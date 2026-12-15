using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using SigMgr.Agent;
using SigMgr.Server.DirectoryImport.ActiveDirectory;
using SigMgr.Server.Workspace;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// Comptes d'un poste vérifiés par l'authentification Windows (audit L1-02, L1-03) : la console partagée ne sert à un PC
/// que les signatures des personnes dont il a prouvé la session Windows, de leurs délégations Exchange et des boîtes
/// partagées ; « Mes coordonnées » n'ouvre que leurs propres fiches. Kerberos est simulé (en-tête de test).
/// </summary>
public sealed class WindowsAccountsTests
{
    private const string AliceSid = "S-1-5-21-1004336348-1177238915-682003330-1105";
    private const string BrunoSid = "S-1-5-21-1004336348-1177238915-682003330-1106";

    private sealed class FakeOutlook : IOutlookHost
    {
        public Dictionary<string, string> Settings { get; } = new(StringComparer.Ordinal);

        public List<string> Accounts { get; } = [];

        public string? OfficeVersion => "16.0";

        public string SignaturesDirectory { get; } = Path.Combine(Path.GetTempPath(), "sigmgr-outlook-" + Guid.NewGuid().ToString("N"), "Signatures");

        public IReadOnlyList<string> AccountAddresses() => Accounts;

        public string? GetMailSetting(string name) => Settings.GetValueOrDefault(name);

        public void SetMailSetting(string name, string value) => Settings[name] = value;

        public void DeleteMailSetting(string name) => Settings.Remove(name);
    }

    private static string StateDirectory() => Path.Combine(Path.GetTempPath(), "sigmgr-agent-" + Guid.NewGuid().ToString("N"));

    /// <summary>Annuaire AD simulé : Alice peut envoyer de la part de Bruno ; Emma n'a aucun lien avec Alice.</summary>
    private static FakeLdapDirectory Directory()
    {
        var ad = new FakeLdapDirectory();
        ad.User("bruno.leroy", "Bruno", "Leroy", "Directeur", "Direction", guid: "22222222-2222-2222-2222-222222222222",
            extra: [("objectSid", [BrunoSid]), ("sAMAccountName", ["bruno.leroy"]), ("userPrincipalName", ["Bruno.Leroy@exemple.fr"])]);
        string brunoDn = ad.Dn("Bruno", "Leroy");
        ad.User("alice.martin", "Alice", "Martin", "Assistante de direction", "Direction", guid: "11111111-1111-1111-1111-111111111111",
            extra: [("objectSid", [AliceSid]), ("sAMAccountName", ["alice.martin"]), ("userPrincipalName", ["alice.martin@exemple.fr"]),
                ("publicDelegatesBL", [brunoDn]), ("msExchDelegateListBL", ["CN=Hors Perimetre,OU=Autres,DC=exemple,DC=fr"])]);
        ad.User("emma.petit", "Emma", "Petit", "Juriste", "Juridique", guid: "33333333-3333-3333-3333-333333333333",
            extra: [("sAMAccountName", ["emma.petit"]), ("userPrincipalName", ["emma.petit@exemple.fr"])]);
        return ad;
    }

    private static async Task<(ServerModeFixture Server, HttpClient Admin, string Key)> Start()
    {
        var server = new ServerModeFixture();
        await server.InitializeAsync();
        HttpClient admin = await server.FirstAdmin();
        WorkspaceStore store = server.App.Services.GetRequiredService<WorkspaceStore>();
        store.LdapFactory = (_, _) => Directory();
        await admin.PutAsJsonAsync("/api/directory/ad", new { settings = new { enabled = true, server = "dc1.exemple.fr", bindUser = "lecture@exemple.fr", baseDn = "DC=exemple,DC=fr" }, password = "x" });
        JsonNode preview = JsonNode.Parse(await (await admin.PostAsync("/api/directory/ad/preview", null)).Content.ReadAsStringAsync())!["preview"]!;
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/directory/changes/apply", new { token = preview["token"]!.GetValue<string>() })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/agents/settings", new { accountCheck = "Windows" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/api/publish", null)).StatusCode);
        string key = JsonNode.Parse(await admin.GetStringAsync("/api/security"))!["enrollmentKey"]!.GetValue<string>();
        return (server, admin, key);
    }

    private static HttpClient AgentClient(ServerModeFixture server, string state)
    {
        HttpClient agent = server.Browser();
        agent.DefaultRequestHeaders.Add("X-SigMgr-Csrf", "1");
        agent.DefaultRequestHeaders.Add("Authorization", "Bearer " + AgentState.Load(state).AgentId + "." + AgentCredentials.Load(state).Secret);
        return agent;
    }

    private static async Task<List<string>> PackageAddresses(HttpClient agent, long version)
    {
        HttpResponseMessage response = await agent.GetAsync("/api/agent/packages/" + version);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var zip = new System.IO.Compression.ZipArchive(await response.Content.ReadAsStreamAsync());
        using Stream assignments = zip.GetEntry("data/assignments.json")!.Open();
        JsonNode root = (await JsonNode.ParseAsync(assignments))!;
        return [.. root["assignments"]!.AsArray().Select(a => a!["address"]!.GetValue<string>())];
    }

    [Fact]
    public async Task La_synchronisation_AD_lit_le_compte_Windows_et_les_delegations()
    {
        var settings = new AdSettings { Enabled = true, Server = "dc1.exemple.fr", BaseDn = "DC=exemple,DC=fr" };
        AdReadResult read = await AdDirectoryReader.ReadAsync(Directory(), settings, CancellationToken.None);
        DirectoryRecord alice = read.People.Single(p => p.Email == "alice.martin@exemple.fr");
        Assert.Equal(AliceSid, alice.WindowsSid);
        Assert.Equal("alice.martin", alice.WindowsLogin);
        Assert.Equal("alice.martin@exemple.fr", alice.WindowsUpn);
        // Délégation vers une boîte du périmètre seulement (l'autre lien vise un objet non synchronisé).
        Assert.Equal(["bruno.leroy@exemple.fr"], alice.DelegatedMailboxes);
        Assert.Null(read.People.Single(p => p.Email == "emma.petit@exemple.fr").WindowsSid);
        Assert.Equal("bruno.leroy@exemple.fr", read.People.Single(p => p.Email == "bruno.leroy@exemple.fr").WindowsUpn);

        // SID binaire de l'AD (MS-DTYP 2.4.2.2) en texte.
        byte[] sid = [1, 5, 0, 0, 0, 0, 0, 5, 21, 0, 0, 0, 0xDC, 0xF4, 0xDC, 0x3B, 0x83, 0x3D, 0x2B, 0x46, 0x82, 0x8B, 0xA6, 0x28, 0x51, 0x04, 0, 0];
        Assert.Equal(AliceSid, LdapDirectoryClient.SidToString(sid));
        Assert.Null(LdapDirectoryClient.SidToString([1, 5, 0, 0]));
        Assert.Null(LdapDirectoryClient.SidToString([2, 0, 0, 0, 0, 0, 0, 5]));
    }

    [Fact]
    public async Task Un_poste_ne_recoit_que_les_comptes_de_la_session_Windows_prouvee()
    {
        (ServerModeFixture server, HttpClient admin, string key) = await Start();
        await using (server)
        using (admin)
        {
            long version = JsonNode.Parse(await admin.GetStringAsync("/api/status"))!["lastPublishedVersion"]!.GetValue<long>();

            // Le PC d'Alice déclare aussi le compte d'Emma dans Outlook : sans preuve, il n'est pas servi.
            var outlook = new FakeOutlook { Accounts = { "alice.martin@exemple.fr", "emma.petit@exemple.fr" } };
            string state = StateDirectory();
            new AgentCredentials { EnrollmentKey = key }.Save(state);
            var log = new List<string>();
            using (var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, server.Pin, log.Add))
            {
                http.IdentityTestHeaders[TestWindowsAuthentication.Header] = @"EXEMPLE\alice.martin|" + AliceSid + "|Kerberos";
                var runner = new AgentRunner(outlook, http, state, log.Add);
                runner.RunCycle();
                CycleReport report = runner.RunCycle();
                Assert.Equal(version, report.AppliedVersion);
                Assert.Equal(AgentAccountState.Installed, report.Accounts.Single(a => a.Account == "alice.martin@exemple.fr").Status);
                Assert.Equal(AgentAccountState.Unknown, report.Accounts.Single(a => a.Account == "emma.petit@exemple.fr").Status);
            }

            using HttpClient agent = AgentClient(server, state);
            List<string> addresses = await PackageAddresses(agent, version);
            Assert.Contains("alice.martin@exemple.fr", addresses);
            Assert.Contains("bruno.leroy@exemple.fr", addresses); // « envoyer de la part de » d'après Exchange
            Assert.Contains("contact@exemple.fr", addresses); // boîte partagée
            Assert.DoesNotContain("emma.petit@exemple.fr", addresses);

            // « Mes coordonnées » : la fiche d'Alice seulement (ni Emma, ni Bruno dont elle n'est que déléguée).
            JsonNode details = JsonNode.Parse(await agent.GetStringAsync("/api/agent/coordonnees"))!;
            Assert.Equal(["alice.martin@exemple.fr"], details["people"]!.AsArray().Select(p => p!["account"]!.GetValue<string>()));
            HttpResponseMessage forged = await agent.PutAsJsonAsync("/api/agent/coordonnees", new { account = "emma.petit@exemple.fr", fields = new { jobTitle = "Pirate" } });
            Assert.Equal(HttpStatusCode.Forbidden, forged.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await agent.PostAsJsonAsync("/api/agent/coordonnees/apercu", new { account = "bruno.leroy@exemple.fr", fields = new { } })).StatusCode);

            // Écran « Postes » : session prouvée et compte non vérifié signalé.
            JsonNode fleet = JsonNode.Parse(await admin.GetStringAsync("/api/agents"))!;
            Assert.True(fleet["windowsAccountCheck"]!.GetValue<bool>());
            JsonNode pc = fleet["agents"]!.AsArray().Single()!;
            Assert.Equal(@"EXEMPLE\alice.martin", pc["windowsUsers"]!.AsArray().Single()!["name"]!.GetValue<string>());
            JsonNode alert = pc["alerts"]!.AsArray().Single(a => a!["kind"]!.GetValue<string>() == "Unverified")!;
            Assert.Contains("emma.petit@exemple.fr", alert["message"]!.GetValue<string>(), StringComparison.Ordinal);
            Assert.DoesNotContain(pc["alerts"]!.AsArray(), a => a!["kind"]!.GetValue<string>() == "UnknownAccount");
        }
    }

    [Fact]
    public async Task Sans_preuve_ou_preuve_douteuse_seules_les_boites_partagees()
    {
        (ServerModeFixture server, HttpClient admin, string key) = await Start();
        await using (server)
        using (admin)
        {
            long version = JsonNode.Parse(await admin.GetStringAsync("/api/status"))!["lastPublishedVersion"]!.GetValue<long>();
            var outlook = new FakeOutlook { Accounts = { "alice.martin@exemple.fr" } };
            string state = StateDirectory();
            new AgentCredentials { EnrollmentKey = key }.Save(state);
            var log = new List<string>();
            using (var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, server.Pin, log.Add))
            {
                // Pas de Kerberos (PC hors domaine) : la console demande l'authentification Windows, le poste ne la fournit pas.
                var runner = new AgentRunner(outlook, http, state, log.Add);
                runner.RunCycle();
                Assert.Equal(AgentAccountState.Unknown, Assert.Single(runner.RunCycle().Accounts).Status);
            }

            Assert.Contains(log, l => l.Contains("session Windows", StringComparison.Ordinal));
            using HttpClient agent = AgentClient(server, state);
            Assert.Equal(["contact@exemple.fr"], await PackageAddresses(agent, version));
            JsonNode configuration = JsonNode.Parse(await (await agent.PostAsJsonAsync("/api/agent/checkin",
                new { agentId = AgentState.Load(state).AgentId, machine = "PC-1", user = "alice", accounts = new[] { "alice.martin@exemple.fr" }, activeVersion = version })).Content.ReadAsStringAsync())!;
            Assert.True(configuration["verifyWindowsUser"]!.GetValue<bool>());
            Assert.Empty(configuration["mappings"]!.AsObject());

            // NTLM (relayable) : refusé.
            using (var ntlm = new HttpRequestMessage(HttpMethod.Post, "/api/agent/identity"))
            {
                ntlm.Headers.Add(TestWindowsAuthentication.Header, @"EXEMPLE\alice.martin|" + AliceSid + "|NTLM");
                HttpResponseMessage refused = await agent.SendAsync(ntlm);
                Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
                Assert.Contains("NTLM", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            }

            // Même identifiant, autre SID (homonyme d'un autre domaine) : non reconnu.
            using (var other = new HttpRequestMessage(HttpMethod.Post, "/api/agent/identity"))
            {
                other.Headers.Add(TestWindowsAuthentication.Header, @"AUTRE\alice.martin|S-1-5-21-1-2-3-1105|Kerberos");
                JsonNode answer = JsonNode.Parse(await (await agent.SendAsync(other)).Content.ReadAsStringAsync())!;
                Assert.False(answer["verified"]!.GetValue<bool>());
            }

            // Nom d'utilisateur principal (console sous Linux : pas de SID) : reconnu.
            using (var upn = new HttpRequestMessage(HttpMethod.Post, "/api/agent/identity"))
            {
                upn.Headers.Add(TestWindowsAuthentication.Header, "Bruno.Leroy@EXEMPLE.FR||Kerberos");
                JsonNode answer = JsonNode.Parse(await (await agent.SendAsync(upn)).Content.ReadAsStringAsync())!;
                Assert.Equal("bruno.leroy@exemple.fr", answer["person"]!.GetValue<string>());
            }

            Assert.Contains("bruno.leroy@exemple.fr", await PackageAddresses(agent, version));

            // Règles de rattachement sans SID : nom principal (domaine compris) seulement.
            WorkspaceStore store = server.App.Services.GetRequiredService<WorkspaceStore>();
            Assert.Null(store.PersonForWindowsUser(@"EXEMPLE\alice.martin", null));
            Assert.Null(store.PersonForWindowsUser("alice.martin", null));
            Assert.Null(store.PersonForWindowsUser("alice.martin@AUTRE.EXEMPLE", null));
            Assert.Equal("alice.martin@exemple.fr", store.PersonForWindowsUser("alice.martin@EXEMPLE.FR", null)?.Email);
            Assert.Equal("alice.martin@exemple.fr", store.PersonForWindowsUser(@"EXEMPLE\alice.martin", AliceSid)?.Email);
            Assert.Null(store.PersonForWindowsUser(@"EXEMPLE\alice.martin", "S-1-5-21-9-9-9-1105"));

            // Sans secret de poste : la preuve Windows seule ne suffit pas.
            using HttpClient anonymous = server.Browser();
            anonymous.DefaultRequestHeaders.Add("X-SigMgr-Csrf", "1");
            using var alone = new HttpRequestMessage(HttpMethod.Post, "/api/agent/identity");
            alone.Headers.Add(TestWindowsAuthentication.Header, @"EXEMPLE\alice.martin|" + AliceSid + "|Kerberos");
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(alone)).StatusCode);
        }
    }

    [Fact]
    public async Task Comptes_declares_quand_la_verification_est_desactivee()
    {
        (ServerModeFixture server, HttpClient admin, string key) = await Start();
        await using (server)
        using (admin)
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/agents/settings", new { accountCheck = "Declared" })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/agents/settings", new { accountCheck = 9 })).StatusCode);
            var outlook = new FakeOutlook { Accounts = { "emma.petit@exemple.fr" } };
            string state = StateDirectory();
            new AgentCredentials { EnrollmentKey = key }.Save(state);
            using (var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, server.Pin, _ => { }))
            {
                var runner = new AgentRunner(outlook, http, state, _ => { });
                runner.RunCycle();
                Assert.Equal(AgentAccountState.Installed, Assert.Single(runner.RunCycle().Accounts).Status);
            }
        }
    }

    [Fact]
    public async Task La_vraie_authentification_Windows_demande_Negotiate()
    {
        var server = new ServerModeFixture { RealWindowsAuthentication = true };
        await server.InitializeAsync();
        await using (server)
        using (HttpClient admin = await server.FirstAdmin())
        {
            string key = JsonNode.Parse(await admin.GetStringAsync("/api/security"))!["enrollmentKey"]!.GetValue<string>();
            string state = StateDirectory();
            new AgentCredentials { EnrollmentKey = key }.Save(state);
            using (var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, server.Pin, _ => { }))
            {
                Assert.Equal(EnrollmentOutcome.Enrolled, http.Enroll());
            }

            using HttpClient agent = server.Browser();
            agent.DefaultRequestHeaders.Add("X-SigMgr-Csrf", "1");
            agent.DefaultRequestHeaders.Add(HttpAgentServer.AgentAuthHeader, AgentState.Load(state).AgentId + "." + AgentCredentials.Load(state).Secret);
            HttpResponseMessage challenge = await agent.PostAsync("/api/agent/identity", null);
            Assert.Equal(HttpStatusCode.Unauthorized, challenge.StatusCode);
            Assert.Contains("Negotiate", challenge.Headers.WwwAuthenticate.Select(h => h.Scheme));

            // L'en-tête de secret dédié ne vaut que pour la preuve de session ; les autres requêtes ne voient pas Negotiate.
            Assert.Equal(HttpStatusCode.Unauthorized, (await agent.GetAsync("/api/agent/bootstrap")).StatusCode);
            agent.DefaultRequestHeaders.Add("Authorization", "Bearer " + AgentState.Load(state).AgentId + "." + AgentCredentials.Load(state).Secret);
            HttpResponseMessage bootstrap = await agent.GetAsync("/api/agent/bootstrap");
            Assert.Equal(HttpStatusCode.OK, bootstrap.StatusCode);
            Assert.Empty(bootstrap.Headers.WwwAuthenticate);
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/status")).StatusCode);
            using var login = new HttpRequestMessage(HttpMethod.Post, "/api/session/login") { Content = JsonContent.Create(new { login = "x", password = "y" }) };
            login.Headers.Add("Authorization", "Negotiate TlRMTVNTUAABAAAAB4IIogAAAAAAAAAAAAAAAAAAAAAKAGFKAAAADw==");
            login.Headers.Add("X-SigMgr-Csrf", "1");
            using HttpClient anonymous = server.Browser();
            HttpResponseMessage refused = await anonymous.SendAsync(login);
            Assert.Empty(refused.Headers.WwwAuthenticate); // pas d'échange NTLM ouvert hors de la preuve de session
        }
    }
}
