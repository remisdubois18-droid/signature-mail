using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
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
///                       [--secret-file FICHIER] [--internal-domains a.fr,b.fr] [--budget-ms 2000]
/// SigMgr.Gateway import --store DIR --package DIR --trusted-key FICHIER --installation ID
/// </code>
/// </summary>
public static class Program
{
    private static readonly JsonSerializerOptions LogJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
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
                _ => Usage(),
            };
        }
        catch (ArgumentException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 2;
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

        using var provider = new PolicyProvider(store, packagePolicy, Log);
        provider.Reload();
        provider.StartWatching(TimeSpan.FromSeconds(10));
        if (provider.Current is null)
        {
            Log(new GatewayEvent("warning", "policy", "None", 0, null, null, "aucune politique active : les messages sont transmis inchangés"));
        }

        var processor = new PolicyMessageProcessor(() => provider.Current, new ProcessedStamp(secret), new SignatureApplierOptions { InternalDomains = internalDomains });
        var milterOptions = new MilterOptions
        {
            ProcessingBudget = TimeSpan.FromMilliseconds(int.Parse(options.GetValueOrDefault("budget-ms") ?? "2000", CultureInfo.InvariantCulture)),
        };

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
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length)
            {
                throw new ArgumentException("Argument invalide : " + args[i]);
            }

            options[args[i][2..]] = args[++i];
        }

        return options;
    }

    private static string Required(Dictionary<string, string> options, string name) =>
        options.TryGetValue(name, out string? value) ? value : throw new ArgumentException("Option obligatoire manquante : --" + name);

    private static int Usage()
    {
        Console.Error.WriteLine("Usage : SigMgr.Gateway run|import --store DIR --trusted-key FICHIER --installation ID [...]");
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
