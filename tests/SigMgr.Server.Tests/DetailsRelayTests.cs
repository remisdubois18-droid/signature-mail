using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using SigMgr.Agent;
using SigMgr.Server.Security;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// « Mes coordonnées » côté PC : relais local (127.0.0.1) entre la fenêtre du navigateur et la console, présentation du PC
/// avant l'ouverture, invitation une fois par compte.
/// </summary>
public sealed class DetailsRelayTests
{
    private const string Alice = "alice.martin@exemple.fr";

    private sealed class FakeOutlook : IOutlookHost
    {
        public List<string> Accounts { get; } = [];

        public string? OfficeVersion { get; set; } = "16.0";

        public string SignaturesDirectory { get; } = Path.Combine(Path.GetTempPath(), "sigmgr-outlook-" + Guid.NewGuid().ToString("N"), "Signatures");

        public IReadOnlyList<string> AccountAddresses() => [.. Accounts];

        public string? GetMailSetting(string name) => null;

        public void SetMailSetting(string name, string value)
        {
        }

        public void DeleteMailSetting(string name)
        {
        }
    }

    private static string StateDirectory() => Path.Combine(Path.GetTempPath(), "sigmgr-agent-" + Guid.NewGuid().ToString("N"));

    // ---------- HTTP brut vers le relais (contrôle exact des en-têtes envoyés) ----------

    private sealed record RawResponse(int Status, Dictionary<string, List<string>> Headers, string Body)
    {
        public string? Header(string name) => Headers.TryGetValue(name, out List<string>? values) ? string.Join(", ", values) : null;
    }

    private static async Task<RawResponse> SendRaw(DetailsRelay relay, string head, byte[]? body = null)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, relay.BaseAddress.Port);
        NetworkStream stream = client.GetStream();
        await stream.WriteAsync(Encoding.Latin1.GetBytes(head));
        if (body is not null)
        {
            await stream.WriteAsync(body);
        }

        using var received = new MemoryStream();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await stream.CopyToAsync(received, timeout.Token);
        byte[] bytes = received.ToArray();
        int end = bytes.AsSpan().IndexOf("\r\n\r\n"u8);
        Assert.True(end > 0, "Réponse HTTP incomplète : " + Encoding.Latin1.GetString(bytes));
        string[] lines = Encoding.Latin1.GetString(bytes, 0, end).Split("\r\n");
        var headers = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':', StringComparison.Ordinal);
            string name = line[..colon];
            if (!headers.TryGetValue(name, out List<string>? values))
            {
                headers[name] = values = [];
            }

            values.Add(line[(colon + 1)..].Trim());
        }

        return new RawResponse(int.Parse(lines[0].Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture), headers, Encoding.UTF8.GetString(bytes, end + 4, bytes.Length - end - 4));
    }

    private static string Host(DetailsRelay relay) => "127.0.0.1:" + relay.BaseAddress.Port;

    private static Task<RawResponse> Get(DetailsRelay relay, string target, string? cookie) =>
        SendRaw(relay, "GET " + target + " HTTP/1.1\r\nHost: " + Host(relay) + "\r\n" + (cookie is null ? string.Empty : "Cookie: " + cookie + "\r\n") + "\r\n");

    private static Task<RawResponse> Send(DetailsRelay relay, string method, string target, string? cookie, string? json, string extraHeaders = "")
    {
        byte[] body = json is null ? [] : Encoding.UTF8.GetBytes(json);
        string head = method + " " + target + " HTTP/1.1\r\nHost: " + Host(relay) + "\r\n"
            + (cookie is null ? string.Empty : "Cookie: " + cookie + "\r\n")
            + "Origin: http://" + Host(relay) + "\r\nX-SigMgr-Csrf: 1\r\n"
            + (json is null ? string.Empty : "Content-Type: application/json\r\n")
            + "Content-Length: " + body.Length + "\r\n" + extraHeaders + "\r\n";
        return SendRaw(relay, head, body);
    }

    /// <summary>Ouvre la fenêtre par le lien à usage unique : cookie de session (« nom=valeur »).</summary>
    private static async Task<string> Open(DetailsRelay relay)
    {
        RawResponse opened = await Get(relay, relay.StartUrl.PathAndQuery, null);
        Assert.Equal(302, opened.Status);
        string setCookie = opened.Header("Set-Cookie")!;
        return setCookie[..setCookie.IndexOf(';', StringComparison.Ordinal)];
    }

    private sealed class FakeConsole
    {
        public ConcurrentQueue<(string Method, string Target, string? Body, string? ContentType)> Calls { get; } = new();

        public Task<RelayedResponse> Forward(HttpMethod method, string target, byte[]? body, string? contentType, CancellationToken cancellationToken)
        {
            Calls.Enqueue((method.Method, target, body is null ? null : Encoding.UTF8.GetString(body), contentType));
            return Task.FromResult(new RelayedResponse(200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes("<p>page de la console</p>"),
            [
                new("Content-Security-Policy", "default-src 'self'"),
                new("Set-Cookie", "volé=1"),
                new("Strict-Transport-Security", "max-age=31536000"),
                new("Cache-Control", "max-age=60"),
            ]));
        }
    }

    // ---------- relais seul (console simulée) ----------

    [Fact]
    public async Task Sans_cookie_refuse_et_lien_d_ouverture_a_usage_unique()
    {
        var console = new FakeConsole();
        await using DetailsRelay relay = DetailsRelay.Start(console.Forward);
        Assert.Equal("127.0.0.1", relay.StartUrl.Host);
        Assert.StartsWith("/ouvrir?t=", relay.StartUrl.PathAndQuery, StringComparison.Ordinal);

        RawResponse page = await Get(relay, "/moi/", null);
        Assert.Equal(403, page.Status);
        Assert.StartsWith("text/html", page.Header("Content-Type"), StringComparison.Ordinal);
        Assert.Contains("Ouvrez « Mes coordonnées » depuis le menu Démarrer.", page.Body, StringComparison.Ordinal);
        RawResponse api = await Get(relay, "/api/agent/coordonnees", null);
        Assert.Equal(403, api.Status);
        Assert.Contains("menu Démarrer", JsonNode.Parse(api.Body)!["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(403, (await Get(relay, "/ouvrir?t=mauvais-jeton", null)).Status);
        Assert.Equal(403, (await Get(relay, "/ouvrir", null)).Status);
        Assert.Empty(console.Calls);

        // Bon lien : cookie de session protégé, puis la page.
        RawResponse opened = await Get(relay, relay.StartUrl.PathAndQuery, null);
        Assert.Equal(302, opened.Status);
        Assert.Equal("/moi/", opened.Header("Location"));
        string setCookie = opened.Header("Set-Cookie")!;
        Assert.Contains("; HttpOnly", setCookie, StringComparison.Ordinal);
        Assert.Contains("; SameSite=Strict", setCookie, StringComparison.Ordinal);
        Assert.Contains("; Path=/", setCookie, StringComparison.Ordinal);
        string cookie = setCookie[..setCookie.IndexOf(';', StringComparison.Ordinal)];

        // Le lien ne sert qu'une fois (sans le cookie) ; avec le cookie, une fenêtre rechargée retrouve la page.
        Assert.Equal(403, (await Get(relay, relay.StartUrl.PathAndQuery, null)).Status);
        Assert.Equal(302, (await Get(relay, relay.StartUrl.PathAndQuery, cookie)).Status);

        RawResponse forwarded = await Get(relay, "/moi/", cookie);
        Assert.Equal(200, forwarded.Status);
        Assert.Equal("<p>page de la console</p>", forwarded.Body);
        Assert.Equal("default-src 'self'", forwarded.Header("Content-Security-Policy"));
        Assert.Equal("nosniff", forwarded.Header("X-Content-Type-Options"));
        Assert.Equal("close", forwarded.Header("Connection"));
        // Jamais de cookie ni de HSTS repris de la console.
        Assert.Null(forwarded.Header("Set-Cookie"));
        Assert.Null(forwarded.Header("Strict-Transport-Security"));
        Assert.Equal(("GET", "/moi/"), console.Calls.Select(c => (c.Method, c.Target)).Single());

        // Cookie inventé, ou de valeur proche : refusé.
        string name = cookie[..cookie.IndexOf('=', StringComparison.Ordinal)];
        Assert.Equal(403, (await Get(relay, "/moi/", name + "=invente")).Status);
        Assert.Equal(403, (await Get(relay, "/moi/", cookie + "x")).Status);
        Assert.Single(console.Calls);

        // Réponses d'API : jamais mises en cache.
        RawResponse coordinates = await Get(relay, "/api/agent/coordonnees", cookie);
        Assert.Equal("no-store", coordinates.Header("Cache-Control"));
    }

    [Fact]
    public async Task Invitation_la_page_le_sait()
    {
        var console = new FakeConsole();
        await using DetailsRelay relay = DetailsRelay.Start(console.Forward, new DetailsRelayOptions { Invitation = true });
        RawResponse opened = await Get(relay, relay.StartUrl.PathAndQuery, null);
        Assert.Equal("/moi/?invitation=1", opened.Header("Location"));
        string setCookie = opened.Header("Set-Cookie")!;
        Assert.Equal(200, (await Get(relay, "/moi/?invitation=1", setCookie[..setCookie.IndexOf(';', StringComparison.Ordinal)])).Status);
        Assert.Equal("/moi/?invitation=1", console.Calls.Single().Target);
    }

    [Fact]
    public async Task Hote_et_origine_controles()
    {
        var console = new FakeConsole();
        await using DetailsRelay relay = DetailsRelay.Start(console.Forward);
        string cookie = await Open(relay);
        int port = relay.BaseAddress.Port;

        // Anti « DNS rebinding » : seule l'adresse exacte du relais.
        foreach (string host in new[] { "localhost:" + port, "evil.example:" + port, "evil.example", "127.0.0.1", "127.0.0.1:" + (port + 1) })
        {
            RawResponse refused = await SendRaw(relay, "GET /moi/ HTTP/1.1\r\nHost: " + host + "\r\nCookie: " + cookie + "\r\n\r\n");
            Assert.Equal(400, refused.Status);
        }

        Assert.Equal(400, (await SendRaw(relay, "GET /moi/ HTTP/1.1\r\nCookie: " + cookie + "\r\n\r\n")).Status);
        Assert.Equal(400, (await SendRaw(relay, "GET /moi/ HTTP/1.1\r\nHost: " + Host(relay) + "\r\nHost: " + Host(relay) + "\r\nCookie: " + cookie + "\r\n\r\n")).Status);
        // Même le lien d'ouverture exige le bon hôte.
        Assert.Empty(console.Calls);

        // Modifications : origine du relais (ou absente) et en-tête anti-CSRF.
        string alive = "POST /vivant HTTP/1.1\r\nHost: " + Host(relay) + "\r\nCookie: " + cookie + "\r\nContent-Length: 0\r\n";
        Assert.Equal(403, (await SendRaw(relay, alive + "Origin: http://evil.example\r\nX-SigMgr-Csrf: 1\r\n\r\n")).Status);
        Assert.Equal(403, (await SendRaw(relay, alive + "Origin: null\r\nX-SigMgr-Csrf: 1\r\n\r\n")).Status);
        Assert.Equal(403, (await SendRaw(relay, alive + "Origin: http://" + Host(relay) + "\r\n\r\n")).Status);
        Assert.Equal(204, (await SendRaw(relay, alive + "Origin: http://" + Host(relay) + "\r\nX-SigMgr-Csrf: 1\r\n\r\n")).Status);
        Assert.Equal(204, (await SendRaw(relay, alive + "X-SigMgr-Csrf: 1\r\n\r\n")).Status);
        Assert.False(relay.Completion.IsCompleted);
    }

    [Fact]
    public async Task Requetes_invalides_ou_trop_grandes_refusees_sans_arreter_le_relais()
    {
        var console = new FakeConsole();
        await using DetailsRelay relay = DetailsRelay.Start(console.Forward, new DetailsRelayOptions { ReadTimeout = TimeSpan.FromMilliseconds(800) });
        string cookie = await Open(relay);
        string host = "Host: " + Host(relay) + "\r\n";

        Assert.Equal(400, (await SendRaw(relay, "\u0001\u0002 n'importe quoi\r\n\r\n")).Status);
        Assert.Equal(400, (await SendRaw(relay, "GET http://127.0.0.1/moi/ HTTP/1.1\r\n" + host + "\r\n")).Status);
        Assert.Equal(400, (await SendRaw(relay, "GET /moi/ HTTP/2.0\r\n" + host + "\r\n")).Status);
        Assert.Equal(400, (await SendRaw(relay, "GET /moi/ HTTP/1.1\r\n" + host + " suite: repliée\r\n\r\n")).Status);
        Assert.Equal(431, (await SendRaw(relay, "GET /moi/ HTTP/1.1\r\n" + host + "X-Long: " + new string('a', 17 * 1024) + "\r\n\r\n")).Status);

        // Contenu : 64 Ko au plus, longueur annoncée obligatoire, pas d'envoi par morceaux, JSON seulement.
        RawResponse tooLarge = await SendRaw(relay, "PUT /api/agent/coordonnees HTTP/1.1\r\n" + host + "Cookie: " + cookie
            + "\r\nX-SigMgr-Csrf: 1\r\nContent-Type: application/json\r\nContent-Length: 70000\r\n\r\n");
        Assert.Equal(413, tooLarge.Status);
        Assert.Equal(411, (await SendRaw(relay, "PUT /api/agent/coordonnees HTTP/1.1\r\n" + host + "Cookie: " + cookie
            + "\r\nX-SigMgr-Csrf: 1\r\nContent-Type: application/json\r\nTransfer-Encoding: chunked\r\n\r\n2\r\n{}\r\n0\r\n\r\n")).Status);
        Assert.Equal(411, (await SendRaw(relay, "PUT /api/agent/coordonnees HTTP/1.1\r\n" + host + "Cookie: " + cookie
            + "\r\nX-SigMgr-Csrf: 1\r\nContent-Type: application/json\r\n\r\n")).Status);
        Assert.Equal(415, (await SendRaw(relay, "PUT /api/agent/coordonnees HTTP/1.1\r\n" + host + "Cookie: " + cookie
            + "\r\nX-SigMgr-Csrf: 1\r\nContent-Type: text/plain\r\nContent-Length: 2\r\n\r\n", "{}"u8.ToArray())).Status);
        Assert.Equal(400, (await SendRaw(relay, "PUT /api/agent/coordonnees HTTP/1.1\r\n" + host + "Cookie: " + cookie
            + "\r\nX-SigMgr-Csrf: 1\r\nContent-Type: application/json\r\nContent-Length: -1\r\n\r\n")).Status);

        // Rien d'autre que la page et les coordonnées n'est transmis à la console.
        Assert.Equal(404, (await Get(relay, "/api/directory", cookie)).Status);
        Assert.Equal(404, (await Get(relay, "/api/agent/bootstrap", cookie)).Status);
        Assert.Equal(404, (await Get(relay, "/moi/../api/directory", cookie)).Status);
        Assert.Equal(404, (await Get(relay, "/moi/%2e%2e/api/directory", cookie)).Status);
        Assert.Equal(404, (await Get(relay, "/moi//evil.example/x", cookie)).Status);
        RawResponse delete = await Send(relay, "DELETE", "/api/agent/coordonnees", cookie, null);
        Assert.Equal(405, delete.Status);
        Assert.Equal("GET, PUT, POST", delete.Header("Allow"));
        Assert.NotNull(delete.Header("Content-Security-Policy"));
        Assert.Equal(405, (await Send(relay, "POST", "/moi/", cookie, "{}")).Status);
        Assert.Empty(console.Calls);

        // Connexion ouverte sans requête complète : fermée après le délai de lecture.
        using (var idle = new TcpClient())
        {
            await idle.ConnectAsync(IPAddress.Loopback, relay.BaseAddress.Port);
            await idle.GetStream().WriteAsync("GET /moi/ HTTP/1.1\r\n"u8.ToArray());
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            int read;
            try
            {
                read = await idle.GetStream().ReadAsync(new byte[64], timeout.Token);
            }
            catch (IOException)
            {
                read = 0;
            }

            Assert.Equal(0, read);
        }

        // Toujours en service.
        Assert.Equal(204, (await Send(relay, "POST", "/vivant", cookie, "{}")).Status);
        Assert.Equal(200, (await Get(relay, "/moi/moi.js", cookie)).Status);
        Assert.Equal("/moi/moi.js", Assert.Single(console.Calls).Target);
        Assert.False(relay.Completion.IsCompleted);
    }

    [Theory]
    [InlineData("/moi/", true)]
    [InlineData("/moi/moi.js", true)]
    [InlineData("/moi/?invitation=1", true)]
    [InlineData("/api/agent/coordonnees", true)]
    [InlineData("/api/agent/coordonnees/apercu", true)]
    [InlineData("/moi", false)]
    [InlineData("/moi/../api/directory", false)]
    [InlineData("/moi/%2e%2e/api/agents", false)]
    [InlineData("/moi//evil", false)]
    [InlineData("/moi/a\\b", false)]
    [InlineData("/moi/?x=<script>", false)]
    [InlineData("/api/agent/coordonnees?x=1", false)]
    [InlineData("/api/agent/coordonnees/", false)]
    [InlineData("/api/agent/checkin", false)]
    [InlineData("/api/directory", false)]
    [InlineData("http://evil.example/moi/", false)]
    [InlineData("//evil.example/moi/", false)]
    [InlineData("", false)]
    public void Adresses_relayees(string path, bool relayed) => Assert.Equal(relayed, HttpAgentServer.IsRelayPath(path));

    [Fact]
    public async Task Arret_sans_nouvelles_de_la_fenetre_et_duree_maximale()
    {
        var console = new FakeConsole();
        await using (DetailsRelay idle = DetailsRelay.Start(console.Forward, new DetailsRelayOptions { IdleTimeout = TimeSpan.FromMilliseconds(300) }))
        {
            await idle.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("fenêtre sans nouvelles", idle.StopReason);
            using var client = new TcpClient();
            await Assert.ThrowsAnyAsync<SocketException>(() => client.ConnectAsync(IPAddress.Loopback, idle.BaseAddress.Port));
        }

        // Signe de vie de la page : le relais reste en service, puis s'arrête quand elle se tait.
        await using (DetailsRelay alive = DetailsRelay.Start(console.Forward, new DetailsRelayOptions { IdleTimeout = TimeSpan.FromSeconds(2) }))
        {
            string cookie = await Open(alive);
            for (int i = 0; i < 8; i++)
            {
                await Task.Delay(400);
                Assert.Equal(204, (await Send(alive, "POST", "/vivant", cookie, "{}")).Status);
            }

            Assert.False(alive.Completion.IsCompleted);
            await alive.Completion.WaitAsync(TimeSpan.FromSeconds(15));
        }

        await using (DetailsRelay limited = DetailsRelay.Start(console.Forward, new DetailsRelayOptions { MaxLifetime = TimeSpan.FromMilliseconds(500) }))
        {
            await Open(limited);
            await limited.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("durée maximale atteinte", limited.StopReason);
        }
    }

    // ---------- avec la vraie console ----------

    [Fact]
    public async Task Mode_poste_presentation_puis_coordonnees_lues_et_enregistrees_par_le_relais()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient admin = server.Client();
        string state = StateDirectory();
        var outlook = new FakeOutlook();
        outlook.Accounts.Add(Alice);
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, null, null);
        var runner = new AgentRunner(outlook, http, state, _ => { });
        var invited = new List<IReadOnlyList<string>>();
        runner.DetailsInvitation = accounts =>
        {
            invited.Add(accounts);
            return true;
        };

        // Présentation seule : la console connaît les comptes du PC, rien n'est installé ni invité.
        AgentConfiguration config = runner.CheckInOnly();
        Assert.NotNull(config);
        Assert.Empty(invited);
        Assert.False(Directory.Exists(outlook.SignaturesDirectory) && Directory.EnumerateFileSystemEntries(outlook.SignaturesDirectory).Any());
        AgentState saved = AgentState.Load(state);
        Assert.Empty(saved.Installed);
        Assert.Null(saved.PublicKey);
        Assert.Contains(Alice, await admin.GetStringAsync("/api/agents"), StringComparison.Ordinal);

        await using DetailsRelay relay = DetailsRelay.Start(http);
        string cookie = await Open(relay);

        // La page de la console, telle quelle (en-têtes de sécurité de la console compris).
        RawResponse page = await Get(relay, "/moi/", cookie);
        Assert.Equal(200, page.Status);
        Assert.StartsWith("text/html", page.Header("Content-Type"), StringComparison.Ordinal);
        Assert.Contains("Mes coordonnées", page.Body, StringComparison.Ordinal);
        Assert.Equal(LocalOnlySecurity.ContentSecurityPolicy, page.Header("Content-Security-Policy"));
        Assert.Null(page.Header("Set-Cookie"));
        Assert.Equal(200, (await Get(relay, "/moi/moi.js", cookie)).Status);

        // Coordonnées : les comptes de ce PC (identité ajoutée par le relais).
        RawResponse read = await Get(relay, "/api/agent/coordonnees", cookie);
        Assert.Equal(200, read.Status);
        Assert.Equal("no-store", read.Header("Cache-Control"));
        JsonNode details = JsonNode.Parse(read.Body)!;
        JsonNode person = Assert.Single(details["people"]!.AsArray())!;
        Assert.Equal(Alice, person["account"]!.GetValue<string>());
        Assert.Equal("+33 1 23 45 67 89", person["fields"]!["telephone"]!.GetValue<string>());

        // Plusieurs requêtes à la fois (le navigateur ouvre plusieurs connexions).
        RawResponse[] parallel = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Get(relay, "/api/agent/coordonnees", cookie)));
        Assert.All(parallel, r => Assert.Equal(200, r.Status));

        // Aperçu puis enregistrement.
        string request = "{\"account\":\"" + Alice + "\",\"fields\":{\"telephone\":\"+33 1 98 76 54 32\"}}";
        RawResponse preview = await Send(relay, "POST", "/api/agent/coordonnees/apercu", cookie, request);
        Assert.Equal(200, preview.Status);
        Assert.NotNull(JsonNode.Parse(preview.Body)!["kind"]);
        RawResponse savedDetails = await Send(relay, "PUT", "/api/agent/coordonnees", cookie, request);
        Assert.Equal(200, savedDetails.Status);
        JsonNode directory = JsonNode.Parse(await admin.GetStringAsync("/api/directory"))!;
        JsonNode alice = directory.AsArray().Single(p => p!["email"]!.GetValue<string>() == Alice)!;
        Assert.Equal("+33 1 98 76 54 32", alice["fields"]!["telephone"]!.GetValue<string>());

        // Refus de la console transmis tel quel (message à afficher dans la page).
        RawResponse other = await Send(relay, "PUT", "/api/agent/coordonnees", cookie, "{\"account\":\"bruno.durand@exemple.fr\",\"fields\":{}}");
        Assert.Equal(403, other.Status);
        Assert.Contains("n'est pas celui de ce PC", JsonNode.Parse(other.Body)!["message"]!.GetValue<string>(), StringComparison.Ordinal);

        // « Fermer » : le relais s'arrête.
        Assert.Equal(204, (await Send(relay, "POST", "/fermer", cookie, "{}")).Status);
        await relay.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("fenêtre fermée", relay.StopReason);
    }

    [Fact]
    public async Task Console_injoignable_message_simple()
    {
        string state = StateDirectory();
        using var http = new HttpAgentServer(new Uri("http://127.0.0.1:9"), TimeSpan.FromSeconds(5), state, null, null);
        var runner = new AgentRunner(new FakeOutlook(), http, state, _ => { });
        await Assert.ThrowsAsync<HttpRequestException>(() => Task.Run(runner.CheckInOnly));

        await using DetailsRelay relay = DetailsRelay.Start(http);
        string cookie = await Open(relay);
        RawResponse api = await Get(relay, "/api/agent/coordonnees", cookie);
        Assert.Equal(502, api.Status);
        Assert.Contains("ne répond pas", JsonNode.Parse(api.Body)!["message"]!.GetValue<string>(), StringComparison.Ordinal);
        RawResponse page = await Get(relay, "/moi/", cookie);
        Assert.Equal(502, page.Status);
        Assert.Contains("ne répond pas", page.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Console_partagee_le_relais_presente_le_secret_du_poste()
    {
        await using var server = new ServerModeFixture();
        await server.InitializeAsync();
        using HttpClient admin = await server.FirstAdmin();
        string key = JsonNode.Parse(await admin.GetStringAsync("/api/security"))!["enrollmentKey"]!.GetValue<string>();
        string state = StateDirectory();
        new AgentCredentials { EnrollmentKey = key }.Save(state);
        const string account = "nina.roux@exemple.fr";
        var outlook = new FakeOutlook();
        outlook.Accounts.Add(account);
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, server.Pin, null);
        new AgentRunner(outlook, http, state, _ => { }).CheckInOnly();
        Assert.False(string.IsNullOrEmpty(AgentCredentials.Load(state).Secret));

        // Sans le secret (en-tête seul) : refusé par la console partagée.
        using (HttpClient anonymous = server.Browser())
        {
            using var forged = new HttpRequestMessage(HttpMethod.Get, "/api/agent/coordonnees");
            forged.Headers.Add(HttpAgentServer.AgentHeader, AgentState.Load(state).AgentId);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(forged)).StatusCode);
        }

        await using DetailsRelay relay = DetailsRelay.Start(http);
        string cookie = await Open(relay);
        RawResponse page = await Get(relay, "/moi/", cookie);
        Assert.Equal(200, page.Status);
        Assert.Null(page.Header("Strict-Transport-Security"));
        Assert.Null(page.Header("Set-Cookie"));
        RawResponse read = await Get(relay, "/api/agent/coordonnees", cookie);
        Assert.Equal(200, read.Status);
        Assert.Equal(account, Assert.Single(JsonNode.Parse(read.Body)!["people"]!.AsArray())!["account"]!.GetValue<string>());

        RawResponse saved = await Send(relay, "PUT", "/api/agent/coordonnees", cookie,
            "{\"account\":\"" + account + "\",\"fields\":{\"givenName\":\"Nina\",\"surname\":\"Roux\",\"telephone\":\"+33 4 11 22 33 44\"}}");
        Assert.Equal(200, saved.Status);
        JsonNode nina = JsonNode.Parse(await admin.GetStringAsync("/api/directory"))!.AsArray().Single(p => p!["email"]!.GetValue<string>() == account)!;
        Assert.Equal("+33 4 11 22 33 44", nina["fields"]!["telephone"]!.GetValue<string>());
    }

    // ---------- invitation ----------

    [Fact]
    public async Task Invitation_une_seule_fois_par_compte_et_memorisee()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        string state = StateDirectory();
        const string newcomer = "nouvelle.personne@exemple.fr";
        var outlook = new FakeOutlook();
        outlook.Accounts.AddRange([Alice, newcomer]);
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, null, null);

        // Sans hôte Windows (tests, --une-fois) : aucune invitation, rien de noté.
        new AgentRunner(outlook, http, state, _ => { }).RunCycle();
        Assert.Empty(AgentState.Load(state).DetailsInvited);

        var invited = new List<IReadOnlyList<string>>();
        bool launched = false;
        AgentRunner Runner() => new(outlook, http, state, _ => { })
        {
            DetailsInvitation = accounts =>
            {
                invited.Add(accounts);
                return launched;
            },
        };

        // Fenêtre impossible à ouvrir : rien de noté, nouvel essai au passage suivant.
        AgentRunner runner = Runner();
        Assert.True(runner.RunCycle().ConsoleReached);
        Assert.Equal(new[] { newcomer }, Assert.Single(invited));
        Assert.Empty(AgentState.Load(state).DetailsInvited);

        // Ouverte : notée, plus jamais réinvitée (même par un nouvel agent, après redémarrage). Alice (fiche complète) jamais.
        launched = true;
        runner.RunCycle();
        Assert.Equal(2, invited.Count);
        Assert.Equal(new[] { newcomer }, AgentState.Load(state).DetailsInvited);
        runner.RunCycle();
        Runner().RunCycle();
        Assert.Equal(2, invited.Count);

        // Un nouveau compte dans Outlook : invité à son tour, seul.
        const string second = "autre.personne@exemple.fr";
        outlook.Accounts.Add(second);
        runner.RunCycle();
        Assert.Equal(3, invited.Count);
        Assert.Equal(new[] { second }, invited[^1]);
        Assert.Equal(new[] { newcomer, second }, AgentState.Load(state).DetailsInvited);
        Assert.DoesNotContain(invited, accounts => accounts.Contains(Alice));

        // La présentation seule (fenêtre ouverte à la main) n'invite jamais.
        outlook.Accounts.Add("troisieme.personne@exemple.fr");
        runner.CheckInOnly();
        Assert.Equal(3, invited.Count);

        // Réglage de la console : invitation désactivée.
        using HttpClient admin = server.Client();
        Assert.True((await admin.PutAsJsonAsync("/api/agents/settings", new { inviteOwnDetails = false })).IsSuccessStatusCode);
        runner.RunCycle();
        Assert.Equal(3, invited.Count);
    }

    [Fact]
    public void Etat_ancien_sans_liste_d_invitations_lisible()
    {
        string state = StateDirectory();
        Directory.CreateDirectory(state);
        File.WriteAllText(Path.Combine(state, "state.json"), "{\"agentId\":\"" + new string('a', 32) + "\",\"mappings\":{},\"installed\":[]}");
        AgentState loaded = AgentState.Load(state);
        Assert.Equal(new string('a', 32), loaded.AgentId);
        Assert.NotNull(loaded.DetailsInvited);
        Assert.Empty(loaded.DetailsInvited);
    }
}
