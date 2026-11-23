using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using SigMgr.Rules;
using SigMgr.Server.DirectoryImport;
using SigMgr.Server.DirectoryImport.ActiveDirectory;

namespace SigMgr.Server.Workspace;

/// <summary>Changements en attente de validation (aperçu), conservés 30 minutes au plus.</summary>
internal sealed record PendingDirectoryChanges(DirectoryChangeSet Changes, string DirectoryHash, DateTimeOffset CreatedAtUtc, string Trigger);

/// <summary>Compte rendu d'une synchronisation (historique affiché dans la console).</summary>
public sealed class AdSyncReport
{
    public DateTimeOffset AtUtc { get; set; }

    /// <summary>« manuelle » ou « planifiée ».</summary>
    public string Trigger { get; set; } = string.Empty;

    /// <summary>« aperçu », « appliquée », « aucun changement », « non appliquée », « erreur ».</summary>
    public string Outcome { get; set; } = string.Empty;

    public int Added { get; set; }

    public int Updated { get; set; }

    public int Disabled { get; set; }

    public int Warnings { get; set; }

    public string Message { get; set; } = string.Empty;

    public long DurationMs { get; set; }
}

/// <summary>Résultat d'une opération sur une fiche : réussite, ou refus avec un message en français.</summary>
public sealed record PersonOperation(bool Ok, int Status, string? Message, DirectoryRecord? Record)
{
    /// <summary>Champ de la console concerné par le refus (message affiché à côté), ou null.</summary>
    public string? Field { get; init; }

    public static PersonOperation Done(DirectoryRecord? record) => new(true, 200, null, record);

    public static PersonOperation Refused(int status, string message, string? field = null) => new(false, status, message, null) { Field = field };
}

/// <summary>Annuaire : saisie dans la console, aperçu et application des imports, réglages de l'Active Directory.</summary>
public sealed partial class WorkspaceStore
{
    public const int MaxPendingChanges = 8;
    public static readonly TimeSpan PendingLifetime = TimeSpan.FromMinutes(30);
    private const int MaxSyncHistory = 30;

    private readonly Dictionary<string, PendingDirectoryChanges> pendingChanges = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim adSyncGate = new(1, 1);
    private AdSecretStore? adSecrets;

    /// <summary>Ouverture de la connexion à l'annuaire (remplacée par un annuaire simulé dans les tests).</summary>
    public Func<AdSettings, string?, ILdapDirectory> LdapFactory { get; set; } = LdapDirectoryClient.Connect;

    internal AdSecretStore AdSecrets => adSecrets ??= new AdSecretStore(Path.Combine(Root, "secrets"), MachineScopeSecrets);

    /// <summary>Une seule synchronisation à la fois (manuelle ou planifiée).</summary>
    internal SemaphoreSlim AdSyncGate => adSyncGate;

    // ---------- fiches ----------

    public async Task<PersonOperation> CreatePersonAsync(PersonEditRequest request)
    {
        DirectoryRecord record = DirectoryValidation.Build(request);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<DirectoryRecord> directory = GetDirectory();
            if (directory.Count >= DirectoryValidation.MaxPersons)
            {
                return PersonOperation.Refused(400, "Annuaire plein (" + DirectoryValidation.MaxPersons + " personnes au plus).");
            }

            if (DirectoryValidation.FindAddressConflict(directory, record, null) is { } conflict)
            {
                return PersonOperation.Refused(409, conflict, ConflictField(conflict, record));
            }

            record.Id = record.Email;
            for (int i = 2; directory.Any(p => p.Id.Equals(record.Id, StringComparison.Ordinal)); i++)
            {
                record.Id = record.Email + "#" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            record.Source = DirectorySource.Manual;
            directory.Add(record);
            Write("directory.json", directory);
            return PersonOperation.Done(record);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Modifie une fiche. Pour une personne de l'Active Directory, l'identité tenue par l'annuaire (adresse, alias,
    /// groupes, compte activé) reste en lecture seule ; ses coordonnées ne font que pré-remplir la fiche : une correction
    /// faite ici est gardée aux synchronisations suivantes (<see cref="DirectoryRecord.LocalFields"/>).
    /// </summary>
    public async Task<PersonOperation> UpdatePersonAsync(string id, PersonEditRequest request)
    {
        DirectoryRecord wanted = DirectoryValidation.Build(request);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<DirectoryRecord> directory = GetDirectory();
            DirectoryRecord? record = directory.FirstOrDefault(p => p.Id.Equals(id, StringComparison.Ordinal));
            if (record is null)
            {
                return PersonOperation.Refused(404, "Personne introuvable (elle a peut-être été supprimée entre-temps).");
            }

            List<FieldChange> changes = DirectoryMerge.Compare(record, wanted);
            var managed = new HashSet<string>(record.ManagedFields, StringComparer.OrdinalIgnoreCase);
            if (record.Source == DirectorySource.ActiveDirectory)
            {
                // Identité tenue par l'AD (adresse, alias, groupes, compte activé) : elle décide des règles et des PC.
                FieldChange? locked = changes.FirstOrDefault(c => managed.Contains(c.Field) && !DirectoryValidation.IsAllowedField(c.Field));
                if (locked is not null)
                {
                    return PersonOperation.Refused(409, "« " + locked.Label + " » vient de l'Active Directory : modifiez-le dans l'Active Directory, il sera repris à la prochaine synchronisation.", locked.Field);
                }
            }

            if (DirectoryValidation.FindAddressConflict(directory, wanted, record.Id) is { } conflict)
            {
                return PersonOperation.Refused(409, conflict, ConflictField(conflict, wanted));
            }

            // Coordonnées corrigées : gardées aux synchronisations (AD) et aux imports, valeur de l'annuaire notée.
            foreach (FieldChange change in changes.Where(c => DirectoryValidation.IsAllowedField(c.Field)))
            {
                TrackLocalEdit(record, change.Field, change.Before, change.After, LocalFieldEdit.ByConsole,
                    sourced: record.Source == DirectorySource.ActiveDirectory && managed.Contains(change.Field));
            }

            record.Email = wanted.Email;
            record.Kind = wanted.Kind;
            record.Enabled = wanted.Enabled;
            record.Aliases = wanted.Aliases;
            record.Groups = wanted.Groups;
            record.Fields = wanted.Fields;
            Write("directory.json", directory);
            return PersonOperation.Done(record);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<PersonOperation> DeletePersonAsync(string id)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<DirectoryRecord> directory = GetDirectory();
            DirectoryRecord? record = directory.FirstOrDefault(p => p.Id.Equals(id, StringComparison.Ordinal));
            if (record is null)
            {
                return PersonOperation.Refused(404, "Personne introuvable.");
            }

            if (record.Source == DirectorySource.ActiveDirectory)
            {
                return PersonOperation.Refused(409, "Cette personne vient de l'Active Directory : elle reviendrait à la prochaine synchronisation. "
                    + "Désactivez son compte dans l'Active Directory, ou indiquez « Compte technique » comme type, ou excluez-la d'une règle.");
            }

            string? rule = RulesUsing(record);
            if (rule is not null)
            {
                return PersonOperation.Refused(409, "Cette personne est citée dans la règle « " + rule + " » : retirez-la de la règle avant de la supprimer, ou désactivez-la.");
            }

            directory.Remove(record);
            Write("directory.json", directory);
            return PersonOperation.Done(null);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Champ à signaler pour une adresse déjà utilisée : l'adresse principale, ou les alias.</summary>
    private static string ConflictField(string conflict, DirectoryRecord candidate) =>
        conflict.Contains("« " + candidate.Email + " »", StringComparison.OrdinalIgnoreCase) ? DirectoryValidation.EmailKey : DirectoryValidation.AliasesKey;

    /// <summary>Changements d'un aperçu encore valable (consultation complète avant validation), ou null.</summary>
    internal DirectoryChangeSet? StagedChanges(string? token)
    {
        lock (pendingChanges)
        {
            return token is not null && pendingChanges.TryGetValue(token, out PendingDirectoryChanges? pending) && DateTimeOffset.UtcNow - pending.CreatedAtUtc <= PendingLifetime
                ? pending.Changes
                : null;
        }
    }

    private string? RulesUsing(DirectoryRecord record)
    {
        var keys = new HashSet<string>(record.Aliases.Append(record.Email).Append(record.Id), StringComparer.OrdinalIgnoreCase);
        foreach (SignatureRule rule in GetRules())
        {
            IEnumerable<RuleTarget> targets = rule.Exclusions.Append(rule.Target);
            if (targets.Any(t => t.Kind == TargetKind.User && t.Value is not null && keys.Contains(t.Value)))
            {
                return rule.Name.Length > 0 ? rule.Name : rule.Id;
            }
        }

        return null;
    }

    // ---------- aperçu puis application ----------

    /// <summary>Met de côté des changements calculés ; renvoie le jeton à présenter pour les appliquer.</summary>
    /// <param name="directoryHash">Empreinte de l'annuaire lu pour calculer les changements (<see cref="DirectoryHash"/>).</param>
    internal string StageChanges(DirectoryChangeSet changes, string trigger, string directoryHash)
    {
        string token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        lock (pendingChanges)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            foreach (string old in pendingChanges.Where(p => now - p.Value.CreatedAtUtc > PendingLifetime).Select(p => p.Key).ToList())
            {
                pendingChanges.Remove(old);
            }

            while (pendingChanges.Count >= MaxPendingChanges)
            {
                pendingChanges.Remove(pendingChanges.MinBy(p => p.Value.CreatedAtUtc).Key);
            }

            pendingChanges[token] = new PendingDirectoryChanges(changes, directoryHash, now, trigger);
        }

        return token;
    }

    /// <summary>
    /// Applique des changements mis de côté. Refusé si le jeton est inconnu ou périmé, si l'annuaire a changé depuis
    /// l'aperçu, ou si un changement massif n'a pas été confirmé.
    /// </summary>
    public async Task<PersonOperation> ApplyChangesAsync(string? token, bool confirmed)
    {
        PendingDirectoryChanges? pending;
        lock (pendingChanges)
        {
            if (token is null || !pendingChanges.TryGetValue(token, out pending) || DateTimeOffset.UtcNow - pending.CreatedAtUtc > PendingLifetime)
            {
                return PersonOperation.Refused(410, "Aperçu périmé : relancez l'aperçu avant de valider.");
            }
        }

        if (pending.Changes.RequiresConfirmation && !confirmed)
        {
            return PersonOperation.Refused(409, pending.Changes.ConfirmationMessage ?? "Confirmation nécessaire.");
        }

        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!string.Equals(DirectoryHash(), pending.DirectoryHash, StringComparison.Ordinal))
            {
                lock (pendingChanges)
                {
                    pendingChanges.Remove(token);
                }

                return PersonOperation.Refused(409, "L'annuaire a été modifié depuis l'aperçu : relancez l'aperçu.");
            }

            Write("directory.json", pending.Changes.Result);
            lock (pendingChanges)
            {
                pendingChanges.Remove(token);
            }
        }
        finally
        {
            gate.Release();
        }

        if (pending.Changes.Origin == "ad")
        {
            AddAdReport(new AdSyncReport
            {
                AtUtc = DateTimeOffset.UtcNow,
                Trigger = pending.Trigger,
                Outcome = "appliquée",
                Added = pending.Changes.Added,
                Updated = pending.Changes.Updated,
                Disabled = pending.Changes.Disabled,
                Warnings = pending.Changes.Warnings.Count,
                Message = "Changements validés par l'administrateur.",
            });
        }

        return PersonOperation.Done(null);
    }

    /// <summary>Application directe (synchronisation planifiée sans changement massif, ou ancien point d'import).</summary>
    internal async Task<bool> ApplyIfUnchangedAsync(DirectoryChangeSet changes, string expectedHash)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!string.Equals(DirectoryHash(), expectedHash, StringComparison.Ordinal))
            {
                return false;
            }

            Write("directory.json", changes.Result);
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Empreinte du fichier d'annuaire : détecte une modification entre l'aperçu et la validation.</summary>
    internal string DirectoryHash()
    {
        string path = Path.Combine(Root, "directory.json");
        return File.Exists(path) ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) : string.Empty;
    }

    // ---------- réglages de l'Active Directory ----------

    public AdSettings GetAdSettings() => Read<AdSettings>("ad-settings.json") ?? new AdSettings();

    public bool AdPasswordSet => AdSecrets.HasPassword;

    internal string? LoadAdPassword() => AdSecrets.Load();

    /// <summary>
    /// Enregistre les réglages. Mot de passe : vide = inchangé ; mais si le serveur, le port, la sécurité ou le compte
    /// changent sans nouveau mot de passe, l'ancien est effacé (il ne doit pas partir vers un autre serveur).
    /// </summary>
    public async Task SaveAdSettingsAsync(AdSettings settings, string? newPassword, bool clearPassword)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            AdSettings previous = GetAdSettings();
            if (!string.IsNullOrEmpty(newPassword))
            {
                AdSecrets.Save(newPassword);
            }
            else if (clearPassword || settings.Auth == LdapAuth.Windows || !previous.SameEndpoint(settings))
            {
                AdSecrets.Clear();
            }

            Write("ad-settings.json", settings);
        }
        finally
        {
            gate.Release();
        }
    }

    public List<AdSyncReport> GetAdHistory() => Read<List<AdSyncReport>>("ad-sync-history.json") ?? [];

    internal void AddAdReport(AdSyncReport report)
    {
        lock (pendingChanges)
        {
            List<AdSyncReport> history = GetAdHistory();
            history.Insert(0, report);
            Write("ad-sync-history.json", history.Take(MaxSyncHistory).ToList());
        }
    }
}
