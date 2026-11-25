using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using SigMgr.Rendering;

namespace SigMgr.Server.Workspace;

/// <summary>
/// Paramètres de l'organisation (écran « Paramètres », chantier F) : nom, informations par défaut des signatures,
/// fuseau horaire, options de publication. Enregistrés dans <c>settings.json</c>.
/// </summary>
public sealed class OrganizationSettings
{
    /// <summary>Nom de l'organisation, affiché dans la console (n'apparaît pas dans les signatures).</summary>
    public string OrganizationName { get; set; } = string.Empty;

    /// <summary>
    /// Informations par défaut : utilisées dans les signatures quand la fiche d'une personne ne contient pas ce champ
    /// (par exemple la société, le site web ou l'adresse du siège).
    /// </summary>
    public Dictionary<string, string> Defaults { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Fuseau horaire (identifiant IANA, ex. « Europe/Paris ») ; vide = celui de l'ordinateur.</summary>
    public string TimeZone { get; set; } = string.Empty;

    /// <summary>Demander une confirmation, avec le résumé des changements, avant de publier.</summary>
    public bool ConfirmBeforePublish { get; set; } = true;

    /// <summary>Afficher le rappel « modifications non publiées » en haut de chaque écran.</summary>
    public bool RemindUnpublished { get; set; } = true;

    /// <summary>
    /// Domaines de l'organisation en plus de ceux des adresses de l'annuaire (minuscules, ex. « mairie.example ») : un
    /// message dont tous les destinataires y sont est « interne ».
    /// </summary>
    public List<string> InternalDomains { get; set; } = [];
}

/// <summary>Empreinte de la configuration au moment de la dernière publication (par partie).</summary>
public sealed class PublishedFingerprint
{
    public long Version { get; set; }

    /// <summary>2 : modèles et règles comptés hors brouillons (WorkspaceStore.Drafts.cs). Absent (0) : fichiers entiers.</summary>
    public int Format { get; set; }

    public Dictionary<string, string> Parts { get; set; } = new(StringComparer.Ordinal);
}

public sealed partial class WorkspaceStore
{
    /// <summary>Champs que l'on peut compléter par défaut (informations communes à toute l'organisation).</summary>
    public static readonly IReadOnlyList<string> DefaultableFields =
    [
        ProfileFields.Company, ProfileFields.Telephone, ProfileFields.Website, ProfileFields.Street,
        ProfileFields.PostalCode, ProfileFields.City, ProfileFields.Country, ProfileFields.Office,
    ];

    private static readonly string[] PeopleAndSettingsParts = ["directory", "settings"];

    /// <summary>Parties de la configuration qui changent les signatures publiées.</summary>
    public static readonly IReadOnlyList<string> ConfigurationParts = ["templates", "rules", "directory", "settings"];

    public const int MaxSettingLength = 200;

    private const string SettingsFile = "settings.json";

    private const string FingerprintFile = "published-fingerprint.json";

    public OrganizationSettings GetSettings() => Read<OrganizationSettings>(SettingsFile) ?? new OrganizationSettings();

    public async Task SaveSettingsAsync(OrganizationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Write(SettingsFile, settings);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Domaines trouvés automatiquement : ceux des adresses (principales et alias) des personnes actives de l'annuaire,
    /// en minuscules, triés.
    /// </summary>
    public static List<string> AutoInternalDomains(IEnumerable<DirectoryRecord> directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        return [.. directory.Where(p => p is not null && p.Enabled)
            .SelectMany(p => (p.Aliases ?? []).Prepend(p.Email))
            .Select(SigMgr.Publishing.PublicationCompiler.DomainOf)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>Tous les domaines de l'organisation (messages internes) : ceux de l'annuaire et ceux ajoutés dans Réglages.</summary>
    public List<string> InternalDomains() =>
        [.. AutoInternalDomains(GetDirectory()).Concat(GetSettings().InternalDomains ?? []).Select(d => d.Trim().ToLowerInvariant()).Where(d => d.Length > 0)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>Fuseau des paramètres ; celui de l'ordinateur si absent ou inconnu sur cette machine.</summary>
    public static TimeZoneInfo ResolveTimeZone(string? id) =>
        !string.IsNullOrWhiteSpace(id) && TimeZoneInfo.TryFindSystemTimeZoneById(id, out TimeZoneInfo? zone) ? zone : TimeZoneInfo.Local;

    /// <summary>Jour courant dans le fuseau de l'organisation.</summary>
    public static DateOnly TodayIn(TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);

    /// <summary>Copie de la fiche, complétée par les informations par défaut là où elle est vide (la fiche enregistrée ne change pas).</summary>
    public static DirectoryRecord WithDefaults(DirectoryRecord record, OrganizationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.Defaults.Count == 0 || record.Kind == SigMgr.Rules.PersonKind.Service)
        {
            return record;
        }

        var fields = new Dictionary<string, string>(record.Fields, StringComparer.OrdinalIgnoreCase);
        foreach ((string field, string value) in settings.Defaults)
        {
            if (!string.IsNullOrWhiteSpace(value) && (!fields.TryGetValue(field, out string? current) || string.IsNullOrWhiteSpace(current)))
            {
                fields[field] = value;
            }
        }

        return new DirectoryRecord
        {
            Id = record.Id,
            Email = record.Email,
            Kind = record.Kind,
            Enabled = record.Enabled,
            Aliases = record.Aliases,
            Groups = record.Groups,
            Fields = fields,
        };
    }

    /// <summary>
    /// Empreinte de chaque partie de la configuration qui influe sur les signatures envoyées : règles hors brouillons
    /// et modèles qu'elles utilisent, annuaire, informations par défaut. Un brouillon enregistré ne la change pas.
    /// </summary>
    /// <param name="ready">Brouillons à compter comme prêts (envoi qui les nomme).</param>
    public Dictionary<string, string> ConfigurationFingerprint(IReadOnlyCollection<string>? ready = null)
    {
        OrganizationSettings settings = GetSettings();
        // Domaines ajoutés : comptés seulement s'il y en a (empreinte des installations existantes inchangée).
        string signatureSettings = settings.InternalDomains is { Count: > 0 } extra
            ? JsonSerializer.Serialize(new { Defaults = settings.Defaults.OrderBy(d => d.Key, StringComparer.Ordinal).ToList(), settings.TimeZone, InternalDomains = extra }, Json)
            : JsonSerializer.Serialize(new { Defaults = settings.Defaults.OrderBy(d => d.Key, StringComparer.Ordinal).ToList(), settings.TimeZone }, Json);
        (string templates, string rules) = LiveFingerprint(ready);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["templates"] = templates,
            ["rules"] = rules,
            ["directory"] = Hash(FileText("directory.json")),
            ["settings"] = Hash(signatureSettings),
        };
    }

    /// <summary>
    /// Parties modifiées depuis la dernière publication ; <c>null</c> si on ne sait pas (publication faite avant
    /// cette fonction) ; liste vide si tout est publié. Jamais publié : toutes les parties.
    /// </summary>
    public IReadOnlyList<string>? UnpublishedParts()
    {
        long version = Info.LastPublishedVersion;
        if (version == 0)
        {
            return ConfigurationParts;
        }

        PublishedFingerprint? published = Read<PublishedFingerprint>(FingerprintFile);
        if (published is null || published.Version != version)
        {
            return null;
        }

        Dictionary<string, string> current = ConfigurationFingerprint();
        if (published.Format < 2)
        {
            // Empreinte d'une version antérieure (fichiers entiers) : modèles et règles comparés aux sources publiées.
            PublicationChanges? pending = GetPendingChanges();
            var parts = new List<string>();
            if (pending is null || !pending.HasBaseline || !pending.Templates.IsEmpty)
            {
                parts.Add("templates");
            }

            if (pending is null || !pending.HasBaseline || !pending.Rules.IsEmpty)
            {
                parts.Add("rules");
            }

            parts.AddRange(PeopleAndSettingsParts.Where(p => !published.Parts.TryGetValue(p, out string? hash) || !string.Equals(hash, current[p], StringComparison.Ordinal)));
            return parts;
        }

        return [.. ConfigurationParts.Where(p => !published.Parts.TryGetValue(p, out string? hash) || !string.Equals(hash, current[p], StringComparison.Ordinal))];
    }

    /// <summary>Appelé par la publication (sous le verrou) : retient l'état de la configuration publiée.</summary>
    private void RecordPublishedFingerprint(long version) =>
        Write(FingerprintFile, new PublishedFingerprint { Version = version, Format = 2, Parts = ConfigurationFingerprint() });

    /// <summary>Date de la dernière publication (lue dans son résumé), ou <c>null</c>.</summary>
    public DateTimeOffset? LastPublishedAtUtc()
    {
        long version = Info.LastPublishedVersion;
        if (version == 0)
        {
            return null;
        }

        string file = Path.Combine(PublicationsRoot, version.ToString(System.Globalization.CultureInfo.InvariantCulture), "summary.json");
        return File.Exists(file) ? JsonSerializer.Deserialize<PublicationSummary>(File.ReadAllText(file), Json)?.PublishedAtUtc : null;
    }

    /// <summary>Parties encore identiques aux données de démonstration (liste « premiers pas » du tableau de bord).</summary>
    public IReadOnlyList<string> PartsStillDemo()
    {
        var parts = new List<string>();
        if (string.Equals(Hash(FileText("directory.json")), Hash(JsonSerializer.Serialize(DemoData.Directory(), Json)), StringComparison.Ordinal))
        {
            parts.Add("directory");
        }

        if (string.Equals(Hash(FileText("templates.json")), Hash(JsonSerializer.Serialize(DemoData.Templates(), Json)), StringComparison.Ordinal))
        {
            parts.Add("templates");
        }

        if (string.Equals(Hash(FileText("rules.json")), Hash(JsonSerializer.Serialize(DemoData.Rules(), Json)), StringComparison.Ordinal))
        {
            parts.Add("rules");
        }

        return parts;
    }

    private string FileText(string file)
    {
        string path = Path.Combine(Root, file);
        return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
