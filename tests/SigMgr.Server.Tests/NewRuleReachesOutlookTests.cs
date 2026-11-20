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
using SigMgr.Agent;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// Parcours du commanditaire : nouvelle signature + nouvelle règle pour une personne, publication, puis le poste.
/// </summary>
public sealed class NewRuleReachesOutlookTests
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

        public string Html() => File.ReadAllText(Path.Combine(SignaturesDirectory, SignatureInstaller.BaseName + ".htm"));
    }

    [Theory]
    [InlineData("me")]
    [InlineData("example")]
    public async Task Nouvelle_regle_publiee_arrive_dans_outlook(string trialMode)
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        const string account = "remi.essai@perso.example";
        var outlook = new FakeOutlook { Accounts = { account } };
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        var runner = new AgentRunner(outlook, http, Path.Combine(Path.GetTempPath(), "sigmgr-agent-" + Guid.NewGuid().ToString("N")), _ => { });
        runner.RunCycle();

        // Essai « Installer dans mon Outlook » (avec mon nom, ou la signature d'une personne de l'exemple).
        string target;
        if (trialMode == "me")
        {
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/directory/person", new { email = account, displayName = "Remi Essai" })).StatusCode);
            target = account;
        }
        else
        {
            Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/agents/mappings", new { account, address = "alice.martin@exemple.fr" })).StatusCode);
            target = "alice.martin@exemple.fr";
        }

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);
        runner.RunCycle();
        Assert.DoesNotContain("SIGNATURE SALON", outlook.Html(), StringComparison.Ordinal);

        // Nouvelle signature (copie de la classique, texte modifié) et nouvelle règle « Une personne » avant la règle par défaut.
        JsonNode created = JsonNode.Parse(await (await client.PostAsJsonAsync("/api/templates", new { name = "Salon", copyFrom = "classique" })).Content.ReadAsStringAsync())!;
        string id = created["id"]!.GetValue<string>();
        JsonNode template = JsonNode.Parse(await client.GetStringAsync("/api/templates/" + id))!;
        template["blocks"]!.AsArray().Insert(0, new JsonObject { ["type"] = "text", ["text"] = "SIGNATURE SALON" });
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync("/api/templates/" + id, new StringContent(template.ToJsonString(), Encoding.UTF8, "application/json"))).StatusCode);
        JsonArray rules = JsonNode.Parse(await client.GetStringAsync("/api/rules"))!["rules"]!.AsArray();
        rules.Insert(rules.Count - 1, new JsonObject
        {
            ["id"] = "", ["name"] = "Nouvelle règle", ["priority"] = 0, ["enabled"] = true,
            ["target"] = new JsonObject { ["kind"] = "User", ["value"] = target },
            ["exclusions"] = new JsonArray(), ["action"] = "ApplyTemplate", ["templateId"] = id, ["lock"] = "Enforced",
        });
        for (int i = 0; i < rules.Count; i++)
        {
            rules[i]!["priority"] = (i + 1) * 10;
        }

        HttpResponseMessage saved = await client.PutAsync("/api/rules", new StringContent(rules.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
        HttpResponseMessage published = await client.PostAsync("/api/publish", null);
        Assert.True(published.IsSuccessStatusCode, await published.Content.ReadAsStringAsync());

        CycleReport report = runner.RunCycle();
        Assert.Equal(2, report.AppliedVersion);
        Assert.Contains("SIGNATURE SALON", outlook.Html(), StringComparison.Ordinal);
    }
}
