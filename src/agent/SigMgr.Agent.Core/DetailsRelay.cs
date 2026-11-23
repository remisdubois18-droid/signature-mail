using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SigMgr.Agent;

/// <summary>Réglages du relais « Mes coordonnées » (valeurs par défaut : usage réel ; plus courtes dans les tests).</summary>
public sealed class DetailsRelayOptions
{
    /// <summary>Arrêt après ce délai sans aucune requête de la fenêtre (elle se signale toutes les 60 secondes).</summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>Arrêt dans tous les cas après cette durée.</summary>
    public TimeSpan MaxLifetime { get; init; } = TimeSpan.FromMinutes(60);

    /// <summary>Délai pour recevoir une requête complète sur une connexion.</summary>
    public TimeSpan ReadTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Fenêtre ouverte par l'invitation de l'agent : la page reçoit <c>?invitation=1</c>.</summary>
    public bool Invitation { get; init; }

    /// <summary>Messages pour le journal de l'agent (démarrage, arrêt, console injoignable) ; jamais le contenu des échanges.</summary>
    public Action<string>? Log { get; init; }
}

/// <summary>
/// Relais local de la fenêtre « Mes coordonnées » : petit serveur HTTP/1.1 sur 127.0.0.1 (port libre) qui sert la page de la
/// console et transmet ses appels à la console avec l'identité du PC (le navigateur ne peut ni s'identifier auprès de la
/// console, ni toujours accepter son certificat auto-signé). Pas de HttpListener : il demande des droits d'administrateur
/// (réservation d'adresse) sous Windows.
/// <list type="bullet">
/// <item>Ouverture par un lien à usage unique (<c>/ouvrir?t=…</c>, 32 octets aléatoires) qui pose un cookie de session
/// (<c>HttpOnly</c>, <c>SameSite=Strict</c>) ; toute autre requête sans ce cookie est refusée.</item>
/// <item>En-tête Host exigé exactement égal à <c>127.0.0.1:port</c> (anti « DNS rebinding ») ; pour les modifications,
/// origine absente ou égale à <c>http://127.0.0.1:port</c> et en-tête <c>X-SigMgr-Csrf: 1</c>.</item>
/// <item>Seules la page (<c>/moi/…</c>) et les adresses des coordonnées sont transmises
/// (<see cref="HttpAgentServer.IsRelayPath"/>) ; cookies et HSTS de la console ne sont jamais repris.</item>
/// <item>Limites : en-têtes 16 Ko, contenu 64 Ko (longueur annoncée obligatoire, pas d'envoi par morceaux), une requête
/// par connexion, 10 secondes pour la recevoir.</item>
/// <item>Arrêt après 3 minutes sans nouvelles de la fenêtre, après 60 minutes, ou quand la fenêtre le demande
/// (<c>POST /fermer</c>).</item>
/// </list>
/// </summary>
public sealed class DetailsRelay : IAsyncDisposable
{
    public const string OpenPath = "/ouvrir";
    public const string AlivePath = "/vivant";
    public const string ClosePath = "/fermer";

    /// <summary>Taille maximale de la ligne de requête et des en-têtes.</summary>
    public const int MaxHeaderBytes = 16 * 1024;

    /// <summary>Taille maximale du contenu d'une requête.</summary>
    public const int MaxBodyBytes = 64 * 1024;

    private const int MaxConnections = 32;
    private const string LocalPolicy = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
    private const string ConsoleUnreachable = "La console de signature ne répond pas pour l'instant. Réessayez dans un moment.";

    private readonly Func<HttpMethod, string, byte[]?, string?, CancellationToken, Task<RelayedResponse>> forward;
    private readonly DetailsRelayOptions options;
    private readonly TcpListener listener;
    private readonly byte[] token;
    private readonly byte[] session;
    private readonly string cookieName;
    private readonly string host;
    private readonly string origin;
    private readonly CancellationTokenSource stopping = new();
    private readonly TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly HashSet<Task> inFlight = [];
    private readonly long started = Environment.TickCount64;
    private long lastActivity = Environment.TickCount64;
    private int busy;
    private int connections;
    private int tokenUsed;
    private int stopped;
    private Task acceptLoop = Task.CompletedTask;
    private Task watchLoop = Task.CompletedTask;

    private DetailsRelay(Func<HttpMethod, string, byte[]?, string?, CancellationToken, Task<RelayedResponse>> forward, DetailsRelayOptions options)
    {
        this.forward = forward;
        this.options = options;
        listener = new TcpListener(IPAddress.Loopback, 0);
        if (OperatingSystem.IsWindows())
        {
            // Aucun autre programme ne peut écouter sur le même port (SO_EXCLUSIVEADDRUSE).
            listener.ExclusiveAddressUse = true;
        }

        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        host = "127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture);
        origin = "http://" + host;
        // Le nom porte le port : les cookies de 127.0.0.1 sont communs à tous les ports (deux fenêtres ouvertes à la fois).
        cookieName = "sigmgr_moi_" + port.ToString(CultureInfo.InvariantCulture);
        string startToken = Base64Url(RandomNumberGenerator.GetBytes(32));
        token = Encoding.ASCII.GetBytes(startToken);
        session = Encoding.ASCII.GetBytes(Base64Url(RandomNumberGenerator.GetBytes(32)));
        BaseAddress = new Uri(origin + "/");
        StartUrl = new Uri(origin + OpenPath + "?t=" + startToken);
    }

    /// <summary>Adresse du relais (<c>http://127.0.0.1:port/</c>).</summary>
    public Uri BaseAddress { get; }

    /// <summary>Lien d'ouverture à usage unique, à donner au navigateur (<c>http://127.0.0.1:port/ouvrir?t=…</c>).</summary>
    public Uri StartUrl { get; }

    /// <summary>Terminée quand le relais s'est arrêté (fenêtre fermée, inactivité, durée maximale).</summary>
    public Task Completion => completion.Task;

    /// <summary>Raison de l'arrêt (null tant qu'il tourne).</summary>
    public string? StopReason { get; private set; }

    /// <summary>Démarre le relais vers la console jointe par <paramref name="console"/> (identité du PC comprise).</summary>
    public static DetailsRelay Start(HttpAgentServer console, DetailsRelayOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(console);
        return Start(console.RelayAsync, options);
    }

    /// <summary>Démarre le relais avec une fonction de transmission (tests).</summary>
    public static DetailsRelay Start(Func<HttpMethod, string, byte[]?, string?, CancellationToken, Task<RelayedResponse>> forward, DetailsRelayOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(forward);
        var relay = new DetailsRelay(forward, options ?? new DetailsRelayOptions());
        relay.acceptLoop = relay.AcceptAsync();
        relay.watchLoop = relay.WatchAsync();
        relay.options.Log?.Invoke("Fenêtre « Mes coordonnées » : relais local démarré sur " + relay.host + ".");
        return relay;
    }

    /// <summary>Arrête le relais (sans effet s'il est déjà arrêté).</summary>
    public void Stop() => Stop("arrêt demandé");

    public async ValueTask DisposeAsync()
    {
        Stop();
        await acceptLoop.ConfigureAwait(false);
        await watchLoop.ConfigureAwait(false);
        Task[] pending;
        lock (inFlight)
        {
            pending = [.. inFlight];
        }

        await Task.WhenAny(Task.WhenAll(pending), Task.Delay(TimeSpan.FromSeconds(5))).ConfigureAwait(false);
        stopping.Dispose();
    }

    private void Stop(string reason)
    {
        if (Interlocked.Exchange(ref stopped, 1) != 0)
        {
            return;
        }

        StopReason = reason;
        try
        {
            stopping.Cancel();
        }
        finally
        {
            listener.Stop();
            options.Log?.Invoke("Fenêtre « Mes coordonnées » : relais local arrêté (" + reason + ").");
            completion.TrySetResult();
        }
    }

    private async Task AcceptAsync()
    {
        while (!stopping.IsCancellationRequested)
        {
            Socket socket;
            try
            {
                socket = await listener.AcceptSocketAsync(stopping.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }
            catch (SocketException)
            {
                if (stopping.IsCancellationRequested)
                {
                    return;
                }

                continue; // connexion abandonnée avant d'être acceptée
            }

            if (Interlocked.Increment(ref connections) > MaxConnections)
            {
                Interlocked.Decrement(ref connections);
                socket.Dispose();
                continue;
            }

            Task task = ServeAsync(socket);
            lock (inFlight)
            {
                inFlight.Add(task);
            }

            _ = task.ContinueWith(
                done =>
                {
                    lock (inFlight)
                    {
                        inFlight.Remove(done);
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    /// <summary>Surveille l'inactivité et la durée maximale.</summary>
    private async Task WatchAsync()
    {
        long idle = (long)options.IdleTimeout.TotalMilliseconds;
        long max = (long)options.MaxLifetime.TotalMilliseconds;
        while (!stopping.IsCancellationRequested)
        {
            long now = Environment.TickCount64;
            long maxLeft = started + max - now;
            long idleLeft = Interlocked.Read(ref lastActivity) + idle - now;
            if (maxLeft <= 0)
            {
                Stop("durée maximale atteinte");
                return;
            }

            if (idleLeft <= 0 && Volatile.Read(ref busy) == 0)
            {
                Stop("fenêtre sans nouvelles");
                return;
            }

            long wait = Math.Clamp(Math.Min(idleLeft > 0 ? idleLeft : 250, maxLeft), 20, 5000);
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(wait), stopping.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void Touch() => Interlocked.Exchange(ref lastActivity, Environment.TickCount64);

    /// <summary>Une connexion : une requête, une réponse, puis fermeture. Ne lève jamais d'exception.</summary>
    private async Task ServeAsync(Socket socket)
    {
        bool stopAfter = false;
        try
        {
            using (socket)
            using (var stream = new NetworkStream(socket, ownsSocket: false))
            {
                Reply? reply;
                bool authorized = false;
                using (var reading = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token))
                {
                    reading.CancelAfter(options.ReadTimeout);
                    (Request? request, Reply? refusal) = await ReadAsync(stream, reading.Token).ConfigureAwait(false);
                    if (request is null)
                    {
                        reply = refusal;
                    }
                    else
                    {
                        authorized = request.Authorized;
                        if (authorized)
                        {
                            Interlocked.Increment(ref busy);
                            Touch();
                        }

                        try
                        {
                            reply = await RespondAsync(request, stopping.Token).ConfigureAwait(false);
                        }
                        finally
                        {
                            if (authorized)
                            {
                                Touch();
                                Interlocked.Decrement(ref busy);
                            }
                        }
                    }
                }

                if (reply is null)
                {
                    return; // connexion fermée par le navigateur avant la fin de la requête
                }

                stopAfter = reply.StopAfter;

                using (var writing = new CancellationTokenSource(options.ReadTimeout))
                {
                    await stream.WriteAsync(reply.Serialize(), writing.Token).ConfigureAwait(false);
                    await stream.FlushAsync(writing.Token).ConfigureAwait(false);
                }

                // Fermeture en douceur : le navigateur lit la réponse avant la fin de la connexion, même si une partie de sa
                // requête (contenu refusé) n'a pas été lue.
                socket.Shutdown(SocketShutdown.Send);
                using (var draining = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
                {
                    await DrainAsync(stream, draining.Token).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // connexion coupée, délai dépassé ou relais arrêté : rien à répondre
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Une requête inattendue ne doit jamais arrêter le relais.
            options.Log?.Invoke("Fenêtre « Mes coordonnées » : requête ignorée (" + ex.GetType().Name + ").");
        }
        finally
        {
            Interlocked.Decrement(ref connections);
            if (stopAfter)
            {
                Stop("fenêtre fermée"); // même si la réponse n'a pas pu être écrite (fenêtre déjà fermée)
            }
        }
    }

    private static async Task DrainAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        byte[] sink = new byte[8192];
        int total = 0;
        while (total < 4 * MaxBodyBytes)
        {
            int read = await stream.ReadAsync(sink, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return;
            }

            total += read;
        }
    }

    // ---------- lecture de la requête ----------

    private sealed record Request(string Method, string Path, string Query, Dictionary<string, string> Headers, byte[]? Body, bool HasLength, bool Authorized);

    /// <summary>Requête complète, ou réponse de refus (requête invalide), ou ni l'une ni l'autre (connexion fermée).</summary>
    private async Task<(Request? Request, Reply? Refusal)> ReadAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[MaxHeaderBytes];
        int filled = 0;
        int end = -1;
        while (end < 0)
        {
            if (filled == buffer.Length)
            {
                return (null, Reply.Text(431, "En-têtes trop longs."));
            }

            int read = await stream.ReadAsync(buffer.AsMemory(filled), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return (null, null);
            }

            int from = Math.Max(0, filled - 3);
            filled += read;
            end = buffer.AsSpan(from, filled - from).IndexOf("\r\n\r\n"u8);
            if (end >= 0)
            {
                end += from;
            }
        }

        string[] lines = Encoding.Latin1.GetString(buffer, 0, end).Split("\r\n");
        string[] requestLine = lines[0].Split(' ');
        if (requestLine.Length != 3 || requestLine[0].Length is 0 or > 16 || !requestLine[0].All(char.IsAsciiLetterUpper)
            || requestLine[2] is not ("HTTP/1.1" or "HTTP/1.0")
            || !requestLine[1].StartsWith('/') || requestLine[1].Length > 2048 || !requestLine[1].All(c => c is > ' ' and < '\u007f'))
        {
            return (null, Reply.Text(400, "Requête invalide."));
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0 || !line.AsSpan(0, colon).ToString().All(IsTokenChar))
            {
                return (null, Reply.Text(400, "En-tête invalide."));
            }

            string name = line[..colon];
            string value = line[(colon + 1)..].Trim(' ', '\t');
            if (value.Any(c => c is < ' ' and not '\t' or '\u007f'))
            {
                return (null, Reply.Text(400, "En-tête invalide."));
            }

            if (headers.TryGetValue(name, out string? previous))
            {
                if (name.Equals("Host", StringComparison.OrdinalIgnoreCase) || name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    return (null, Reply.Text(400, "En-tête en double."));
                }

                value = previous + (name.Equals("Cookie", StringComparison.OrdinalIgnoreCase) ? "; " : ", ") + value;
            }

            headers[name] = value;
        }

        // Anti « DNS rebinding » : seule l'adresse exacte du relais est acceptée.
        if (!headers.TryGetValue("Host", out string? hostHeader) || !string.Equals(hostHeader, host, StringComparison.Ordinal))
        {
            return (null, Reply.Text(400, "Hôte non autorisé."));
        }

        if (headers.ContainsKey("Transfer-Encoding"))
        {
            return (null, Reply.Text(411, "Longueur du contenu requise."));
        }

        int length = 0;
        bool hasLength = headers.TryGetValue("Content-Length", out string? lengthHeader);
        if (hasLength)
        {
            if (lengthHeader!.Length is 0 or > 9 || !lengthHeader.All(char.IsAsciiDigit))
            {
                return (null, Reply.Text(400, "Longueur du contenu invalide."));
            }

            length = int.Parse(lengthHeader, NumberStyles.None, CultureInfo.InvariantCulture);
            if (length > MaxBodyBytes)
            {
                return (null, Reply.Text(413, "Contenu trop volumineux."));
            }
        }

        byte[]? body = null;
        if (length > 0)
        {
            body = new byte[length];
            int already = Math.Min(filled - (end + 4), length);
            Array.Copy(buffer, end + 4, body, 0, already);
            if (already < length && headers.TryGetValue("Expect", out string? expect) && expect.Equals("100-continue", StringComparison.OrdinalIgnoreCase))
            {
                await stream.WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray(), cancellationToken).ConfigureAwait(false);
            }

            int received = already;
            while (received < length)
            {
                int read = await stream.ReadAsync(body.AsMemory(received), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    return (null, null);
                }

                received += read;
            }
        }

        string target = requestLine[1];
        int question = target.IndexOf('?', StringComparison.Ordinal);
        string path = question < 0 ? target : target[..question];
        string query = question < 0 ? string.Empty : target[(question + 1)..];
        return (new Request(requestLine[0], path, query, headers, body, hasLength, HasSession(headers)), null);
    }

    private static bool IsTokenChar(char c) => char.IsAsciiLetterOrDigit(c) || "!#$%&'*+-.^_`|~".Contains(c, StringComparison.Ordinal);

    private bool HasSession(Dictionary<string, string> headers)
    {
        if (!headers.TryGetValue("Cookie", out string? cookies))
        {
            return false;
        }

        foreach (string cookie in cookies.Split(';'))
        {
            int equals = cookie.IndexOf('=', StringComparison.Ordinal);
            if (equals > 0 && cookie[..equals].Trim() == cookieName
                && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(cookie[(equals + 1)..].Trim()), session))
            {
                return true;
            }
        }

        return false;
    }

    // ---------- réponses ----------

    private async Task<Reply> RespondAsync(Request request, CancellationToken cancellationToken)
    {
        bool api = request.Path.StartsWith("/api/", StringComparison.Ordinal);
        if (request.Path == OpenPath)
        {
            return Open(request);
        }

        if (!request.Authorized)
        {
            return Refuse(api);
        }

        bool get = request.Method == "GET";
        if (!get)
        {
            // Modification : seulement depuis la page du relais (origine absente ou exacte) avec l'en-tête anti-CSRF.
            bool originOk = !request.Headers.TryGetValue("Origin", out string? from) || string.Equals(from, origin, StringComparison.Ordinal);
            if (!originOk || !request.Headers.TryGetValue(HttpAgentServer.CsrfHeader, out string? csrf) || csrf != "1")
            {
                return api ? Reply.Json(403, "Requête refusée.") : Reply.Text(403, "Requête refusée.");
            }
        }

        switch (request.Path)
        {
            case "/":
            case "/moi":
                return get ? Reply.Redirect(HttpAgentServer.DetailsPagePrefix) : NotAllowed("GET", api);
            case AlivePath:
                return request.Method == "POST" ? Reply.Empty(204) : NotAllowed("POST", api);
            case ClosePath:
                return request.Method == "POST" ? Reply.Empty(204) with { StopAfter = true } : NotAllowed("POST", api);
            case HttpAgentServer.DetailsApiPath:
                return request.Method switch
                {
                    "GET" => await ForwardAsync(HttpMethod.Get, request.Path, null, null, api: true, cancellationToken).ConfigureAwait(false),
                    "PUT" => await ForwardBodyAsync(HttpMethod.Put, request, cancellationToken).ConfigureAwait(false),
                    "POST" => await ForwardBodyAsync(HttpMethod.Post, request, cancellationToken).ConfigureAwait(false),
                    _ => NotAllowed("GET, PUT, POST", api),
                };
            case HttpAgentServer.DetailsPreviewPath:
                return request.Method == "POST"
                    ? await ForwardBodyAsync(HttpMethod.Post, request, cancellationToken).ConfigureAwait(false)
                    : NotAllowed("POST", api);
        }

        if (request.Path.StartsWith(HttpAgentServer.DetailsPagePrefix, StringComparison.Ordinal))
        {
            string target = request.Query.Length > 0 ? request.Path + "?" + request.Query : request.Path;
            if (!get)
            {
                return NotAllowed("GET", api);
            }

            return HttpAgentServer.IsRelayPath(target)
                ? await ForwardAsync(HttpMethod.Get, target, null, null, api: false, cancellationToken).ConfigureAwait(false)
                : Reply.Text(404, "Page introuvable.");
        }

        return api ? Reply.Json(404, "Adresse inconnue.") : Reply.Text(404, "Page introuvable.");
    }

    /// <summary>Lien d'ouverture : à usage unique ; il pose le cookie de session et mène à la page.</summary>
    private Reply Open(Request request)
    {
        string page = HttpAgentServer.DetailsPagePrefix + (options.Invitation ? "?invitation=1" : string.Empty);
        if (request.Method != "GET")
        {
            return NotAllowed("GET", api: false);
        }

        if (request.Authorized)
        {
            return Reply.Redirect(page); // fenêtre rechargée : déjà ouverte
        }

        string? given = request.Query.Split('&').Where(p => p.StartsWith("t=", StringComparison.Ordinal)).Select(p => p[2..]).FirstOrDefault();
        if (given is null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(given), token)
            || Interlocked.Exchange(ref tokenUsed, 1) != 0)
        {
            return Refuse(api: false);
        }

        Touch();
        long maxAge = (long)options.MaxLifetime.TotalSeconds;
        Reply redirect = Reply.Redirect(page);
        return redirect with
        {
            Headers = [.. redirect.Headers, new("Set-Cookie", cookieName + "=" + Encoding.ASCII.GetString(session) + "; HttpOnly; SameSite=Strict; Path=/; Max-Age="
                + maxAge.ToString(CultureInfo.InvariantCulture))],
        };
    }

    private static Reply Refuse(bool api) => api
        ? Reply.Json(403, "Ouvrez « Mes coordonnées » depuis le menu Démarrer.")
        : Reply.Page(403, "Ouvrez « Mes coordonnées » depuis le menu Démarrer.");

    private static Reply NotAllowed(string allow, bool api)
    {
        Reply reply = api ? Reply.Json(405, "Méthode non autorisée.") : Reply.Text(405, "Méthode non autorisée.");
        return reply with { Headers = [.. reply.Headers, new("Allow", allow)] };
    }

    private async Task<Reply> ForwardBodyAsync(HttpMethod method, Request request, CancellationToken cancellationToken)
    {
        if (!request.HasLength)
        {
            return Reply.Json(411, "Longueur du contenu requise.");
        }

        if (!request.Headers.TryGetValue("Content-Type", out string? type) || !MediaTypeHeaderValue.TryParse(type, out MediaTypeHeaderValue? media)
            || !string.Equals(media.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
        {
            return Reply.Json(415, "Contenu attendu au format JSON.");
        }

        return await ForwardAsync(method, request.Path, request.Body ?? [], type, api: true, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Reply> ForwardAsync(HttpMethod method, string target, byte[]? body, string? contentType, bool api, CancellationToken cancellationToken)
    {
        RelayedResponse response;
        try
        {
            response = await forward(method, target, body, contentType, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            options.Log?.Invoke("Fenêtre « Mes coordonnées » : console injoignable (" + ex.GetType().Name + ").");
            return api ? Reply.Json(502, ConsoleUnreachable) : Reply.Page(502, ConsoleUnreachable);
        }

        var headers = new List<KeyValuePair<string, string>>();
        foreach (KeyValuePair<string, string> header in response.Headers)
        {
            bool replaced = header.Key.Equals("X-Content-Type-Options", StringComparison.OrdinalIgnoreCase)
                || (api && header.Key.Equals("Cache-Control", StringComparison.OrdinalIgnoreCase));
            if (!replaced && HttpAgentServer.RelayedHeaders.Contains(header.Key, StringComparer.OrdinalIgnoreCase))
            {
                headers.Add(header);
            }
        }

        if (api)
        {
            headers.Add(new("Cache-Control", "no-store"));
        }

        if (!headers.Any(h => h.Key.Equals("Referrer-Policy", StringComparison.OrdinalIgnoreCase)))
        {
            headers.Add(new("Referrer-Policy", "no-referrer"));
        }

        return new Reply(response.StatusCode, response.ContentType, response.Body, headers);
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Réponse écrite telle quelle (une seule par connexion, puis fermeture).</summary>
    private sealed record Reply(int Status, string? ContentType, byte[] Body, IReadOnlyList<KeyValuePair<string, string>> Headers)
    {
        public bool StopAfter { get; init; }

        public static Reply Empty(int status) => new(status, null, [], []);

        public static Reply Redirect(string location) => new(302, null, [], [new("Location", location)]);

        public static Reply Text(int status, string message) =>
            new(status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(message), [new("Content-Security-Policy", LocalPolicy)]);

        public static Reply Json(int status, string message) =>
            new(status, "application/json; charset=utf-8", System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { message }, HttpAgentServer.Json),
                [new("Cache-Control", "no-store"), new("Content-Security-Policy", LocalPolicy)]);

        /// <summary>Petite page en français (lien périmé, console injoignable).</summary>
        public static Reply Page(int status, string message) =>
            new(status, "text/html; charset=utf-8",
                Encoding.UTF8.GetBytes("<!doctype html><html lang=\"fr\"><head><meta charset=\"utf-8\"><title>Mes coordonnées</title></head><body><p>"
                    + message.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal)
                    + "</p></body></html>"),
                [new("Content-Security-Policy", LocalPolicy)]);

        public byte[] Serialize()
        {
            var head = new StringBuilder();
            head.Append("HTTP/1.1 ").Append(Status.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(Reason(Status)).Append("\r\n");
            if (ContentType is not null && Safe(ContentType))
            {
                head.Append("Content-Type: ").Append(ContentType).Append("\r\n");
            }

            if (Status is not (204 or 304))
            {
                head.Append("Content-Length: ").Append(Body.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            }

            head.Append("Connection: close\r\n");
            head.Append("X-Content-Type-Options: nosniff\r\n");
            head.Append("X-Frame-Options: DENY\r\n");
            foreach (KeyValuePair<string, string> header in Headers.Where(h => Safe(h.Key) && Safe(h.Value)))
            {
                head.Append(header.Key).Append(": ").Append(header.Value).Append("\r\n");
            }

            head.Append("\r\n");
            byte[] start = Encoding.ASCII.GetBytes(head.ToString());
            return Status is 204 or 304 ? start : [.. start, .. Body];
        }

        /// <summary>Valeur d'en-tête sans caractère de contrôle ni caractère non ASCII (aucune injection d'en-tête).</summary>
        private static bool Safe(string value) => value.All(c => c is >= ' ' and < '\u007f');

        private static string Reason(int status) => status switch
        {
            200 => "OK",
            204 => "No Content",
            302 => "Found",
            304 => "Not Modified",
            400 => "Bad Request",
            401 => "Unauthorized",
            403 => "Forbidden",
            404 => "Not Found",
            405 => "Method Not Allowed",
            409 => "Conflict",
            411 => "Length Required",
            413 => "Content Too Large",
            415 => "Unsupported Media Type",
            422 => "Unprocessable Content",
            431 => "Request Header Fields Too Large",
            500 => "Internal Server Error",
            502 => "Bad Gateway",
            _ => "Status",
        };
    }
}
