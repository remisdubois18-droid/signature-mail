using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using SigMgr.Agent;
using SigMgr.Server.Workspace;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// Gestion des postes (parc) : compte rendu enrichi de l'agent, alertes, mode strict par groupe, historique, retrait.
/// Vrai serveur et vrai agent (<see cref="AgentRunner"/>) ; seul Outlook est simulé.
/// </summary>
public sealed class AgentFleetTests
{
    private sealed class FakeOutlook : IOutlookHost
    {
        public Dictionary<string, string> Settings { get; } = new(StringComparer.Ordinal);

        public List<string> Accounts { get; } = [];

        public string? OfficeVersion { get; set; } = "16.0";

        public string SignaturesDirectory { get; } = Path.Combine(Path.GetTempPath(), "sigmgr-outlook-" + Guid.NewGuid().ToString("N"), "Signatures");

        public IReadOnlyList<string> AccountAddresses() => Accounts;

        public string? GetMailSetting(string name) => Settings.GetValueOrDefault(name);

        public void SetMailSetting(string name, string value) => Settings[name] = value;

        public void DeleteMailSetting(string name) => Settings.Remove(name);
    }

    private static string StateDirectory() => Path.Combine(Path.GetTempPath(), "sigmgr-agent-" + Guid.NewGuid().ToString("N"));

    private static async Task<ServerFixture> StartAsync()
    {
        var server = new ServerFixture();
        await server.InitializeAsync();
        return server;
    }

    private static WorkspaceStore Store(ServerFixture server) => server.App.Services.GetRequiredService<WorkspaceStore>();

    private static async Task Publish(ServerFixture server)
    {
        using HttpClient client = server.Client();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);
    }

    private static async Task<JsonNode> Agents(ServerFixture server)
    {
        using HttpClient client = server.Client();
        return JsonNode.Parse(await client.GetStringAsync("/api/agents"))!;
    }

    [Fact]
    public async Task Compte_rendu_enrichi_version_mode_strict_et_controle_a_l_envoi()
    {
        await using ServerFixture server = await StartAsync();
        using HttpClient client = server.Client();
        await Publish(server);
        var outlook = new FakeOutlook { Accounts = { "alice.martin@exemple.fr" } };
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        string state = StateDirectory();
        var probes = new List<bool>();
        var runner = new AgentRunner(outlook, http, state, _ => { })
        {
            SendCheckProbe = enabled =>
            {
                probes.Add(enabled);
                return enabled ? new AgentSendCheck(AgentSendCheckState.Active, "Outlook rejoint") : new AgentSendCheck(AgentSendCheckState.Inactive, "arrêté");
            },
        };

        // Sans mode strict : contrôle non demandé (raison en clair), version de l'agent transmise.
        runner.RunCycle();
        JsonNode agent = (await Agents(server))["agents"]![0]!;
        Assert.Equal(AgentVersionInfo.Current, agent["agentVersion"]!.GetValue<string>());
        Assert.Matches(@"^\d+\.\d+\.\d+", AgentVersionInfo.Current);
        Assert.False(agent["strictMode"]!.GetValue<bool>());
        Assert.Equal("Inactive", agent["sendCheck"]!["state"]!.GetValue<string>());
        Assert.Equal("mode strict non demandé", agent["sendCheck"]!["detail"]!.GetValue<string>());
        Assert.Equal("ok", agent["health"]!.GetValue<string>());
        Assert.Equal("réglage par défaut", agent["strictReason"]!.GetValue<string>());
        Assert.Equal(["alice.martin@exemple.fr"], agent["persons"]!.AsArray().Select(p => p!.GetValue<string>()));

        // Mode strict : le contrôle est demandé à l'hôte, son état part dans le compte rendu.
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/agents/settings", new { hideOtherSignatures = true })).StatusCode);
        runner.RunCycle();
        Assert.Equal([false, true], probes);
        agent = (await Agents(server))["agents"]![0]!;
        Assert.True(agent["strictMode"]!.GetValue<bool>());
        Assert.True(agent["strictExpected"]!.GetValue<bool>());
        Assert.Equal("Active", agent["sendCheck"]!["state"]!.GetValue<string>());
        JsonNode summary = (await Agents(server))["summary"]!;
        Assert.Equal(1, summary["sendCheckActive"]!.GetValue<int>());
        Assert.Equal(1, summary["strict"]!.GetValue<int>());

        // Contrôle impossible (Outlook refuse) alors que le mode strict est attendu : alerte grave sur le poste.
        runner.SendCheckProbe = _ => new AgentSendCheck(AgentSendCheckState.Unavailable, "Outlook refuse la connexion de l'agent");
        runner.RunCycle();
        agent = (await Agents(server))["agents"]![0]!;
        Assert.Equal("error", agent["health"]!.GetValue<string>());
        JsonNode alert = agent["alerts"]!.AsArray().Single(a => a!["kind"]!.GetValue<string>() == "SendCheck")!;
        Assert.Contains("Outlook refuse la connexion", alert["message"]!.GetValue<string>(), StringComparison.Ordinal);

        // Hôte sans contrôle à l'envoi (tests, ancien hôte) : état inconnu, pas d'alerte inventée.
        runner.SendCheckProbe = null;
        runner.RunCycle();
        agent = (await Agents(server))["agents"]![0]!;
        Assert.Null(agent["sendCheck"]);
        Assert.Equal("ok", agent["health"]!.GetValue<string>());
    }

    [Fact]
    public async Task Mode_strict_par_groupe_calcule_pour_chaque_poste_et_envoye_a_l_agent()
    {
        await using ServerFixture server = await StartAsync();
        using HttpClient client = server.Client();
        await Publish(server);
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        var direction = new FakeOutlook { Accounts = { "chloe.dubois@exemple.fr" } };
        var ventes = new FakeOutlook { Accounts = { "bruno.leroy@exemple.fr" } };
        var perso = new FakeOutlook { Accounts = { "moi@perso.example" } };
        string directionState = StateDirectory();
        string ventesState = StateDirectory();
        string persoState = StateDirectory();
        var runners = new[]
        {
            new AgentRunner(direction, http, directionState, _ => { }),
            new AgentRunner(ventes, http, ventesState, _ => { }),
            new AgentRunner(perso, http, persoState, _ => { }),
        };

        // Défaut : non ; groupe « Direction » : imposé.
        HttpResponseMessage put = await client.PutAsJsonAsync("/api/agents/settings", new { hideOtherSignatures = false, groups = new[] { new { group = "Direction", strict = true } } });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        foreach (AgentRunner runner in runners)
        {
            runner.RunCycle();
        }

        Assert.True(AgentState.Load(directionState).HideOtherSignatures);
        Assert.False(AgentState.Load(ventesState).HideOtherSignatures);
        Assert.False(AgentState.Load(persoState).HideOtherSignatures);
        JsonNode chloe = (await Agents(server))["agents"]!.AsArray().Single(a => a!["accounts"]![0]!.GetValue<string>() == "chloe.dubois@exemple.fr")!;
        Assert.Equal("groupe « Direction »", chloe["strictReason"]!.GetValue<string>());

        // Défaut : oui ; groupe « Ventes » : non imposé (exception) ; un compte associé suit les groupes de la personne choisie.
        put = await client.PutAsJsonAsync("/api/agents/settings", new { hideOtherSignatures = true, groups = new[] { new { group = "ventes", strict = false } } });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/agents/mappings", new { account = "moi@perso.example", address = "david.nguyen@exemple.fr" })).StatusCode);
        foreach (AgentRunner runner in runners)
        {
            runner.RunCycle();
        }

        Assert.True(AgentState.Load(directionState).HideOtherSignatures);
        Assert.False(AgentState.Load(ventesState).HideOtherSignatures);
        Assert.False(AgentState.Load(persoState).HideOtherSignatures);

        // Conflit entre groupes d'un même poste : le plus sûr l'emporte (imposé).
        perso.Accounts.Add("chloe.dubois@exemple.fr");
        put = await client.PutAsJsonAsync("/api/agents/settings", new { groups = new[] { new { group = "Ventes", strict = false }, new { group = "Siège", strict = true } } });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        runners[2].RunCycle();
        Assert.True(AgentState.Load(persoState).HideOtherSignatures);

        // Les champs non fournis restent tels quels (ancienne console, case « mode strict » seule).
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/agents/settings", new { hideOtherSignatures = false })).StatusCode);
        JsonNode settings = (await Agents(server))["settings"]!;
        Assert.Equal(2, settings["groups"]!.AsArray().Count);
        Assert.Equal(24, settings["staleHours"]!.GetValue<int>());
    }

    [Fact]
    public async Task Reglages_invalides_refuses()
    {
        await using ServerFixture server = await StartAsync();
        using HttpClient client = server.Client();
        foreach (object bad in new object[]
        {
            new { staleHours = 0 },
            new { staleHours = 721 },
            new { groups = new[] { new { group = " ", strict = true } } },
            new { groups = new[] { new { group = "Direction", strict = true }, new { group = "direction", strict = false } } },
            new { groups = Enumerable.Range(0, 201).Select(i => new { group = "G" + i, strict = true }).ToArray() },
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/agents/settings", bad)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/agents/settings", new { staleHours = 72 })).StatusCode);
        Assert.Equal(72, (await Agents(server))["settings"]!["staleHours"]!.GetValue<int>());

        // Sans en-tête anti-CSRF : refusé.
        using HttpClient bare = server.Client(withCsrfHeader: false);
        Assert.NotEqual(HttpStatusCode.OK, (await bare.PutAsJsonAsync("/api/agents/settings", new { staleHours = 5 })).StatusCode);
    }

    [Fact]
    public async Task Alertes_poste_non_vu_version_en_retard_compte_inconnu_outlook_absent()
    {
        await using ServerFixture server = await StartAsync();
        using HttpClient client = server.Client();
        WorkspaceStore store = Store(server);
        await Publish(server);
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        var alice = new FakeOutlook { Accounts = { "alice.martin@exemple.fr" } };
        string aliceState = StateDirectory();
        new AgentRunner(alice, http, aliceState, _ => { }).RunCycle();
        var stranger = new FakeOutlook { Accounts = { "inconnu@perso.example" } };
        string strangerState = StateDirectory();
        new AgentRunner(stranger, http, strangerState, _ => { }).RunCycle();
        var noOutlook = new FakeOutlook { OfficeVersion = null };
        string noOutlookState = StateDirectory();
        new AgentRunner(noOutlook, http, noOutlookState, _ => { }).RunCycle();

        DateTimeOffset now = DateTimeOffset.UtcNow;
        Dictionary<string, AgentRecord> views = store.GetAgentViews(now).ToDictionary(a => a.AgentId);
        AgentRecord aliceView = views[AgentState.Load(aliceState).AgentId];
        Assert.Equal("ok", aliceView.Health);
        Assert.Empty(aliceView.Alerts!);
        AgentAlert unknown = Assert.Single(views[AgentState.Load(strangerState).AgentId].Alerts!);
        Assert.Equal(AgentAlertKind.UnknownAccount, unknown.Kind);
        Assert.Contains("inconnu@perso.example", unknown.Message, StringComparison.Ordinal);
        Assert.Equal(AgentAlertKind.NoOutlook, Assert.Single(views[AgentState.Load(noOutlookState).AgentId].Alerts!).Kind);

        // Nouvelle publication : pas d'alerte pendant le délai laissé aux postes, puis « version en retard ».
        await Publish(server);
        Assert.DoesNotContain(store.GetAgentViews(now).Single(a => a.AgentId == aliceView.AgentId).Alerts!, a => a.Kind == AgentAlertKind.Outdated);
        AgentRecord late = store.GetAgentViews(now + WorkspaceStore.OutdatedGrace + TimeSpan.FromMinutes(1)).Single(a => a.AgentId == aliceView.AgentId);
        AgentAlert outdated = Assert.Single(late.Alerts!);
        Assert.Equal(AgentAlertKind.Outdated, outdated.Kind);
        Assert.Contains("Version 1 appliquée alors que la version 2 est publiée", outdated.Message, StringComparison.Ordinal);

        // Poste silencieux au-delà du délai réglé (24 h par défaut, puis 72 h) : alerte grave, sans doublon « en retard ».
        AgentRecord silent = store.GetAgentViews(now + TimeSpan.FromHours(25)).Single(a => a.AgentId == aliceView.AgentId);
        Assert.Equal("error", silent.Health);
        AgentAlert stale = Assert.Single(silent.Alerts!);
        Assert.Equal(AgentAlertKind.Stale, stale.Kind);
        Assert.Contains("Pas de nouvelles depuis 25 h", stale.Message, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/agents/settings", new { staleHours = 72 })).StatusCode);
        Assert.DoesNotContain(store.GetAgentViews(now + TimeSpan.FromHours(25)).Single(a => a.AgentId == aliceView.AgentId).Alerts!, a => a.Kind == AgentAlertKind.Stale);
        Assert.Contains("3 jours", store.GetAgentViews(now + TimeSpan.FromHours(80)).Single(a => a.AgentId == aliceView.AgentId).Alerts![0].Message, StringComparison.Ordinal);

        // Résumé du parc pour l'en-tête de l'écran (et le tableau de bord).
        JsonNode summary = (await Agents(server))["summary"]!;
        Assert.Equal(3, summary["total"]!.GetValue<int>());
        Assert.Equal(2, summary["withAlerts"]!.GetValue<int>());
        Assert.Equal(1, summary["byKind"]!["UnknownAccount"]!.GetValue<int>());
    }

    [Fact]
    public async Task Fiche_du_poste_historique_regroupe_et_retrait_de_la_liste()
    {
        await using ServerFixture server = await StartAsync();
        using HttpClient client = server.Client();
        await Publish(server);
        var outlook = new FakeOutlook { Accounts = { "alice.martin@exemple.fr" } };
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        string state = StateDirectory();
        var runner = new AgentRunner(outlook, http, state, _ => { });
        runner.RunCycle();
        runner.RunCycle();
        runner.RunCycle();
        string id = AgentState.Load(state).AgentId;

        // Comptes rendus identiques : une seule ligne, avec le nombre de passages.
        JsonNode detail = JsonNode.Parse(await client.GetStringAsync("/api/agents/" + id))!;
        JsonNode entry = Assert.Single(detail["history"]!.AsArray())!;
        Assert.Equal(3, entry["count"]!.GetValue<int>());
        Assert.Equal(1, entry["appliedVersion"]!.GetValue<long>());
        Assert.Equal("1 signature installée", entry["summary"]!.GetValue<string>());

        // Un changement crée une nouvelle ligne ; la liste du parc n'envoie pas l'historique (allégée).
        await Publish(server);
        runner.RunCycle();
        detail = JsonNode.Parse(await client.GetStringAsync("/api/agents/" + id))!;
        Assert.Equal([2L, 1L], detail["history"]!.AsArray().Select(e => e!["appliedVersion"]!.GetValue<long>()));
        Assert.Empty((await Agents(server))["agents"]![0]!["history"]!.AsArray());

        // Au plus 10 lignes.
        for (int i = 0; i < 12; i++)
        {
            outlook.Accounts.Add("compte" + i + "@perso.example");
            runner.RunCycle();
        }

        Assert.Equal(10, JsonNode.Parse(await client.GetStringAsync("/api/agents/" + id))!["history"]!.AsArray().Count);

        // Identifiant invalide ou inconnu : 404 ; retrait : le poste disparaît, puis revient à son prochain contact.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/agents/..%2Fworkspace")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/agents/" + new string('0', 32))).StatusCode);
        using HttpClient bare = server.Client(withCsrfHeader: false);
        Assert.NotEqual(HttpStatusCode.OK, (await bare.DeleteAsync("/api/agents/" + id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync("/api/agents/" + id)).StatusCode);
        Assert.Empty((await Agents(server))["agents"]!.AsArray());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/agents/" + id)).StatusCode);
        runner.RunCycle();
        Assert.Single((await Agents(server))["agents"]!.AsArray());
    }

    [Fact]
    public async Task Erreur_d_installation_signalee_a_la_console_puis_resolue()
    {
        await using ServerFixture server = await StartAsync();
        await Publish(server);
        var outlook = new FakeOutlook { Accounts = { "alice.martin@exemple.fr" } };
        // Dossier des signatures inutilisable (un fichier porte son nom) : l'installation échoue.
        Directory.CreateDirectory(Path.GetDirectoryName(outlook.SignaturesDirectory)!);
        File.WriteAllText(outlook.SignaturesDirectory, "pas un dossier");
        var log = new List<string>();
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        var runner = new AgentRunner(outlook, http, StateDirectory(), log.Add);

        CycleReport failed = runner.RunCycle();
        Assert.Equal(AgentAccountState.Error, Assert.Single(failed.Accounts).Status);
        Assert.Contains(log, l => l.StartsWith("Erreur pendant l'installation", StringComparison.Ordinal));
        JsonNode agent = (await Agents(server))["agents"]![0]!;
        Assert.Equal("error", agent["health"]!.GetValue<string>());
        Assert.Contains("installation impossible", agent["alerts"]![0]!["message"]!.GetValue<string>(), StringComparison.Ordinal);

        // Problème réglé sur le PC : la signature s'installe au passage suivant, l'alerte disparaît.
        File.Delete(outlook.SignaturesDirectory);
        Assert.Equal(AgentAccountState.Installed, Assert.Single(runner.RunCycle().Accounts).Status);
        Assert.Equal("ok", (await Agents(server))["agents"]![0]!["health"]!.GetValue<string>());
    }

    [Fact]
    public async Task Agent_ancien_sans_les_nouveaux_champs_toujours_accepte()
    {
        await using ServerFixture server = await StartAsync();
        using HttpClient client = server.Client();
        string id = new('b', 32);
        HttpResponseMessage checkin = await client.PostAsync("/api/agent/checkin", new StringContent(
            "{\"agentId\":\"" + id + "\",\"machine\":\"PC-ANCIEN\",\"user\":\"u\",\"officeVersion\":\"16.0\",\"accounts\":[\"alice.martin@exemple.fr\"],\"activeVersion\":0}",
            Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, checkin.StatusCode);
        JsonNode config = JsonNode.Parse(await checkin.Content.ReadAsStringAsync())!;
        Assert.False(config["hideOtherSignatures"]!.GetValue<bool>());
        HttpResponseMessage report = await client.PostAsync("/api/agent/report", new StringContent(
            "{\"agentId\":\"" + id + "\",\"appliedVersion\":0,\"accounts\":[{\"account\":\"alice.martin@exemple.fr\",\"status\":\"Bizarre\",\"detail\":\"x\"}],\"corrections\":-4,\"message\":\"m\"}",
            Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, report.StatusCode);
        JsonNode agent = (await Agents(server))["agents"]![0]!;
        Assert.Null(agent["agentVersion"]);
        Assert.Null(agent["sendCheck"]);
        Assert.Null(agent["strictMode"]);
        Assert.Equal(0, agent["corrections"]!.GetValue<int>());
        // État inconnu ramené à « erreur » (jamais de valeur libre affichée comme un état).
        Assert.Equal("Error", agent["statuses"]![0]!["status"]!.GetValue<string>());
        Assert.Contains(agent["alerts"]!.AsArray(), a => a!["kind"]!.GetValue<string>() == "Error");

        // État de contrôle à l'envoi inconnu : ignoré ; version trop longue : coupée.
        report = await client.PostAsJsonAsync("/api/agent/report", new
        {
            agentId = id, appliedVersion = 0, accounts = Array.Empty<object>(), corrections = 0, message = "",
            agentVersion = new string('9', 100), strictMode = true, sendCheck = new { state = "<script>", detail = "x" },
        });
        Assert.Equal(HttpStatusCode.OK, report.StatusCode);
        agent = (await Agents(server))["agents"]![0]!;
        Assert.Null(agent["sendCheck"]);
        Assert.Equal(40, agent["agentVersion"]!.GetValue<string>().Length);
    }

    [Fact]
    public async Task Postes_gardes_en_memoire_et_relus_apres_redemarrage()
    {
        string workspace;
        string id;
        {
            await using ServerFixture server = await StartAsync();
            workspace = server.Workspace;
            await Publish(server);
            var outlook = new FakeOutlook { Accounts = { "alice.martin@exemple.fr" } };
            using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
            string state = StateDirectory();
            new AgentRunner(outlook, http, state, _ => { }).RunCycle();
            id = AgentState.Load(state).AgentId;

            // Le changement d'état est écrit tout de suite (une coupure ne le perd pas).
            using var copy = new WorkspaceStore(CopyOf(workspace));
            AgentRecord saved = Assert.Single(copy.GetAgents());
            Assert.Equal(id, saved.AgentId);
            Assert.Equal(1, saved.AppliedVersion);
            Assert.Null(saved.Alerts); // champs calculés jamais enregistrés
        }

        Assert.False(Directory.Exists(workspace));
    }

    private static string CopyOf(string workspace)
    {
        string target = Path.Combine(Path.GetTempPath(), "sigmgr-copy-" + Guid.NewGuid().ToString("N"));
        foreach (string file in Directory.GetFiles(workspace, "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(target, Path.GetRelativePath(workspace, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }

        return target;
    }
}
