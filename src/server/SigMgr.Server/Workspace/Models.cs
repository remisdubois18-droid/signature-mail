using System;
using System.Collections.Generic;
using System.Linq;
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

        var profile = new SignatureProfile(Fields.Select(f => new KeyValuePair<string, string?>(f.Key, f.Value)));
        profile.Set(ProfileFields.Email, Email);
        return new DirectoryEntry(person, profile);
    }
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
