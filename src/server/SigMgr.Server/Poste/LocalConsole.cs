using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SigMgr.Agent;

namespace SigMgr.Server.Poste;

/// <summary>
/// La console « mode poste » qui tourne déjà sur ce PC : où la chercher (adresse notée, port par défaut), comment la
/// reconnaître (même dossier de données, réponse de <c>/api/status</c>), une seule console par dossier de données et par
/// session Windows (marqueur nommé), arrêt propre de la console lancée en arrière-plan (signal nommé).
/// </summary>
internal static class LocalConsole
{
    private const string NamePrefix = @"Local\SignatureManagerConsole-";

    /// <summary>Adresses à essayer : celle notée par la console au démarrage (si elle est locale), puis le port demandé.</summary>
    public static IReadOnlyList<Uri> Candidates(string? notedUrl, int port)
    {
        var candidates = new List<Uri>();
        if (AgentLayout.TryConsole(notedUrl?.Trim(), allowRemote: false) is { } noted && noted.Scheme == Uri.UriSchemeHttp)
        {
            candidates.Add(noted);
        }

        if (port is > 0 and <= 65535)
        {
            var fallback = new Uri("http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture));
            if (!candidates.Any(c => c.Port == fallback.Port && c.IsLoopback))
            {
                candidates.Add(fallback);
            }
        }

        return candidates;
    }

    /// <summary>Adresses à essayer pour la console de ce PC (adresse notée dans le profil, puis <paramref name="port"/>).</summary>
    public static IReadOnlyList<Uri> Candidates(int port)
    {
        string? noted = null;
        try
        {
            string path = LocalConsoleLayout.NotedUrlPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            noted = File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // port par défaut seulement
        }

        return Candidates(noted, port);
    }

    /// <summary>
    /// Vrai si la réponse de <c>/api/status</c> est celle d'une console Signature Manager qui travaille sur
    /// <paramref name="workspace"/> (une console d'essai lancée sur d'autres données n'est pas « la » console du PC).
    /// </summary>
    public static bool ServesWorkspace(string? statusJson, string workspace)
    {
        if (string.IsNullOrWhiteSpace(statusJson))
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(statusJson);
            JsonElement root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("installationId", out JsonElement installation) && installation.ValueKind == JsonValueKind.String
                && root.TryGetProperty("workspace", out JsonElement folder) && folder.ValueKind == JsonValueKind.String
                && SameFolder(folder.GetString()!, workspace);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Même dossier (chemin complet, sans séparateur final ; sans tenir compte de la casse sous Windows).</summary>
    public static bool SameFolder(string a, string b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        try
        {
            return string.Equals(Normalize(a), Normalize(b), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>Première adresse où répond la console de <paramref name="workspace"/>, sinon <c>null</c>.</summary>
    /// <param name="readStatus">Lecture de <c>/api/status</c> (texte JSON, ou <c>null</c> si rien ne répond).</param>
    public static async Task<Uri?> FindAsync(IEnumerable<Uri> candidates, string workspace, Func<Uri, CancellationToken, Task<string?>> readStatus, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(readStatus);
        foreach (Uri candidate in candidates)
        {
            if (ServesWorkspace(await readStatus(candidate, cancellation).ConfigureAwait(false), workspace))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// Console en arrière-plan : à démarrer seulement si ce lancement a obtenu la place (<paramref name="claimed"/>) et
    /// qu'aucune console de ces données ne répond déjà (par exemple une version précédente ouverte dans une fenêtre).
    /// </summary>
    public static async Task<bool> ShouldStartAsync(bool claimed, Func<Task<Uri?>> findRunning)
    {
        ArgumentNullException.ThrowIfNull(findRunning);
        return claimed && await findRunning().ConfigureAwait(false) is null;
    }

    /// <summary>
    /// Attend qu'une console réponde (jusqu'à <paramref name="timeout"/>) ; abandonne plus tôt si <paramref name="gaveUp"/>
    /// (le programme lancé s'est arrêté en erreur).
    /// </summary>
    /// <param name="delay">Pause entre deux essais (tests : immédiate).</param>
    public static async Task<Uri?> WaitAsync(Func<CancellationToken, Task<Uri?>> find, Func<bool> gaveUp, TimeSpan timeout, TimeSpan step,
        Func<TimeSpan, CancellationToken, Task>? delay = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(gaveUp);
        delay ??= Task.Delay;
        int attempts = Math.Max(1, (int)Math.Ceiling(timeout / step));
        var elapsed = Stopwatch.StartNew();
        for (int attempt = 0; ; attempt++)
        {
            if (await find(cancellation).ConfigureAwait(false) is { } found)
            {
                return found;
            }

            if (attempt >= attempts || elapsed.Elapsed >= timeout || gaveUp())
            {
                return null;
            }

            await delay(step, cancellation).ConfigureAwait(false);
        }
    }

    /// <summary>Lecture réelle de <c>/api/status</c> (sans proxy, délai court) ; <c>null</c> si rien ne répond.</summary>
    public static async Task<string?> ReadStatusAsync(Uri console, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(console);
        if (IsPortFree(console.Port))
        {
            // Rien n'écoute : inutile d'essayer (sous Windows, une connexion refusée en local prend environ 2 secondes).
            return null;
        }

        using var handler = new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(2), AllowAutoRedirect = false };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(4) };
        try
        {
            using HttpResponseMessage response = await client.GetAsync(new Uri(console, "/api/status"), cancellation).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return null;
        }
    }

    /// <summary>Console de <paramref name="workspace"/> qui répond sur ce PC (adresse notée ou <paramref name="port"/>), sinon <c>null</c>.</summary>
    public static Task<Uri?> FindRunningAsync(string workspace, int port, CancellationToken cancellation = default) =>
        FindAsync(Candidates(port), workspace, ReadStatusAsync, cancellation);

    /// <summary>Port libre sur 127.0.0.1 (rien n'y écoute).</summary>
    public static bool IsPortFree(int port)
    {
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    /// <summary>Clé courte d'un dossier de données (noms des objets Windows partagés par les consoles de ce dossier).</summary>
    public static string WorkspaceKey(string workspace)
    {
        string normalized = Normalize(workspace).ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..16];
    }

    /// <summary>Marqueur « une console de ces données tourne dans cette session » (console à la main ou en arrière-plan).</summary>
    public static string InstanceName(string workspace) => NamePrefix + WorkspaceKey(workspace);

    /// <summary>Signal d'arrêt de la console en arrière-plan (existe tant qu'elle tourne).</summary>
    public static string BackgroundStopName(string workspace) => NamePrefix + WorkspaceKey(workspace) + "-ArretArrierePlan";

    /// <summary>Prend la place de console de ces données dans la session, ou <c>null</c> si une autre console la tient déjà.</summary>
    [SupportedOSPlatform("windows")]
    public static EventWaitHandle? TryClaim(string workspace)
    {
        var marker = new EventWaitHandle(false, EventResetMode.ManualReset, InstanceName(workspace), out bool createdNew);
        if (createdNew)
        {
            return marker;
        }

        marker.Dispose();
        return null;
    }

    /// <summary>Vrai si une console (nouvelle version) de ces données tourne dans cette session.</summary>
    [SupportedOSPlatform("windows")]
    public static bool IsRunning(string workspace) => Exists(InstanceName(workspace));

    /// <summary>Vrai si la console en arrière-plan de ces données tourne dans cette session.</summary>
    [SupportedOSPlatform("windows")]
    public static bool IsBackgroundRunning(string workspace) => Exists(BackgroundStopName(workspace));

    /// <summary>Signal attendu par la console en arrière-plan (remis à zéro : un ancien signal ne l'arrête pas).</summary>
    [SupportedOSPlatform("windows")]
    public static EventWaitHandle BackgroundStopSignal(string workspace)
    {
        var handle = new EventWaitHandle(false, EventResetMode.ManualReset, BackgroundStopName(workspace));
        handle.Reset();
        return handle;
    }

    /// <summary>Demande l'arrêt propre de la console en arrière-plan ; vrai si elle tournait.</summary>
    [SupportedOSPlatform("windows")]
    public static bool RequestBackgroundStop(string workspace)
    {
        if (!EventWaitHandle.TryOpenExisting(BackgroundStopName(workspace), out EventWaitHandle? handle))
        {
            return false;
        }

        using (handle)
        {
            handle.Set();
        }

        return true;
    }

    [SupportedOSPlatform("windows")]
    private static bool Exists(string name)
    {
        if (!EventWaitHandle.TryOpenExisting(name, out EventWaitHandle? handle))
        {
            return false;
        }

        handle.Dispose();
        return true;
    }
}
