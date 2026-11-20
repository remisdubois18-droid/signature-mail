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

/// <summary>
/// Chantier UX Annuaire : fiche de consultation (explication, état de publication), signature prévue de la liste,
/// erreurs rattachées au champ, aperçu d'import consultable en entier.
/// </summary>
public sealed class DirectoryPeopleUxTests
{
    private static async Task<JsonNode> Json(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync()) ?? throw new InvalidOperationException("Réponse vide");

    private static async Task<ServerFixture> Start()
    {
        var server = new ServerFixture();
        await server.InitializeAsync();
        return server;
    }

    private static Task<HttpResponseMessage> Details(HttpClient client, string id) =>
        client.GetAsync("/api/directory/people/" + Uri.EscapeDataString(id) + "/details");

    [Fact]
    public async Task Fiche_explique_l_affectation_de_groupe_prioritaire_et_l_etat_de_publication()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();

        JsonNode bruno = await Json(await Details(client, "bruno.leroy@exemple.fr"));
        JsonNode explanation = bruno["explanation"]!;
        Assert.Equal("applied", explanation["status"]!.GetValue<string>());
        Assert.Equal("Bruno", explanation["givenName"]!.GetValue<string>());
        Assert.Equal("ventes", explanation["rule"]!["id"]!.GetValue<string>());
        Assert.Equal("Group", explanation["rule"]!["targetKind"]!.GetValue<string>());
        Assert.Equal("Équipe commerciale", explanation["rule"]!["templateName"]!.GetValue<string>());
        Assert.Equal("Ventes", explanation["group"]!.GetValue<string>());
        Assert.Contains(explanation["overridden"]!.AsArray(), r => r!["id"]!.GetValue<string>() == "defaut");
        Assert.Contains("Bruno Leroy", bruno["previewHtml"]!.GetValue<string>(), StringComparison.Ordinal);
        JsonNode address = bruno["addresses"]!.AsArray().Single()!;
        Assert.True(address["primary"]!.GetValue<bool>());
        Assert.Equal("commercial", address["planned"]!["templateId"]!.GetValue<string>());
        Assert.Equal("never", address["publication"]!.GetValue<string>());
        Assert.Equal(0, bruno["lastPublishedVersion"]!.GetValue<long>());

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);
        address = (await Json(await Details(client, "bruno.leroy@exemple.fr")))["addresses"]!.AsArray().Single()!;
        Assert.Equal("same", address["publication"]!.GetValue<string>());
        Assert.Equal("commercial", address["published"]!["templateId"]!.GetValue<string>());

        // Fiche modifiée sans publier : la prochaine publication changera sa signature.
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/directory/people/bruno.leroy%40exemple.fr", new
        {
            email = "bruno.leroy@exemple.fr",
            kind = "User",
            enabled = true,
            groups = new[] { "Ventes" },
            fields = new { givenName = "Bruno", surname = "Leroy", jobTitle = "Directeur commercial", mobile = "+33 6 98 76 54 32" },
        })).StatusCode);
        address = (await Json(await Details(client, "bruno.leroy@exemple.fr")))["addresses"]!.AsArray().Single()!;
        Assert.Equal("pending", address["publication"]!.GetValue<string>());
        Assert.Contains("Modifications non publiées", address["publicationDetail"]!.GetValue<string>(), StringComparison.Ordinal);

        // Retiré du groupe Ventes : la version publiée donne encore « Équipe commerciale ».
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/directory/people/bruno.leroy%40exemple.fr", new
        {
            email = "bruno.leroy@exemple.fr",
            kind = "User",
            enabled = true,
            groups = Array.Empty<string>(),
            fields = new { givenName = "Bruno", surname = "Leroy" },
        })).StatusCode);
        JsonNode moved = await Json(await Details(client, "bruno.leroy@exemple.fr"));
        Assert.Equal("All", moved["explanation"]!["rule"]!["targetKind"]!.GetValue<string>());
        Assert.Contains("« Équipe commerciale »", moved["addresses"]![0]!["publicationDetail"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains("« Signature classique »", moved["addresses"]![0]!["publicationDetail"]!.GetValue<string>(), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.NotFound, (await Details(client, "inconnu@exemple.fr")).StatusCode);
    }

    [Fact]
    public async Task Fiche_signale_exception_campagne_a_venir_personne_desactivee_et_champs_ad()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        JsonArray rules = (await Json(await client.GetAsync("/api/rules")))["rules"]!.AsArray();
        string tomorrow = DateTime.Today.AddDays(10).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        string later = DateTime.Today.AddDays(20).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        rules.Insert(0, new JsonObject
        {
            ["id"] = "salon", ["name"] = "Salon", ["priority"] = 1, ["enabled"] = true,
            ["target"] = new JsonObject { ["kind"] = "Group", ["value"] = "Ventes" },
            ["exclusions"] = new JsonArray(new JsonObject { ["kind"] = "User", ["value"] = "david.nguyen@exemple.fr" }),
            ["action"] = "ApplyTemplate", ["templateId"] = "classique", ["lock"] = "Enforced",
            ["validFrom"] = tomorrow, ["validUntil"] = later,
        });
        rules.Insert(1, new JsonObject
        {
            ["id"] = "sauf-david", ["name"] = "Ventes sauf David", ["priority"] = 2, ["enabled"] = true,
            ["target"] = new JsonObject { ["kind"] = "Group", ["value"] = "Ventes" },
            ["exclusions"] = new JsonArray(new JsonObject { ["kind"] = "User", ["value"] = "david.nguyen@exemple.fr" }),
            ["action"] = "ApplyTemplate", ["templateId"] = "commercial", ["lock"] = "Enforced",
        });
        for (int i = 0; i < rules.Count; i++)
        {
            rules[i]!["priority"] = i + 1;
        }

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync("/api/rules", new StringContent(rules.ToJsonString(), Encoding.UTF8, "application/json"))).StatusCode);

        JsonNode bruno = (await Json(await Details(client, "bruno.leroy@exemple.fr")))["explanation"]!;
        Assert.Equal("sauf-david", bruno["rule"]!["id"]!.GetValue<string>());
        JsonNode salon = bruno["notInPeriod"]!.AsArray().Single()!;
        Assert.Equal("salon", salon["id"]!.GetValue<string>());
        Assert.Equal(tomorrow, salon["validFrom"]!.GetValue<string>());

        JsonNode david = (await Json(await Details(client, "david.nguyen@exemple.fr")))["explanation"]!;
        Assert.Equal("ventes", david["rule"]!["id"]!.GetValue<string>());
        Assert.Contains(david["excludedBy"]!.AsArray(), r => r!["id"]!.GetValue<string>() == "sauf-david");

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/directory/people/emma.petit%40exemple.fr", new
        {
            email = "emma.petit@exemple.fr", kind = "User", enabled = false, groups = new[] { "RH" }, fields = new { displayName = "Emma Petit" },
        })).StatusCode);
        JsonNode emma = await Json(await Details(client, "emma.petit@exemple.fr"));
        Assert.Equal("disabled", emma["explanation"]!["status"]!.GetValue<string>());
        Assert.Null(emma["previewHtml"]);
        Assert.Empty(emma["managedAttributes"]!.AsObject());
    }

    [Fact]
    public async Task Signature_prevue_de_chaque_personne_pour_la_liste()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/directory/people/emma.petit%40exemple.fr", new
        {
            email = "emma.petit@exemple.fr", kind = "User", enabled = false, groups = new[] { "RH" }, fields = new { displayName = "Emma Petit" },
        })).StatusCode);

        JsonArray planned = (await Json(await client.GetAsync("/api/directory/signatures"))).AsArray();
        Assert.Equal(7, planned.Count);
        JsonNode Of(string id) => planned.Single(p => p!["personId"]!.GetValue<string>() == id)!;
        Assert.Equal("Équipe commerciale", Of("bruno.leroy@exemple.fr")["templateName"]!.GetValue<string>());
        Assert.Equal("Signature classique", Of("alice.martin@exemple.fr")["templateName"]!.GetValue<string>());
        Assert.True(Of("noreply@exemple.fr")["none"]!.GetValue<bool>());
        Assert.Contains("Comptes techniques", Of("noreply@exemple.fr")["reason"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.True(Of("emma.petit@exemple.fr")["none"]!.GetValue<bool>());
        Assert.Equal("désactivée", Of("emma.petit@exemple.fr")["reason"]!.GetValue<string>());
    }

    [Fact]
    public async Task Erreurs_de_saisie_rattachees_au_champ()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        async Task<string?> FieldOf(object person, HttpStatusCode expected)
        {
            HttpResponseMessage r = await client.PostAsJsonAsync("/api/directory/people", person);
            Assert.Equal(expected, r.StatusCode);
            return (await Json(r))["field"]?.GetValue<string>();
        }

        Assert.Equal("email", await FieldOf(new { email = "pas-une-adresse" }, HttpStatusCode.BadRequest));
        Assert.Equal("aliases", await FieldOf(new { email = "a.b@exemple.fr", aliases = new[] { "pas-un-alias" } }, HttpStatusCode.BadRequest));
        Assert.Equal("jobTitle", await FieldOf(new { email = "a.b@exemple.fr", fields = new { jobTitle = new string('x', 300) } }, HttpStatusCode.BadRequest));
        Assert.Equal("groups", await FieldOf(new { email = "a.b@exemple.fr", groups = new[] { new string('g', 200) } }, HttpStatusCode.BadRequest));
        Assert.Equal("email", await FieldOf(new { email = "bruno.leroy@exemple.fr" }, HttpStatusCode.Conflict));
        Assert.Equal("aliases", await FieldOf(new { email = "nouveau@exemple.fr", aliases = new[] { "alice.martin@exemple.fr" } }, HttpStatusCode.Conflict));

        // Le message reste lisible (pas de « (Parameter …) » ajouté).
        HttpResponseMessage invalid = await client.PostAsJsonAsync("/api/directory/people", new { email = "pas-une-adresse" });
        Assert.Equal("Adresse e-mail invalide : « pas-une-adresse ».", (await Json(invalid))["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task Apercu_d_import_consultable_en_entier_categorie_par_categorie()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        var initial = new StringBuilder("Adresse e-mail;Prénom;Nom;Service\r\n");
        for (int i = 0; i < 100; i++)
        {
            initial.Append("agent").Append(i).Append("@ville.example;Agent;N").Append(i).Append(";Conservatoire\r\n");
        }

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/directory/import", new ByteArrayContent(Encoding.UTF8.GetBytes(initial.ToString())))).StatusCode);

        // 80 désactivations et 1 100 ajouts : les 80 restent toutes visibles malgré la limite d'affichage.
        var next = new StringBuilder("Adresse e-mail;Prénom;Nom;Service;Actif\r\n");
        for (int i = 0; i < 100; i++)
        {
            next.Append("agent").Append(i).Append("@ville.example;Agent;N").Append(i).Append(";Conservatoire;").Append(i < 80 ? "non" : "oui").Append("\r\n");
        }

        for (int i = 0; i < 1100; i++)
        {
            next.Append("nouveau").Append(i).Append("@ville.example;Nouveau;N").Append(i).Append(";Musées;oui\r\n");
        }

        HttpResponseMessage response = await client.PostAsync("/api/directory/import/preview?mode=merge", new ByteArrayContent(Encoding.UTF8.GetBytes(next.ToString())));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonNode preview = await Json(response);
        Assert.Equal(80, preview["disabled"]!.GetValue<int>());
        Assert.Equal(1100, preview["added"]!.GetValue<int>());
        JsonArray shown = preview["changes"]!.AsArray();
        Assert.Equal(80, shown.Count(c => c!["kind"]!.GetValue<string>() == "Disabled"));
        Assert.Equal(ServerApp.MaxChangesShown, shown.Count(c => c!["kind"]!.GetValue<string>() == "Added"));

        string token = preview["token"]!.GetValue<string>();
        JsonNode rest = await Json(await client.GetAsync("/api/directory/changes/" + token + "?kind=Added&offset=" + ServerApp.MaxChangesShown));
        Assert.Equal(1100, rest["total"]!.GetValue<int>());
        Assert.Equal(100, rest["changes"]!.AsArray().Count);
        Assert.All(rest["changes"]!.AsArray(), c => Assert.Equal("Added", c!["kind"]!.GetValue<string>()));
        JsonNode disabled = await Json(await client.GetAsync("/api/directory/changes/" + token + "?kind=Disabled"));
        Assert.Equal(80, disabled["changes"]!.AsArray().Count);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/directory/changes/" + token + "?kind=Autre")).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await client.GetAsync("/api/directory/changes/0123456789abcdef0123456789abcdef?kind=Added")).StatusCode);
    }
}
