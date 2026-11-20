using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// Revue d'impact avant publication et retour arrière : bilan calculé sur ce qui est enregistré, adresses citées
/// nominativement (changements, pertes, nouvelles), jeton qui empêche de publier une configuration modifiée depuis la
/// vérification, compteurs de postes qui ne déclarent jamais « à jour » avant toute publication.
/// </summary>
public sealed class PublicationReviewTests
{
    private static async Task<JsonNode> Json(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, response.StatusCode + " : " + body);
        return JsonNode.Parse(body)!;
    }

    private static StringContent Body(JsonNode node) => new(node.ToJsonString(), Encoding.UTF8, "application/json");

    private static async Task<JsonArray> Rules(HttpClient client) => (await Json(await client.GetAsync("/api/rules")))["rules"]!.AsArray();

    private static async Task<JsonNode> Review(HttpClient client) => await Json(await client.GetAsync("/api/publications/review"));

    private static JsonArray List(JsonNode review, string name) => review["addresses"]![name]!.AsArray();

    private static async Task<ServerFixture> Start()
    {
        var server = new ServerFixture();
        await server.InitializeAsync();
        return server;
    }

    [Fact]
    public async Task Premiere_publication_toutes_les_adresses_recoivent_une_signature()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        JsonNode review = await Review(client);
        Assert.Equal(0, review["lastPublishedVersion"]!.GetValue<long>());
        Assert.Equal(1, review["nextVersion"]!.GetValue<long>());
        Assert.True(review["canPublish"]!.GetValue<bool>());
        Assert.False(string.IsNullOrEmpty(review["token"]!.GetValue<string>()));
        JsonNode addresses = review["addresses"]!;
        Assert.Equal(0, addresses["losingCount"]!.GetValue<int>());
        Assert.Equal(addresses["withSignature"]!.GetValue<int>(), addresses["gainingCount"]!.GetValue<int>());
        Assert.Contains(List(review, "gaining"), a => a!["address"]!.GetValue<string>() == "alice.martin@exemple.fr" && a["name"]!.GetValue<string>() == "Alice Martin");
    }

    [Fact]
    public async Task Changements_et_pertes_cites_nominativement_avec_le_motif()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        await Json(await client.PostAsync("/api/publish", null));

        // Ventes → signature classique (changement) ; Emma désactivée (perte) ; règle « aucune signature » pour Chloé (perte).
        JsonArray rules = await Rules(client);
        rules.Single(r => r!["id"]!.GetValue<string>() == "ventes")!["templateId"] = "classique";
        rules.Insert(0, new JsonObject
        {
            ["name"] = "Direction sans signature", ["priority"] = 0, ["enabled"] = true,
            ["target"] = new JsonObject { ["kind"] = "User", ["value"] = "chloe.dubois@exemple.fr" },
            ["action"] = "NoSignature", ["lock"] = "Enforced",
        });
        for (int i = 0; i < rules.Count; i++)
        {
            rules[i]!["priority"] = i + 1;
        }

        await Json(await client.PutAsync("/api/rules", Body(rules)));
        JsonNode emma = (await Json(await client.GetAsync("/api/directory"))).AsArray().Single(p => p!["email"]!.GetValue<string>() == "emma.petit@exemple.fr")!;
        Assert.True((await client.PutAsJsonAsync("/api/directory/people/" + emma["id"]!.GetValue<string>(), new { email = "emma.petit@exemple.fr", enabled = false })).IsSuccessStatusCode);

        JsonNode review = await Review(client);
        Assert.True(review["hasUnpublishedChanges"]!.GetValue<bool>());
        JsonNode bruno = List(review, "changed").Single(a => a!["address"]!.GetValue<string>() == "bruno.leroy@exemple.fr")!;
        Assert.Equal("template", bruno["change"]!.GetValue<string>());
        Assert.Equal("Équipe commerciale", bruno["before"]!["templateName"]!.GetValue<string>());
        Assert.Equal("Signature classique", bruno["after"]!["templateName"]!.GetValue<string>());

        JsonArray losing = List(review, "losing");
        Assert.Equal(2, review["addresses"]!["losingCount"]!.GetValue<int>());
        Assert.Contains(losing, a => a!["address"]!.GetValue<string>() == "emma.petit@exemple.fr" && a["detail"]!.GetValue<string>().Contains("désactivée", System.StringComparison.Ordinal));
        Assert.Contains(losing, a => a!["address"]!.GetValue<string>() == "chloe.dubois@exemple.fr" && a["detail"]!.GetValue<string>().Contains("Direction sans signature", System.StringComparison.Ordinal));

        // Exemple avant / après pour Bruno.
        JsonNode example = await Json(await client.GetAsync("/api/publications/review/example?address=bruno.leroy%40exemple.fr"));
        Assert.Equal("Bruno Leroy", example["name"]!.GetValue<string>());
        Assert.Equal("Équipe commerciale", example["before"]!["templateName"]!.GetValue<string>());
        Assert.Equal("Signature classique", example["after"]!["templateName"]!.GetValue<string>());
        Assert.Contains("Bruno Leroy", example["after"]!["html"]!.GetValue<string>(), System.StringComparison.Ordinal);
        Assert.False(example["same"]!.GetValue<bool>());
        Assert.True((await Json(await client.GetAsync("/api/publications/review/example?address=alice.martin%40exemple.fr")))["same"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Configuration_modifiee_apres_la_verification_publication_refusee()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        string token = (await Review(client))["token"]!.GetValue<string>();

        // Un collègue enregistre une modification entre la vérification et la confirmation.
        JsonArray rules = await Rules(client);
        rules[0]!["name"] = "Renommée par un collègue";
        await Json(await client.PutAsync("/api/rules", Body(rules)));

        HttpResponseMessage refused = await client.PostAsJsonAsync("/api/publish", new { reviewToken = token });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(0, (await Json(await client.GetAsync("/api/status")))["lastPublishedVersion"]!.GetValue<long>());

        // Bilan actualisé : nouveau jeton, publication acceptée.
        string fresh = (await Review(client))["token"]!.GetValue<string>();
        Assert.NotEqual(token, fresh);
        Assert.Equal(1, (await Json(await client.PostAsJsonAsync("/api/publish", new { reviewToken = fresh })))["version"]!.GetValue<long>());

        // Jeton périmé par une publication faite ailleurs.
        string afterFirst = (await Review(client))["token"]!.GetValue<string>();
        await Json(await client.PostAsync("/api/publish", null));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/publish", new { reviewToken = afterFirst })).StatusCode);
    }

    [Fact]
    public async Task Retour_arriere_montre_les_nouvelles_personnes_et_les_modifications_en_attente()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        await Json(await client.PostAsync("/api/publish", null));
        JsonArray rules = await Rules(client);
        rules.Single(r => r!["id"]!.GetValue<string>() == "ventes")!["templateId"] = "classique";
        await Json(await client.PutAsync("/api/rules", Body(rules)));
        await Json(await client.PostAsync("/api/publish", null));

        // Arrivée d'une personne dans le groupe Ventes, et une modification d'affectation non publiée.
        Assert.True((await client.PostAsJsonAsync("/api/directory/people", new { email = "nina.roy@exemple.fr", groups = new[] { "Ventes" }, fields = new { displayName = "Nina Roy" } })).IsSuccessStatusCode);
        rules = await Rules(client);
        rules[0]!["name"] = "Comptes techniques (en cours)";
        await Json(await client.PutAsync("/api/rules", Body(rules)));

        JsonNode preview = await Json(await client.GetAsync("/api/publications/1/restore/preview"));
        Assert.Equal(1, preview["restoredVersion"]!.GetValue<long>());
        Assert.Equal(3, preview["nextVersion"]!.GetValue<long>());
        Assert.True(preview["canPublish"]!.GetValue<bool>());
        JsonNode nina = preview["newcomers"]!.AsArray().Single(n => n!["address"]!.GetValue<string>() == "nina.roy@exemple.fr")!;
        Assert.Equal("Équipe commerciale", nina["signature"]!["templateName"]!.GetValue<string>());
        Assert.Contains("rules", preview["pendingReplaced"]!.AsArray().Select(p => p!.GetValue<string>()));
        Assert.Contains("directory", preview["pendingPublished"]!.AsArray().Select(p => p!.GetValue<string>()));
        Assert.Contains(preview["addresses"]!["changed"]!.AsArray(), a => a!["address"]!.GetValue<string>() == "bruno.leroy@exemple.fr");

        // Jeton périmé : refus ; jeton du bilan : version 3.
        HttpResponseMessage outdated = await client.PostAsJsonAsync("/api/publications/1/restore", new { reviewToken = "0000" });
        Assert.Equal(HttpStatusCode.Conflict, outdated.StatusCode);
        JsonNode restored = await Json(await client.PostAsJsonAsync("/api/publications/1/restore", new { reviewToken = preview["token"]!.GetValue<string>() }));
        Assert.Equal(3, restored["version"]!.GetValue<long>());

        // Version déjà en place : pas de bilan.
        Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync("/api/publications/3/restore/preview")).StatusCode);
    }

    [Fact]
    public async Task Inserer_une_affectation_ne_marque_pas_les_autres_comme_deplacees()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        await Json(await client.PostAsync("/api/publish", null));
        JsonArray rules = await Rules(client);
        rules.Insert(1, new JsonObject
        {
            ["name"] = "Campagne", ["priority"] = 0, ["enabled"] = true,
            ["target"] = new JsonObject { ["kind"] = "Group", ["value"] = "Ventes" },
            ["action"] = "ApplyTemplate", ["templateId"] = "classique", ["lock"] = "Enforced",
        });
        for (int i = 0; i < rules.Count; i++)
        {
            rules[i]!["priority"] = (i + 1) * 10;
        }

        await Json(await client.PutAsync("/api/rules", Body(rules)));
        JsonNode changes = (await Review(client))["changes"]!["rules"]!;
        Assert.Equal(1, changes["added"]!.GetValue<int>());
        Assert.Equal(0, changes["modified"]!.GetValue<int>());
    }

    [Fact]
    public async Task Aucun_poste_a_jour_tant_que_rien_n_est_publie()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        string agentId = new('e', 32);
        Assert.True((await client.PostAsJsonAsync("/api/agent/checkin", new { agentId, machine = "PC-1", user = "u", officeVersion = "16.0", accounts = new[] { "alice.martin@exemple.fr" }, activeVersion = 0 })).IsSuccessStatusCode);
        Assert.True((await client.PostAsJsonAsync("/api/agent/report", new { agentId, appliedVersion = 0, accounts = System.Array.Empty<object>(), corrections = 0, message = "" })).IsSuccessStatusCode);
        JsonNode summary = (await Json(await client.GetAsync("/api/agents")))["summary"]!;
        Assert.Equal(0, summary["upToDate"]!.GetValue<int>());
        Assert.Equal(1, summary["nothingApplied"]!.GetValue<int>());

        await Json(await client.PostAsync("/api/publish", null));
        Assert.True((await client.PostAsJsonAsync("/api/agent/report", new { agentId, appliedVersion = 1, accounts = System.Array.Empty<object>(), corrections = 0, message = "" })).IsSuccessStatusCode);
        Assert.Equal(1, (await Json(await client.GetAsync("/api/agents")))["summary"]!["upToDate"]!.GetValue<int>());
    }
}
