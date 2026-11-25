using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using System.Threading;
using System.Threading.Tasks;
using SigMgr.Gateway;
using SigMgr.Gateway.Milter;
using SigMgr.Signature.Core.Packaging;

namespace SigMgr.Gateway.Host;

/// <summary>
/// Passerelle de signature (ADR-011) — module milter à brancher sur Postfix.
/// <code>
/// SigMgr.Gateway run    --listen 127.0.0.1:8892 --store DIR --trusted-key FICHIER --installation ID
///                       [--secret-file FICHIER] [--submission-token-file FICHIER] [--internal-domains a.fr,b.fr]
///                       [--budget-ms 2000] [--dkim off] [--smtp-line-length-limit 998]
///                       [--asset-base-url https://www.exemple.fr/signatures/] [--handwritten replace|keep]
///                       [--split-reinject-port 10026] [--split-reinject-host 127.0.0.1] [--split-enabled true|false]
///                       [--split-timeout-ms 4000]
/// SigMgr.Gateway import --store DIR --package DIR --trusted-key FICHIER --installation ID
/// SigMgr.Gateway token  --store DIR [--file FICHIER]                    (affiche le jeton de soumission, le crée au besoin)
/// SigMgr.Gateway dkim-keygen   --store DIR --domain exemple.fr [--selector S] [--bits 2048] [--rotate] [--if-missing]
/// SigMgr.Gateway dkim-activate --store DIR --domain exemple.fr          (met en service la clé de rotation)
/// SigMgr.Gateway dkim-records  --store DIR
/// </code>
/// La signature DKIM est active dès qu'une clé existe pour le domaine de l'expéditeur (désactivable : --dkim off) ;
/// les clés sont rechargées à chaud. Avec --submission-token-file, tout message sans jeton valide est refusé (T-33).
/// Avec --split-reinject-port (écoute Postfix locale sans milter), un message adressé à la fois à des collègues et à des
/// personnes extérieures, dont l'expéditeur a une signature propre aux messages internes, est séparé en deux envois.
/// </summary>
public static class Program
{
    // Journal lisible en français (accents non échappés) ; les caractères de contrôle restent échappés.
    private static readonly JsonSerializerOptions LogJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };
    private static readonly object LogGate = new();

    public static async Task<int> Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        try
        {
            Dictionary<string, string> options = ParseOptions(args.Skip(1).ToArray());
            return args.FirstOrDefault() switch
            {
                "run" => await RunAsync(options).ConfigureAwait(false),
                "import" => Import(options),
                "token" => Token(options),
                "dkim-keygen" => DkimKeygen(options),
                "dkim-activate" => DkimActivate(options),
                "dkim-records" => DkimRecords(options),
                _ => Usage(),
            };
        }
        catch (ArgumentException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 2;
        }
        catch (InvalidOperationException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }
    }

    private static async Task<int> RunAsync(Dictionary<string, string> options)
    {
        var store = new PackageStore(Required(options, "store"));
        PackagePolicy packagePolicy = Policy(options);
        byte[] secret = LoadOrCreateSecret(options.GetValueOrDefault("secret-file") ?? Path.Combine(Required(options, "store"), "gateway.secret"));
        var internalDomains = new HashSet<string>(
            (options.GetValueOrDefault("internal-domains") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.OrdinalIgnoreCase);
        string? tokenFile = options.GetValueOrDefault("submission-token-file");
        SubmissionToken? token = tokenFile is null ? null : SubmissionToken.LoadOrCreate(tokenFile);

        string? assetBaseUrl = options.GetValueOrDefault("asset-base-url") is { Length: > 0 } url ? url : null;
        using var provider = new PolicyProvider(store, packagePolicy, Log, assetBaseUrl);
        provider.Reload();
        provider.StartWatching(TimeSpan.FromSeconds(10));
        if (provider.Current is null)
        {
            Log(new GatewayEvent("warning", "policy", "None", 0, null, null, "aucune politique active : les messages sont transmis inchangés"));
        }

        using DkimProvider? dkim = string.Equals(options.GetValueOrDefault("dkim"), "off", StringComparison.OrdinalIgnoreCase)
            ? null
            : new DkimProvider(Required(options, "store"), Log,
                int.Parse(options.GetValueOrDefault("smtp-line-length-limit") ?? "998", CultureInfo.InvariantCulture));
        dkim?.Reload();
        dkim?.StartWatching(TimeSpan.FromSeconds(10));
        Log(token is null
            ? new GatewayEvent("warning", "submission", "Open", 0, null, null, "aucun jeton de soumission exigé : seul Postfix (adresses, certificats) contrôle le relais")
            : new GatewayEvent("info", "submission", "TokenRequired", 0, null, null, "jeton de soumission exigé (en-tête " + SubmissionToken.HeaderName + ")"));

        string handwritten = options.GetValueOrDefault("handwritten") ?? "replace";
        if (handwritten is not ("replace" or "keep"))
        {
            throw new ArgumentException("--handwritten : replace (remplacer une signature tapée à la main) ou keep (la laisser)");
        }

        SmtpReinjector? reinjector = SplitReinjector(options);
        var applierOptions = new SignatureApplierOptions
        {
            InternalDomains = internalDomains,
            SubmissionToken = token,
            ReplaceHandwritten = handwritten == "replace",
            SplitMixedRecipients = reinjector is not null,
            SplitGuard = Required(options, "installation"),
        };
        var processor = new PolicyMessageProcessor(() => provider.Current, new ProcessedStamp(secret), applierOptions, dkim is null ? null : () => dkim.Current);
        var milterOptions = new MilterOptions
        {
            ProcessingBudget = TimeSpan.FromMilliseconds(int.Parse(options.GetValueOrDefault("budget-ms") ?? "2000", CultureInfo.InvariantCulture)),
            Reinjector = reinjector,
        };
        Log(reinjector is null
            ? new GatewayEvent("info", "split", "Off", 0, null, null, "envoi séparé désactivé : un message mélangeant collègues et extérieurs reçoit la signature vers l'extérieur")
            : new GatewayEvent("info", "split", "On", 0, null, null, "envoi séparé actif : copie extérieure réinjectée sur " + reinjector.Endpoint));

        await using var server = new MilterServer(ParseEndpoint(options.GetValueOrDefault("listen") ?? "127.0.0.1:8892"), processor, milterOptions, Log);
        server.Start();
        Log(new GatewayEvent("info", "start", null, 0, provider.Current?.Version, null, "milter en écoute sur " + server.LocalEndpoint));

        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => stop.Cancel();
        try
        {
            await Task.Delay(Timeout.Infinite, stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Log(new GatewayEvent("info", "stop", null, 0, provider.Current?.Version, null, null));
        }

        return 0;
    }

    private static int Import(Dictionary<string, string> options)
    {
        var store = new PackageStore(Required(options, "store"));
        string staging = store.CreateStagingDirectory();
        CopyDirectory(Required(options, "package"), staging);
        PackageVerificationResult result = store.Activate(staging, Policy(options));
        Console.WriteLine(result.IsValid
            ? "Paquet version " + result.Manifest!.Version + " activé."
            : "Paquet refusé : " + result.Reason + " — " + result.Detail);
        return result.IsValid ? 0 : 1;
    }

    private static int Token(Dictionary<string, string> options)
    {
        string file = options.GetValueOrDefault("file") ?? Path.Combine(Required(options, "store"), "submission.token");
        SubmissionToken token = SubmissionToken.LoadOrCreate(file);
        Console.WriteLine("En-tête à ajouter par la règle de routage de la plateforme, avant l'envoi à la passerelle :");
        Console.WriteLine("  " + SubmissionToken.HeaderName + ": " + token.Value);
        return 0;
    }

    private static int DkimKeygen(Dictionary<string, string> options)
    {
        string store = Required(options, "store");
        string domain = Required(options, "domain").Trim().TrimEnd('.').ToLowerInvariant();
        if (options.ContainsKey("if-missing"))
        {
            DkimKey[] existing = DkimKeyStore.ListWithPending(store).Where(k => k.Domain == domain).ToArray();
            if (existing.Length > 0)
            {
                Console.WriteLine("Clé DKIM déjà présente pour " + domain + " :");
                PrintRecords(existing);
                return 0;
            }
        }

        int bits = int.Parse(options.GetValueOrDefault("bits") ?? "2048", CultureInfo.InvariantCulture);
        string selector = options.GetValueOrDefault("selector") ?? DkimKeyStore.DefaultSelector(DateTimeOffset.UtcNow);
        (DkimKey key, string txt) = DkimKeyStore.Generate(store, domain, selector, bits, options.ContainsKey("rotate"));
        Console.WriteLine((key.IsPending ? "Clé de rotation créée (pas encore utilisée) : " : "Clé créée et active : ") + key.PrivateKeyPath);
        Console.WriteLine("Enregistrement DNS à publier (type TXT) :");
        Console.WriteLine("  " + key.DnsName);
        Console.WriteLine("  \"" + txt + "\"");
        if (key.IsPending)
        {
            Console.WriteLine("Une fois l'enregistrement publié et visible : dkim-activate --domain " + domain);
        }

        return 0;
    }

    private static int DkimActivate(Dictionary<string, string> options)
    {
        (DkimKey activated, DkimKey? retired) = DkimKeyStore.Activate(Required(options, "store"), Required(options, "domain"));
        Console.WriteLine("Clé " + activated.Selector + " en service pour " + activated.Domain + " (prise en compte par la passerelle sous 10 s).");
        if (retired is not null)
        {
            Console.WriteLine("Ancienne clé " + retired.Selector + " retirée : laissez son enregistrement DNS (" + retired.DnsName + ") publié quelques jours.");
        }

        return 0;
    }

    private static int DkimRecords(Dictionary<string, string> options)
    {
        IReadOnlyList<DkimKey> keys = DkimKeyStore.ListWithPending(Required(options, "store"));
        if (keys.Count == 0)
        {
            Console.WriteLine("Aucune clé DKIM.");
        }

        PrintRecords(keys);
        return 0;
    }

    private static void PrintRecords(IEnumerable<DkimKey> keys)
    {
        foreach (DkimKey key in keys)
        {
            Console.WriteLine(key.DnsName + " TXT \"" + DkimKeyStore.DnsTxtValue(key) + "\"" + (key.IsPending ? "   (rotation en attente)" : string.Empty));
        }
    }

    private static PackagePolicy Policy(Dictionary<string, string> options)
    {
        using JsonDocument key = JsonDocument.Parse(File.ReadAllText(Required(options, "trusted-key")));
        var trusted = new TrustedKey(
            key.RootElement.GetProperty("keyId").GetString()!,
            Convert.FromBase64String(key.RootElement.GetProperty("x").GetString()!),
            Convert.FromBase64String(key.RootElement.GetProperty("y").GetString()!));
        return new PackagePolicy(Required(options, "installation"), [trusted]);
    }

    private static byte[] LoadOrCreateSecret(string path)
    {
        if (File.Exists(path))
        {
            return File.ReadAllBytes(path);
        }

        byte[] secret = RandomNumberGenerator.GetBytes(32);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            stream.Write(secret);
        }

        return secret;
    }

    private static void CopyDirectory(string source, string destination)
    {
        foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private static IPEndPoint ParseEndpoint(string value) =>
        IPEndPoint.TryParse(value, out IPEndPoint? endpoint) ? endpoint : throw new ArgumentException("Adresse d'écoute invalide : " + value);

    private static Dictionary<string, string> ParseOptions(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || args[i].Length == 2)
            {
                throw new ArgumentException("Argument invalide : " + args[i]);
            }

            // Option sans valeur (--rotate, --if-missing) si l'argument suivant est une autre option.
            bool flag = i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal);
            options[args[i][2..]] = flag ? "true" : args[++i];
        }

        return options;
    }

    private static string Required(Dictionary<string, string> options, string name) =>
        options.TryGetValue(name, out string? value) ? value : throw new ArgumentException("Option obligatoire manquante : --" + name);

    /// <summary>
    /// Envoi séparé (destinataires internes et extérieurs) : actif dès qu'un port de réinjection est donné, sauf
    /// --split-enabled false ; la réinjection se fait uniquement sur une écoute locale.
    /// </summary>
    internal static SmtpReinjector? SplitReinjector(Dictionary<string, string> options)
    {
        string? portText = options.GetValueOrDefault("split-reinject-port");
        string enabled = (options.GetValueOrDefault("split-enabled") ?? "true").Trim().ToLowerInvariant();
        if (enabled is not ("true" or "false" or "yes" or "no" or "on" or "off"))
        {
            throw new ArgumentException("--split-enabled : true ou false");
        }

        if (string.IsNullOrWhiteSpace(portText) || enabled is "false" or "no" or "off")
        {
            return null;
        }

        if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port is < 1 or > 65535)
        {
            throw new ArgumentException("--split-reinject-port : port invalide (" + portText + ")");
        }

        string host = (options.GetValueOrDefault("split-reinject-host") ?? "127.0.0.1").Trim();
        if (!IPAddress.TryParse(host, out IPAddress? address) || !IPAddress.IsLoopback(address))
        {
            throw new ArgumentException("--split-reinject-host : adresse locale attendue (127.0.0.1 ou ::1), pas « " + host + " »");
        }

        int timeoutMs = int.Parse(options.GetValueOrDefault("split-timeout-ms") ?? "4000", CultureInfo.InvariantCulture);
        if (timeoutMs is < 100 or > 30000)
        {
            throw new ArgumentException("--split-timeout-ms : entre 100 et 30000");
        }

        return new SmtpReinjector(host, port, TimeSpan.FromMilliseconds(timeoutMs));
    }

    private static int Usage()
    {
        Console.Error.WriteLine("Usage : SigMgr.Gateway run|import|token|dkim-keygen|dkim-activate|dkim-records --store DIR [...] (voir docs/GUIDE_PASSERELLE.md)");
        return 2;
    }

    /// <summary>Journal JSON par ligne, sans adresse ni contenu de message.</summary>
    private static void Log(GatewayEvent entry)
    {
        string line = JsonSerializer.Serialize(new { ts = DateTimeOffset.UtcNow, entry.Level, entry.Event, entry.Outcome, ms = Math.Round(entry.DurationMs, 2), pub = entry.PolicyVersion, queue = entry.QueueId, entry.Detail }, LogJson);
        lock (LogGate)
        {
            Console.WriteLine(line);
        }
    }
}
