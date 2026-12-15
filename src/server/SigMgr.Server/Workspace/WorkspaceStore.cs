using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Signature.Core.Packaging;

namespace SigMgr.Server.Workspace;

/// <summary>
/// Stockage local en fichiers JSON (mode poste, ADR-016). Écritures atomiques (fichier temporaire puis
/// renommage) et sérialisées par un verrou : aucune corruption en cas d'arrêt brutal.
/// La base PostgreSQL du mode serveur (ADR-003) remplacera cette implémentation derrière la même façade.
/// </summary>
public sealed partial class WorkspaceStore : IDisposable
{
    public static readonly JsonSerializerOptions Json = CreateJsonOptions();

    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly KeyStore keys;

    /// <param name="machineScopeKeys">Mode serveur : clé de publication protégée par DPAPI portée machine (service Windows).</param>
    public WorkspaceStore(string root, bool machineScopeKeys = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(PublicationsRoot);
        keys = new KeyStore(Path.Combine(Root, "keys"), machineScopeKeys);
        MachineScopeSecrets = machineScopeKeys;
        Initialize();
        PurgeAgentPackageStaging();
    }

    public string Root { get; }

    /// <summary>Mode serveur (service Windows) : secrets protégés par DPAPI portée machine, pas utilisateur.</summary>
    public bool MachineScopeSecrets { get; }

    private string PublicationsRoot => Path.Combine(Root, "publications");

    public static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
            AllowOutOfOrderMetadataProperties = true,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    public void Dispose()
    {
        gate.Dispose();
        packageBuilds.Dispose();
    }

    public WorkspaceInfo Info => Read<WorkspaceInfo>("workspace.json") ?? throw new InvalidOperationException("Espace de travail non initialisé.");

    public List<DirectoryRecord> GetDirectory() => Read<List<DirectoryRecord>>("directory.json") ?? [];

    public Dictionary<string, SignatureTemplate> GetTemplates() =>
        Read<Dictionary<string, SignatureTemplate>>("templates.json") ?? new Dictionary<string, SignatureTemplate>(StringComparer.Ordinal);

    public List<SignatureRule> GetRules() => Read<List<SignatureRule>>("rules.json") ?? [];

    public async Task ReplaceDirectoryAsync(IReadOnlyList<DirectoryRecord> records)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Write("directory.json", records);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task SaveTemplateAsync(SignatureTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Dictionary<string, SignatureTemplate> templates = GetTemplates();
            templates[template.Id] = template;
            Write("templates.json", templates);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <returns>Faux si le modèle est encore utilisé par une règle.</returns>
    public async Task<bool> DeleteTemplateAsync(string id)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (GetRules().Any(r => string.Equals(r.TemplateId, id, StringComparison.Ordinal)))
            {
                return false;
            }

            Dictionary<string, SignatureTemplate> templates = GetTemplates();
            templates.Remove(id);
            Write("templates.json", templates);
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task SaveRulesAsync(IReadOnlyList<SignatureRule> rules)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Write("rules.json", rules);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <param name="today">Jour de référence (aperçu « à la date du ») ; aujourd'hui par défaut.</param>
    /// <param name="ready">Brouillons à compter comme prêts (bilan d'un envoi qui les nomme) ; les autres sont ignorés.</param>
    /// <param name="onlyAddress">
    /// Aperçu d'une seule adresse : l'annuaire est réduit aux fiches qui portent cette adresse (principale ou alias), pour
    /// ne pas rendre la signature de toute l'organisation (plusieurs secondes avec quelques milliers de personnes). Les
    /// domaines de l'organisation restent calculés sur l'annuaire complet.
    /// </param>
    public PublicationInput BuildInput(long version, DateOnly? today = null, IReadOnlyCollection<string>? ready = null, string? onlyAddress = null)
    {
        // Paramètres de l'organisation (WorkspaceStore.Settings.cs) : informations par défaut et fuseau horaire.
        OrganizationSettings settings = GetSettings();
        TimeZoneInfo zone = ResolveTimeZone(settings.TimeZone);
        IEnumerable<DirectoryRecord> records = GetDirectory();
        if (onlyAddress is not null)
        {
            records = records.Where(r => string.Equals(r.Email, onlyAddress, StringComparison.OrdinalIgnoreCase)
                || r.Aliases.Any(a => string.Equals(a, onlyAddress, StringComparison.OrdinalIgnoreCase)));
        }

        return new()
        {
            InstallationId = Info.InstallationId,
            Version = version,
            Templates = GetTemplates(),
            Rules = GetRules(ready),
            Directory = records.Select(r => WithDefaults(r, settings).ToEntry()).ToList(),
            Today = today ?? TodayIn(zone),
            TimeZone = zone,
            AssetLoader = GetAsset,
            InternalDomains = InternalDomains(),
        };
    }

    /// <summary>
    /// Compile, signe et enregistre une nouvelle publication (numéro supérieur à toute version existante), avec ses
    /// sources et ce qui a changé (WorkspaceStore.Publications.cs).
    /// </summary>
    /// <param name="expectedToken">
    /// Jeton de la revue d'impact vérifiée par l'administrateur (<see cref="ReviewToken"/>) : si la configuration a changé
    /// depuis, rien n'est publié (<see cref="PublicationOutdatedException"/>). Null : publication sans revue (scripts, tests).
    /// </param>
    /// <param name="ready">
    /// Brouillons que cet envoi marque prêts (assistant : « Confirmer l'envoi aux PC ») ; les autres brouillons restent
    /// hors de l'envoi. Le jeton attendu est celui du bilan calculé avec ces mêmes brouillons.
    /// </param>
    public async Task<PublicationSummary> PublishAsync(string? expectedToken = null, IReadOnlyCollection<string>? ready = null)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (expectedToken is not null && !string.Equals(expectedToken, ReviewToken(ready), StringComparison.Ordinal))
            {
                throw new PublicationOutdatedException();
            }

            List<SignatureRule>? marked = null;
            if (ready is { Count: > 0 })
            {
                marked = MarkReady(GetRules(), ready);
            }

            return PublishLocked(null, marked, null, keepRules: marked is not null);
        }
        finally
        {
            gate.Release();
        }
    }

    public List<PublicationSummary> GetPublications()
    {
        var list = new List<PublicationSummary>();
        foreach (string dir in Directory.GetDirectories(PublicationsRoot))
        {
            string file = Path.Combine(dir, "summary.json");
            if (File.Exists(file) && JsonSerializer.Deserialize<PublicationSummary>(File.ReadAllText(file), Json) is { } summary)
            {
                list.Add(summary);
            }
        }

        return [.. list.OrderByDescending(p => p.Version)];
    }

    public string PackageDirectory(long version) =>
        Path.Combine(PublicationsRoot, version.ToString(CultureInfo.InvariantCulture), "package");

    public TrustedKey PublicKey() => keys.PublicKey();

    /// <summary>
    /// Kit de la passerelle pour une publication (archive ZIP) : le paquet signé tel quel, la clé publique qui permet
    /// de le vérifier et un mode d'emploi avec l'identifiant d'installation. <c>null</c> si la version n'existe pas.
    /// </summary>
    public byte[]? BuildGatewayKit(long version)
    {
        string package = PackageDirectory(version);
        if (!Directory.Exists(package))
        {
            return null;
        }

        WorkspaceInfo info = Info;
        string v = version.ToString(CultureInfo.InvariantCulture);
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string file in Directory.GetFiles(package, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                string name = "paquet/" + Path.GetRelativePath(package, file).Replace('\\', '/');
                zip.CreateEntryFromFile(file, name, CompressionLevel.Optimal);
            }

            AddText(zip, "publication-key.public.json", keys.PublicKeyFileContent());
            AddText(zip, "LISEZMOI.txt", string.Join("\r\n",
                "Kit de la passerelle — publication n° " + v,
                "",
                "Identifiant d'installation : " + info.InstallationId,
                "Clé de publication         : " + info.KeyId,
                "",
                "Première installation (une seule fois) :",
                "  - copier publication-key.public.json à côté de compose.yaml ;",
                "  - indiquer SIGMGR_INSTALLATION_ID=" + info.InstallationId + " dans compose.yaml.",
                "",
                "À chaque publication :",
                "  1. copier le dossier « paquet » de ce kit dans le dossier « paquets/" + v + " » du serveur de la passerelle ;",
                "  2. lancer : docker exec sigmgr-gateway sigmgr import /import/" + v,
                "  La passerelle vérifie la signature du paquet et l'applique en moins de 10 secondes.",
                "  Une version plus ancienne ou un paquet modifié est refusé.",
                "",
                "Messages adressés à la fois à des collègues et à des personnes extérieures (signature des messages internes) :",
                "  la passerelle envoie deux copies, chacune avec sa signature ; les destinataires voient le même message",
                "  (« À » et « Cc » inchangés). Désactivé par défaut (déconseillé pour un premier pilote : doublon possible si la",
                "  passerelle s'arrête entre les deux remises). Conteneur : SIGMGR_SPLIT_ENABLED=yes (écoute locale 127.0.0.1:10026",
                "  sans milter créée automatiquement). Postfix existant : ajoutez dans master.cf",
                "    127.0.0.1:10026 inet n - n - - smtpd -o smtpd_milters= -o non_smtpd_milters= -o content_filter=",
                "      -o receive_override_options=no_address_mappings -o mynetworks=127.0.0.0/8",
                "      -o smtpd_client_restrictions=permit_mynetworks,reject -o smtpd_tls_security_level=none",
                "  et lancez la passerelle avec --split-reinject-port 10026. Sinon, la signature vers l'extérieur est appliquée à tous.",
                "",
                "Guide complet : LISEZMOI.md du paquet d'installation de la passerelle (docs/GUIDE_PASSERELLE.md).",
                ""));
        }

        return buffer.ToArray();
    }

    private static void AddText(ZipArchive zip, string name, string content)
    {
        ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using Stream stream = entry.Open();
        stream.Write(Encoding.UTF8.GetBytes(content));
    }

    private void Initialize()
    {
        if (File.Exists(Path.Combine(Root, "workspace.json")))
        {
            return;
        }

        using (keys.LoadOrCreate(out string keyId))
        {
            Write("workspace.json", new WorkspaceInfo
            {
                InstallationId = "inst-" + Guid.NewGuid().ToString("N"),
                KeyId = keyId,
                CreatedAtUtc = DateTimeOffset.UtcNow,
            });
        }

        Write("directory.json", DemoData.Directory());
        Write("templates.json", DemoData.Templates());
        Write("rules.json", DemoData.Rules());
    }

    private T? Read<T>(string file)
    {
        string path = Path.Combine(Root, file);
        return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : default;
    }

    private void Write<T>(string file, T value)
    {
        RecordAuthors(file, value);
        string path = Path.Combine(Root, file);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
        File.Move(temp, path, overwrite: true);
    }
}
