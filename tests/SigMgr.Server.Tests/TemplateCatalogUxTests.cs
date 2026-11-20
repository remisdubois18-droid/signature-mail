using System;
using System.Globalization;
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
/// Catalogue et création des modèles (chantier UX 2, section 3) : utilisation réelle aujourd'hui et à venir, état de
/// publication, points de départ sans création implicite, brouillon enregistré au premier « Enregistrer », aperçu avec
/// profils d'essai, informations par défaut et lignes masquées expliquées.
/// </summary>
public sealed class TemplateCatalogUxTests
{
    private static async Task<JsonNode> Json(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        return JsonNode.Parse(body) ?? throw new InvalidOperationException("Réponse vide");
    }

    private static StringContent Body(JsonNode node) => new(node.ToJsonString(), Encoding.UTF8, "application/json");

    private static JsonNode Find(JsonNode list, string id) => list.AsArray().Single(t => t!["id"]!.GetValue<string>() == id)!;

    [Fact]
    public async Task Etat_de_publication_jamais_publie_publie_puis_modifie()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        Assert.Equal("new", Find(await Json(await client.GetAsync("/api/templates/overview")), "classique")["state"]!.GetValue<string>());

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);
        JsonNode overview = await Json(await client.GetAsync("/api/templates/overview"));
        Assert.Equal("published", Find(overview, "classique")["state"]!.GetValue<string>());
        Assert.Equal(1, Find(overview, "classique")["publishedVersion"]!.GetValue<long>());

        JsonNode template = await Json(await client.GetAsync("/api/templates/classique"));
        template["style"]!["accentColor"] = "#AA0000";
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync("/api/templates/classique", Body(template))).StatusCode);
        JsonNode created = await Json(await client.PostAsJsonAsync("/api/templates", new { name = "Portes ouvertes", starter = "banniere" }));

        overview = await Json(await client.GetAsync("/api/templates/overview"));
        Assert.Equal("modified", Find(overview, "classique")["state"]!.GetValue<string>());
        Assert.Equal("published", Find(overview, "commercial")["state"]!.GetValue<string>());
        Assert.Equal("new", Find(overview, created["id"]!.GetValue<string>())["state"]!.GetValue<string>());
    }

    [Fact]
    public async Task Utilisation_aujourd_hui_et_a_venir_par_une_affectation_temporaire()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        JsonNode created = await Json(await client.PostAsJsonAsync("/api/templates", new { name = "Portes ouvertes", starter = "banniere" }));
        string id = created["id"]!.GetValue<string>();
        JsonNode usage = await Json(await client.GetAsync("/api/templates/" + id + "/usage"));
        DateOnly today = DateOnly.Parse(usage["today"]!.GetValue<string>(), CultureInfo.InvariantCulture);
        Assert.Equal(0, usage["persons"]!.GetValue<int>());
        Assert.Empty(usage["upcoming"]!.AsArray());
        Assert.Empty(usage["rules"]!.AsArray());

        // Le groupe Ventes (Bruno, David) recevra « Portes ouvertes » du J+10 au J+24 inclus.
        DateOnly from = today.AddDays(10);
        DateOnly until = today.AddDays(24);
        JsonArray rules = (await Json(await client.GetAsync("/api/rules")))["rules"]!.AsArray();
        rules.Insert(0, new JsonObject
        {
            ["name"] = "Portes ouvertes Ventes",
            ["priority"] = 1,
            ["enabled"] = true,
            ["target"] = new JsonObject { ["kind"] = "Group", ["value"] = "Ventes" },
            ["exclusions"] = new JsonArray(),
            ["action"] = "ApplyTemplate",
            ["templateId"] = id,
            ["lock"] = "Enforced",
            ["validFrom"] = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["validUntil"] = until.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        });
        for (int i = 0; i < rules.Count; i++)
        {
            rules[i]!["priority"] = i + 1;
        }

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync("/api/rules", Body(rules))).StatusCode);

        JsonNode card = Find(await Json(await client.GetAsync("/api/templates/overview")), id);
        Assert.Equal(0, card["persons"]!.GetValue<int>());
        JsonArray upcoming = card["upcoming"]!.AsArray();
        Assert.Equal(2, upcoming.Count);
        Assert.Equal(from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), upcoming[0]!["date"]!.GetValue<string>());
        Assert.Equal(2, upcoming[0]!["persons"]!.GetValue<int>());
        Assert.Equal(until.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), upcoming[1]!["date"]!.GetValue<string>());
        Assert.Equal(0, upcoming[1]!["persons"]!.GetValue<int>());
        JsonNode rule = Assert.Single(card["rules"]!.AsArray())!;
        Assert.Equal("Groupe « Ventes »", rule["target"]!.GetValue<string>());
        Assert.True(rule["isTemporary"]!.GetValue<bool>());
        Assert.Contains("Bruno Leroy", card["thumbnail"]!.GetValue<string>(), StringComparison.Ordinal); // personne qui le recevra

        // « Équipe commerciale » perd temporairement ses deux bénéficiaires, puis les retrouve.
        JsonArray commercial = Find(await Json(await client.GetAsync("/api/templates/overview")), "commercial")["upcoming"]!.AsArray();
        Assert.Equal([0, 2], commercial.Select(u => u!["persons"]!.GetValue<int>()));
        Assert.Equal(2, Find(await Json(await client.GetAsync("/api/templates/overview")), "commercial")["persons"]!.GetValue<int>());
    }

    [Fact]
    public async Task Catalogue_banniere_seule_et_images_retirees()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        JsonNode complement = (await Json(await client.GetAsync("/api/templates/starters"))).AsArray()
            .Single(s => s!["id"]!.GetValue<string>() == "complement")!["template"]!.DeepClone();
        complement["removeImages"] = new JsonArray("0123456789abcdef0123456789abcdef.png");
        JsonNode created = await Json(await client.PostAsJsonAsync("/api/templates", new { name = "Noël", template = complement }));

        JsonNode overview = await Json(await client.GetAsync("/api/templates/overview"));
        JsonNode card = Find(overview, created["id"]!.GetValue<string>());
        // Bannière seule (sans la place de la signature personnelle) : le catalogue la montre sous un exemple.
        string addition = card["addition"]!.GetValue<string>();
        Assert.Contains("<img", addition, StringComparison.Ordinal);
        Assert.DoesNotContain("dans Outlook", addition, StringComparison.Ordinal);
        Assert.Contains("dans Outlook", card["thumbnail"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("0123456789abcdef0123456789abcdef.png", Assert.Single(card["removeImages"]!.AsArray())!.GetValue<string>());

        // Signature de l'organisation : pas de bannière seule, aucune image retirée.
        JsonNode classic = Find(overview, "classique");
        Assert.Null(classic["addition"]);
        Assert.Empty(classic["removeImages"]!.AsArray());
    }

    [Fact]
    public async Task Points_de_depart_sans_creation_puis_brouillon_enregistre()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        JsonArray starters = (await Json(await client.GetAsync("/api/templates/starters"))).AsArray();
        Assert.Equal(["institutionnelle", "compacte", "banniere", "vierge", "complement"], starters.Select(s => s!["id"]!.GetValue<string>()));
        foreach (JsonNode? starter in starters)
        {
            Assert.Contains("Alice Martin", starter!["thumbnail"]!.GetValue<string>(), StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(starter["description"]!.GetValue<string>()));
        }

        // Consulter les points de départ ne crée aucun modèle.
        Assert.Equal(3, (await Json(await client.GetAsync("/api/templates"))).AsArray().Count);

        // Les images d'exemple sont servies (miniatures et éditeur).
        string banner = starters.Single(s => s!["id"]!.GetValue<string>() == "banniere")!["template"]!["blocks"]!.AsArray()
            .Single(b => b!["type"]!.GetValue<string>() == "banner")!["source"]!.GetValue<string>();
        Assert.StartsWith("asset:", banner, StringComparison.Ordinal);
        HttpResponseMessage image = await client.GetAsync("/api/assets/" + banner["asset:".Length..]);
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/png", image.Content.Headers.ContentType!.MediaType);

        // Premier « Enregistrer » du brouillon : le contenu préparé dans l'éditeur devient un modèle.
        JsonNode draft = starters.Single(s => s!["id"]!.GetValue<string>() == "banniere")!["template"]!.DeepClone();
        draft["blocks"]!.AsArray().Insert(0, new JsonObject { ["type"] = "text", ["text"] = "Portes ouvertes du Conservatoire" });
        JsonNode created = await Json(await client.PostAsJsonAsync("/api/templates", new { name = "Portes ouvertes", template = draft }));
        Assert.StartsWith("t-", created["id"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("Portes ouvertes", created["name"]!.GetValue<string>());
        JsonNode saved = await Json(await client.GetAsync("/api/templates/" + created["id"]!.GetValue<string>()));
        Assert.Equal("Portes ouvertes du Conservatoire", saved["blocks"]![0]!["text"]!.GetValue<string>());
        Assert.Contains(saved["blocks"]!.AsArray(), b => b!["type"]!.GetValue<string>() == "banner");
        Assert.Equal(4, (await Json(await client.GetAsync("/api/templates"))).AsArray().Count);

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/templates", new { name = "X", starter = "inconnu" })).StatusCode);
    }

    [Fact]
    public async Task Apercu_profils_d_essai_lignes_masquees_et_informations_par_defaut()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        JsonNode classic = await Json(await client.GetAsync("/api/templates/classique"));

        JsonNode noPhone = await Json(await client.PostAsJsonAsync("/api/preview", new { template = classic, testProfile = "sans-telephone" }));
        Assert.True(noPhone["ok"]!.GetValue<bool>());
        Assert.Contains("Jean Martin", noPhone["html"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.DoesNotContain("Mobile :", noPhone["html"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Null(noPhone["personId"]);
        Assert.Equal("profil d'essai « téléphone absent »", noPhone["personLabel"]!.GetValue<string>());
        JsonArray hidden = noPhone["hidden"]!.AsArray();
        Assert.Contains(hidden, h => h!["location"]!.GetValue<string>() == "Bloc 5" && h["reason"]!.GetValue<string>() == "Ligne masquée car le téléphone est vide.");
        Assert.Contains(hidden, h => h!["location"]!.GetValue<string>() == "Bloc 6" && h["reason"]!.GetValue<string>() == "Ligne masquée car le mobile est vide.");

        JsonNode longName = await Json(await client.PostAsJsonAsync("/api/preview", new { template = classic, testProfile = "nom-long" }));
        Assert.Contains("Marie-Christine de La Rochefoucauld-Montmorency", longName["html"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Empty(longName["hidden"]!.AsArray());

        JsonNode shared = await Json(await client.PostAsJsonAsync("/api/preview", new { template = classic, testProfile = "boite-partagee" }));
        Assert.Contains("Accueil", shared["html"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains(shared["hidden"]!.AsArray(), h => h!["reason"]!.GetValue<string>() == "Ligne masquée car le mobile est vide.");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/preview", new { template = classic, testProfile = "pirate" })).StatusCode);

        // Bloc conditionnel et colonnes : emplacement et raison.
        JsonNode conditional = JsonNode.Parse("""
            {"name":"Test","style":{},"blocks":[
              {"type":"columns","columns":[{"blocks":[{"type":"text","text":"Ventes uniquement","conditions":[{"field":"department","operator":"EqualsValue","value":"Ventes"}]}]},
                                           {"blocks":[{"type":"field","label":"Mobile :","value":"{{mobile}}","link":"Phone"}]}]}]}
            """)!;
        JsonNode alice = await Json(await client.PostAsJsonAsync("/api/preview", new { template = conditional, personId = "chloe.dubois@exemple.fr" }));
        Assert.Equal("Chloé Dubois", alice["personLabel"]!.GetValue<string>());
        JsonArray reasons = alice["hidden"]!.AsArray();
        Assert.Contains(reasons, h => h!["location"]!.GetValue<string>() == "Bloc 1 › colonne 1 › Bloc 1" && h["reason"]!.GetValue<string>().Contains("le service vaut « Ventes »", StringComparison.Ordinal));
        Assert.Contains(reasons, h => h!["location"]!.GetValue<string>() == "Bloc 1 › colonne 2 › Bloc 1" && h["reason"]!.GetValue<string>() == "Ligne masquée car le mobile est vide.");

        // Informations par défaut de l'organisation : appliquées dans l'aperçu comme à la publication.
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/settings", new { organizationName = "Exemple", defaults = new { city = "Lyon" }, timeZone = "Europe/Paris", confirmBeforePublish = true, remindUnpublished = true })).StatusCode);
        JsonNode city = JsonNode.Parse("""{"name":"Ville","style":{},"blocks":[{"type":"text","text":"{{displayName}} — {{city}}"}]}""")!;
        JsonNode withDefaults = await Json(await client.PostAsJsonAsync("/api/preview", new { template = city, personId = "alice.martin@exemple.fr" }));
        Assert.Contains("Alice Martin — Lyon", withDefaults["html"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Annuaire_volumineux_catalogue_rapide()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        var csv = new StringBuilder("Adresse e-mail;Prénom;Nom;Service;Groupes\r\n");
        for (int i = 0; i < 3000; i++)
        {
            string group = i % 3 == 0 ? "Ventes" : "Conservatoire";
            csv.Append(CultureInfo.InvariantCulture, $"personne{i}@exemple.fr;Prénom{i};Nom{i};{group};{group}\r\n");
        }

        HttpResponseMessage imported = await client.PostAsync("/api/directory/import", new StringContent(csv.ToString(), Encoding.UTF8, "text/csv"));
        Assert.True(imported.IsSuccessStatusCode, await imported.Content.ReadAsStringAsync());
        var watch = System.Diagnostics.Stopwatch.StartNew();
        JsonNode overview = await Json(await client.GetAsync("/api/templates/overview"));
        watch.Stop();
        Assert.True(Find(overview, "commercial")["persons"]!.GetValue<int>() >= 1000);
        Assert.True(watch.ElapsedMilliseconds < 5000, "Catalogue trop lent : " + watch.ElapsedMilliseconds + " ms");
    }
}
