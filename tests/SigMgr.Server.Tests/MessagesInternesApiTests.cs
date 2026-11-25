using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using SigMgr.Publishing;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// API « une signature pour les messages internes, une autre vers l'extérieur » : domaines de l'organisation dans les
/// réglages, « pour qui » dans la sorte de messages de chaque choix, explication, égalités, liste et paquet envoyé.
/// </summary>
public sealed class MessagesInternesApiTests
{
    private static async Task<JsonNode> Json(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, response.StatusCode + " : " + body);
        return JsonNode.Parse(body)!;
    }

    private static StringContent Body(JsonNode node) => new(node.ToJsonString(), Encoding.UTF8, "application/json");

    private static JsonNode Rule(string id, string name, int priority, string kind, string? value, string template, string? messages = null)
    {
        JsonNode rule = JsonNode.Parse("{\"id\":\"" + id + "\",\"name\":\"" + name + "\",\"priority\":" + priority + ",\"enabled\":true,\"target\":{\"kind\":\"" + kind + "\""
            + (value is null ? string.Empty : ",\"value\":\"" + value + "\"") + "},\"exclusions\":[],\"action\":\"ApplyTemplate\",\"templateId\":\"" + template + "\",\"lock\":\"Enforced\"}")!;
        if (messages is not null)
        {
            rule["messages"] = messages;
        }

        return rule;
    }

    private static JsonArray Rules() =>
    [
        Rule("defaut", "Tout le personnel", 100, "All", null, "classique"),
        Rule("ventes", "Équipe commerciale", 10, "Group", "Ventes", "commercial"),
        Rule("interne", "Entre collègues", 50, "All", null, "boite-partagee", "Internal"),
    ];

    private static async Task<ServerFixture> Start()
    {
        var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        const string csv = "email;nom affiché;groupes;type;actif\n"
            + "chloe@ville.example;Chloé Durand;Ventes,Direction;;oui\n"
            + "bruno@ville.example;Bruno Leroy;Ventes;;oui\n"
            + "anne@conservatoire.example;Anne Roux;Conservatoire;;oui\n"
            + "ancien@ailleurs.example;Ancien;;;non\n";
        await Json(await client.PostAsync("/api/directory/import", new StringContent(csv, Encoding.UTF8, "text/csv")));
        return server;
    }

    [Fact]
    public async Task Domaines_de_l_organisation_dans_les_reglages()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        JsonNode settings = await Json(await client.GetAsync("/api/settings"));
        Assert.Equal(["conservatoire.example", "ville.example"], settings["internalDomainsAuto"]!.AsArray().Select(d => d!.GetValue<string>()));
        Assert.Empty(settings["settings"]!["internalDomains"]!.AsArray());

        JsonNode saved = await Json(await client.PutAsJsonAsync("/api/settings", new
        {
            organizationName = "Ville",
            internalDomains = new[] { " Mairie.Example ", "@ecole.example", "mairie.example", "" },
        }));
        Assert.Equal(["ecole.example", "mairie.example"], saved["settings"]!["internalDomains"]!.AsArray().Select(d => d!.GetValue<string>()));

        // Un écran qui n'envoie pas la liste ne l'efface pas.
        saved = await Json(await client.PutAsJsonAsync("/api/settings", new { organizationName = "Ville de Villeneuve" }));
        Assert.Equal(["ecole.example", "mairie.example"], saved["settings"]!["internalDomains"]!.AsArray().Select(d => d!.GetValue<string>()));

        foreach (string bad in new[] { "http://mairie.example", "mairie", "mai rie.example", "-x.example" })
        {
            HttpResponseMessage refused = await client.PutAsJsonAsync("/api/settings", new { organizationName = "Ville", internalDomains = new[] { bad } });
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        HttpResponseMessage tooMany = await client.PutAsJsonAsync("/api/settings", new { internalDomains = Enumerable.Range(0, 51).Select(i => "d" + i + ".example").ToArray() });
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);

        // Le paquet envoyé porte tous les domaines (annuaire + réglages) dès qu'une signature est réservée aux messages internes.
        await Json(await client.PutAsync("/api/rules", Body(Rules())));
        await Json(await client.PostAsync("/api/publish", null));
        byte[] package = File.ReadAllBytes(Path.Combine(server.Workspace, "publications", "1", "package", PublicationCompiler.AssignmentsFile));
        JsonNode assignments = JsonNode.Parse(package)!;
        Assert.Equal(["conservatoire.example", "ecole.example", "mairie.example", "ville.example"], assignments["internalDomains"]!.AsArray().Select(d => d!.GetValue<string>()));
        JsonNode bruno = assignments["assignments"]!.AsArray().Single(a => a!["address"]!.GetValue<string>() == "bruno@ville.example")!;
        Assert.Equal("commercial", bruno["templateId"]!.GetValue<string>());
        Assert.Equal("boite-partagee", bruno["internal"]!["templateId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Pour_qui_explication_et_liste_selon_les_messages()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        await Json(await client.PutAsync("/api/rules", Body(Rules())));

        JsonArray coverage = (await Json(await client.PostAsync("/api/rules/coverage", Body(new JsonObject { ["rules"] = Rules() })))).AsArray();
        JsonNode interne = coverage.Single(c => c!["index"]!.GetValue<int>() == 2)!;
        Assert.Equal("internal", interne["messages"]!.GetValue<string>());
        Assert.Equal(3, interne["appliedCount"]!.GetValue<int>());
        JsonNode ventes = coverage.Single(c => c!["index"]!.GetValue<int>() == 1)!;
        Assert.Equal("external", ventes["messages"]!.GetValue<string>());
        Assert.Equal(2, ventes["appliedCount"]!.GetValue<int>());

        JsonArray summary = (await Json(await client.PostAsync("/api/rules/summary", Body(new JsonObject { ["rules"] = Rules() })))).AsArray();
        Assert.Equal("internal", summary[2]!["messages"]!.GetValue<string>());
        Assert.Equal(3, summary[2]!["applied"]!.GetValue<int>());

        // Explication vers l'extérieur (par défaut) : la signature habituelle, et ce que reçoivent les messages internes.
        JsonNode bruno = await Json(await client.GetAsync("/api/rules/explain?address=bruno@ville.example"));
        Assert.Equal("external", bruno["messages"]!.GetValue<string>());
        Assert.Equal("ventes", bruno["ruleId"]!.GetValue<string>());
        Assert.Equal("interne", bruno["internal"]!["ruleId"]!.GetValue<string>());
        Assert.Equal("Boîte partagée", bruno["internal"]!["signature"]!.GetValue<string>());
        Assert.StartsWith("Pour les messages internes, Bruno Leroy reçoit la signature « Boîte partagée » : « Entre collègues » concerne tout le personnel ; pour les messages internes, la signature prévue pour eux passe avant",
            bruno["internal"]!["summary"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("OtherMessages", bruno["steps"]!.AsArray().Single(s => s!["ruleId"]!.GetValue<string>() == "interne")!["status"]!.GetValue<string>());

        JsonNode inside = await Json(await client.GetAsync("/api/rules/explain?address=bruno@ville.example&messages=internal"));
        Assert.Equal("internal", inside["messages"]!.GetValue<string>());
        Assert.Equal("interne", inside["ruleId"]!.GetValue<string>());
        Assert.Null(inside["internal"]);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/rules/explain?address=bruno@ville.example&messages=autre")).StatusCode);

        // Liste « signature de chacun » : la signature interne quand elle diffère.
        JsonArray rows = (await Json(await client.GetAsync("/api/assignments")))["rows"]!.AsArray();
        JsonNode row = rows.Single(r => r!["address"]!.GetValue<string>() == "bruno@ville.example")!;
        Assert.Equal("Boîte partagée", row["internal"]!["signature"]!.GetValue<string>());
        Assert.Equal("Entre collègues", row["internal"]!["ruleName"]!.GetValue<string>());

        // Fiche de la personne.
        JsonNode details = await Json(await client.GetAsync("/api/directory/people/" + Uri.EscapeDataString("bruno@ville.example") + "/details"));
        Assert.Equal("interne", details["explanation"]!["internal"]!["ruleId"]!.GetValue<string>());

        // Comparaison : retirer la signature interne change les messages internes seulement.
        JsonArray without = Rules();
        without.RemoveAt(2);
        JsonNode compare = await Json(await client.PostAsync("/api/rules/compare", Body(new JsonObject { ["before"] = Rules(), ["after"] = without })));
        Assert.Equal(3, compare["count"]!.GetValue<int>());
        Assert.All(compare["people"]!.AsArray(), p => Assert.Equal("internal", p!["messages"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Egalite_a_decider_pour_les_messages_internes_seulement()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        JsonArray rules =
        [
            Rule("defaut", "Tout le personnel", 100, "All", null, "classique"),
            Rule("ventes-int", "Ventes entre collègues", 10, "Group", "Ventes", "commercial", "Internal"),
            Rule("dir-int", "Direction entre collègues", 20, "Group", "Direction", "boite-partagee", "Internal"),
        ];
        await Json(await client.PutAsync("/api/rules", Body(rules)));
        JsonNode conflict = Assert.Single((await Json(await client.GetAsync("/api/rules/conflicts")))["conflicts"]!.AsArray())!;
        Assert.Equal("internal", conflict["messages"]!.GetValue<string>());
        Assert.Equal("Pour les messages internes : Chloé Durand est à la fois dans « Ventes » et dans « Direction ».", conflict["text"]!.GetValue<string>());
    }
}
