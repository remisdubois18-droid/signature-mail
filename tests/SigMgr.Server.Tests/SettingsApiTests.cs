using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>Paramètres de l'organisation et indicateur « modifications non publiées » (chantier admin-ux).</summary>
public sealed class SettingsApiTests
{
    private static async Task<JsonNode> Json(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        return JsonNode.Parse(body) ?? throw new InvalidOperationException("Réponse vide");
    }

    private static async Task<ServerFixture> StartAsync()
    {
        var server = new ServerFixture();
        await server.InitializeAsync();
        return server;
    }

    [Fact]
    public async Task Parametres_par_defaut_puis_enregistres_et_visibles_dans_le_statut()
    {
        ServerFixture server = await StartAsync();
        await using (server.ConfigureAwait(true))
        {
            using HttpClient client = server.Client();
            JsonNode initial = await Json(await client.GetAsync("/api/settings"));
            Assert.Equal(string.Empty, initial["settings"]!["organizationName"]!.GetValue<string>());
            Assert.True(initial["settings"]!["confirmBeforePublish"]!.GetValue<bool>());
            Assert.Contains("Europe/Paris", initial["timeZones"]!.AsArray().Select(z => z!["id"]!.GetValue<string>()));
            Assert.Contains("company", initial["defaultableFields"]!.AsArray().Select(f => f!.GetValue<string>()));

            HttpResponseMessage put = await client.PutAsJsonAsync("/api/settings", new
            {
                organizationName = "  Ma Société  ",
                defaults = new { Website = "www.ma-societe.fr", city = "Lyon", country = "" },
                timeZone = "Europe/Paris",
                confirmBeforePublish = false,
                remindUnpublished = true,
            });
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            JsonNode saved = (await Json(put))["settings"]!;
            Assert.Equal("Ma Société", saved["organizationName"]!.GetValue<string>());
            Assert.Equal("www.ma-societe.fr", saved["defaults"]!["website"]!.GetValue<string>());
            Assert.Null(saved["defaults"]!["country"]);

            JsonNode status = await Json(await client.GetAsync("/api/status"));
            Assert.Equal("Ma Société", status["organizationName"]!.GetValue<string>());
            Assert.False(status["confirmBeforePublish"]!.GetValue<bool>());
        }
    }

    [Theory]
    [InlineData("{\"organizationName\":\"x\",\"timeZone\":\"Mars/Olympus\"}")]
    [InlineData("{\"defaults\":{\"motDePasse\":\"secret\"}}")]
    [InlineData("{\"defaults\":{\"city\":\"Ly\\non\"}}")]
    [InlineData("{\"defaults\":{\"website\":\"www.exemple.fr\\\" onclick=\\\"x\"}}")]
    [InlineData("{\"organizationName\":\"\\u0007cloche\"}")]
    public async Task Parametres_invalides_refuses(string body)
    {
        ServerFixture server = await StartAsync();
        await using (server.ConfigureAwait(true))
        {
            using HttpClient client = server.Client();
            using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            HttpResponseMessage response = await client.PutAsync("/api/settings", content);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.False(string.IsNullOrWhiteSpace((await Json(response))["message"]!.GetValue<string>()));
        }
    }

    [Fact]
    public async Task Nom_trop_long_refuse_et_modification_sans_en_tete_anti_csrf_refusee()
    {
        ServerFixture server = await StartAsync();
        await using (server.ConfigureAwait(true))
        {
            using HttpClient client = server.Client();
            HttpResponseMessage tooLong = await client.PutAsJsonAsync("/api/settings", new { organizationName = new string('a', 101) });
            Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);

            using HttpClient noCsrf = server.Client(withCsrfHeader: false);
            HttpResponseMessage forbidden = await noCsrf.PutAsJsonAsync("/api/settings", new { organizationName = "Pirate" });
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }
    }

    [Fact]
    public async Task Informations_par_defaut_completent_les_signatures_sans_modifier_l_annuaire()
    {
        ServerFixture server = await StartAsync();
        await using (server.ConfigureAwait(true))
        {
            using HttpClient client = server.Client();
            const string standard = "+33 1 99 88 77 66";
            string before = (await Json(await client.GetAsync("/api/signature?address=bruno.leroy%40exemple.fr")))["html"]!.GetValue<string>();
            Assert.DoesNotContain(standard, before, StringComparison.Ordinal);

            Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/settings", new { defaults = new { telephone = standard } })).StatusCode);

            // Bruno n'a pas de téléphone dans l'annuaire : le standard s'affiche.
            string after = (await Json(await client.GetAsync("/api/signature?address=bruno.leroy%40exemple.fr")))["html"]!.GetValue<string>();
            Assert.Contains(standard, after, StringComparison.Ordinal);

            // Alice a son propre numéro : il est conservé.
            string alice = (await Json(await client.GetAsync("/api/signature?address=alice.martin%40exemple.fr")))["html"]!.GetValue<string>();
            Assert.DoesNotContain(standard, alice, StringComparison.Ordinal);

            // La compte technique (noreply) n'est pas complété, et la fiche enregistrée reste inchangée.
            JsonNode directory = await Json(await client.GetAsync("/api/directory"));
            JsonNode bruno = directory.AsArray().First(p => p!["email"]!.GetValue<string>() == "bruno.leroy@exemple.fr")!;
            Assert.Null(bruno["fields"]!["telephone"]);
        }
    }

    [Fact]
    public async Task Indicateur_modifications_non_publiees()
    {
        ServerFixture server = await StartAsync();
        await using (server.ConfigureAwait(true))
        {
            using HttpClient client = server.Client();
            JsonNode status = await Json(await client.GetAsync("/api/status"));
            Assert.True(status["hasUnpublishedChanges"]!.GetValue<bool>());
            Assert.Null(status["lastPublishedAtUtc"]?.GetValue<string>());
            Assert.Equal(3, status["stillDemo"]!.AsArray().Count);

            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);
            status = await Json(await client.GetAsync("/api/status"));
            Assert.False(status["hasUnpublishedChanges"]!.GetValue<bool>());
            Assert.Empty(status["unpublishedParts"]!.AsArray());
            Assert.NotNull(status["lastPublishedAtUtc"]);

            // Réglages sans effet sur les signatures (nom, options) : toujours « tout est publié ».
            await client.PutAsJsonAsync("/api/settings", new { organizationName = "Ma Société", confirmBeforePublish = false });
            Assert.False((await Json(await client.GetAsync("/api/status")))["hasUnpublishedChanges"]!.GetValue<bool>());

            // Une règle modifiée : modifications non publiées, partie « rules ».
            JsonNode rules = await Json(await client.GetAsync("/api/rules"));
            JsonArray list = rules["rules"]!.AsArray();
            list[0]!["name"] = "Règle renommée";
            using (var content = new StringContent(list.ToJsonString(), System.Text.Encoding.UTF8, "application/json"))
            {
                Assert.Equal(HttpStatusCode.OK, (await client.PutAsync("/api/rules", content)).StatusCode);
            }

            status = await Json(await client.GetAsync("/api/status"));
            Assert.True(status["hasUnpublishedChanges"]!.GetValue<bool>());
            Assert.Equal(["rules"], status["unpublishedParts"]!.AsArray().Select(p => p!.GetValue<string>()));
            Assert.DoesNotContain("rules", status["stillDemo"]!.AsArray().Select(p => p!.GetValue<string>()));

            // Information par défaut : partie « settings ».
            await client.PutAsJsonAsync("/api/settings", new { defaults = new { city = "Lyon" } });
            status = await Json(await client.GetAsync("/api/status"));
            Assert.Contains("settings", status["unpublishedParts"]!.AsArray().Select(p => p!.GetValue<string>()));

            // Nouvelle publication : de nouveau à jour.
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);
            Assert.False((await Json(await client.GetAsync("/api/status")))["hasUnpublishedChanges"]!.GetValue<bool>());
        }
    }
}
