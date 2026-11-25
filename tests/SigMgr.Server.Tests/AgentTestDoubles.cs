using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SigMgr.Agent;
using SigMgr.Signature.Core.Fingerprinting;
using SigMgr.Signature.Core.Packaging;

namespace SigMgr.Server.Tests;

/// <summary>
/// Console simulée pour l'agent : publications écrites à la main (format du paquet, champs nouveaux compris : jours de la
/// semaine, signatures au choix, noms), signées comme par la vraie console (ECDSA P-256), servies en archive ZIP.
/// </summary>
internal sealed class FakeAgentConsole : IAgentServer, IDisposable
{
    public const string InstallationId = "installation-essai";
    private const string KeyId = "cle-essai";

    private readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly Dictionary<long, byte[]> packages = [];
    private readonly string work = Path.Combine(Path.GetTempPath(), "sigmgr-faux-paquet-" + Guid.NewGuid().ToString("N"));

    /// <summary>Correspondances compte Outlook → adresse de l'annuaire envoyées à l'agent.</summary>
    public Dictionary<string, string> Mappings { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Mode strict demandé à l'agent.</summary>
    public bool Strict { get; set; }

    public long Latest { get; private set; }

    public List<AgentReport> Reports { get; } = [];

    public AgentBootstrap Bootstrap()
    {
        ECParameters p = key.ExportParameters(false);
        return new AgentBootstrap(InstallationId, new AgentPublicKey(KeyId, Convert.ToBase64String(p.Q.X!), Convert.ToBase64String(p.Q.Y!)));
    }

    public AgentConfiguration CheckIn(AgentCheckIn checkIn) =>
        new(Latest, new Dictionary<string, string>(Mappings, StringComparer.OrdinalIgnoreCase)) { HideOtherSignatures = Strict, InstallationId = InstallationId };

    public byte[] DownloadPackage(long version) => packages[version];

    public void Report(AgentReport report) => Reports.Add(report);

    /// <summary>Publie une nouvelle version : affectations et variantes (objets sérialisés en JSON, noms en camelCase).</summary>
    /// <param name="internalDomains">Domaines internes de l'organisation (messages internes) ; absent des anciens paquets.</param>
    public long Publish(IEnumerable<object> assignments, IEnumerable<object> variants, IReadOnlyDictionary<string, byte[]>? assets = null, IReadOnlyList<string>? internalDomains = null)
    {
        long version = ++Latest;
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        byte[] assignmentsJson = internalDomains is null
            ? JsonSerializer.SerializeToUtf8Bytes(new { version, assignments }, options)
            : JsonSerializer.SerializeToUtf8Bytes(new { version, internalDomains, assignments }, options);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["data/assignments.json"] = assignmentsJson,
            ["data/variants.json"] = JsonSerializer.SerializeToUtf8Bytes(new { version, variants }, options),
        };
        foreach ((string name, byte[] content) in assets ?? new Dictionary<string, byte[]>())
        {
            files["assets/" + name] = content;
        }

        string directory = Path.Combine(work, version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        PackageWriter.Write(directory, InstallationId, version, files, key, KeyId, DateTimeOffset.UtcNow);
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string file in Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                zip.CreateEntryFromFile(file, Path.GetRelativePath(directory, file).Replace('\\', '/'));
            }
        }

        packages[version] = buffer.ToArray();
        return version;
    }

    /// <summary>Variante comme la console la publie : HTML entouré des marqueurs, texte avec le séparateur « -- », empreinte.</summary>
    public static PackageVariant Variant(string id, string? name, IReadOnlyList<string> lines, string? placement = null, string? image = null)
    {
        // Accents gardés tels quels (UTF-8), seuls les caractères spéciaux du HTML sont échappés.
        static string Escape(string line) => line.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);
        string inner = "<table><tr><td style=\"font-family:Arial\">" + string.Join("<br>", lines.Select(Escape))
            + (image is null ? string.Empty : "<br><img src=\"asset:" + image + "\" alt=\"logo\">") + "</td></tr></table>";
        return new PackageVariant(id, name, "modele", SignatureMarkers.Wrap(inner, id, 1), "-- \n" + string.Join("\n", lines),
            SignatureFingerprint.FromHtml(inner), SignatureFingerprint.FromPlainText(string.Join("\n", lines)), placement);
    }

    /// <summary>
    /// Affectation d'une adresse (règle de base), avec ses périodes, ses signatures au choix et sa signature des messages
    /// internes (<see cref="Internal"/>).
    /// </summary>
    public static object Assignment(string address, string? variantId, IReadOnlyList<object>? periods = null, IReadOnlyList<string>? alternatives = null, object? internalRule = null) => new
    {
        address,
        personId = "p-" + address,
        ruleId = "regle-base",
        action = variantId is null ? "NoSignature" : "ApplyTemplate",
        @lock = "FillOnly",
        templateId = "modele",
        variantId,
        periods,
        alternatives,
        @internal = internalRule,
    };

    /// <summary>Signature des messages internes d'une adresse (null : « aucune signature »), avec ses périodes.</summary>
    public static object Internal(string? variantId, IReadOnlyList<object>? periods = null) => new
    {
        ruleId = "regle-interne",
        action = variantId is null ? "NoSignature" : "ApplyTemplate",
        @lock = "FillOnly",
        templateId = "modele",
        variantId,
        periods,
    };

    /// <summary>Période programmée, éventuellement limitée à certains jours de la semaine (ISO : 1 = lundi).</summary>
    public static object Period(DateTimeOffset from, DateTimeOffset? until, string variantId, IReadOnlyList<int>? days = null) => new
    {
        from,
        until,
        ruleId = "regle-periode",
        action = "ApplyTemplate",
        @lock = "FillOnly",
        templateId = "modele",
        variantId,
        days,
    };

    public void Dispose()
    {
        key.Dispose();
        try
        {
            Directory.Delete(work, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
            // rien à nettoyer
        }
    }
}

/// <summary>Variante du fichier data/variants.json (noms en camelCase à la sérialisation).</summary>
internal sealed record PackageVariant(string Id, string? Name, string TemplateId, string Html, string Text, string HtmlFingerprint, string TextFingerprint, string? Placement);

/// <summary>
/// Profil Outlook simulé : comptes (adresse, choix de signature par compte comme dans le registre), réglage commun
/// (Common\MailSettings) et dossier des signatures temporaire.
/// </summary>
internal sealed class FakeOutlookProfile : IOutlookHost
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "sigmgr-profil-outlook-" + Guid.NewGuid().ToString("N"));

    public FakeOutlookProfile(params string[] accounts)
    {
        SignaturesDirectory = Path.Combine(root, "Signatures");
        Accounts.AddRange(accounts);
    }

    /// <summary>Adresses des comptes (compte par défaut en premier).</summary>
    public List<string> Accounts { get; } = [];

    /// <summary>Réglage commun à tous les comptes (nouveaux messages, réponses).</summary>
    public Dictionary<string, string> Settings { get; } = new(StringComparer.Ordinal);

    /// <summary>Choix de signature de chaque compte du profil : clé → (nouveaux messages, réponses, adresse lue).</summary>
    public Dictionary<string, (string? New, string? Reply, string? Address)> AccountChoices { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? OfficeVersion => "16.0";

    public string SignaturesDirectory { get; }

    public IReadOnlyList<string> AccountAddresses() => Accounts;

    public string? GetMailSetting(string name) => Settings.GetValueOrDefault(name);

    public void SetMailSetting(string name, string value) => Settings[name] = value;

    public void DeleteMailSetting(string name) => Settings.Remove(name);

    public IReadOnlyList<AccountSignatureChoice> AccountSignatureChoices() =>
        [.. AccountChoices.Select(a => new AccountSignatureChoice(a.Key, a.Value.New, a.Value.Reply) { Address = a.Value.Address })];

    public void SetAccountSignatureChoice(string accountKey, string valueName, string? signature)
    {
        (string? New, string? Reply, string? Address) now = AccountChoices[accountKey];
        AccountChoices[accountKey] = valueName == AccountSignatureChoice.NewValue ? (signature, now.Reply, now.Address) : (now.New, signature, now.Address);
    }

    public bool Exists(string name) => File.Exists(Path.Combine(SignaturesDirectory, name + ".htm"));

    public string Html(string name = SignatureInstaller.BaseName) => File.ReadAllText(Path.Combine(SignaturesDirectory, name + ".htm"));

    public string Text(string name = SignatureInstaller.BaseName) => File.ReadAllText(Path.Combine(SignaturesDirectory, name + ".txt"));

    /// <summary>Signatures présentes dans le dossier d'Outlook (noms, sans extension).</summary>
    public IReadOnlyList<string> Signatures() =>
        Directory.Exists(SignaturesDirectory)
            ? [.. Directory.GetFiles(SignaturesDirectory, "*.htm").Select(Path.GetFileNameWithoutExtension).OfType<string>().Order(StringComparer.Ordinal)]
            : [];

    /// <summary>Signature écrite par la personne elle-même dans Outlook.</summary>
    public void WritePersonal(string name)
    {
        Directory.CreateDirectory(SignaturesDirectory);
        File.WriteAllText(Path.Combine(SignaturesDirectory, name + ".htm"), "<html><body><p>" + name + "<br>Mairie</p></body></html>", Encoding.UTF8);
        File.WriteAllText(Path.Combine(SignaturesDirectory, name + ".txt"), name);
    }

    public void Delete()
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (DirectoryNotFoundException)
        {
            // rien à nettoyer
        }
    }
}

/// <summary>Horloge réglable et fuseau horaire fixe (jours de la semaine, minuit) : les tests ne dépendent pas du PC.</summary>
internal sealed class TestClock(DateTimeOffset now, TimeZoneInfo zone) : TimeProvider
{
    /// <summary>Fuseau à heure fixe (UTC+1, comme Paris en hiver), sans changement d'heure.</summary>
    public static TimeZoneInfo Paris { get; } = TimeZoneInfo.CreateCustomTimeZone("Essai+01", TimeSpan.FromHours(1), "Essai (UTC+1)", "Essai (UTC+1)");

    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();

    public override TimeZoneInfo LocalTimeZone => zone;
}
