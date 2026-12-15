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
    public async Task La_cle_seule_ne_permet_pas_de_prendre_la_place_d_un_poste_enrole()
    {
        (ServerModeFixture server, HttpClient admin, string key) = await Start();
        await using (server)
        using (admin)
        using (HttpClient raw = server.Browser())
        {
            raw.DefaultRequestHeaders.Add("X-SigMgr-Csrf", "1");
            string agentId = new string('d', 32);
            HttpResponseMessage first = await raw.PostAsJsonAsync("/api/agent/enroll", new { agentId, machine = "PC-1", user = "alice", key });
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            string secret = JsonNode.Parse(await first.Content.ReadAsStringAsync())!["secret"]!.GetValue<string>();

            // Même identifiant, bonne clé, sans le secret actuel ou avec un faux : refus, le poste en place garde son secret.
            HttpResponseMessage noSecret = await raw.PostAsJsonAsync("/api/agent/enroll", new { agentId, machine = "PIRATE", user = "x", key });
            Assert.Equal(HttpStatusCode.Conflict, noSecret.StatusCode);
            HttpResponseMessage wrongSecret = await raw.PostAsJsonAsync("/api/agent/enroll", new { agentId, machine = "PIRATE", user = "x", key, previousSecret = "faux-secret" });
            Assert.Equal(HttpStatusCode.Conflict, wrongSecret.StatusCode);
            using (var check = new HttpRequestMessage(HttpMethod.Get, "/api/agent/bootstrap"))
            {
                check.Headers.Add("Authorization", "Bearer " + agentId + "." + secret);
                Assert.Equal(HttpStatusCode.OK, (await raw.SendAsync(check)).StatusCode);
            }

            // Réinstallation légitime (secret actuel présenté) : acceptée, même secret (pas de rotation).
            HttpResponseMessage again = await raw.PostAsJsonAsync("/api/agent/enroll", new { agentId, machine = "PC-1", user = "alice", key, previousSecret = secret });
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            Assert.Equal(secret, JsonNode.Parse(await again.Content.ReadAsStringAsync())!["secret"]!.GetValue<string>());

            // Poste retiré par un administrateur : l'enrôlement redevient libre.
            Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync("/api/agents/" + agentId)).StatusCode);
            HttpResponseMessage fresh = await raw.PostAsJsonAsync("/api/agent/enroll", new { agentId, machine = "PC-1", user = "alice", key });
            Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
            Assert.NotEqual(secret, JsonNode.Parse(await fresh.Content.ReadAsStringAsync())!["secret"]!.GetValue<string>());

            JsonNode journal = JsonNode.Parse(await admin.GetStringAsync("/api/security/journal"))!;
            Assert.Contains(journal.AsArray(), e => e!["kind"]!.GetValue<string>() == "enrolement-refuse"
                && e["detail"]?.GetValue<string>()?.Contains("déjà enrôlé", StringComparison.Ordinal) == true);
        }
    }

    [Fact]
    public async Task Agent_reinstalle_garde_son_secret_ou_prend_une_nouvelle_identite()
    {
        (ServerModeFixture server, HttpClient admin, string key) = await Start();
        await using (server)
        using (admin)
        {
            string state = StateDirectory();
            new AgentCredentials { EnrollmentKey = key }.Save(state);
            using (var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, server.Pin, null))
            {
                Assert.Equal(EnrollmentOutcome.Enrolled, http.Enroll());
            }

            string secret = AgentCredentials.Load(state).Secret!;

            // Réinstallation (script d'ouverture de session) : clé en attente, secret actuel conservé et présenté.
            new AgentCredentials { EnrollmentKey = key, Secret = secret }.Save(state);
            using (var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, server.Pin, null))
            {
                Assert.Equal(EnrollmentOutcome.Enrolled, http.Enroll());
            }

            Assert.Equal(secret, AgentCredentials.Load(state).Secret);

            // Secret perdu ou illisible (mot de passe Windows réinitialisé, profil restauré) mais identifiant gardé : la console
            // refuse de réenregistrer cet identifiant ; le poste prend une nouvelle identité et s'enregistre seul.
            string oldId = AgentState.Load(state).AgentId;
            new AgentCredentials { EnrollmentKey = key }.Save(state);
            var log = new List<string>();
            using (var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, server.Pin, log.Add))
            {
                Assert.Equal(EnrollmentOutcome.Enrolled, http.Enroll());
                Assert.True(new AgentRunner(new FakeOutlook(), http, state, log.Add).RunCycle().ConsoleReached, string.Join(Environment.NewLine, log));
            }

            string newId = AgentState.Load(state).AgentId;
            Assert.NotEqual(oldId, newId);
            Assert.Contains(log, l => l.Contains("autre identité", StringComparison.Ordinal));
            AgentCredentials renewed = AgentCredentials.Load(state);
            Assert.Null(renewed.EnrollmentKey);
            Assert.NotEqual(secret, renewed.Secret);

            // L'ancien poste garde son secret : personne n'a pris sa place.
            using (HttpClient raw = server.Browser())
            {
                raw.DefaultRequestHeaders.Add("X-SigMgr-Csrf", "1");
                raw.DefaultRequestHeaders.Add("Authorization", "Bearer " + oldId + "." + secret);
                Assert.Equal(HttpStatusCode.OK, (await raw.GetAsync("/api/agent/bootstrap")).StatusCode);
            }
        }
    }

    [Fact]
    public async Task Cle_d_enrolement_limitee_dans_le_temps()
    {
        (ServerModeFixture server, HttpClient admin, string key) = await Start();
        await using (server)
        using (admin)
        {
            // Clé par défaut : valable 14 jours, affichée avec sa date limite.
            JsonNode security = JsonNode.Parse(await admin.GetStringAsync("/api/security"))!;
            DateTimeOffset expires = security["enrollmentKeyExpiresUtc"]!.GetValue<DateTimeOffset>();
            Assert.InRange(expires - DateTimeOffset.UtcNow, TimeSpan.FromDays(13.9), TimeSpan.FromDays(14));
            Assert.False(security["enrollmentKeyExpired"]!.GetValue<bool>());

            // Durée choisie par l'administrateur, bornée.
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/security/enrollment-key", new { days = 0 })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/security/enrollment-key", new { days = 91 })).StatusCode);
            HttpResponseMessage seven = await admin.PostAsJsonAsync("/api/security/enrollment-key", new { days = 7 });
            Assert.Equal(HttpStatusCode.OK, seven.StatusCode);
            JsonNode created = JsonNode.Parse(await seven.Content.ReadAsStringAsync())!;
            Assert.InRange(created["enrollmentKeyExpiresUtc"]!.GetValue<DateTimeOffset>() - DateTimeOffset.UtcNow, TimeSpan.FromDays(6.9), TimeSpan.FromDays(7));
            key = created["enrollmentKey"]!.GetValue<string>();

            // Un poste s'enregistre pendant la vague.
            string state = StateDirectory();
            new AgentCredentials { EnrollmentKey = key }.Save(state);
            using (var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, server.Pin, null))
            {
                Assert.Equal(EnrollmentOutcome.Enrolled, http.Enroll());
            }

            string secret = AgentCredentials.Load(state).Secret!;

            // Vague terminée (clé expirée, écrite comme le ferait le temps qui passe).
            string keyFile = Path.Combine(server.Server.Layout.DataDirectory, "securite", "cle-enrolement.protegee");
            Security.SecretProtector.Write(keyFile, System.Text.Encoding.UTF8.GetBytes(
                "{\"key\":\"" + key + "\",\"expiresAtUtc\":\"" + DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O") + "\"}"));
            Assert.True(JsonNode.Parse(await admin.GetStringAsync("/api/security"))!["enrollmentKeyExpired"]!.GetValue<bool>());

            // Nouveau poste : refusé, sans blocage de l'adresse (ce n'est pas une devinette).
            using (HttpClient raw = server.Browser())
            {
                raw.DefaultRequestHeaders.Add("X-SigMgr-Csrf", "1");
                for (int i = 0; i < 25; i++)
                {
                    HttpResponseMessage late = await raw.PostAsJsonAsync("/api/agent/enroll", new { agentId = new string('e', 32), machine = "PC-2", user = "bob", key });
                    Assert.Equal(HttpStatusCode.Forbidden, late.StatusCode);
                    Assert.Contains("expirée", await late.Content.ReadAsStringAsync(), StringComparison.Ordinal);
                }
            }

            // Poste déjà enregistré dont le script d'ouverture de session garde l'ancienne clé : son secret suffit,
            // la clé expirée n'est même pas examinée (réinstallation du programme sans nouvelle vague).
            new AgentCredentials { EnrollmentKey = key, Secret = secret }.Save(state);
            using (var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, server.Pin, null))
            {
                Assert.Equal(EnrollmentOutcome.Enrolled, http.Enroll());
                Assert.True(new AgentRunner(new FakeOutlook(), http, state, _ => { }).RunCycle().ConsoleReached);
            }

            Assert.Null(AgentCredentials.Load(state).EnrollmentKey);
            Assert.Equal(secret, AgentCredentials.Load(state).Secret);

            // Secret faux et clé expirée : refusé côté console ; le poste garde ce qu'il a sans boucler.
            new AgentCredentials { EnrollmentKey = key, Secret = "faux" + secret[4..] }.Save(state);
            using (var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, server.Pin, null))
            {
                Assert.Equal(EnrollmentOutcome.NotNeeded, http.Enroll());
            }

            Assert.Null(AgentCredentials.Load(state).EnrollmentKey);

            // Clé d'une version précédente (sans date limite) : gardée, mais limitée à 14 jours à partir de la mise à jour.
            Security.SecretProtector.Write(keyFile, System.Text.Encoding.UTF8.GetBytes("ANCI-ENNE-CLE0"));
            security = JsonNode.Parse(await admin.GetStringAsync("/api/security"))!;
            Assert.InRange(security["enrollmentKeyExpiresUtc"]!.GetValue<DateTimeOffset>() - DateTimeOffset.UtcNow, TimeSpan.FromDays(13.9), TimeSpan.FromDays(14));
            Assert.False(security["enrollmentKeyExpired"]!.GetValue<bool>());
            Assert.Equal("ANCI-ENNE-CLE0", security["enrollmentKey"]!.GetValue<string>());
            security = JsonNode.Parse(await admin.GetStringAsync("/api/security"))!;
            Assert.Equal("ANCI-ENNE-CLE0", security["enrollmentKey"]!.GetValue<string>());

            JsonNode journal = JsonNode.Parse(await admin.GetStringAsync("/api/security/journal"))!;
            Assert.Contains(journal.AsArray(), e => e!["detail"]?.GetValue<string>() == "clé d'enrôlement expirée");
            Assert.Contains(journal.AsArray(), e => e!["detail"]?.GetValue<string>()?.Contains("valable 7 jour", StringComparison.Ordinal) == true);
        }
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
    public async Task Chaque_poste_ne_recoit_que_les_signatures_de_ses_comptes()
    {
        (ServerModeFixture server, HttpClient admin, string key) = await Start();
        await using (server)
        using (admin)
        {
            var outlook = new FakeOutlook { Accounts = { "alice.martin@exemple.fr" } };
            string state = StateDirectory();
            new AgentCredentials { EnrollmentKey = key }.Save(state);
            var log = new List<string>();
            using (var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, server.Pin, log.Add))
            {
                var runner = new AgentRunner(outlook, http, state, log.Add);
                Assert.True(runner.RunCycle().ConsoleReached, string.Join(Environment.NewLine, log));
                Assert.Equal(1, runner.RunCycle().AppliedVersion);
                Assert.Equal(AgentAccountState.Installed, Assert.Single(runner.RunCycle().Accounts).Status);
            }

            string agentId = AgentState.Load(state).AgentId;
            string secret = AgentCredentials.Load(state).Secret!;
            using HttpClient agent = server.Browser();
            agent.DefaultRequestHeaders.Add("Authorization", "Bearer " + agentId + "." + secret);

            // Paquet de ce poste : Alice et la boîte partagée, jamais les collègues (téléphones, fonctions).
            List<string> addresses = await PackageAddresses(agent, 1);
            Assert.Contains("alice.martin@exemple.fr", addresses);
            Assert.Contains("contact@exemple.fr", addresses);
            Assert.DoesNotContain("bruno.leroy@exemple.fr", addresses);
            Assert.DoesNotContain("emma.petit@exemple.fr", addresses);

            // Le paquet installé sur le poste est bien celui-là (pas la publication complète).
            string installed = Directory.GetDirectories(Path.Combine(state, "store", "packages")).Single();
            string installedAssignments = await File.ReadAllTextAsync(Path.Combine(installed, "data", "assignments.json"));
            Assert.DoesNotContain("bruno.leroy@exemple.fr", installedAssignments, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(installed, "data", "scope.json")));

            // Compte ajouté dans Outlook : même publication, paquet de ce poste mis à jour au cycle suivant.
            outlook.Accounts.Add("bruno.leroy@exemple.fr");
            var log2 = new List<string>();
            using (var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10), state, server.Pin, log2.Add))
            {
                var runner = new AgentRunner(outlook, http, state, log2.Add);
                runner.RunCycle();
                CycleReport report = runner.RunCycle();
                Assert.Equal(1, report.AppliedVersion);
                Assert.All(report.Accounts, a => Assert.Equal(AgentAccountState.Installed, a.Status));
            }

            Assert.Contains(log2, l => l.Contains("paquet de ce poste mis à jour", StringComparison.Ordinal));
            Assert.Contains("bruno.leroy@exemple.fr", await PackageAddresses(agent, 1));

            // Tout le parc après une publication : téléchargements simultanés, tous complets et identiques.
            List<string>[] parallel = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => PackageAddresses(agent, 1)));
            Assert.All(parallel, p => Assert.Equal(parallel[0], p));

            // Version pas encore publiée : rien.
            Assert.Equal(HttpStatusCode.NotFound, (await agent.GetAsync("/api/agent/packages/2")).StatusCode);

            // La publication complète reste celle de la passerelle (kit téléchargé par un administrateur).
            HttpResponseMessage kit = await admin.GetAsync("/api/publications/1/kit");
            Assert.Equal(HttpStatusCode.OK, kit.StatusCode);
            using var kitZip = new System.IO.Compression.ZipArchive(await kit.Content.ReadAsStreamAsync());
            System.IO.Compression.ZipArchiveEntry full = kitZip.Entries.Single(e => e.FullName.EndsWith("data/assignments.json", StringComparison.Ordinal));
            using (var reader = new StreamReader(full.Open()))
            {
                Assert.Contains("emma.petit@exemple.fr", await reader.ReadToEndAsync(), StringComparison.Ordinal);
            }

            // Un poste ne peut pas obtenir ce kit.
            Assert.Equal(HttpStatusCode.Unauthorized, (await agent.GetAsync("/api/publications/1/kit")).StatusCode);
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
