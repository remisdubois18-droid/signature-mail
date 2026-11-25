using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;

namespace SigMgr.Server.Workspace;

/// <summary>Un élément ajouté, retiré ou modifié entre deux publications.</summary>
public sealed class PublicationChangeItem
{
    /// <summary>« Added », « Removed » ou « Modified ».</summary>
    public string Kind { get; set; } = string.Empty;

    public string Id { get; set; } = string.Empty;

    /// <summary>Nom lisible (nom du modèle, de la règle, nom affiché de la personne).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Ce qui a changé, en français (« groupes », « période »…), pour un élément modifié.</summary>
    public List<string> Details { get; set; } = [];
}

/// <summary>Changements d'une catégorie (modèles, règles ou personnes) : comptes exacts, liste tronquée.</summary>
public sealed class PublicationChangeGroup
{
    public int Added { get; set; }

    public int Removed { get; set; }

    public int Modified { get; set; }

    public List<PublicationChangeItem> Items { get; set; } = [];

    public bool IsEmpty => Added + Removed + Modified == 0;
}

/// <summary>Ce qui a changé entre une publication (ou le brouillon) et la publication précédente.</summary>
public sealed class PublicationChanges
{
    /// <summary>Version de comparaison ; <c>null</c> pour la première publication.</summary>
    public long? ComparedToVersion { get; set; }

    /// <summary>
    /// Faux si la version de comparaison a été publiée avant l'enregistrement des sources (modèles, règles, personnes) :
    /// seules les différences par adresse sont alors connues.
    /// </summary>
    public bool HasBaseline { get; set; }

    public PublicationChangeGroup Templates { get; set; } = new();

    public PublicationChangeGroup Rules { get; set; } = new();

    public PublicationChangeGroup Persons { get; set; } = new();

    /// <summary>Différences par adresse d'envoi (contenu publié), si elles sont connues.</summary>
    public AssignmentDiff? Addresses { get; set; }

    /// <summary>Vrai si aucun modèle, règle ni personne n'a changé.</summary>
    public bool ConfigurationUnchanged => HasBaseline && Templates.IsEmpty && Rules.IsEmpty && Persons.IsEmpty;
}

/// <summary>Historique d'une publication : résumé + origine (retour arrière) + changements.</summary>
public sealed class PublicationHistoryEntry
{
    public long Version { get; set; }

    public DateTimeOffset PublishedAtUtc { get; set; }

    public int Addresses { get; set; }

    public int Variants { get; set; }

    public int WithoutSignature { get; set; }

    public List<PublicationIssue> Warnings { get; set; } = [];

    public List<DateOnly> ScheduledChanges { get; set; } = [];

    /// <summary>Version republiée par un retour arrière ; <c>null</c> pour une publication ordinaire.</summary>
    public long? RestoredFromVersion { get; set; }

    /// <summary>Changements par rapport à la publication précédente ; <c>null</c> si inconnus (publication ancienne).</summary>
    public PublicationChanges? Changes { get; set; }

    /// <summary>Vrai si les modèles et règles de cette version sont conservés : un retour arrière est possible.</summary>
    public bool CanRestore { get; set; }
}

/// <summary>Données propres à l'historique, enregistrées à côté de <c>summary.json</c> (le paquet signé n'est pas modifié).</summary>
public sealed class PublicationHistoryRecord
{
    public long? RestoredFromVersion { get; set; }

    public PublicationChanges? Changes { get; set; }
}

/// <summary>Le retour arrière est impossible (version absente, sources non conservées…).</summary>
public sealed class PublicationRestoreException : Exception
{
    public PublicationRestoreException()
    {
    }

    public PublicationRestoreException(string message)
        : base(message)
    {
    }

    public PublicationRestoreException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Publications : historique détaillé, sources de chaque version (modèles, règles, personnes) et retour arrière.
/// Un retour arrière republie les modèles et règles d'une ancienne version comme une <b>nouvelle</b> version (numéro
/// supérieur) : l'historique n'est jamais réécrit et les postes, qui refusent une version plus ancienne, l'appliquent.
/// </summary>
public sealed partial class WorkspaceStore
{
    /// <summary>Nombre maximal d'éléments cités par catégorie dans un historique (les comptes restent exacts).</summary>
    public const int MaxListedChanges = 100;

    private const string SourceDirectory = "source";
    private const string PreviousDraftDirectory = "brouillon-remplace";
    private const string HistoryFile = "history.json";

    private static readonly Dictionary<string, string> RuleLabels = new(StringComparer.Ordinal)
    {
        ["name"] = "nom", ["priority"] = "ordre", ["enabled"] = "activation", ["target"] = "pour qui", ["exclusions"] = "exceptions",
        ["action"] = "signature", ["templateId"] = "signature", ["lock"] = "verrouillage", ["validFrom"] = "période", ["validUntil"] = "période", ["alsoTargets"] = "pour qui", ["layer"] = "type", ["draft"] = "brouillon",
        ["days"] = "jours de la semaine", ["winsOver"] = "choix fait dans « À décider »", ["messages"] = "messages internes ou vers l'extérieur",
    };

    private static readonly Dictionary<string, string> TemplateLabels = new(StringComparer.Ordinal)
    {
        ["name"] = "nom", ["style"] = "mise en forme", ["blocks"] = "contenu", ["expertHtml"] = "HTML (mode expert)",
    };

    private static readonly Dictionary<string, string> PersonLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["email"] = "e-mail", ["kind"] = "type", ["enabled"] = "activation", ["aliases"] = "alias", ["groups"] = "groupes",
        [ProfileFields.DisplayName] = "nom affiché", [ProfileFields.GivenName] = "prénom", [ProfileFields.Surname] = "nom",
        [ProfileFields.JobTitle] = "fonction", [ProfileFields.Department] = "service", [ProfileFields.Company] = "société",
        [ProfileFields.Telephone] = "téléphone", [ProfileFields.InternalPhone] = "téléphone interne", [ProfileFields.Mobile] = "mobile", [ProfileFields.Office] = "bureau",
        [ProfileFields.Street] = "adresse", [ProfileFields.PostalCode] = "code postal", [ProfileFields.City] = "ville",
        [ProfileFields.Country] = "pays", [ProfileFields.Website] = "site web",
    };

    /// <summary>Historique détaillé, de la plus récente à la plus ancienne.</summary>
    public List<PublicationHistoryEntry> GetPublicationHistory()
    {
        var entries = new List<PublicationHistoryEntry>();
        foreach (PublicationSummary summary in GetPublications())
        {
            string dir = VersionDirectory(summary.Version);
            PublicationHistoryRecord? record = ReadJson<PublicationHistoryRecord>(Path.Combine(dir, HistoryFile));
            entries.Add(new PublicationHistoryEntry
            {
                Version = summary.Version,
                PublishedAtUtc = summary.PublishedAtUtc,
                Addresses = summary.Addresses,
                Variants = summary.Variants,
                WithoutSignature = summary.WithoutSignature,
                Warnings = summary.Warnings,
                ScheduledChanges = summary.ScheduledChanges,
                RestoredFromVersion = record?.RestoredFromVersion,
                Changes = record?.Changes,
                CanRestore = HasSource(summary.Version),
            });
        }

        return entries;
    }

    /// <summary>
    /// Modifications enregistrées dans la console mais pas encore publiées (modèles, règles, personnes), par rapport à
    /// la dernière publication. <c>null</c> si rien n'a encore été publié.
    /// </summary>
    /// <param name="ready">Brouillons comptés comme prêts ; les autres brouillons ne sont pas des changements à envoyer.</param>
    public PublicationChanges? GetPendingChanges(IReadOnlyCollection<string>? ready = null)
    {
        long last = Info.LastPublishedVersion;
        if (last <= 0)
        {
            return null;
        }

        return CompareConfiguration(last, GetTemplates(), GetRules(ready), GetDirectory());
    }

    /// <summary>
    /// Vrai si la configuration actuelle diffère de la dernière publication (ou si rien n'est publié). Inconnu (faux)
    /// si la dernière publication est antérieure à l'enregistrement des sources.
    /// </summary>
    public bool HasUnpublishedChanges(IReadOnlyCollection<string>? ready = null)
    {
        PublicationChanges? pending = GetPendingChanges(ready);
        return pending is null || (pending.HasBaseline && !pending.ConfigurationUnchanged);
    }

    /// <summary>
    /// Retour arrière : rétablit les modèles et les règles de <paramref name="version"/> et les publie comme nouvelle
    /// version. Les personnes restent celles de l'annuaire actuel. Les modèles créés depuis sont conservés (inutilisés
    /// par les règles rétablies). Le brouillon remplacé est sauvegardé dans le dossier de la nouvelle version.
    /// Tout ou rien : si la compilation échoue, rien n'est modifié.
    /// </summary>
    /// <exception cref="PublicationRestoreException">Version absente, déjà en place ou sans sources conservées.</exception>
    /// <exception cref="PublicationException">Les modèles ou règles rétablis ne peuvent pas être publiés.</exception>
    public async Task<PublicationSummary> RestorePublicationAsync(long version, string? expectedToken = null)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (expectedToken is not null && !string.Equals(expectedToken, ReviewToken(), StringComparison.Ordinal))
            {
                throw new PublicationOutdatedException();
            }

            (Dictionary<string, SignatureTemplate> templates, List<SignatureRule> restoredRules) = RestoredConfiguration(version);
            return PublishLocked(templates, restoredRules, version, keepRules: true);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Compile, signe et enregistre une nouvelle publication (appelant : verrou pris). Le numéro est toujours supérieur
    /// à toute version existante. Avec <paramref name="restoredFrom"/>, les modèles et règles fournis remplacent ceux de
    /// l'espace de travail une fois la publication réussie.
    /// </summary>
    /// <param name="keepRules">Enregistre <paramref name="rulesOverride"/> comme règles de l'espace (brouillons compris).</param>
    private PublicationSummary PublishLocked(Dictionary<string, SignatureTemplate>? templatesOverride, List<SignatureRule>? rulesOverride, long? restoredFrom, bool keepRules = false)
    {
        WorkspaceInfo info = Info;
        long version = Math.Max(info.LastPublishedVersion, HighestVersionOnDisk()) + 1;
        Dictionary<string, SignatureTemplate> templates = templatesOverride ?? GetTemplates();
        List<SignatureRule> rules = rulesOverride ?? GetRules();
        List<DirectoryRecord> directory = GetDirectory();
        string? fallbackAssets = restoredFrom is { } from ? Path.Combine(PackageDirectory(from), PublicationCompiler.AssetsDirectory) : null;

        // Paramètres de l'organisation (informations par défaut, fuseau, « aujourd'hui ») : comme l'aperçu (BuildInput).
        PublicationInput current = BuildInput(version);
        PublicationResult result = PublicationCompiler.Compile(new PublicationInput
        {
            InstallationId = info.InstallationId,
            Version = version,
            Templates = templates,
            Rules = rules,
            Directory = current.Directory,
            Today = current.Today,
            TimeZone = current.TimeZone,
            InternalDomains = current.InternalDomains,
            AssetLoader = name => GetAsset(name) ?? FallbackAsset(fallbackAssets, name),
        });

        string versionDir = VersionDirectory(version);
        string staging = versionDir + ".tmp-" + Guid.NewGuid().ToString("N");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using (ECDsa key = keys.LoadOrCreate(out string keyId))
        {
            PublicationCompiler.WritePackage(result, Path.Combine(staging, "package"), info.InstallationId, key, keyId, now);
        }

        var summary = new PublicationSummary
        {
            Version = version,
            PublishedAtUtc = now,
            Addresses = result.Assignments.Count,
            Variants = result.Variants.Count,
            WithoutSignature = result.Assignments.Count(a => a.VariantId is null),
            Warnings = [.. result.Warnings],
            ScheduledChanges = [.. result.ScheduledChanges],
        };
        File.WriteAllText(Path.Combine(staging, "summary.json"), JsonSerializer.Serialize(summary, Json));

        // Sources de la version (retour arrière, « ce qui a changé ») et historique : hors du paquet signé.
        string sourceDir = Path.Combine(staging, SourceDirectory);
        Directory.CreateDirectory(sourceDir);
        File.WriteAllText(Path.Combine(sourceDir, "templates.json"), JsonSerializer.Serialize(templates, Json));
        // Les brouillons ne font pas partie d'une version : seules les règles envoyées sont conservées.
        File.WriteAllText(Path.Combine(sourceDir, "rules.json"), JsonSerializer.Serialize(LiveRules(rules), Json));
        File.WriteAllText(Path.Combine(sourceDir, "directory.json"), JsonSerializer.Serialize(directory, Json));

        PublicationChanges? changes = null;
        long previous = PreviousVersion(version);
        if (previous > 0)
        {
            changes = CompareConfiguration(previous, templates, rules, directory);
            byte[]? before = ReadPackageFile(previous, PublicationCompiler.AssignmentsFile);
            if (before is not null)
            {
                changes.Addresses = PublicationComparer.Compare(PublicationComparer.ReadAssignments(before), result.Assignments, MaxListedChanges);
            }
        }

        File.WriteAllText(Path.Combine(staging, HistoryFile), JsonSerializer.Serialize(new PublicationHistoryRecord { RestoredFromVersion = restoredFrom, Changes = changes }, Json));

        if (restoredFrom is not null)
        {
            string backup = Path.Combine(staging, PreviousDraftDirectory);
            Directory.CreateDirectory(backup);
            File.WriteAllText(Path.Combine(backup, "templates.json"), JsonSerializer.Serialize(GetTemplates(), Json));
            File.WriteAllText(Path.Combine(backup, "rules.json"), JsonSerializer.Serialize(GetRules(), Json));
        }

        Directory.Move(staging, versionDir);

        if (templatesOverride is not null)
        {
            Write("templates.json", templatesOverride);
        }

        if (rulesOverride is not null && keepRules)
        {
            Write("rules.json", rulesOverride);
        }

        info.LastPublishedVersion = version;
        Write("workspace.json", info);
        // Indicateur « modifications non publiées » de l'en-tête (WorkspaceStore.Settings.cs) : la configuration
        // actuelle (modèles et règles rétablis compris) devient la référence.
        RecordPublishedFingerprint(version);
        return summary;
    }

    /// <summary>Affectations du paquet signé d'une version, ou <c>null</c> si elle n'existe pas.</summary>
    public IReadOnlyList<PublishedAssignment>? PublishedAssignments(long version) =>
        ReadPackageFile(version, PublicationCompiler.AssignmentsFile) is { } content ? PublicationComparer.ReadAssignments(content) : null;

    private string VersionDirectory(long version) => Path.Combine(PublicationsRoot, VersionText(version));

    private bool HasSource(long version) =>
        File.Exists(Path.Combine(VersionDirectory(version), SourceDirectory, "templates.json"))
        && File.Exists(Path.Combine(VersionDirectory(version), SourceDirectory, "rules.json"));

    private long HighestVersionOnDisk() =>
        Directory.GetDirectories(PublicationsRoot)
            .Select(d => long.TryParse(Path.GetFileName(d), NumberStyles.None, CultureInfo.InvariantCulture, out long v) ? v : 0)
            .DefaultIfEmpty(0)
            .Max();

    /// <summary>Plus grande version publiée strictement inférieure à <paramref name="version"/> (0 si aucune).</summary>
    private long PreviousVersion(long version) =>
        Directory.GetDirectories(PublicationsRoot)
            .Select(d => long.TryParse(Path.GetFileName(d), NumberStyles.None, CultureInfo.InvariantCulture, out long v) ? v : 0)
            .Where(v => v > 0 && v < version && File.Exists(Path.Combine(VersionDirectory(v), "summary.json")))
            .DefaultIfEmpty(0)
            .Max();

    private byte[]? ReadPackageFile(long version, string relativePath)
    {
        string path = Path.Combine(PackageDirectory(version), relativePath.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    private static byte[]? FallbackAsset(string? directory, string name)
    {
        if (directory is null || name.Length == 0 || name.Contains('/', StringComparison.Ordinal) || name.Contains('\\', StringComparison.Ordinal) || name.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        string path = Path.Combine(directory, name);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    private static T? ReadJson<T>(string path) =>
        File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : default;

    /// <summary>Compare la configuration donnée aux sources de la version <paramref name="version"/>.</summary>
    private PublicationChanges CompareConfiguration(long version, Dictionary<string, SignatureTemplate> templates, List<SignatureRule> rules, List<DirectoryRecord> directory)
    {
        var changes = new PublicationChanges { ComparedToVersion = version };
        string source = Path.Combine(VersionDirectory(version), SourceDirectory);
        if (!HasSource(version))
        {
            return changes;
        }

        changes.HasBaseline = true;
        Dictionary<string, SignatureTemplate> oldTemplates = ReadJson<Dictionary<string, SignatureTemplate>>(Path.Combine(source, "templates.json")) ?? new Dictionary<string, SignatureTemplate>(StringComparer.Ordinal);
        List<SignatureRule> oldRules = ReadJson<List<SignatureRule>>(Path.Combine(source, "rules.json")) ?? [];
        List<DirectoryRecord> oldDirectory = ReadJson<List<DirectoryRecord>>(Path.Combine(source, "directory.json")) ?? [];

        // Seuls comptent les modèles utilisés par des règles envoyées (avant ou après) ; brouillons exclus des deux côtés.
        oldRules = LiveRules(oldRules);
        rules = LiveRules(rules);
        HashSet<string> used = UsedTemplateIds(oldRules);
        used.UnionWith(UsedTemplateIds(rules));
        changes.Templates = CompareById(
            oldTemplates.Values.Where(t => used.Contains(t.Id)), templates.Values.Where(t => used.Contains(t.Id)), t => t.Id, t => string.IsNullOrWhiteSpace(t.Name) ? t.Id : t.Name, TemplateLabels, "contenu", []);
        // L'ordre compte en relatif : insérer une affectation renumérote les autres sans changer leur place entre elles.
        var common = new HashSet<string>(oldRules.Select(r => r.Id).Intersect(rules.Select(r => r.Id), StringComparer.Ordinal), StringComparer.Ordinal);
        changes.Rules = CompareById(
            RelativeOrder(oldRules, common), RelativeOrder(rules, common), r => r.Id, r => string.IsNullOrWhiteSpace(r.Name) ? r.Id : r.Name, RuleLabels, "autre réglage", ["isTemporary"]);
        changes.Persons = CompareById(
            oldDirectory, directory, p => p.Id, p => p.DisplayName, PersonLabels, "autres informations", ["displayName"]);
        return changes;
    }

    /// <summary>
    /// Compare deux listes par identifiant, propriété JSON par propriété JSON (les propriétés ajoutées plus tard par
    /// d'autres écrans sont donc prises en compte). Les objets imbriqués de type dictionnaire (champs d'une personne)
    /// sont comparés clé par clé.
    /// </summary>
    /// <summary>Copie des affectations communes aux deux versions, numérotées 1, 2, 3… dans leur ordre d'évaluation.</summary>
    private static List<SignatureRule> RelativeOrder(List<SignatureRule> rules, HashSet<string> common)
    {
        List<SignatureRule> copy = JsonSerializer.Deserialize<List<SignatureRule>>(JsonSerializer.Serialize(rules, Json), Json) ?? [];
        int rank = 0;
        foreach (SignatureRule rule in copy.Where(r => common.Contains(r.Id)).OrderBy(r => r.Priority))
        {
            rule.Priority = ++rank;
        }

        return copy;
    }

    private static PublicationChangeGroup CompareById<T>(
        IEnumerable<T> before,
        IEnumerable<T> after,
        Func<T, string> id,
        Func<T, string> name,
        Dictionary<string, string> labels,
        string otherLabel,
        string[] ignored)
    {
        var group = new PublicationChangeGroup();
        Dictionary<string, T> oldById = Index(before, id);
        Dictionary<string, T> newById = Index(after, id);

        foreach ((string key, T item) in newById.OrderBy(p => name(p.Value), StringComparer.CurrentCulture))
        {
            if (!oldById.TryGetValue(key, out T? old))
            {
                group.Added++;
                Add(group, new PublicationChangeItem { Kind = "Added", Id = key, Name = name(item) });
                continue;
            }

            List<string> details = Differences(JsonSerializer.SerializeToNode(old, Json), JsonSerializer.SerializeToNode(item, Json), labels, otherLabel, ignored);
            if (details.Count > 0)
            {
                group.Modified++;
                Add(group, new PublicationChangeItem { Kind = "Modified", Id = key, Name = name(item), Details = details });
            }
        }

        foreach ((string key, T item) in oldById.Where(p => !newById.ContainsKey(p.Key)).OrderBy(p => name(p.Value), StringComparer.CurrentCulture))
        {
            group.Removed++;
            Add(group, new PublicationChangeItem { Kind = "Removed", Id = key, Name = name(item) });
        }

        return group;
    }

    private static Dictionary<string, T> Index<T>(IEnumerable<T> items, Func<T, string> id)
    {
        var index = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (T item in items)
        {
            if (item is not null && !string.IsNullOrEmpty(id(item)))
            {
                index[id(item)] = item;
            }
        }

        return index;
    }

    private static void Add(PublicationChangeGroup group, PublicationChangeItem item)
    {
        if (group.Items.Count < MaxListedChanges)
        {
            group.Items.Add(item);
        }
    }

    private static List<string> Differences(JsonNode? before, JsonNode? after, Dictionary<string, string> labels, string otherLabel, string[] ignored)
    {
        var details = new List<string>();
        if (before is not JsonObject a || after is not JsonObject b)
        {
            if (!JsonNode.DeepEquals(before, after))
            {
                details.Add(otherLabel);
            }

            return details;
        }

        foreach (string property in a.Select(p => p.Key).Union(b.Select(p => p.Key), StringComparer.Ordinal).Where(p => !ignored.Contains(p, StringComparer.Ordinal)))
        {
            JsonNode? x = a[property];
            JsonNode? y = b[property];
            if (x is JsonObject ox && y is JsonObject oy && property == "fields")
            {
                foreach (string field in ox.Select(p => p.Key).Union(oy.Select(p => p.Key), StringComparer.OrdinalIgnoreCase))
                {
                    if (!string.Equals(Text(ox, field), Text(oy, field), StringComparison.Ordinal))
                    {
                        AddDetail(details, labels.TryGetValue(field, out string? label) ? label : field);
                    }
                }
            }
            else if (!JsonNode.DeepEquals(x, y))
            {
                AddDetail(details, labels.TryGetValue(property, out string? label) ? label : otherLabel);
            }
        }

        return details;
    }

    private static string Text(JsonObject fields, string key)
    {
        foreach ((string name, JsonNode? value) in fields)
        {
            if (string.Equals(name, key, StringComparison.OrdinalIgnoreCase))
            {
                return value?.ToString() ?? string.Empty;
            }
        }

        return string.Empty;
    }

    private static void AddDetail(List<string> details, string label)
    {
        if (!details.Contains(label, StringComparer.Ordinal))
        {
            details.Add(label);
        }
    }
}
