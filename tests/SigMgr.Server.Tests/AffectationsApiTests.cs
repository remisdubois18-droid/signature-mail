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
/// Écran « Affectations » (chantier UX 2-C) : écart entre une population et ses bénéficiaires expliqué, bilan par
/// affectation à sa date de référence, vérification d'une campagne à trois dates, personnes touchées par un changement
/// de priorité. Données fictives : le groupe Conservatoire (45 personnes, dont une boîte partagée exclue, une personne
/// désactivée et la directrice, aussi dans le groupe « Direction » : pendant ses dates, la campagne « Portes ouvertes »
/// passe avant sa signature permanente — « le plus précis l'emporte »).
/// </summary>
public sealed class AffectationsApiTests
{
    private static readonly DateOnly Start = new(2027, 3, 1);
    private static readonly DateOnly End = new(2027, 3, 14);

    private static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<JsonNode> Json(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, response.StatusCode + " : " + body);
        return JsonNode.Parse(body)!;
    }

    private static StringContent Body(JsonNode node) => new(node.ToJsonString(), Encoding.UTF8, "application/json");

    private static async Task<ServerFixture> StartConservatoire()
    {
        var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        var csv = new StringBuilder("email;nom affiché;groupes;type;actif\n");
        for (int i = 1; i <= 42; i++)
        {
            csv.Append("eleve").Append(i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)).Append("@conservatoire.example;Enseignant ")
                .Append(i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)).Append(";Conservatoire;;oui\n");
        }

        csv.Append("accueil@conservatoire.example;Accueil du conservatoire;Conservatoire;partagée;oui\n");
        csv.Append("ancien@conservatoire.example;Ancien professeur;Conservatoire;;non\n");
        csv.Append("directrice@conservatoire.example;Camille Directrice;Conservatoire,Direction;;oui\n");
        csv.Append("autre@ville.example;Agent de la ville;Mairie;;oui\n");
        HttpResponseMessage imported = await client.PostAsync("/api/directory/import", new StringContent(csv.ToString(), Encoding.UTF8, "text/csv"));
        Assert.True(imported.IsSuccessStatusCode, await imported.Content.ReadAsStringAsync());
        return server;
    }

    private static JsonArray ConservatoireRules(bool portesFirst = false)
    {
        var direction = JsonNode.Parse("{\"id\":\"direction\",\"name\":\"Direction\",\"priority\":10,\"enabled\":true,\"target\":{\"kind\":\"Group\",\"value\":\"Direction\"},\"exclusions\":[],\"action\":\"ApplyTemplate\",\"templateId\":\"classique\",\"lock\":\"Enforced\"}")!;
        var portes = JsonNode.Parse("{\"id\":\"portes\",\"name\":\"Portes ouvertes\",\"priority\":20,\"enabled\":true,\"target\":{\"kind\":\"Group\",\"value\":\"Conservatoire\"},"
            + "\"exclusions\":[{\"kind\":\"User\",\"value\":\"accueil@conservatoire.example\"}],\"action\":\"ApplyTemplate\",\"templateId\":\"commercial\",\"lock\":\"Enforced\","
            + "\"validFrom\":\"" + Day(Start) + "\",\"validUntil\":\"" + Day(End) + "\"}")!;
        var all = JsonNode.Parse("{\"id\":\"defaut\",\"name\":\"Tout le monde\",\"priority\":100,\"enabled\":true,\"target\":{\"kind\":\"All\"},\"exclusions\":[],\"action\":\"ApplyTemplate\",\"templateId\":\"classique\",\"lock\":\"Enforced\"}")!;
        if (portesFirst)
        {
            portes["priority"] = 10;
            direction["priority"] = 20;
            return [portes, direction, all];
        }

        return [direction, portes, all];
    }

    [Fact]
    public async Task Ecart_entre_population_et_beneficiaires_explique_nominativement()
    {
        await using ServerFixture server = await StartConservatoire();
        using HttpClient client = server.Client();
        JsonArray coverage = (await Json(await client.PostAsync("/api/rules/coverage",
            Body(new JsonObject { ["rules"] = ConservatoireRules(), ["date"] = Day(Start), ["limit"] = 10 })))).AsArray();
        JsonNode portes = coverage.Single(c => c!["index"]!.GetValue<int>() == 1)!;

        Assert.True(portes["active"]!.GetValue<bool>());
        Assert.Equal(43, portes["appliedCount"]!.GetValue<int>());
        Assert.Equal(10, portes["applied"]!.AsArray().Count); // liste limitée, compteur complet
        JsonNode excluded = Assert.Single(portes["excluded"]!.AsArray())!;
        Assert.Equal("Accueil du conservatoire", excluded["name"]!.GetValue<string>());
        Assert.Equal("SharedMailbox", excluded["kind"]!.GetValue<string>());
        Assert.Empty(portes["shadowed"]!.AsArray());
        JsonNode disabled = Assert.Single(portes["disabled"]!.AsArray())!;
        Assert.Equal("Ancien professeur", disabled["name"]!.GetValue<string>());
        Assert.Equal(1, portes["disabledCount"]!.GetValue<int>());
        Assert.Equal(0, portes["tiedCount"]!.GetValue<int>());

        // La directrice est visée par « Direction », mais la campagne l'emporte pendant ses dates : écart expliqué.
        JsonNode direction = coverage.Single(c => c!["index"]!.GetValue<int>() == 0)!;
        JsonNode shadowed = Assert.Single(direction["shadowed"]!.AsArray())!;
        Assert.Equal("Camille Directrice", shadowed["person"]!["name"]!.GetValue<string>());
        Assert.Equal("Portes ouvertes", shadowed["decidedBy"]!.GetValue<string>());
        Assert.Equal("Équipe commerciale", shadowed["decidedBySignature"]!.GetValue<string>());
        Assert.Equal("pendant ses dates, passe avant une signature permanente", shadowed["reason"]!.GetValue<string>());
    }

    [Fact]
    public async Task Bilan_par_affectation_a_sa_date_de_reference()
    {
        await using ServerFixture server = await StartConservatoire();
        using HttpClient client = server.Client();
        JsonArray rules = ConservatoireRules();
        rules.Add(JsonNode.Parse("{\"id\":\"off\",\"name\":\"Ancienne campagne\",\"priority\":50,\"enabled\":false,\"target\":{\"kind\":\"Group\",\"value\":\"Mairie\"},\"exclusions\":[],\"action\":\"NoSignature\",\"lock\":\"Enforced\"}"));
        JsonArray summary = (await Json(await client.PostAsync("/api/rules/summary",
            Body(new JsonObject { ["rules"] = rules, ["date"] = Day(Start.AddDays(-10)) })))).AsArray();

        JsonNode portes = summary[1]!;
        Assert.Equal("upcoming", portes["state"]!.GetValue<string>());
        Assert.Equal(Day(Start), portes["referenceDate"]!.GetValue<string>());
        Assert.Equal(43, portes["applied"]!.GetValue<int>());
        Assert.Equal(45, portes["population"]!.GetValue<int>());
        // Ordre général : « aucune signature » pour un groupe (ici arrêtée), puis la campagne, puis les signatures permanentes.
        Assert.Equal(2, portes["position"]!.GetValue<int>());

        Assert.Equal("permanent", summary[0]!["state"]!.GetValue<string>());
        Assert.Equal(1, summary[0]!["applied"]!.GetValue<int>());
        Assert.Equal("disabled", summary[3]!["state"]!.GetValue<string>());
        Assert.False(summary[3]!["active"]!.GetValue<bool>());

        // Pendant la campagne puis après : en cours, puis terminée (regardée à son dernier jour).
        JsonArray during = (await Json(await client.PostAsync("/api/rules/summary", Body(new JsonObject { ["rules"] = ConservatoireRules(), ["date"] = Day(Start.AddDays(3)) })))).AsArray();
        Assert.Equal("current", during[1]!["state"]!.GetValue<string>());
        JsonArray after = (await Json(await client.PostAsync("/api/rules/summary", Body(new JsonObject { ["rules"] = ConservatoireRules(), ["date"] = Day(End.AddDays(5)) })))).AsArray();
        Assert.Equal("ended", after[1]!["state"]!.GetValue<string>());
        Assert.Equal(Day(End), after[1]!["referenceDate"]!.GetValue<string>());
    }

    [Fact]
    public async Task Campagne_verifiee_a_trois_dates_signature_habituelle_revient()
    {
        await using ServerFixture server = await StartConservatoire();
        using HttpClient client = server.Client();
        var dates = new JsonArray(Day(Start.AddDays(-1)), Day(Start), Day(End.AddDays(1)));
        JsonNode timeline = await Json(await client.PostAsync("/api/rules/timeline",
            Body(new JsonObject { ["rules"] = ConservatoireRules(), ["index"] = 1, ["dates"] = dates })));

        Assert.Equal(44, timeline["total"]!.GetValue<int>());
        Assert.Equal(1, timeline["disabled"]!.GetValue<int>());
        JsonArray perDate = timeline["dates"]!.AsArray();
        static int Count(JsonNode date, string signature) =>
            date["groups"]!.AsArray().Where(g => g!["signature"]!.GetValue<string>() == signature).Sum(g => g!["count"]!.GetValue<int>());
        Assert.Equal(44, Count(perDate[0]!, "Signature classique"));
        Assert.Equal(43, Count(perDate[1]!, "Équipe commerciale")); // la directrice aussi, pendant la campagne
        Assert.Equal(1, Count(perDate[1]!, "Signature classique"));
        Assert.Equal(44, Count(perDate[2]!, "Signature classique"));

        JsonNode enseignant = timeline["people"]!.AsArray().First(p => p!["email"]!.GetValue<string>() == "eleve01@conservatoire.example")!;
        string[] cells = [.. enseignant["cells"]!.AsArray().Select(c => c!["signature"]!.GetValue<string>())];
        Assert.Equal(["Signature classique", "Équipe commerciale", "Signature classique"], cells);
        Assert.True(enseignant["cells"]![1]!["byThisRule"]!.GetValue<bool>());

        HttpResponseMessage bad = await client.PostAsync("/api/rules/timeline", Body(new JsonObject { ["rules"] = ConservatoireRules(), ["index"] = 7, ["dates"] = dates.DeepClone() }));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Changement_de_priorite_liste_les_personnes_qui_changent_de_signature()
    {
        await using ServerFixture server = await StartConservatoire();
        using HttpClient client = server.Client();
        // La priorité ne départage plus que deux choix à égalité (même précision, mêmes dates) : ici deux signatures
        // permanentes de groupe, et la directrice est dans les deux groupes.
        static JsonArray Permanent(bool portesFirst)
        {
            JsonArray rules = ConservatoireRules(portesFirst);
            JsonObject portes = rules.Single(r => r!["id"]!.GetValue<string>() == "portes")!.AsObject();
            portes.Remove("validFrom");
            portes.Remove("validUntil");
            return rules;
        }

        JsonNode result = await Json(await client.PostAsync("/api/rules/compare", Body(new JsonObject
        {
            ["before"] = Permanent(portesFirst: false),
            ["after"] = Permanent(portesFirst: true),
            ["date"] = Day(Start.AddDays(-10)),
        })));

        Assert.Equal(1, result["count"]!.GetValue<int>());
        JsonNode person = Assert.Single(result["people"]!.AsArray())!;
        Assert.Equal("Camille Directrice", person["name"]!.GetValue<string>());
        Assert.Equal(Day(Start.AddDays(-10)), person["date"]!.GetValue<string>());
        Assert.Equal("Signature classique", person["before"]!["signature"]!.GetValue<string>());
        Assert.Equal("Direction", person["before"]!["rule"]!.GetValue<string>());
        Assert.Equal("Équipe commerciale", person["after"]!["signature"]!.GetValue<string>());
        Assert.Equal("commercial", person["after"]!["templateId"]!.GetValue<string>());

        // Désactiver la campagne : les 43 bénéficiaires reviennent à la signature habituelle pendant la campagne.
        JsonArray off = ConservatoireRules();
        off[1]!["enabled"] = false;
        JsonNode disabling = await Json(await client.PostAsync("/api/rules/compare", Body(new JsonObject
        {
            ["before"] = ConservatoireRules(), ["after"] = off, ["date"] = Day(Start.AddDays(-10)), ["limit"] = 5,
        })));
        Assert.Equal(43, disabling["count"]!.GetValue<int>());
        Assert.Equal(5, disabling["people"]!.AsArray().Count);
    }

    [Fact]
    public async Task Explication_parle_d_affectation_et_donne_les_liens()
    {
        await using ServerFixture server = await StartConservatoire();
        using HttpClient client = server.Client();
        JsonArray rules = ConservatoireRules();
        Assert.True((await client.PutAsync("/api/rules", Body(rules))).IsSuccessStatusCode);
        JsonNode why = await Json(await client.GetAsync("/api/rules/explain?address=eleve03@conservatoire.example&date=" + Day(Start)));

        Assert.Equal("Enseignant 03 reçoit la signature « Équipe commerciale » du 01/03/2027 au 14/03/2027 : Enseignant 03 fait partie du groupe « Conservatoire », "
            + "ce qui passe pendant ses dates avant la signature de tout le personnel.",
            why["summary"]!.GetValue<string>());
        Assert.Equal("portes", why["ruleId"]!.GetValue<string>());
        Assert.Equal("commercial", why["templateId"]!.GetValue<string>());
        Assert.Equal("Portes ouvertes", why["ruleName"]!.GetValue<string>());
        Assert.Equal(1, why["position"]!.GetValue<int>());
        Assert.Equal("pendant ses dates, passe avant une signature permanente", why["why"]!.GetValue<string>());
    }

    [Fact]
    public async Task Affectations_mal_formees_refusees_par_les_nouvelles_api()
    {
        await using ServerFixture server = await StartConservatoire();
        using HttpClient client = server.Client();
        foreach (string path in new[] { "/api/rules/summary", "/api/rules/timeline" })
        {
            HttpResponseMessage response = await client.PostAsync(path, Body(new JsonObject { ["rules"] = null, ["index"] = 0, ["dates"] = new JsonArray("2027-01-01") }));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        HttpResponseMessage compare = await client.PostAsync("/api/rules/compare", Body(new JsonObject { ["before"] = ConservatoireRules(), ["after"] = null }));
        Assert.Equal(HttpStatusCode.BadRequest, compare.StatusCode);
    }
}
