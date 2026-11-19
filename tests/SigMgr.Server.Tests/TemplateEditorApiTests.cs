using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>API de l'éditeur de modèles : liste détaillée, renommage, duplication, suppression contrôlée, aperçu.</summary>
public sealed class TemplateEditorApiTests
{
    private static async Task<JsonNode> Json(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        return JsonNode.Parse(body) ?? throw new InvalidOperationException("Réponse vide");
    }

    private static StringContent Body(JsonNode node) => new(node.ToJsonString(), Encoding.UTF8, "application/json");

    [Fact]
    public async Task Liste_detaillee_avec_usage_et_miniature()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        JsonArray list = (await Json(await client.GetAsync("/api/templates/overview"))).AsArray();
        Assert.Equal(3, list.Count);

        JsonNode classic = list.Single(t => t!["id"]!.GetValue<string>() == "classique")!;
        Assert.Equal(3, classic["persons"]!.GetValue<int>()); // Alice, Chloé, Emma
        Assert.Equal("Tous les utilisateurs", Assert.Single(classic["rules"]!.AsArray())!["name"]!.GetValue<string>());
        Assert.Equal(0, classic["errors"]!.GetValue<int>());
        Assert.False(classic["isExpert"]!.GetValue<bool>());
        string thumbnail = classic["thumbnail"]!.GetValue<string>();
        Assert.Contains("Alice Martin", thumbnail, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", thumbnail, StringComparison.OrdinalIgnoreCase);

        JsonNode commercial = list.Single(t => t!["id"]!.GetValue<string>() == "commercial")!;
        Assert.Equal(2, commercial["persons"]!.GetValue<int>()); // Bruno, David
        Assert.Contains("Bruno Leroy", commercial["thumbnail"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(1, list.Single(t => t!["id"]!.GetValue<string>() == "boite-partagee")!["persons"]!.GetValue<int>());
    }

    [Fact]
    public async Task Modele_avec_erreurs_liste_sans_miniature()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        JsonNode created = await Json(await client.PostAsJsonAsync("/api/templates", new { name = "Brouillon" }));
        created["blocks"] = new JsonArray(new JsonObject { ["type"] = "image", ["source"] = "", ["altText"] = "", ["widthPx"] = 10, ["heightPx"] = 10 });
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync("/api/templates/" + created["id"], Body(created))).StatusCode);

        JsonNode draft = (await Json(await client.GetAsync("/api/templates/overview"))).AsArray().Single(t => t!["name"]!.GetValue<string>() == "Brouillon")!;
        Assert.True(draft["errors"]!.GetValue<int>() >= 2);
        Assert.Null(draft["thumbnail"]);
        Assert.Equal(0, draft["persons"]!.GetValue<int>());
        Assert.Empty(draft["rules"]!.AsArray());
    }

    [Fact]
    public async Task Renommage_controle()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        HttpResponseMessage ok = await client.PutAsJsonAsync("/api/templates/classique/name", new { name = "  Signature générale  " });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("Signature générale", (await Json(await client.GetAsync("/api/templates/classique")))["name"]!.GetValue<string>());

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/templates/classique/name", new { name = "   " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/templates/classique/name", new { name = new string('a', 81) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/templates/classique/name", new { name = "a\u0000b" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/templates/inconnu/name", new { name = "X" })).StatusCode);

        using HttpClient noCsrf = server.Client(withCsrfHeader: false);
        Assert.NotEqual(HttpStatusCode.OK, (await noCsrf.PutAsJsonAsync("/api/templates/classique/name", new { name = "Piratage" })).StatusCode);
        Assert.Equal("Signature générale", (await Json(await client.GetAsync("/api/templates/classique")))["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task Duplication_avec_nom_unique()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        JsonNode first = await Json(await client.PostAsJsonAsync("/api/templates", new { name = "Copie de Signature classique", copyFrom = "classique" }));
        JsonNode second = await Json(await client.PostAsJsonAsync("/api/templates", new { name = "Copie de Signature classique", copyFrom = "classique" }));
        Assert.Equal("Copie de Signature classique", first["name"]!.GetValue<string>());
        Assert.Equal("Copie de Signature classique (2)", second["name"]!.GetValue<string>());
        Assert.NotEqual(first["id"]!.GetValue<string>(), second["id"]!.GetValue<string>());
        Assert.Equal(
            (await Json(await client.GetAsync("/api/templates/classique")))["blocks"]!.ToJsonString(),
            second["blocks"]!.ToJsonString());

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/templates", new { name = "X", copyFrom = "inconnu" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/templates", new { name = new string('x', 200) })).StatusCode);
    }

    [Fact]
    public async Task Suppression_refusee_avec_le_nom_des_regles()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        HttpResponseMessage refused = await client.DeleteAsync("/api/templates/commercial");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("« Équipe commerciale »", (await Json(refused))["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/templates/inconnu")).StatusCode);
        Assert.Equal(3, (await Json(await client.GetAsync("/api/templates"))).AsArray().Count);
    }

    [Fact]
    public async Task Enregistrement_refuse_sans_nom_ou_trop_volumineux()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        JsonNode template = await Json(await client.GetAsync("/api/templates/classique"));
        template["name"] = "";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync("/api/templates/classique", Body(template))).StatusCode);

        template["name"] = "Énorme";
        var blocks = new JsonArray();
        for (int i = 0; i < 500; i++)
        {
            blocks.Add(new JsonObject { ["type"] = "text", ["text"] = "x" });
        }

        template["blocks"] = blocks;
        HttpResponseMessage tooBig = await client.PutAsync("/api/templates/classique", Body(template));
        Assert.Equal(HttpStatusCode.BadRequest, tooBig.StatusCode);
        Assert.Equal("Signature classique", (await Json(await client.GetAsync("/api/templates/classique")))["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task Apercu_par_personne_avec_banniere_reseaux_et_conditions()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        JsonNode template = JsonNode.Parse("""
            {"id":"x","name":"Campagne","blocks":[
              {"type":"text","text":"{{displayName}}"},
              {"type":"text","text":"Équipe commerciale","conditions":[{"field":"department","operator":"EqualsValue","value":"ventes"}]},
              {"type":"columns","columns":[
                {"widthPx":120,"verticalAlign":"Middle","paddingRightPx":12,"blocks":[{"type":"text","text":"Colonne A"}]},
                {"blocks":[{"type":"social","iconSizePx":20,"items":[{"label":"LinkedIn","url":"https://www.linkedin.com/company/exemple"}]}]}]},
              {"type":"banner","source":"https://cdn.exemple.fr/b.png","altText":"Salon 2027","widthPx":480,"heightPx":90,"linkUrl":"https://www.exemple.fr/salon"}
            ]}
            """)!;

        async Task<JsonNode> Preview(string person) =>
            await Json(await client.PostAsync("/api/preview", Body(new JsonObject { ["template"] = template.DeepClone(), ["personId"] = person })));

        JsonNode bruno = await Preview("bruno.leroy@exemple.fr");
        JsonNode alice = await Preview("alice.martin@exemple.fr");
        Assert.True(bruno["ok"]!.GetValue<bool>());
        Assert.Contains("Équipe commerciale", bruno["text"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.DoesNotContain("Équipe commerciale", alice["text"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains("Salon 2027 (https://www.exemple.fr/salon)", alice["text"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains("width=\"120\"", alice["html"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains(">LinkedIn</a>", alice["html"]!.GetValue<string>(), StringComparison.Ordinal);

        template["blocks"]![1]!["conditions"]![0]!["value"] = "";
        JsonNode invalid = await Preview("alice.martin@exemple.fr");
        Assert.False(invalid["ok"]!.GetValue<bool>());
        JsonNode issue = Assert.Single(invalid["issues"]!.AsArray())!;
        Assert.Equal("Bloc 2", issue["location"]!.GetValue<string>());
    }
}
