using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using SigMgr.Agent;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// Console réinstallée ou données effacées (nouvelle clé de signature, publications qui recommencent au n° 1) : en mode
/// poste, l'agent reconnaît la console de ce PC et applique ses publications ; une console partagée qui change de clé est
/// refusée et signalée. Le contrôle à l'envoi n'arrête jamais l'agent.
/// </summary>
public sealed class ConsoleResetTests
{
    private const string Account = "alice.martin@exemple.fr";

    private sealed class FakeOutlook : IOutlookHost
    {
        public Dictionary<string, string> Settings { get; } = new(StringComparer.Ordinal);

        public string? OfficeVersion { get; set; } = "16.0";

        public string SignaturesDirectory { get; } = Path.Combine(Path.GetTempPath(), "sigmgr-outlook-" + Guid.NewGuid().ToString("N"), "Signatures");

        public IReadOnlyList<string> AccountAddresses() => [Account];

        public string? GetMailSetting(string name) => Settings.GetValueOrDefault(name);

        public void SetMailSetting(string name, string value) => Settings[name] = value;

        public void DeleteMailSetting(string name) => Settings.Remove(name);

        public string Html() => File.ReadAllText(Path.Combine(SignaturesDirectory, SignatureInstaller.BaseName + ".htm"));
    }

    /// <summary>Même adresse pour l'agent, console remplacée derrière (comme une console relancée sur le même port).</summary>
    private sealed class SwitchableServer(IAgentServer target) : IAgentServer
    {
        public IAgentServer Target { get; set; } = target;

        /// <summary>Simule une console plus ancienne, qui n'envoie pas son identifiant d'installation.</summary>
        public bool HideInstallationId { get; set; }

        public AgentBootstrap Bootstrap() => Target.Bootstrap();

        public AgentConfiguration CheckIn(AgentCheckIn checkIn)
        {
            AgentConfiguration config = Target.CheckIn(checkIn);
            return HideInstallationId ? config with { InstallationId = null } : config;
        }

        public byte[] DownloadPackage(long version) => Target.DownloadPackage(version);

        public void Report(AgentReport report) => Target.Report(report);
    }

    private sealed class Scenario : IAsyncDisposable
    {
        public ServerFixture First { get; } = new();

        public ServerFixture Second { get; } = new();

        public FakeOutlook Outlook { get; } = new();

        public string State { get; } = Path.Combine(Path.GetTempPath(), "sigmgr-agent-" + Guid.NewGuid().ToString("N"));

        public string LocalAppData { get; } = Path.Combine(Path.GetTempPath(), "sigmgr-profil-" + Guid.NewGuid().ToString("N"));

        public List<string> Log { get; } = [];

        public SwitchableServer Server { get; private set; } = null!;

        public AgentRunner Runner { get; private set; } = null!;

        private readonly List<IDisposable> clients = [];

        public async Task StartAsync(bool trustLocal)
        {
            await First.InitializeAsync();
            await Second.InitializeAsync();
            Server = new SwitchableServer(Agent(First));
            Runner = new AgentRunner(Outlook, Server, State, Log.Add)
            {
                TrustNewConsole = trustLocal ? bootstrap => AgentLayout.IsLocalConsole(bootstrap, LocalAppData) : null,
            };
        }

        public HttpAgentServer Agent(ServerFixture fixture)
        {
            var http = new HttpAgentServer(fixture.BaseAddress, TimeSpan.FromSeconds(10));
            clients.Add(http);
            return http;
        }

        /// <summary>Ce que fait la console en mode poste au démarrage : noter son identité dans le profil de l'utilisateur.</summary>
        public async Task NoteLocalIdentityAsync(ServerFixture fixture)
        {
            using HttpClient client = fixture.Client();
            string path = AgentLayout.LocalConsoleIdentityPath(LocalAppData);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, await client.GetStringAsync("/api/agent/bootstrap"));
        }

        public async ValueTask DisposeAsync()
        {
            foreach (IDisposable client in clients)
            {
                client.Dispose();
            }

            await First.DisposeAsync();
            await Second.DisposeAsync();
            foreach (string folder in new[] { State, LocalAppData, Path.GetDirectoryName(Outlook.SignaturesDirectory)! })
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                }
                catch (DirectoryNotFoundException)
                {
                    // rien à nettoyer
                }
            }
        }
    }

    /// <summary>Ajoute un texte repère à la signature « classique » puis publie (nouvelle version).</summary>
    private static async Task<long> PublishWithMarkerAsync(ServerFixture fixture, string marker)
    {
        using HttpClient client = fixture.Client();
        JsonNode template = JsonNode.Parse(await client.GetStringAsync("/api/templates/classique"))!;
        template["blocks"]!.AsArray().Insert(0, new JsonObject { ["type"] = "text", ["text"] = marker });
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync("/api/templates/classique", new StringContent(template.ToJsonString(), Encoding.UTF8, "application/json"))).StatusCode);
        HttpResponseMessage published = await client.PostAsync("/api/publish", null);
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        return JsonNode.Parse(await published.Content.ReadAsStringAsync())!["version"]!.GetValue<long>();
    }

    [Fact]
    public async Task Console_du_pc_reinstallee_est_reconnue_et_sa_nouvelle_signature_appliquee()
    {
        await using var scenario = new Scenario();
        await scenario.StartAsync(trustLocal: true);
        await scenario.NoteLocalIdentityAsync(scenario.First);
        for (int i = 1; i <= 3; i++)
        {
            await PublishWithMarkerAsync(scenario.First, "ANCIENNE CONSOLE " + i);
        }

        Assert.Equal(3, scenario.Runner.RunCycle().AppliedVersion);
        Assert.Contains("ANCIENNE CONSOLE 3", scenario.Outlook.Html(), StringComparison.Ordinal);

        // Données de la console effacées (guide de démonstration) : nouvelle installation, nouvelle clé, publication n° 1.
        scenario.Server.Target = scenario.Agent(scenario.Second);
        await scenario.NoteLocalIdentityAsync(scenario.Second);
        Assert.Equal(1, await PublishWithMarkerAsync(scenario.Second, "NOUVELLE SIGNATURE SALON"));

        CycleReport report = scenario.Runner.RunCycle();
        Assert.Null(report.Refusal);
        Assert.Equal(1, report.AppliedVersion);
        Assert.Contains("NOUVELLE SIGNATURE SALON", scenario.Outlook.Html(), StringComparison.Ordinal);
        Assert.DoesNotContain("ANCIENNE CONSOLE", scenario.Outlook.Html(), StringComparison.Ordinal);
        Assert.Contains(scenario.Log, l => l.StartsWith("Nouvelle console détectée sur ce PC", StringComparison.Ordinal));

        // Les publications suivantes arrivent normalement.
        await PublishWithMarkerAsync(scenario.Second, "DEUXIEME PUBLICATION");
        Assert.Equal(2, scenario.Runner.RunCycle().AppliedVersion);
        Assert.Contains("DEUXIEME PUBLICATION", scenario.Outlook.Html(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Console_plus_ancienne_sans_identifiant_reconnue_au_refus_du_paquet()
    {
        await using var scenario = new Scenario();
        await scenario.StartAsync(trustLocal: true);
        scenario.Server.HideInstallationId = true;
        await PublishWithMarkerAsync(scenario.First, "ANCIENNE CONSOLE");
        Assert.Equal(1, scenario.Runner.RunCycle().AppliedVersion);

        scenario.Server.Target = scenario.Agent(scenario.Second);
        await scenario.NoteLocalIdentityAsync(scenario.Second);
        await PublishWithMarkerAsync(scenario.Second, "NOUVELLE CONSOLE A");
        await PublishWithMarkerAsync(scenario.Second, "NOUVELLE CONSOLE B");

        CycleReport report = scenario.Runner.RunCycle();
        Assert.Null(report.Refusal);
        Assert.Equal(2, report.AppliedVersion);
        Assert.Contains("NOUVELLE CONSOLE B", scenario.Outlook.Html(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Console_qui_n_est_pas_celle_de_ce_pc_reste_refusee()
    {
        await using var scenario = new Scenario();
        await scenario.StartAsync(trustLocal: true);
        await scenario.NoteLocalIdentityAsync(scenario.First);
        await PublishWithMarkerAsync(scenario.First, "SIGNATURE OFFICIELLE");
        Assert.Equal(1, scenario.Runner.RunCycle().AppliedVersion);

        // Une autre console répond à la même adresse, mais l'identité notée dans le profil reste celle de la première.
        scenario.Server.Target = scenario.Agent(scenario.Second);
        await PublishWithMarkerAsync(scenario.Second, "SIGNATURE PIRATE");
        await PublishWithMarkerAsync(scenario.Second, "SIGNATURE PIRATE 2");

        CycleReport report = scenario.Runner.RunCycle();
        Assert.NotNull(report.Refusal);
        Assert.Equal(1, report.AppliedVersion);
        Assert.Contains("SIGNATURE OFFICIELLE", scenario.Outlook.Html(), StringComparison.Ordinal);
        Assert.DoesNotContain("PIRATE", scenario.Outlook.Html(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Console_partagee_reinstallee_est_refusee_et_signalee_dans_postes()
    {
        await using var scenario = new Scenario();
        await scenario.StartAsync(trustLocal: false);
        await scenario.NoteLocalIdentityAsync(scenario.First);
        await PublishWithMarkerAsync(scenario.First, "SIGNATURE OFFICIELLE");
        Assert.Equal(1, scenario.Runner.RunCycle().AppliedVersion);

        scenario.Server.Target = scenario.Agent(scenario.Second);
        await scenario.NoteLocalIdentityAsync(scenario.Second);
        await PublishWithMarkerAsync(scenario.Second, "AUTRE CONSOLE");

        CycleReport report = scenario.Runner.RunCycle();
        Assert.NotNull(report.Refusal);
        Assert.Contains("Réinstallez l'agent", report.Refusal, StringComparison.Ordinal);
        Assert.Equal(1, report.AppliedVersion);
        Assert.Contains("SIGNATURE OFFICIELLE", scenario.Outlook.Html(), StringComparison.Ordinal);
        Assert.Single(scenario.Log, l => l.StartsWith("Publications refusées", StringComparison.Ordinal));

        // Écrit une seule fois dans le journal, mais signalé à chaque passage.
        Assert.NotNull(scenario.Runner.RunCycle().Refusal);
        Assert.Single(scenario.Log, l => l.StartsWith("Publications refusées", StringComparison.Ordinal));

        using HttpClient client = scenario.Second.Client();
        JsonNode agents = JsonNode.Parse(await client.GetStringAsync("/api/agents"))!;
        JsonNode agent = agents["agents"]!.AsArray().Single()!;
        JsonArray alerts = agent["alerts"]!.AsArray();
        Assert.Contains(alerts, a => a!["kind"]!.GetValue<string>() == "Refused" && a["severity"]!.GetValue<string>() == "error");
        Assert.DoesNotContain(alerts, a => a!["kind"]!.GetValue<string>() == "Outdated");
        Assert.Equal(1, agents["summary"]!["byKind"]!["Refused"]!.GetValue<int>());
    }

    [Fact]
    public async Task Erreur_du_controle_a_l_envoi_n_arrete_pas_l_agent()
    {
        await using var scenario = new Scenario();
        await scenario.StartAsync(trustLocal: true);
        using (HttpClient client = scenario.First.Client())
        {
            Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/agents/settings", new { hideOtherSignatures = true })).StatusCode);
        }

        await PublishWithMarkerAsync(scenario.First, "SIGNATURE OFFICIELLE");
        scenario.Runner.SendCheckProbe = _ => throw new NotImplementedException("GetIDsOfNames");

        CycleReport report = scenario.Runner.RunCycle();
        Assert.Equal(1, report.AppliedVersion);
        Assert.Contains("SIGNATURE OFFICIELLE", scenario.Outlook.Html(), StringComparison.Ordinal);
        Assert.Contains(scenario.Log, l => l.StartsWith("Contrôle à l'envoi indisponible", StringComparison.Ordinal));

        using HttpClient console = scenario.First.Client();
        JsonNode agent = JsonNode.Parse(await console.GetStringAsync("/api/agents"))!["agents"]!.AsArray().Single()!;
        Assert.Equal(AgentSendCheckState.Unavailable, agent["sendCheck"]!["state"]!.GetValue<string>());
    }
}
