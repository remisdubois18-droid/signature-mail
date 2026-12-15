using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Server.DirectoryImport;

namespace SigMgr.Server.Workspace;

/// <summary>Coordonnées envoyées depuis la fenêtre « Mes coordonnées » du PC (un compte Outlook de ce PC).</summary>
public sealed record OwnDetailsRequest(string? Account, IReadOnlyDictionary<string, string?>? Fields, IReadOnlyList<string>? Hidden, string? Email);

/// <summary>Résultat d'un enregistrement : la fiche à jour, ou le refus (message à côté du champ concerné).</summary>
public sealed record OwnDetailsOperation(bool Ok, int Status, string? Message, string? Field, DirectoryRecord? Record)
{
    public static OwnDetailsOperation Done(DirectoryRecord record) => new(true, 200, null, null, record);

    public static OwnDetailsOperation Refused(int status, string message, string? field = null) => new(false, status, message, field, null);
}

/// <summary>Aperçu de la signature d'une personne pour la fenêtre « Mes coordonnées ».</summary>
/// <param name="Kind">organisation (signature complète), complement (sous sa signature personnelle), personnelle
/// (elle garde sa propre signature, rien n'est ajouté), aucune, indisponible (erreur de configuration).</param>
public sealed record OwnPreview(string Kind, string? Html, string? Text, string? TemplateName)
{
    public const string Organisation = "organisation";
    public const string Complement = "complement";
    public const string Personal = "personnelle";
    public const string None = "aucune";
    public const string Unavailable = "indisponible";
}

/// <summary>
/// « Mes coordonnées » : chacun complète ou corrige depuis son PC les informations de sa signature. Ce qui vient de
/// l'Active Directory (ou d'un fichier) ne fait que pré-remplir : une correction est gardée aux synchronisations
/// suivantes (<see cref="DirectoryRecord.LocalFields"/>). Une personne hors de l'annuaire peut créer sa fiche.
/// Rien n'est envoyé aux PC sans « Envoyer aux PC » : la modification compte parmi les changements prêts.
/// </summary>
public sealed partial class WorkspaceStore
{
    /// <summary>Champs de la fenêtre « Mes coordonnées », dans l'ordre affiché.</summary>
    public static readonly IReadOnlyList<string> OwnDetailsFields =
    [
        ProfileFields.GivenName, ProfileFields.Surname, ProfileFields.JobTitle, ProfileFields.Department,
        ProfileFields.Telephone, ProfileFields.InternalPhone, ProfileFields.Mobile,
        ProfileFields.Street, ProfileFields.PostalCode, ProfileFields.City,
    ];

    /// <summary>Champs que la personne peut choisir de ne pas afficher dans sa signature.</summary>
    public static readonly IReadOnlyList<string> HideableFields = [ProfileFields.Mobile, ProfileFields.InternalPhone];

    /// <summary>Champs dont l'absence fait inviter la personne à compléter ses coordonnées.</summary>
    public static readonly IReadOnlyList<string> ExpectedDetails = [ProfileFields.GivenName, ProfileFields.Surname, ProfileFields.JobTitle, ProfileFields.Telephone];

    private static readonly HashSet<string> PhoneFields = new(StringComparer.OrdinalIgnoreCase) { ProfileFields.Telephone, ProfileFields.InternalPhone, ProfileFields.Mobile };

    public AgentRecord? FindAgent(string agentId) => GetAgents().FirstOrDefault(a => a.AgentId.Equals(agentId, StringComparison.Ordinal));

    /// <summary>
    /// Fiche d'un compte Outlook : correspondance de compte définie dans la console, sinon adresse ou alias de l'annuaire.
    /// </summary>
    public DirectoryRecord? PersonForAccount(string account, List<DirectoryRecord>? directory = null, Dictionary<string, string>? mappings = null)
    {
        directory ??= GetDirectory();
        string address = (mappings ?? GetAccountMappings()).GetValueOrDefault(account) ?? account;
        return directory.FirstOrDefault(p => p.Email.Equals(address, StringComparison.OrdinalIgnoreCase))
            ?? directory.FirstOrDefault(p => p.Aliases.Any(a => a.Equals(address, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Comptes Outlook de ce PC (déclarés à son dernier passage ; seulement ceux des sessions Windows prouvées quand les
    /// comptes sont vérifiés), chacun avec sa fiche s'il en a une.
    /// </summary>
    public List<(string Account, DirectoryRecord? Person)> PeopleOfAgent(string agentId)
    {
        AgentRecord? agent = FindAgent(agentId);
        if (agent is null)
        {
            return [];
        }

        List<DirectoryRecord> directory = GetDirectory();
        return [.. TrustedAccounts(agent).Distinct(StringComparer.OrdinalIgnoreCase).Select(a => (a, PersonForAccount(a, directory)))];
    }

    /// <summary>
    /// Comptes à inviter à compléter leurs coordonnées : fiche absente, ou une information attendue manquante (prénom,
    /// nom, fonction, téléphone). Jamais les boîtes partagées ni les fiches désactivées.
    /// </summary>
    public List<string> AccountsToInvite(IEnumerable<string> accounts)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        if (!GetAgentSettings().InviteOwnDetails)
        {
            return [];
        }

        List<DirectoryRecord> directory = GetDirectory();
        var invite = new List<string>();
        foreach (string account in accounts.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            DirectoryRecord? person = PersonForAccount(account, directory);
            if (person is null || (person.Enabled && person.Kind == PersonKind.User && ExpectedDetails.Any(f => !person.Fields.TryGetValue(f, out string? v) || string.IsNullOrWhiteSpace(v))))
            {
                invite.Add(account);
            }
        }

        return invite;
    }

    /// <summary>
    /// Note une correction locale d'un champ (par la personne ou dans la console) pour qu'elle soit gardée aux
    /// synchronisations. <paramref name="sourced"/> : le champ est fourni par l'annuaire d'origine (AD, fichier) ; sa
    /// valeur d'alors est notée, et revenir à cette valeur annule la correction.
    /// </summary>
    public static void TrackLocalEdit(DirectoryRecord record, string field, string? before, string? after, string by, bool sourced)
    {
        ArgumentNullException.ThrowIfNull(record);
        string? key = record.LocalFields?.Keys.FirstOrDefault(k => k.Equals(field, StringComparison.OrdinalIgnoreCase));
        LocalFieldEdit? existing = key is null ? null : record.LocalFields![key];
        if (existing is null && !sourced && by == LocalFieldEdit.ByConsole)
        {
            return; // fiche tenue dans la console : rien à protéger
        }

        string? source = existing is not null ? existing.SourceValue : sourced ? NullIfEmpty(before) : null;
        record.LocalFields ??= new Dictionary<string, LocalFieldEdit>(StringComparer.OrdinalIgnoreCase);
        if (key is not null)
        {
            record.LocalFields.Remove(key);
        }

        if (!(sourced || existing?.SourceValue is not null) || !string.Equals(NullIfEmpty(after), source, StringComparison.Ordinal))
        {
            record.LocalFields[field] = new LocalFieldEdit(by, DateTimeOffset.UtcNow, source);
        }

        if (record.LocalFields.Count == 0)
        {
            record.LocalFields = null;
        }
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    /// Fiche telle qu'elle serait avec ces coordonnées (sans rien enregistrer) : copie de la fiche du compte, ou nouvelle
    /// fiche pour une personne hors de l'annuaire. Lève <see cref="ArgumentException"/> (champ dans Data) si une valeur
    /// est invalide.
    /// </summary>
    public DirectoryRecord ApplyOwnDetails(DirectoryRecord? person, string account, OwnDetailsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        DirectoryRecord record = person is null
            ? new DirectoryRecord { Id = string.Empty, Email = account, Source = DirectorySource.Manual }
            : DirectoryMerge.Clone(person);
        var managed = new HashSet<string>(record.ManagedFields, StringComparer.OrdinalIgnoreCase);
        bool Sourced(string field) => record.Source == DirectorySource.File || (record.Source == DirectorySource.ActiveDirectory && managed.Contains(field));
        void Set(string field, string? value)
        {
            string? before = record.Fields.TryGetValue(field, out string? old) ? old : null;
            if (string.Equals(NullIfEmpty(before), NullIfEmpty(value), StringComparison.Ordinal))
            {
                return;
            }

            TrackLocalEdit(record, field, before, value, LocalFieldEdit.ByPerson, Sourced(field));
            if (string.IsNullOrWhiteSpace(value))
            {
                record.Fields.Remove(field);
            }
            else
            {
                record.Fields[field] = value;
            }
        }

        foreach ((string key, string? raw) in request.Fields ?? new Dictionary<string, string?>())
        {
            string? field = OwnDetailsFields.FirstOrDefault(f => f.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (field is null)
            {
                throw DirectoryValidation.FieldError("Information inconnue : « " + key + " ».", null);
            }

            Set(field, CleanOwnValue(field, raw));
        }

        // Nom affiché : suit le prénom et le nom saisis.
        string composed = string.Join(' ', new[] { record.Fields.GetValueOrDefault(ProfileFields.GivenName), record.Fields.GetValueOrDefault(ProfileFields.Surname) }
            .Where(v => !string.IsNullOrWhiteSpace(v)));
        if (composed.Length > 0 && (request.Fields ?? new Dictionary<string, string?>()).Keys.Any(k => k.Equals(ProfileFields.GivenName, StringComparison.OrdinalIgnoreCase) || k.Equals(ProfileFields.Surname, StringComparison.OrdinalIgnoreCase)))
        {
            Set(ProfileFields.DisplayName, composed);
        }

        List<string> hidden = [.. (request.Hidden ?? []).Select(h => HideableFields.FirstOrDefault(f => f.Equals(h, StringComparison.OrdinalIgnoreCase))).OfType<string>().Distinct(StringComparer.Ordinal)];
        record.HiddenFields = hidden.Count > 0 ? hidden : null;

        string shown = (request.Email ?? string.Empty).Trim();
        if (shown.Length == 0 || shown.Equals(record.Email, StringComparison.OrdinalIgnoreCase))
        {
            record.SignatureEmail = null;
        }
        else if (shown.Length > 254 || !ShownEmailPattern().IsMatch(shown))
        {
            throw DirectoryValidation.FieldError("Adresse e-mail invalide (exemple : prenom.nom@ville.fr).", ProfileFields.Email);
        }
        else
        {
            record.SignatureEmail = shown;
        }

        return record;
    }

    /// <summary>Nettoie une valeur saisie ; les numéros sont mis en forme (04 70 00 00 00, +33 4 70 00 00 00).</summary>
    public static string CleanOwnValue(string field, string? raw)
    {
        string label = DirectoryValidation.FieldLabel(field);
        string text = DirectoryValidation.CleanValue(raw, label, 100, field);
        if (text.Length == 0)
        {
            return text;
        }

        if (PhoneFields.Contains(field))
        {
            if (!PhonePattern().IsMatch(text) || !text.Any(char.IsAsciiDigit))
            {
                throw DirectoryValidation.FieldError(label + " : chiffres, espaces, « + », points ou tirets seulement (exemple : 04 70 00 00 00).", field);
            }

            return FormatPhone(text);
        }

        if (field.Equals(ProfileFields.PostalCode, StringComparison.OrdinalIgnoreCase) && !PostalCodePattern().IsMatch(text))
        {
            throw DirectoryValidation.FieldError(label + " : chiffres et lettres seulement (exemple : 03100).", field);
        }

        return text;
    }

    /// <summary>Numéro français à 10 chiffres → « 04 70 00 00 00 » ; « +33 » suivi de 9 chiffres → « +33 4 70 00 00 00 ».</summary>
    public static string FormatPhone(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string digits = new([.. text.Where(char.IsAsciiDigit)]);
        if (!text.TrimStart().StartsWith('+') && digits.Length == 10 && digits[0] == '0')
        {
            return string.Join(' ', Enumerable.Range(0, 5).Select(i => digits.Substring(i * 2, 2)));
        }

        if (text.TrimStart().StartsWith("+33", StringComparison.Ordinal) && digits.Length == 11)
        {
            string rest = digits[2..];
            return "+33 " + rest[0] + " " + string.Join(' ', Enumerable.Range(0, 4).Select(i => rest.Substring(1 + (i * 2), 2)));
        }

        return string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Enregistre les coordonnées d'un compte de ce PC (fiche existante corrigée, ou nouvelle fiche pour une personne hors
    /// de l'annuaire). Le compte doit être l'un de ceux que le PC a déclarés.
    /// </summary>
    public async Task<OwnDetailsOperation> SaveOwnDetailsAsync(string agentId, OwnDetailsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            AgentRecord? agent = FindAgent(agentId);
            string account = (request.Account ?? string.Empty).Trim();
            if (agent is null || !TrustedAccounts(agent).Contains(account, StringComparer.OrdinalIgnoreCase))
            {
                return OwnDetailsOperation.Refused(403, "Ce compte Outlook n'est pas celui de ce PC : rouvrez « Mes coordonnées » depuis le menu Démarrer.");
            }

            List<DirectoryRecord> directory = GetDirectory();
            DirectoryRecord? person = PersonForAccount(account, directory);
            if (person is not null && person.Kind == PersonKind.SharedMailbox)
            {
                return OwnDetailsOperation.Refused(409, "Ce compte est une boîte partagée : ses informations se modifient dans la console.");
            }

            DirectoryRecord updated;
            try
            {
                updated = ApplyOwnDetails(person, account, request);
            }
            catch (ArgumentException ex)
            {
                return OwnDetailsOperation.Refused(400, ex.Message, ex.Data[DirectoryValidation.FieldDataKey] as string);
            }

            if (person is null)
            {
                if (directory.Count >= DirectoryValidation.MaxPersons)
                {
                    return OwnDetailsOperation.Refused(400, "Annuaire plein : demandez au service informatique de vous ajouter.");
                }

                updated.Id = account;
                for (int i = 2; directory.Any(p => p.Id.Equals(updated.Id, StringComparison.Ordinal)); i++)
                {
                    updated.Id = account + "#" + i.ToString(CultureInfo.InvariantCulture);
                }

                directory.Add(updated);
            }
            else
            {
                directory[directory.IndexOf(person)] = updated;
            }

            Write("directory.json", directory);
            return OwnDetailsOperation.Done(updated);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Signature qu'aurait cette fiche (telle que les PC la recevraient au prochain envoi) : même calcul que l'envoi,
    /// limité à cette personne. Images intégrées (data:) : la fenêtre du PC n'a pas accès aux images de la console.
    /// </summary>
    public OwnPreview PreviewFor(DirectoryRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        PublicationInput all = BuildInput(Info.LastPublishedVersion + 1);
        OrganizationSettings settings = GetSettings();
        var input = new PublicationInput
        {
            InstallationId = all.InstallationId,
            Version = all.Version,
            Templates = all.Templates,
            Rules = all.Rules,
            Directory = [WithDefaults(string.IsNullOrEmpty(record.Id) ? WithId(record) : record, settings).ToEntry()],
            Today = all.Today,
            TimeZone = all.TimeZone,
            InternalDomains = all.InternalDomains,
            AssetLoader = all.AssetLoader,
        };
        PublicationResult result;
        try
        {
            result = PublicationCompiler.Compile(input);
        }
        catch (PublicationException)
        {
            return new OwnPreview(OwnPreview.Unavailable, null, null, null);
        }

        result.Decisions.TryGetValue(record.Email, out RuleDecision? decision);
        PublishedVariant? variant = result.VariantFor(record.Email);
        if (variant is null)
        {
            return new OwnPreview(decision?.Action == RuleAction.KeepPersonal ? OwnPreview.Personal : OwnPreview.None, null, null, null);
        }

        string html = InlineAssets(variant.Html);
        bool complement = string.Equals(variant.Placement, PublishedVariant.AppendToPersonal, StringComparison.Ordinal);
        string? name = !complement && all.Templates.TryGetValue(variant.TemplateId, out SignatureTemplate? template) ? template.Name : null;
        return new OwnPreview(complement ? OwnPreview.Complement : OwnPreview.Organisation, html, variant.Text, name);
    }

    /// <summary>Remplace les références « asset:nom » par l'image elle-même (data:), pour un aperçu autonome.</summary>
    private string InlineAssets(string html) => AssetReference.Rewrite(html, name =>
    {
        byte[]? content = GetAsset(name);
        if (content is null)
        {
            return string.Empty;
        }

        string type = name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ? "image/jpeg" : name.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) ? "image/gif" : "image/png";
        return "data:" + type + ";base64," + Convert.ToBase64String(content);
    });

    private static DirectoryRecord WithId(DirectoryRecord record)
    {
        DirectoryRecord copy = DirectoryMerge.Clone(record);
        copy.Id = record.Email;
        return copy;
    }

    /// <summary>
    /// Suggestions pour la fenêtre « Mes coordonnées » : adresses (rue, code postal, ville) et services déjà connus,
    /// les plus fréquents d'abord.
    /// </summary>
    public (List<(string Street, string PostalCode, string City, int Count)> Addresses, List<string> Departments) OwnDetailsSuggestions()
    {
        List<DirectoryRecord> people = [.. GetDirectory().Where(p => p.Enabled)];
        var addresses = people
            .Select(p => (Street: p.Fields.GetValueOrDefault(ProfileFields.Street) ?? string.Empty, PostalCode: p.Fields.GetValueOrDefault(ProfileFields.PostalCode) ?? string.Empty, City: p.Fields.GetValueOrDefault(ProfileFields.City) ?? string.Empty))
            .Where(a => a.Street.Length > 0)
            .GroupBy(a => (a.Street.ToUpperInvariant(), a.PostalCode, a.City.ToUpperInvariant()))
            .Select(g => (g.First().Street, g.First().PostalCode, g.First().City, Count: g.Count()))
            .OrderByDescending(a => a.Count).ThenBy(a => a.Street, StringComparer.CurrentCultureIgnoreCase)
            .Take(15)
            .ToList();
        List<string> departments = [.. people
            .Select(p => p.Fields.GetValueOrDefault(ProfileFields.Department))
            .OfType<string>()
            .Where(d => d.Length > 0)
            .GroupBy(d => d, StringComparer.CurrentCultureIgnoreCase)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
            .Take(40)
            .Select(g => g.First())];
        return (addresses, departments);
    }

    [GeneratedRegex(@"^[0-9+().\-/ ]{1,30}$", RegexOptions.CultureInvariant)]
    private static partial Regex PhonePattern();

    [GeneratedRegex(@"^[0-9A-Za-z \-]{1,10}$", RegexOptions.CultureInvariant)]
    private static partial Regex PostalCodePattern();

    [GeneratedRegex(@"^[^@\s<>""(),;:\\]{1,64}@[A-Za-z0-9](?:[A-Za-z0-9\-]{0,62}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9\-]{0,62}[A-Za-z0-9])?)+$", RegexOptions.CultureInvariant)]
    private static partial Regex ShownEmailPattern();
}
