using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;

namespace SigMgr.Server.Workspace;

/// <summary>Métadonnées de l'espace de travail local.</summary>
public sealed class WorkspaceInfo
{
    public string InstallationId { get; set; } = string.Empty;

    public string KeyId { get; set; } = string.Empty;

    public long LastPublishedVersion { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>Personne de l'annuaire local (import CSV ou données de démonstration).</summary>
public sealed class DirectoryRecord
{
    public string Id { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public PersonKind Kind { get; set; } = PersonKind.User;

    public bool Enabled { get; set; } = true;

    public List<string> Aliases { get; set; } = [];

    public List<string> Groups { get; set; } = [];

    /// <summary>Champs de signature (noms normalisés, cf. <see cref="ProfileFields"/>).</summary>
    public Dictionary<string, string> Fields { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // --- chantier annuaire-ad : origine de la fiche (champs additifs, absents des anciens fichiers) ---

    /// <summary>Origine de la fiche : saisie dans la console, fichier importé ou Active Directory.</summary>
    public DirectorySource Source { get; set; } = DirectorySource.Manual;

    /// <summary>Identifiant stable dans l'annuaire d'origine (objectGUID de l'Active Directory, entryUUID d'OpenLDAP).</summary>
    public string? ExternalId { get; set; }

    /// <summary>
    /// Données tenues par l'annuaire d'origine, en lecture seule dans la console : noms de champs de signature
    /// et pseudo-champs <c>email</c>, <c>aliases</c>, <c>groups</c>, <c>enabled</c>.
    /// </summary>
    public List<string> ManagedFields { get; set; } = [];

    /// <summary>Dernière synchronisation de la fiche avec son annuaire d'origine.</summary>
    public DateTimeOffset? SyncedAtUtc { get; set; }

    // --- coordonnées corrigées par la personne (depuis son PC) ou dans la console (champs additifs) ---

    /// <summary>
    /// Champs corrigés localement : l'annuaire d'origine (AD, fichier) ne fait que pré-remplir, une correction est gardée
    /// aux synchronisations et imports suivants. La valeur de l'annuaire est notée pour pouvoir la reprendre ; la
    /// correction disparaît d'elle-même quand l'annuaire donne la même valeur.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, LocalFieldEdit>? LocalFields { get; set; }

    /// <summary>Champs que la personne ne veut pas voir dans sa signature (portable, téléphone interne).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? HiddenFields { get; set; }

    /// <summary>
    /// Adresse e-mail affichée dans la signature quand elle diffère de l'adresse du compte (qui reste l'identité de la
    /// personne pour les règles et les PC).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SignatureEmail { get; set; }

    // --- comptes vérifiés des postes (authentification Windows) : tenus par la synchronisation Active Directory ---

    /// <summary>SID du compte Windows de la personne (objectSid, forme « S-1-5-21-… »).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WindowsSid { get; set; }

    /// <summary>Nom d'ouverture de session Windows (sAMAccountName), sans domaine.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WindowsLogin { get; set; }

    /// <summary>Nom d'utilisateur principal (userPrincipalName), en minuscules.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WindowsUpn { get; set; }

    /// <summary>
    /// Boîtes que la personne utilise par délégation d'après Exchange (accès complet avec ajout automatique dans
    /// Outlook : msExchDelegateListBL ; « envoyer de la part de » : publicDelegatesBL) : adresses principales.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? DelegatedMailboxes { get; set; }

    /// <summary>Vrai si ce champ de signature est corrigé localement (gardé aux synchronisations).</summary>
    public bool IsLocal(string field) => LocalFields is not null && LocalFields.Keys.Any(k => k.Equals(field, StringComparison.OrdinalIgnoreCase));

    /// <summary>Vrai si la personne a choisi de ne pas afficher ce champ dans sa signature.</summary>
    public bool IsHidden(string field) => HiddenFields is not null && HiddenFields.Any(k => k.Equals(field, StringComparison.OrdinalIgnoreCase));

    public string DisplayName => Fields.TryGetValue(ProfileFields.DisplayName, out string? name) && name.Length > 0 ? name : Email;

    public DirectoryEntry ToEntry()
    {
        var person = new DirectoryPerson { Id = Id, Kind = Kind, Enabled = Enabled, PrimaryAddress = Email };
        foreach (string alias in Aliases)
        {
            person.Aliases.Add(alias);
        }

        foreach (string group in Groups)
        {
            person.Groups.Add(group);
        }

        var profile = new SignatureProfile(Fields.Where(f => !IsHidden(f.Key)).Select(f => new KeyValuePair<string, string?>(f.Key, f.Value)));
        profile.Set(ProfileFields.Email, string.IsNullOrWhiteSpace(SignatureEmail) ? Email : SignatureEmail);
        return new DirectoryEntry(person, profile);
    }
}

/// <summary>
/// Correction locale d'un champ : par qui (« personne » depuis son PC, « console »), quand, et la valeur que donnait
/// l'annuaire d'origine à ce moment (null : aucune).
/// </summary>
public sealed record LocalFieldEdit(string By, DateTimeOffset AtUtc, string? SourceValue)
{
    public const string ByPerson = "personne";
    public const string ByConsole = "console";
}

/// <summary>Origine d'une fiche de l'annuaire (chantier annuaire-ad).</summary>
public enum DirectorySource
{
    /// <summary>Saisie dans la console (ou données de démonstration).</summary>
    Manual,

    /// <summary>Import d'un fichier Excel / CSV.</summary>
    File,

    /// <summary>Synchronisation Active Directory / LDAP : champs gérés en lecture seule.</summary>
    ActiveDirectory,
}

/// <summary>Résumé d'une publication, conservé avec le paquet signé.</summary>
public sealed class PublicationSummary
{
    public long Version { get; set; }

    public DateTimeOffset PublishedAtUtc { get; set; }

    public int Addresses { get; set; }

    public int Variants { get; set; }

    public int WithoutSignature { get; set; }

    public List<PublicationIssue> Warnings { get; set; } = [];

    /// <summary>Jours où une signature temporaire commence ou se termine (appliqués sans republier).</summary>
    public List<DateOnly> ScheduledChanges { get; set; } = [];
}
