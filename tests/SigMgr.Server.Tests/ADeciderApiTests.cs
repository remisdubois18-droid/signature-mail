using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// API des jours de la semaine, de « le plus précis l'emporte » et de « À décider » : jours et choix faits enregistrés,
/// égalités listées, décision prise (« prioriser »), « pour qui » avec les égalités, explication en français simple.
/// </summary>
public sealed class ADeciderApiTests
{
    private static async Task<JsonNode> Json(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, response.StatusCode + " : " + body);
        return JsonNode.Parse(body)!;
    }

    private static StringContent Body(JsonNode node) => new(node.ToJsonString(), Encoding.UTF8, "application/json");

    private static JsonNode Rule(string id, string name, int priority, string kind, string? value, string template) =>
        JsonNode.Parse("{\"id\":\"" + id + "\",\"name\":\"" + name + "\",\"priority\":" + priority + ",\"enabled\":true,\"target\":{\"kind\":\"" + kind + "\""
            + (value is null ? string.Empty : ",\"value\":\"" + value + "\"") + "},\"exclusions\":[],\"action\":\"ApplyTemplate\",\"templateId\":\"" + template + "\",\"lock\":\"Enforced\"}")!;

    private static JsonArray TwoGroups() =>
    [
        Rule("defaut", "Tout le personnel", 100, "All", null, "classique"),
        Rule("ventes", "Équipe commerciale", 10, "Group", "Ventes", "commercial"),
        Rule("conserv", "Conservatoire", 20, "Group", "Conservatoire", "boite-partagee"),
    ];

    private static async Task<ServerFixture> Start()
    {
        var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        const string csv = "email;nom affiché;groupes;type;actif\n"
            + "chloe@ville.example;Chloé Durand;Ventes,Conservatoire;;oui\n"
            + "eric@ville.example;Éric Petit;Ventes,Conservatoire;;oui\n"
            + "bruno@ville.example;Bruno Leroy;Ventes;;oui\n"
            + "anne@ville.example;Anne Roux;Conservatoire;;oui\n"
            + "camille@ville.example;Camille Morel;Sport;;oui\n";
        await Json(await client.PostAsync("/api/directory/import", new StringContent(csv, Encoding.UTF8, "text/csv")));
        return server;
    }

    private static async Task<JsonNode> Action(HttpClient client, string id, string action, string? over = null) =>
        await Json(await client.PostAsync("/api/rules/" + id + "/action", Body(new JsonObject { ["action"] = action, ["over"] = over })));

    [Fact]
    public async Task Jours_et_choix_faits_enregistres_et_normalises()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        await Json(await client.PutAsync("/api/rules", Body(TwoGroups())));

        JsonNode culture = Rule("culture", "Camille culture", 5, "User", "camille@ville.example", "commercial");
        culture["days"] = new JsonArray("Tuesday", "Monday", "Monday");
        culture["winsOver"] = new JsonArray("ventes", "inconnue", "culture", "ventes");
        JsonNode saved = (await Json(await client.PutAsync("/api/rules/culture", Body(culture))))["rule"]!;
        Assert.Equal(["Monday", "Tuesday"], saved["days"]!.AsArray().Select(d => d!.GetValue<string>()));
        Assert.Equal(["ventes"], saved["winsOver"]!.AsArray().Select(d => d!.GetValue<string>()));

        JsonArray rules = (await Json(await client.GetAsync("/api/rules")))["rules"]!.AsArray();
        JsonNode stored = rules.Single(r => r!["id"]!.GetValue<string>() == "culture")!;
        Assert.Equal(["Monday", "Tuesday"], stored["days"]!.AsArray().Select(d => d!.GetValue<string>()));

        // Les sept jours : tous les jours (le champ disparaît).
        culture["days"] = new JsonArray("Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday");
        Assert.Null((await Json(await client.PutAsync("/api/rules/culture", Body(culture))))["rule"]!["days"]);

        // La liste complète garde aussi les jours.
        JsonArray all = TwoGroups();
        JsonNode weekly = Rule("culture", "Camille culture", 5, "User", "camille@ville.example", "commercial");
        weekly["days"] = new JsonArray("Friday");
        all.Add(weekly);
        await Json(await client.PutAsync("/api/rules", Body(all)));
        stored = (await Json(await client.GetAsync("/api/rules")))["rules"]!.AsArray().Single(r => r!["id"]!.GetValue<string>() == "culture")!;
        Assert.Equal(["Friday"], stored["days"]!.AsArray().Select(d => d!.GetValue<string>()));

        // Explication : le vendredi, la signature de ce jour-là ; le jeudi, la signature habituelle.
        JsonNode friday = await Json(await client.GetAsync("/api/rules/explain?address=camille@ville.example&date=2027-03-05"));
        Assert.Equal("Camille Morel reçoit la signature « Équipe commerciale » le vendredi : son nom figure dans « Camille culture », "
            + "ce qui passe ces jours-là avant la signature de tout le personnel.", friday["summary"]!.GetValue<string>());
        JsonNode thursday = await Json(await client.GetAsync("/api/rules/explain?address=camille@ville.example&date=2027-03-04"));
        Assert.Equal("defaut", thursday["ruleId"]!.GetValue<string>());
        JsonNode skipped = thursday["steps"]!.AsArray().Single(s => s!["ruleId"]!.GetValue<string>() == "culture")!;
        Assert.Equal("OutsidePeriod", skipped["status"]!.GetValue<string>());
        Assert.Equal("Seulement le vendredi : ignorée ce jour-là.", skipped["text"]!.GetValue<string>());

        // Jour inconnu refusé.
        weekly["days"] = new JsonArray(9);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync("/api/rules/culture", Body(weekly))).StatusCode);
    }

    [Fact]
    public async Task Egalite_listee_dans_A_decider_puis_decidee()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        await Json(await client.PutAsync("/api/rules", Body(TwoGroups())));

        JsonNode list = await Json(await client.GetAsync("/api/rules/conflicts"));
        JsonNode conflict = Assert.Single(list["conflicts"]!.AsArray())!;
        Assert.Equal("ventes", conflict["first"]!["id"]!.GetValue<string>());
        Assert.Equal("Équipe commerciale", conflict["first"]!["name"]!.GetValue<string>());
        Assert.Equal("Équipe commerciale", conflict["first"]!["signature"]!.GetValue<string>());
        Assert.Equal("conserv", conflict["second"]!["id"]!.GetValue<string>());
        Assert.Equal("Boîte partagée", conflict["second"]!["signature"]!.GetValue<string>());
        Assert.Equal("ventes", conflict["winner"]!.GetValue<string>());
        Assert.Equal(2, conflict["count"]!.GetValue<int>());
        Assert.Equal(["Chloé Durand", "Éric Petit"], conflict["people"]!.AsArray().Select(p => p!["name"]!.GetValue<string>()));
        Assert.Equal("chloe@ville.example", conflict["people"]![0]!["email"]!.GetValue<string>());
        Assert.Equal(["Ventes", "Conservatoire"], conflict["groups"]!.AsArray().Select(g => g!.GetValue<string>()));
        Assert.Equal("2 personnes sont à la fois dans « Ventes » et dans « Conservatoire ».", conflict["text"]!.GetValue<string>());

        // « Pour qui » : les égalités de chaque choix.
        JsonArray coverage = (await Json(await client.PostAsync("/api/rules/coverage", Body(new JsonObject { ["rules"] = TwoGroups() })))).AsArray();
        JsonNode conserv = coverage.Single(c => c!["index"]!.GetValue<int>() == 2)!;
        Assert.Equal(2, conserv["tiedCount"]!.GetValue<int>());
        JsonNode tie = conserv["tied"]![0]!;
        Assert.Equal(1, tie["otherIndex"]!.GetValue<int>());
        Assert.Equal("Équipe commerciale", tie["other"]!.GetValue<string>());
        Assert.Equal("Équipe commerciale", tie["otherSignature"]!.GetValue<string>());
        Assert.False(tie["winsNow"]!.GetValue<bool>());
        Assert.Contains("à décider", conserv["shadowed"]![0]!["reason"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.True(coverage.Single(c => c!["index"]!.GetValue<int>() == 1)!["tied"]![0]!["winsNow"]!.GetValue<bool>());

        // Explication : l'égalité est dite simplement.
        JsonNode chloe = await Json(await client.GetAsync("/api/rules/explain?address=chloe@ville.example"));
        Assert.Equal("ventes", chloe["ruleId"]!.GetValue<string>());
        Assert.True(chloe["undecided"]!.GetValue<bool>());
        Assert.Equal("conserv", chloe["tied"]![0]!["ruleId"]!.GetValue<string>());
        Assert.Equal("Chloé Durand reçoit la signature « Équipe commerciale » : Chloé Durand fait partie du groupe « Ventes ». "
            + "À décider : « Boîte partagée » est aussi prévue pour Chloé Durand (« Conservatoire ») ; en attendant, « Équipe commerciale » l'emporte.",
            chloe["summary"]!.GetValue<string>());

        // Décision : « Conservatoire » passe avant « Équipe commerciale » pour les personnes des deux groupes.
        JsonNode decided = await Action(client, "conserv", "prioriser", "ventes");
        Assert.Equal(["ventes"], decided["rule"]!["winsOver"]!.AsArray().Select(d => d!.GetValue<string>()));
        Assert.Empty((await Json(await client.GetAsync("/api/rules/conflicts")))["conflicts"]!.AsArray());
        chloe = await Json(await client.GetAsync("/api/rules/explain?address=chloe@ville.example"));
        Assert.Equal("conserv", chloe["ruleId"]!.GetValue<string>());
        Assert.False(chloe["undecided"]!.GetValue<bool>());
        Assert.Contains("choix fait dans « À décider »", chloe["summary"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("ventes", (await Json(await client.GetAsync("/api/rules/explain?address=bruno@ville.example")))["ruleId"]!.GetValue<string>());

        // Changer d'avis : la décision inverse remplace la première.
        await Action(client, "ventes", "prioriser", "conserv");
        JsonArray rules = (await Json(await client.GetAsync("/api/rules")))["rules"]!.AsArray();
        Assert.Null(rules.Single(r => r!["id"]!.GetValue<string>() == "conserv")!["winsOver"]);
        Assert.Equal("ventes", (await Json(await client.GetAsync("/api/rules/explain?address=chloe@ville.example")))["ruleId"]!.GetValue<string>());
        Assert.Equal("new", (await Json(await client.GetAsync("/api/rules")))["states"]!["ventes"]!.GetValue<string>());

        // Supprimer l'autre choix : la décision n'a plus d'objet.
        await Action(client, "conserv", "supprimer");
        rules = (await Json(await client.GetAsync("/api/rules")))["rules"]!.AsArray();
        Assert.Null(rules.Single(r => r!["id"]!.GetValue<string>() == "ventes")!["winsOver"]);
    }

    [Fact]
    public async Task Prioriser_refuse_les_demandes_invalides()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        await Json(await client.PutAsync("/api/rules", Body(TwoGroups())));

        async Task<HttpStatusCode> Status(string id, string? over)
        {
            HttpResponseMessage response = await client.PostAsync("/api/rules/" + id + "/action", Body(new JsonObject { ["action"] = "prioriser", ["over"] = over }));
            string body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                Assert.False(string.IsNullOrWhiteSpace(JsonNode.Parse(body)!["message"]!.GetValue<string>()));
            }

            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.BadRequest, await Status("ventes", "ventes"));
        Assert.Equal(HttpStatusCode.BadRequest, await Status("ventes", null));
        Assert.Equal(HttpStatusCode.NotFound, await Status("ventes", "inconnue"));
        Assert.Equal(HttpStatusCode.NotFound, await Status("inconnue", "ventes"));
        Assert.Null((await Json(await client.GetAsync("/api/rules")))["rules"]!.AsArray().Single(r => r!["id"]!.GetValue<string>() == "ventes")!["winsOver"]);
    }
}
