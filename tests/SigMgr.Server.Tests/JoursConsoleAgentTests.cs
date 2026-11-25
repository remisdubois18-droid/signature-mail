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
/// De la console au PC, sans paquet écrit à la main : Alice reçoit « Pôle Culture » le lundi et le mardi (elle y est
/// nommée, avec ces jours-là), « Pôle Sport » les autres jours. La console publie ; l'agent applique selon le jour du PC
/// et propose les deux signatures dans « Aujourd'hui je travaille pour… ».
/// </summary>
public sealed class JoursConsoleAgentTests
{
    private const string Alice = "alice.martin@exemple.fr";

    private static async Task<string> CreateTemplate(HttpClient client, string name, string line)
    {
        HttpResponseMessage created = await client.PostAsJsonAsync("/api/templates", new { name, copyFrom = "classique" });
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        string id = JsonNode.Parse(await created.Content.ReadAsStringAsync())!["id"]!.GetValue<string>();
        JsonNode template = JsonNode.Parse(await client.GetStringAsync("/api/templates/" + id))!;
        template["blocks"]!.AsArray().Insert(0, new JsonObject { ["type"] = "text", ["text"] = line });
        HttpResponseMessage saved = await client.PutAsync("/api/templates/" + id, new StringContent(template.ToJsonString(), System.Text.Encoding.UTF8, "application/json"));
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
        return id;
    }

    private static async Task SaveRule(HttpClient client, object rule)
    {
        HttpResponseMessage r = await client.PutAsJsonAsync("/api/rules/nouvelle", rule);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Regle_du_lundi_publiee_par_la_console_appliquee_par_l_agent_selon_le_jour()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        string culture = await CreateTemplate(client, "Pôle Culture", "Pôle Culture — Ville de Montval");
        string sport = await CreateTemplate(client, "Pôle Sport", "Pôle Sport — Ville de Montval");
        await SaveRule(client, new { name = "Alice au sport", enabled = true, priority = 0, target = new { kind = "User", value = Alice }, exclusions = Array.Empty<object>(), action = "ApplyTemplate", templateId = sport, @lock = "FillOnly" });
        await SaveRule(client, new { name = "Alice à la culture", enabled = true, priority = 0, target = new { kind = "User", value = Alice }, exclusions = Array.Empty<object>(), action = "ApplyTemplate", templateId = culture, @lock = "FillOnly", days = new[] { "Monday", "Tuesday" } });
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);

        // Lundi prochain (les périodes publiées commencent aujourd'hui), 9 h à l'heure du PC.
        DateOnly day = DateOnly.FromDateTime(DateTime.Now).AddDays(1);
        while (day.DayOfWeek != DayOfWeek.Monday)
        {
            day = day.AddDays(1);
        }

        var monday = new DateTimeOffset(day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.FromHours(1));
        var clock = new TestClock(monday, TestClock.Paris);
        var outlook = new FakeOutlookProfile(Alice);
        string state = Path.Combine(Path.GetTempPath(), "sigmgr-agent-jours-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
            var runner = new AgentRunner(outlook, http, state, _ => { }, clock);

            CycleReport report = runner.RunCycle();
            Assert.Contains("Pôle Culture — Ville de Montval", outlook.Text(), StringComparison.Ordinal);
            // (texte de la signature : le HTML écrit « ô » en entité.)
            // Les deux signatures au choix, avec leur nom ; aussi installées pour être choisies à la main dans Outlook.
            Assert.Equal(["Pôle Culture", "Pôle Sport"], report.DayChoices.Select(c => c.Name).Order(StringComparer.Ordinal));
            Assert.Contains(SignatureInstaller.BaseName + " - Pôle Sport", outlook.Signatures());

            // Mercredi : « Pôle Sport », sans nouvel envoi de la console.
            clock.Now = monday.AddDays(2);
            report = runner.RunCycle();
            Assert.Contains("Pôle Sport — Ville de Montval", outlook.Text(), StringComparison.Ordinal);
            Assert.DoesNotContain("Pôle Culture — Ville de Montval", outlook.Text(), StringComparison.Ordinal);

            // « Aujourd'hui je travaille pour… Pôle Culture » : appliqué aussitôt pour la journée.
            string cultureVariant = report.DayChoices.Single(c => c.Name == "Pôle Culture").VariantId;
            runner.ChooseForToday(Alice, cultureVariant);
            Assert.Contains("Pôle Culture — Ville de Montval", outlook.Text(), StringComparison.Ordinal);
            clock.Now = monday.AddDays(3);
            runner.RunCycle();
            Assert.Contains("Pôle Sport — Ville de Montval", outlook.Text(), StringComparison.Ordinal);
        }
        finally
        {
            outlook.Delete();
            if (Directory.Exists(state))
            {
                Directory.Delete(state, recursive: true);
            }
        }
    }
    [Fact]
    public async Task Signature_des_messages_internes_publiee_par_la_console_mise_par_l_agent_a_l_envoi()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        string courte = await CreateTemplate(client, "Courte", "Signature courte entre collègues");
        await SaveRule(client, new { name = "Entre collègues", enabled = true, priority = 0, target = new { kind = "All" }, exclusions = Array.Empty<object>(), action = "ApplyTemplate", templateId = courte, @lock = "FillOnly", messages = "Internal" });
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);

        var outlook = new FakeOutlookProfile(Alice);
        string state = Path.Combine(Path.GetTempPath(), "sigmgr-agent-interne-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
            var runner = new AgentRunner(outlook, http, state, _ => { }, new TestClock(DateTimeOffset.Now, TestClock.Paris));
            runner.RunCycle();

            // Par défaut, la signature habituelle ; la signature des messages internes est aussi proposée dans Outlook.
            Assert.DoesNotContain("Signature courte entre collègues", outlook.Text(), StringComparison.Ordinal);
            string internalName = SignatureInstaller.BaseName + " (messages internes)";
            Assert.Contains(internalName, outlook.Signatures());
            Assert.Contains("Signature courte entre collègues", outlook.Text(internalName), StringComparison.Ordinal);
            InternalOverview overview = runner.DescribeInternal();
            Assert.Contains("exemple.fr", overview.Domains);
            Assert.Equal(AudienceKind.Internal, MessageAudience.Decide([new MessageRecipient("bruno.leroy@exemple.fr", false)], overview.Domains));
            Assert.Equal(AudienceKind.External, MessageAudience.Decide([new MessageRecipient("bruno.leroy@exemple.fr", false), new MessageRecipient("client@ailleurs.example", false)], overview.Domains));

            // À l'envoi, tous les destinataires internes : la signature courte remplace la signature habituelle.
            string body = "<html><body><p>Bonjour,</p>" + outlook.Html() + "</body></html>";
            SenderSwap swap = runner.ForMessage(Alice, null, body, html: true, AudienceKind.Internal)!;
            Assert.Equal(SwapOutcome.Replaced, swap.Outcome);
            Assert.Contains("Signature courte entre coll", swap.NewBody, StringComparison.Ordinal); // « è » écrit en entité dans le HTML
            // Un destinataire extérieur : rien ne change.
            Assert.Null(runner.ForMessage(Alice, null, body, html: true, AudienceKind.External)!.NewBody);
        }
        finally
        {
            outlook.Delete();
            if (Directory.Exists(state))
            {
                Directory.Delete(state, recursive: true);
            }
        }
    }
}
