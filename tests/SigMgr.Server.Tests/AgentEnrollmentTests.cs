using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using SigMgr.Agent;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// Agents de poste face à une console partagée (mode serveur, HTTPS, certificat auto-signé) : enrôlement par la clé,
/// secret propre au poste, épinglage du certificat, révocation. Seul Outlook est simulé.
/// </summary>
public sealed class AgentEnrollmentTests
{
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

    private static async Task<(ServerModeFixture Server, HttpClient Admin, string Key)> Start()
    {
        var server = new ServerModeFixture();
        await server.InitializeAsync();
        HttpClient admin = await server.FirstAdmin();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/api/publish", null)).StatusCode);
        string key = JsonNode.Parse(await admin.GetStringAsync("/api/security"))!["enrollmentKey"]!.GetValue<string>();
        return (server, admin, key);
    }

    [Fact]
    public async Task Points_d_entree_des_agents_fermes_sans_secret()
    {
        (ServerModeFixture server, HttpClient admin, _) = await Start();
        await using (server)
        using (admin)
        using (HttpClient anonymous = server.Browser())
        {
            anonymous.DefaultRequestHeaders.Add("X-SigMgr-Csrf", "1");
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/agent/bootstrap")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/agent/packages/1")).StatusCode);
            using var forged = new HttpRequestMessage(HttpMethod.Get, "/api/agent/bootstrap");
            forged.Headers.Add("Authorization", "Bearer " + new string('a', 32) + ".secret-invente");
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(forged)).StatusCode);
            // La session d'un administrateur ne suffit pas : les points d'entrée des agents exigent le secret d'un poste.
            Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/agent/bootstrap")).StatusCode);

            HttpResponseMessage badKey = await anonymous.PostAsJsonAsync("/api/agent/enroll", new { agentId = new string('b', 32), machine = "PC", user = "u", key = "ZZZZ-ZZZZ" });
            Assert.Equal(HttpStatusCode.Forbidden, badKey.StatusCode);
        }
    }

    [Fact]
    public async Task Agent_enrole_par_la_cle_installe_la_signature_puis_revoque()
    {
        (ServerModeFixture server, HttpClient admin, string key) = await Start();
        await using (server)
        using (admin)
        {
            var outlook = new FakeOutlook { Accounts = { "alice.martin@exemple.fr" } };
            string state = StateDirectory();
            new AgentCredentials { EnrollmentKey = key.ToLowerInvariant() }.Save(state);
            var log = new List<string>();
            // Empreinte telle qu'affichée dans la console (avec « : »).
            using (var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, server.Server.Thumbprint, log.Add))
            {
                var runner = new AgentRunner(outlook, http, state, log.Add);
                CycleReport report = runner.RunCycle();
                Assert.True(report.ConsoleReached, string.Join(Environment.NewLine, log));
                Assert.Equal(1, report.AppliedVersion);
                Assert.Equal(AgentAccountState.Installed, Assert.Single(report.Accounts).Status);
            }

            // La clé est oubliée ; seul le secret du poste reste, jamais écrit en clair par la console.
            AgentCredentials saved = AgentCredentials.Load(state);
            Assert.Null(saved.EnrollmentKey);
            Assert.False(string.IsNullOrEmpty(saved.Secret));
            string agentId = AgentState.Load(state).AgentId;
            string credentials = await File.ReadAllTextAsync(Path.Combine(server.Server.Layout.DataDirectory, "securite", "postes-enroles.json"));
            Assert.Contains(agentId, credentials, StringComparison.Ordinal);
            Assert.DoesNotContain(saved.Secret!, credentials, StringComparison.Ordinal);

            JsonNode agents = JsonNode.Parse(await admin.GetStringAsync("/api/agents"))!;
            Assert.Equal(agentId, agents["agents"]![0]!["agentId"]!.GetValue<string>());

            // Un poste ne peut pas rendre compte au nom d'un autre.
            using (HttpClient raw = server.Browser())
            {
                raw.DefaultRequestHeaders.Add("X-SigMgr-Csrf", "1");
                raw.DefaultRequestHeaders.Add("Authorization", "Bearer " + agentId + "." + saved.Secret);
                Assert.Equal(HttpStatusCode.OK, (await raw.GetAsync("/api/agent/bootstrap")).StatusCode);
                HttpResponseMessage spoof = await raw.PostAsJsonAsync("/api/agent/report", new AgentReport(new string('c', 32), 1, [], 0, "x"));
                Assert.Equal(HttpStatusCode.Forbidden, spoof.StatusCode);
            }

            // Nouvelle clé d'enrôlement : le poste déjà enrôlé continue de fonctionner.
            Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/api/security/enrollment-key", null)).StatusCode);
            var log2 = new List<string>();
            using (var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, server.Pin, log2.Add))
            {
                Assert.True(new AgentRunner(outlook, http, state, log2.Add).RunCycle().ConsoleReached);

                // Révocation (poste retiré) : refus, message clair pour l'utilisateur ; la signature reste en place.
                var store = (Workspace.WorkspaceStore)server.App.Services.GetService(typeof(Workspace.WorkspaceStore))!;
                Assert.True(await store.RevokeAgentAsync(agentId));
                CycleReport refused = new AgentRunner(outlook, http, state, log2.Add).RunCycle();
                Assert.False(refused.ConsoleReached);
                Assert.Equal(1, refused.AppliedVersion);
                Assert.Contains(log2, l => l.Contains("plus) autorisé", StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public async Task Certificat_inattendu_ou_cle_refusee_bloquent_l_enrolement()
    {
        (ServerModeFixture server, HttpClient admin, string key) = await Start();
        await using (server)
        using (admin)
        {
            string state = StateDirectory();
            new AgentCredentials { EnrollmentKey = key }.Save(state);
            using (var wrongPin = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, new string('A', 64), null))
            {
                Assert.Equal(EnrollmentOutcome.CertificateMismatch, wrongPin.Enroll());
            }

            // Sans empreinte : certificat auto-signé refusé (validation Windows/Linux habituelle).
            using (var noPin = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, null, null))
            {
                Assert.Equal(EnrollmentOutcome.Unreachable, noPin.Enroll());
            }

            Assert.Equal(key, AgentCredentials.Load(state).EnrollmentKey);
            new AgentCredentials { EnrollmentKey = "MAUV-AISE-CLE0" }.Save(state);
            using (var badKey = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, server.Pin, null))
            {
                Assert.Equal(EnrollmentOutcome.KeyRefused, badKey.Enroll());
            }

            new AgentCredentials { EnrollmentKey = key }.Save(state);
            using (var good = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, server.Pin, null))
            {
                Assert.Equal(EnrollmentOutcome.Enrolled, good.Enroll());
                Assert.Equal(EnrollmentOutcome.NotNeeded, good.Enroll());
            }

            JsonNode journal = JsonNode.Parse(await admin.GetStringAsync("/api/security/journal"))!;
            Assert.Contains(journal.AsArray(), e => e!["kind"]!.GetValue<string>() == "poste-enrole");
            Assert.Contains(journal.AsArray(), e => e!["kind"]!.GetValue<string>() == "enrolement-refuse");
        }
    }

    [Fact]
    public void Empreinte_normalisee()
    {
        string hex = string.Concat(Enumerable.Repeat("ab", 32));
        Assert.Equal(hex.ToUpperInvariant(), AgentCredentials.NormalizePin(string.Join(':', Enumerable.Repeat("AB", 32))));
        Assert.Equal(hex.ToUpperInvariant(), AgentCredentials.NormalizePin(hex));
        Assert.Null(AgentCredentials.NormalizePin("AB:CD"));
        Assert.Null(AgentCredentials.NormalizePin(new string('Z', 64)));
        Assert.Null(AgentCredentials.NormalizePin(null));
    }
}
