using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Server.Workspace;

namespace SigMgr.Server.DirectoryImport;

public enum DirectoryChangeKind
{
    Added,
    Updated,
    Disabled,
    Removed,
}

/// <summary>Valeur d'une donnée avant / après (null = absente).</summary>
public sealed record FieldChange(string Field, string Label, string? Before, string? After);

/// <summary>Changement prévu pour une personne.</summary>
public sealed record PersonChange(DirectoryChangeKind Kind, string Id, string Email, string DisplayName, IReadOnlyList<FieldChange> Fields);

/// <summary>Remarque sur une personne ou une ligne (non bloquante : la personne concernée est laissée de côté).</summary>
public sealed record DirectoryWarning(string Subject, string Message);

/// <summary>
/// Changements calculés avant leur application (« aperçu ») : rien n'est modifié tant que l'administrateur n'a pas validé.
/// </summary>
public sealed class DirectoryChangeSet
{
    /// <summary><c>file</c> (import Excel / CSV) ou <c>ad</c> (Active Directory).</summary>
    public string Origin { get; init; } = "file";

    public List<PersonChange> Changes { get; } = [];

    public int Unchanged { get; set; }

    public List<DirectoryWarning> Warnings { get; } = [];

    public List<ImportError> Errors { get; init; } = [];

    public List<string> IgnoredColumns { get; init; } = [];

    public int Added => Changes.Count(c => c.Kind == DirectoryChangeKind.Added);

    public int Updated => Changes.Count(c => c.Kind == DirectoryChangeKind.Updated);

    public int Disabled => Changes.Count(c => c.Kind == DirectoryChangeKind.Disabled);

    public int Removed => Changes.Count(c => c.Kind == DirectoryChangeKind.Removed);

    /// <summary>Changement massif (beaucoup de personnes désactivées ou retirées) : confirmation explicite exigée.</summary>
    public bool RequiresConfirmation { get; set; }

    public string? ConfirmationMessage { get; set; }

    /// <summary>Annuaire complet après application (non envoyé à la console).</summary>
    [JsonIgnore]
    public List<DirectoryRecord> Result { get; set; } = [];
}

/// <summary>
/// Calcul des changements d'annuaire : import de fichier (fusion ou remplacement) et synchronisation Active Directory.
/// Fonctions pures : l'annuaire actuel n'est jamais modifié, le résultat est une copie.
/// </summary>
public static class DirectoryMerge
{
    /// <summary>Au-delà, une désactivation ou un retrait est jugé massif et doit être confirmé.</summary>
    public static int MassChangeThreshold(int population) => Math.Max(3, population / 10);

    /// <summary>
    /// Import d'un fichier. Fusion : ajoute et met à jour (seules les colonnes présentes dans le fichier sont modifiées).
    /// Remplacement : en plus, retire les personnes absentes du fichier. Les personnes de l'Active Directory ne sont jamais
    /// modifiées ni retirées par un fichier.
    /// </summary>
    public static DirectoryChangeSet FromFile(IReadOnlyList<DirectoryRecord> current, ImportResult import, bool replace)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(import);
        var set = new DirectoryChangeSet { Origin = "file", Errors = [.. import.Errors], IgnoredColumns = [.. import.IgnoredColumns] };
        List<DirectoryRecord> result = [.. current.Select(Clone)];
        Dictionary<string, DirectoryRecord> byEmail = Index(result, aliases: false);
        Dictionary<string, DirectoryRecord> byAddress = Index(result, aliases: true);
        var touched = new HashSet<string>(StringComparer.Ordinal);

        foreach (DirectoryRecord incoming in import.Records)
        {
            if (Check(incoming) is { } invalid)
            {
                set.Warnings.Add(new DirectoryWarning(incoming.Email, invalid + " Ligne ignorée."));
                continue;
            }

            byEmail.TryGetValue(incoming.Email, out DirectoryRecord? record);
            if (record is null && byAddress.TryGetValue(incoming.Email, out DirectoryRecord? owner))
            {
                set.Warnings.Add(new DirectoryWarning(incoming.Email, "Cette adresse est un alias de " + owner.DisplayName + ". Ligne ignorée."));
                continue;
            }

            if (record is { Source: DirectorySource.ActiveDirectory })
            {
                touched.Add(record.Id);
                set.Warnings.Add(new DirectoryWarning(incoming.Email, "Personne gérée par l'Active Directory : ligne ignorée (modifiez-la dans l'Active Directory)."));
                continue;
            }

            DropConflictingAliases(incoming, byAddress, record, set);
            if (record is null)
            {
                incoming.Id = UniqueId(result, incoming.Email);
                incoming.Source = DirectorySource.File;
                result.Add(incoming);
                byEmail[incoming.Email] = incoming;
                Register(byAddress, incoming);
                touched.Add(incoming.Id);
                set.Changes.Add(Describe(DirectoryChangeKind.Added, null, incoming));
                continue;
            }

            DirectoryRecord before = Clone(record);
            foreach (string column in import.Columns)
            {
                switch (column)
                {
                    case DirectoryValidation.GroupsKey:
                        record.Groups = [.. incoming.Groups];
                        break;
                    case DirectoryValidation.AliasesKey:
                        record.Aliases = [.. incoming.Aliases];
                        break;
                    case "kind":
                        record.Kind = incoming.Kind;
                        break;
                    case DirectoryValidation.EnabledKey:
                        record.Enabled = incoming.Enabled;
                        break;
                    default:
                        string? value = incoming.Fields.TryGetValue(column, out string? found) ? found : null;
                        if (!KeepLocal(record, column, value))
                        {
                            SetField(record, column, value);
                        }

                        break;
                }
            }

            // Nom affiché recomposé par l'import à partir du prénom et du nom.
            if (!import.Columns.Contains(ProfileFields.DisplayName, StringComparer.OrdinalIgnoreCase)
                && !record.IsLocal(ProfileFields.DisplayName)
                && incoming.Fields.TryGetValue(ProfileFields.DisplayName, out string? composed))
            {
                record.Fields[ProfileFields.DisplayName] = composed;
            }

            touched.Add(record.Id);
            Register(byAddress, record);
            AddIfChanged(set, before, record);
        }

        if (replace)
        {
            foreach (DirectoryRecord record in result.Where(r => r.Source != DirectorySource.ActiveDirectory && !touched.Contains(r.Id)).ToList())
            {
                result.Remove(record);
                set.Changes.Add(Describe(DirectoryChangeKind.Removed, record, null));
            }

            int population = current.Count(r => r.Source != DirectorySource.ActiveDirectory);
            if (set.Removed > MassChangeThreshold(population))
            {
                set.RequiresConfirmation = true;
                set.ConfirmationMessage = set.Removed.ToString(CultureInfo.InvariantCulture)
                    + " personne(s) absente(s) du fichier seront retirées de l'annuaire.";
            }
        }

        set.Result = result;
        return set;
    }

    /// <summary>
    /// Synchronisation Active Directory. Rapprochement par identifiant stable (objectGUID), sinon par adresse principale
    /// (une fiche saisie ou importée passe alors sous la gestion de l'Active Directory). Une personne de l'Active Directory
    /// qui n'est plus renvoyée (supprimée, désactivée, sortie du filtre) est <b>désactivée</b>, jamais supprimée.
    /// </summary>
    public static DirectoryChangeSet FromActiveDirectory(IReadOnlyList<DirectoryRecord> current, IReadOnlyList<DirectoryRecord> incoming, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(incoming);
        var set = new DirectoryChangeSet { Origin = "ad" };
        List<DirectoryRecord> result = [.. current.Select(Clone)];
        var byExternal = new Dictionary<string, DirectoryRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (DirectoryRecord r in result.Where(r => r.Source == DirectorySource.ActiveDirectory && !string.IsNullOrEmpty(r.ExternalId)))
        {
            byExternal.TryAdd(r.ExternalId!, r);
        }

        Dictionary<string, DirectoryRecord> byEmail = Index(result, aliases: false);
        Dictionary<string, DirectoryRecord> byAddress = Index(result, aliases: true);
        var matched = new HashSet<string>(StringComparer.Ordinal);

        foreach (DirectoryRecord source in incoming)
        {
            DirectoryRecord person = Clone(source);
            if (Check(person) is { } invalid)
            {
                set.Warnings.Add(new DirectoryWarning(person.Email, invalid + " Personne ignorée."));
                continue;
            }

            DirectoryRecord? record = null;
            if (!string.IsNullOrEmpty(person.ExternalId))
            {
                byExternal.TryGetValue(person.ExternalId, out record);
            }

            if (record is null && byEmail.TryGetValue(person.Email, out DirectoryRecord? sameEmail)
                && (sameEmail.Source != DirectorySource.ActiveDirectory || !matched.Contains(sameEmail.Id)))
            {
                record = sameEmail;
            }

            if (record is not null && matched.Contains(record.Id))
            {
                set.Warnings.Add(new DirectoryWarning(person.Email, "Adresse présente deux fois dans l'Active Directory : seconde fiche ignorée."));
                continue;
            }

            if (byAddress.TryGetValue(person.Email, out DirectoryRecord? holder) && holder != record && holder.Source != DirectorySource.ActiveDirectory)
            {
                set.Warnings.Add(new DirectoryWarning(person.Email, "Cette adresse est déjà un alias de " + holder.DisplayName + " (fiche de la console) : personne ignorée."));
                continue;
            }

            DropConflictingAliases(person, byAddress, record, set, onlyLocal: true);
            person.Source = DirectorySource.ActiveDirectory;
            person.SyncedAtUtc = now;
            if (record is null)
            {
                person.Id = UniqueId(result, person.Email);
                result.Add(person);
                byEmail[person.Email] = person;
                Register(byAddress, person);
                matched.Add(person.Id);
                set.Changes.Add(Describe(DirectoryChangeKind.Added, null, person));
                continue;
            }

            DirectoryRecord before = Clone(record);
            record.Email = person.Email;
            record.Aliases = [.. person.Aliases];
            record.Groups = [.. person.Groups];
            record.Enabled = person.Enabled;
            if (person.Kind == PersonKind.SharedMailbox)
            {
                record.Kind = PersonKind.SharedMailbox; // reconnue par Exchange ; sinon le type choisi dans la console est conservé
            }

            foreach (string field in person.ManagedFields.Where(DirectoryValidation.IsAllowedField))
            {
                string? value = person.Fields.TryGetValue(field, out string? found) ? found : null;
                if (!KeepLocal(record, field, value))
                {
                    SetField(record, field, value);
                }
            }

            record.Source = DirectorySource.ActiveDirectory;
            record.ExternalId = person.ExternalId;
            record.WindowsSid = person.WindowsSid;
            record.WindowsLogin = person.WindowsLogin;
            record.WindowsUpn = person.WindowsUpn;
            record.DelegatedMailboxes = person.DelegatedMailboxes is { Count: > 0 } delegated ? [.. delegated] : null;
            record.ManagedFields = [.. person.ManagedFields];
            record.SyncedAtUtc = now;
            byEmail[record.Email] = record;
            Register(byAddress, record);
            matched.Add(record.Id);
            AddIfChanged(set, before, record);
        }

        int population = current.Count(r => r.Source == DirectorySource.ActiveDirectory && r.Enabled);
        foreach (DirectoryRecord record in result.Where(r => r.Source == DirectorySource.ActiveDirectory && r.Enabled && !matched.Contains(r.Id)))
        {
            DirectoryRecord before = Clone(record);
            record.Enabled = false;
            record.SyncedAtUtc = now;
            AddIfChanged(set, before, record);
        }

        int disabled = set.Disabled;
        if (population > 0 && incoming.Count == 0)
        {
            set.RequiresConfirmation = true;
            set.ConfirmationMessage = "L'Active Directory n'a renvoyé personne : les " + population.ToString(CultureInfo.InvariantCulture)
                + " personnes synchronisées seraient désactivées. Vérifiez le filtre et le compte de lecture.";
        }
        else if (disabled > MassChangeThreshold(population))
        {
            set.RequiresConfirmation = true;
            set.ConfirmationMessage = disabled.ToString(CultureInfo.InvariantCulture) + " personne(s) sur "
                + population.ToString(CultureInfo.InvariantCulture) + " seraient désactivées (absentes de l'Active Directory ou hors du filtre).";
        }

        set.Result = result;
        return set;
    }

    /// <summary>Contrôle d'une fiche venant d'un fichier ou d'un annuaire ; message d'erreur ou null.</summary>
    public static string? Check(DirectoryRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!CsvDirectoryImporter.LooksLikeEmail(record.Email))
        {
            return "Adresse e-mail invalide.";
        }

        foreach ((string key, string value) in record.Fields)
        {
            if (!DirectoryValidation.IsAllowedField(key))
            {
                return "Colonne « " + key + " » non utilisable (40 lettres ou chiffres au plus).";
            }

            if (value.Length > DirectoryValidation.MaxFieldLength || value.Any(char.IsControl))
            {
                return DirectoryValidation.FieldLabel(key) + " : valeur trop longue ou caractères non autorisés.";
            }
        }

        if (record.Groups.Count > DirectoryValidation.MaxGroups || record.Groups.Any(g => g.Length > DirectoryValidation.MaxGroupLength || g.Any(char.IsControl)))
        {
            return "Groupes trop nombreux ou trop longs.";
        }

        record.Aliases = [.. record.Aliases.Where(a => CsvDirectoryImporter.LooksLikeEmail(a) && !a.Equals(record.Email, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(DirectoryValidation.MaxAliases)];
        return null;
    }

    public static DirectoryRecord Clone(DirectoryRecord source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new DirectoryRecord
        {
            Id = source.Id,
            Email = source.Email,
            Kind = source.Kind,
            Enabled = source.Enabled,
            Aliases = [.. source.Aliases],
            Groups = [.. source.Groups],
            Fields = new Dictionary<string, string>(source.Fields, StringComparer.OrdinalIgnoreCase),
            Source = source.Source,
            ExternalId = source.ExternalId,
            ManagedFields = [.. source.ManagedFields],
            SyncedAtUtc = source.SyncedAtUtc,
            LocalFields = source.LocalFields is null ? null : new Dictionary<string, LocalFieldEdit>(source.LocalFields, StringComparer.OrdinalIgnoreCase),
            HiddenFields = source.HiddenFields is null ? null : [.. source.HiddenFields],
            SignatureEmail = source.SignatureEmail,
            WindowsSid = source.WindowsSid,
            WindowsLogin = source.WindowsLogin,
            WindowsUpn = source.WindowsUpn,
            DelegatedMailboxes = source.DelegatedMailboxes is null ? null : [.. source.DelegatedMailboxes],
        };
    }

    /// <summary>
    /// Champ corrigé localement (par la personne ou dans la console) : l'annuaire ne fait que pré-remplir, la correction
    /// est gardée et la nouvelle valeur de l'annuaire notée ; si l'annuaire donne désormais la même valeur, la correction
    /// n'a plus lieu d'être. Faux si le champ n'est pas corrigé (l'annuaire l'écrit normalement).
    /// </summary>
    public static bool KeepLocal(DirectoryRecord record, string field, string? incoming)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.LocalFields is null)
        {
            return false;
        }

        string? key = record.LocalFields.Keys.FirstOrDefault(k => k.Equals(field, StringComparison.OrdinalIgnoreCase));
        if (key is null)
        {
            return false;
        }

        string current = record.Fields.TryGetValue(field, out string? value) ? value : string.Empty;
        if (string.Equals(current, incoming ?? string.Empty, StringComparison.Ordinal))
        {
            record.LocalFields.Remove(key);
        }
        else
        {
            record.LocalFields[key] = record.LocalFields[key] with { SourceValue = string.IsNullOrEmpty(incoming) ? null : incoming };
        }

        if (record.LocalFields.Count == 0)
        {
            record.LocalFields = null;
        }

        return true;
    }

    /// <summary>Différences visibles entre deux états d'une fiche (adresse, type, état, alias, groupes, champs).</summary>
    public static List<FieldChange> Compare(DirectoryRecord? before, DirectoryRecord? after)
    {
        var changes = new List<FieldChange>();
        void Add(string field, string? a, string? b)
        {
            a = string.IsNullOrEmpty(a) ? null : a;
            b = string.IsNullOrEmpty(b) ? null : b;
            if (!string.Equals(a, b, StringComparison.Ordinal))
            {
                changes.Add(new FieldChange(field, DirectoryValidation.FieldLabel(field), a, b));
            }
        }

        Add(DirectoryValidation.EmailKey, before?.Email, after?.Email);
        Add("kind", before is null ? null : DirectoryCsv.KindLabel(before.Kind), after is null ? null : DirectoryCsv.KindLabel(after.Kind));
        Add(DirectoryValidation.EnabledKey, before is null ? null : YesNo(before.Enabled), after is null ? null : YesNo(after.Enabled));
        Add(DirectoryValidation.AliasesKey, JoinSorted(before?.Aliases), JoinSorted(after?.Aliases));
        Add(DirectoryValidation.GroupsKey, JoinSorted(before?.Groups), JoinSorted(after?.Groups));
        Add(DirectoryValidation.WindowsAccountKey, WindowsAccount(before), WindowsAccount(after));
        Add(DirectoryValidation.DelegatedKey, JoinSorted(before?.DelegatedMailboxes), JoinSorted(after?.DelegatedMailboxes));
        IEnumerable<string> keys = (before?.Fields.Keys ?? Enumerable.Empty<string>()).Concat(after?.Fields.Keys ?? Enumerable.Empty<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => Order(k)).ThenBy(k => k, StringComparer.OrdinalIgnoreCase);
        foreach (string key in keys)
        {
            Add(key, before?.Fields.GetValueOrDefault(key), after?.Fields.GetValueOrDefault(key));
        }

        return changes;
    }

    private static int Order(string field)
    {
        int index = ProfileFields.All.ToList().FindIndex(f => f.Equals(field, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? int.MaxValue : index;
    }

    private static string YesNo(bool value) => value ? "oui" : "non";

    private static string? JoinSorted(IEnumerable<string>? values) =>
        values is null ? null : string.Join(", ", values.Order(StringComparer.OrdinalIgnoreCase));

    private static string? WindowsAccount(DirectoryRecord? record) =>
        record is null || (record.WindowsLogin is null && record.WindowsUpn is null && record.WindowsSid is null) ? null
            : string.Join(" ", new[] { record.WindowsLogin, record.WindowsUpn, record.WindowsSid }.Where(v => !string.IsNullOrEmpty(v)));

    private static void AddIfChanged(DirectoryChangeSet set, DirectoryRecord before, DirectoryRecord after)
    {
        List<FieldChange> changes = Compare(before, after);
        if (changes.Count == 0)
        {
            set.Unchanged++;
            return;
        }

        DirectoryChangeKind kind = before.Enabled && !after.Enabled ? DirectoryChangeKind.Disabled : DirectoryChangeKind.Updated;
        set.Changes.Add(new PersonChange(kind, after.Id, after.Email, after.DisplayName, changes));
    }

    private static PersonChange Describe(DirectoryChangeKind kind, DirectoryRecord? before, DirectoryRecord? after)
    {
        DirectoryRecord subject = (after ?? before)!;
        return new PersonChange(kind, subject.Id, subject.Email, subject.DisplayName, Compare(before, after));
    }

    private static void SetField(DirectoryRecord record, string field, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            record.Fields.Remove(field);
        }
        else
        {
            record.Fields[field] = value;
        }
    }

    private static Dictionary<string, DirectoryRecord> Index(IEnumerable<DirectoryRecord> records, bool aliases)
    {
        var index = new Dictionary<string, DirectoryRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (DirectoryRecord r in records)
        {
            index.TryAdd(r.Email, r);
            if (aliases)
            {
                foreach (string alias in r.Aliases)
                {
                    index.TryAdd(alias, r);
                }
            }
        }

        return index;
    }

    private static void Register(Dictionary<string, DirectoryRecord> byAddress, DirectoryRecord record)
    {
        byAddress[record.Email] = record;
        foreach (string alias in record.Aliases)
        {
            byAddress.TryAdd(alias, record);
        }
    }

    /// <summary>Retire les alias déjà portés par une autre fiche (avec un avertissement).</summary>
    private static void DropConflictingAliases(DirectoryRecord incoming, Dictionary<string, DirectoryRecord> byAddress, DirectoryRecord? self, DirectoryChangeSet set, bool onlyLocal = false)
    {
        foreach (string alias in incoming.Aliases.ToList())
        {
            if (byAddress.TryGetValue(alias, out DirectoryRecord? owner) && owner != self
                && (!onlyLocal || owner.Source != DirectorySource.ActiveDirectory))
            {
                incoming.Aliases.Remove(alias);
                set.Warnings.Add(new DirectoryWarning(incoming.Email, "Alias « " + alias + " » ignoré : déjà utilisé par " + owner.DisplayName + "."));
            }
        }
    }

    private static string UniqueId(IEnumerable<DirectoryRecord> records, string email)
    {
        var ids = new HashSet<string>(records.Select(r => r.Id), StringComparer.Ordinal);
        string id = email.ToLowerInvariant();
        for (int i = 2; ids.Contains(id); i++)
        {
            id = email.ToLowerInvariant() + "#" + i.ToString(CultureInfo.InvariantCulture);
        }

        return id;
    }
}
