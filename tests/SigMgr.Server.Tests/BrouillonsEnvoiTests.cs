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
/// Refonte « agir d'abord » : bannière ajoutée sous la signature de chacun (sans la remplacer), brouillon gardé pour plus
/// tard jamais envoyé (même quand un collègue envoie ses changements), envoi explicite qui nomme le brouillon, auteurs.
/// </summary>
public sealed class BrouillonsEnvoiTests
{
    // La campagne de Noël est placée l'an prochain : le bilan prend « aujourd'hui » comme référence une fois la période
    // commencée, donc des dates fixes rendraient le test faux à partir du 1er décembre.
    private static readonly int AnneeCampagne = DateTime.Today.Year + 1;

    private static string Jour(string moisJour) => AnneeCampagne.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-" + moisJour;

    private static async Task<JsonNode> Json(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, response.StatusCode + " : " + body);
        return JsonNode.Parse(body)!;
    }

    private static StringContent Body(JsonNode node) => new(node.ToJsonString(), Encoding.UTF8, "application/json");

    private static JsonObject Noel(bool draft, string? id = null) => new()
    {
        ["rule"] = new JsonObject
        {
            ["id"] = id ?? string.Empty,
            ["name"] = "Noël",
            ["target"] = new JsonObject { ["kind"] = "All" },
            ["validFrom"] = Jour("12-01"),
            ["validUntil"] = Jour("12-31"),
            ["draft"] = draft,
        },
        ["template"] = new JsonObject
        {
            ["name"] = "Noël",
            ["blocks"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "Joyeuses fêtes !" }),
        },
    };

    private static async Task<long> Publish(HttpClient client, JsonNode? review = null)
    {
        var request = new JsonObject();
        if (review is not null)
        {
            request["reviewToken"] = review["token"]!.GetValue<string>();
            request["ready"] = review["ready"]!.DeepClone();
        }

        return (await Json(await client.PostAsync("/api/publish", Body(request))))["version"]!.GetValue<long>();
    }

    private static async Task<bool> Pending(HttpClient client) =>
        (await Json(await client.GetAsync("/api/status")))["hasUnpublishedChanges"]!.GetValue<bool>();

    [Fact]
    public async Task Banniere_ajoutee_sous_la_signature_de_l_organisation_sans_la_remplacer()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        await Publish(client);

        JsonNode bilan = await Json(await client.PostAsync("/api/ajouts/bilan", Body(Noel(draft: false))));
        Assert.Equal(Jour("12-01"), bilan["reference"]!.GetValue<string>());
        int audience = bilan["audience"]!.GetValue<int>();
        Assert.True(audience > 0);
        // Les comptes techniques (« aucune signature ») ne reçoivent pas la bannière.
        Assert.True(bilan["withoutSignature"]!.GetValue<int>() > 0);
        Assert.Contains(bilan["bases"]!.AsArray(), b => b!["kind"]!.GetValue<string>() == "organisation" && b["name"]!.GetValue<string>() == "Signature classique");
        Assert.Contains("Joyeuses", bilan["example"]!["additionHtml"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.NotNull(bilan["example"]!["baseHtml"]);

        JsonNode saved = await Json(await client.PostAsync("/api/ajouts", Body(Noel(draft: false))));
        string ruleId = saved["rule"]!["id"]!.GetValue<string>();
        Assert.Equal("Addition", saved["rule"]!["layer"]!.GetValue<string>());
        Assert.Equal("new", saved["state"]!.GetValue<string>());
        Assert.True(await Pending(client));

        JsonNode review = await Json(await client.GetAsync("/api/publications/review"));
        Assert.Contains(review["changes"]!["rules"]!["items"]!.AsArray(), i => i!["id"]!.GetValue<string>() == ruleId);
        Assert.Contains(review["changes"]!["templates"]!["items"]!.AsArray(), i => i!["name"]!.GetValue<string>() == "Noël");
        await Publish(client, review);
        Assert.False(await Pending(client));

        // Pendant la période, la signature de l'organisation est conservée et la bannière ajoutée dessous.
        JsonNode explain = await Json(await client.GetAsync("/api/rules/explain?address=alice.martin@exemple.fr&date=" + Jour("12-10")));
        Assert.Equal("classique", explain["templateId"]!.GetValue<string>());
        Assert.Contains(explain["additions"]!.AsArray(), a => a!["status"]!.GetValue<string>() == "Applied" && a["banner"]!.GetValue<string>() == "Noël");
        JsonNode signature = await Json(await client.GetAsync("/api/signature?address=alice.martin@exemple.fr&date=" + Jour("12-10")));
        string html = signature["html"]!.GetValue<string>();
        Assert.Contains("Alice Martin", html, StringComparison.Ordinal);
        Assert.Contains("Joyeuses", html, StringComparison.Ordinal);
        Assert.False(signature["complement"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Signature_personnelle_gardee_et_banniere_ajoutee_en_complement()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();

        // Tout le monde garde sa propre signature (écrite dans Outlook) : rien n'est installé tant qu'il n'y a pas d'ajout.
        JsonNode defaut = (await Json(await client.GetAsync("/api/rules")))["rules"]!.AsArray().Single(r => r!["id"]!.GetValue<string>() == "defaut")!.DeepClone();
        defaut["action"] = "KeepPersonal";
        defaut["templateId"] = null;
        await Json(await client.PutAsync("/api/rules/defaut", Body(defaut)));
        JsonNode before = await Json(await client.GetAsync("/api/signature?address=emma.petit@exemple.fr"));
        Assert.Null(before["html"]);
        JsonNode rows = await Json(await client.GetAsync("/api/assignments"));
        JsonNode emma = rows["rows"]!.AsArray().Single(r => r!["address"]!.GetValue<string>() == "emma.petit@exemple.fr")!;
        Assert.Equal("NoSignature", emma["action"]!.GetValue<string>());
        Assert.True(emma["personal"]!.GetValue<bool>());

        // Bannière permanente : complément sous la signature personnelle, même format de paquet qu'avant.
        JsonObject banner = Noel(draft: false);
        banner["rule"]!["validFrom"] = null;
        banner["rule"]!["validUntil"] = null;
        JsonNode bilan = await Json(await client.PostAsync("/api/ajouts/bilan", Body(banner)));
        Assert.Contains(bilan["bases"]!.AsArray(), b => b!["kind"]!.GetValue<string>() == "personnelle");
        Assert.Null(bilan["example"]!["baseHtml"]);
        await Json(await client.PostAsync("/api/ajouts", Body(banner)));
        JsonNode after = await Json(await client.GetAsync("/api/signature?address=emma.petit@exemple.fr"));
        Assert.True(after["complement"]!.GetValue<bool>());
        Assert.Contains("Joyeuses", after["html"]!.GetValue<string>(), StringComparison.Ordinal);
        JsonNode emmaAfter = (await Json(await client.GetAsync("/api/assignments")))["rows"]!.AsArray().Single(r => r!["address"]!.GetValue<string>() == "emma.petit@exemple.fr")!;
        Assert.Equal("ApplyTemplate", emmaAfter["action"]!.GetValue<string>());
        Assert.Equal("Noël", emmaAfter["additions"]!.AsArray().Single()!["name"]!.GetValue<string>());

        // Fiche de la personne : signature personnelle + bannière, dans la liste comme dans l'explication.
        JsonNode explain = await Json(await client.GetAsync("/api/rules/explain?address=emma.petit@exemple.fr"));
        Assert.True(explain["personal"]!.GetValue<bool>());
        Assert.Contains("Noël", explain["summary"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Brouillon_garde_pour_plus_tard_jamais_envoye_puis_envoye_quand_il_est_nomme()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        await Publish(client);

        JsonNode saved = await Json(await client.PostAsync("/api/ajouts", Body(Noel(draft: true))));
        string ruleId = saved["rule"]!["id"]!.GetValue<string>();
        Assert.Equal("draft", saved["state"]!.GetValue<string>());
        // Un brouillon n'est pas un changement à envoyer : rien en attente, bilan sans lui.
        Assert.False(await Pending(client));
        JsonNode review = await Json(await client.GetAsync("/api/publications/review"));
        Assert.True(review["changes"]!["rules"]!["items"]!.AsArray().Count == 0);
        Assert.Contains(review["drafts"]!.AsArray(), d => d!["id"]!.GetValue<string>() == ruleId);

        // « En cours » : le brouillon est listé, avec son public.
        JsonNode travaux = await Json(await client.GetAsync("/api/travaux"));
        JsonNode line = travaux["drafts"]!.AsArray().Single(d => d!["rule"]!["id"]!.GetValue<string>() == ruleId)!;
        Assert.True(line["audience"]!.GetValue<int>() > 0);
        Assert.Equal("banniere", line["kind"]!.GetValue<string>());

        // Le lendemain : dates modifiées, toujours en brouillon.
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/rules/" + ruleId + "/action", new { action = "dates", validFrom = Jour("12-05") })).StatusCode);
        Assert.False(await Pending(client));

        // Un envoi qui ne nomme pas le brouillon le laisse de côté.
        JsonNode rules = await Json(await client.GetAsync("/api/rules"));
        JsonArray list = rules["rules"]!.AsArray();
        list.Single(r => r!["id"]!.GetValue<string>() == "ventes")!["name"] = "Équipe commerciale (renommée)";
        await Json(await client.PutAsync("/api/rules?revision=" + rules["revision"]!.GetValue<string>(), Body(list)));
        long v2 = await Publish(client, await Json(await client.GetAsync("/api/publications/review")));
        JsonNode after = await Json(await client.GetAsync("/api/ajouts/" + ruleId));
        Assert.True(after["rule"]!["draft"]!.GetValue<bool>());
        Assert.Equal(Jour("12-05"), after["rule"]!["validFrom"]!.GetValue<string>());
        JsonNode history = (await Json(await client.GetAsync("/api/publications"))).AsArray().Single(e => e!["version"]!.GetValue<long>() == v2)!;
        Assert.DoesNotContain(history["changes"]!["rules"]!["items"]!.AsArray(), i => i!["id"]!.GetValue<string>() == ruleId);

        // « Confirmer l'envoi aux PC » : le bilan nomme le brouillon, l'envoi le marque prêt et l'envoie.
        JsonNode withDraft = await Json(await client.GetAsync("/api/publications/review?pret=" + ruleId));
        Assert.Equal([ruleId], withDraft["ready"]!.AsArray().Select(r => r!.GetValue<string>()));
        Assert.Contains(withDraft["changes"]!["rules"]!["items"]!.AsArray(), i => i!["id"]!.GetValue<string>() == ruleId);
        // Le jeton d'un bilan sans le brouillon ne permet pas de l'envoyer.
        JsonNode plain = await Json(await client.GetAsync("/api/publications/review"));
        Assert.NotEqual(plain["token"]!.GetValue<string>(), withDraft["token"]!.GetValue<string>());
        HttpResponseMessage refused = await client.PostAsync("/api/publish", Body(new JsonObject { ["reviewToken"] = plain["token"]!.GetValue<string>(), ["ready"] = new JsonArray(ruleId) }));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);

        await Publish(client, withDraft);
        JsonNode sent = await Json(await client.GetAsync("/api/ajouts/" + ruleId));
        Assert.Null(sent["rule"]!["draft"]);
        Assert.Equal("sent", sent["state"]!.GetValue<string>());
    }

    [Fact]
    public async Task Liste_perimee_refusee_et_retour_arriere_qui_garde_les_brouillons()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        await Publish(client);
        JsonNode stale = await Json(await client.GetAsync("/api/rules"));

        // Un collègue enregistre un brouillon entre-temps : la liste lue avant est refusée (le brouillon n'est pas écrasé).
        string draftId = (await Json(await client.PostAsync("/api/ajouts", Body(Noel(draft: true)))))["rule"]!["id"]!.GetValue<string>();
        HttpResponseMessage conflict = await client.PutAsync("/api/rules?revision=" + stale["revision"]!.GetValue<string>(), Body(stale["rules"]!.DeepClone()));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        // Une modification enregistrée seule (PUT /api/rules/{id}) ne touche pas au brouillon.
        JsonNode ventes = stale["rules"]!.AsArray().Single(r => r!["id"]!.GetValue<string>() == "ventes")!.DeepClone();
        ventes["templateId"] = "classique";
        await Json(await client.PutAsync("/api/rules/ventes", Body(ventes)));
        await Publish(client);
        Assert.Contains((await Json(await client.GetAsync("/api/rules")))["rules"]!.AsArray(), r => r!["id"]!.GetValue<string>() == draftId);

        // Retour à la version 1 : le brouillon d'aujourd'hui est gardé.
        await Json(await client.PostAsync("/api/publications/1/restore", null));
        JsonNode restored = await Json(await client.GetAsync("/api/rules"));
        Assert.Contains(restored["rules"]!.AsArray(), r => r!["id"]!.GetValue<string>() == draftId && r["draft"]!.GetValue<bool>());
        Assert.Equal("commercial", restored["rules"]!.AsArray().Single(r => r!["id"]!.GetValue<string>() == "ventes")!["templateId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Deux_collegues_l_un_envoie_le_brouillon_de_l_autre_reste_intact()
    {
        await using var server = new ServerModeFixture();
        await server.InitializeAsync();
        HttpClient alice = await server.FirstAdmin("alice");
        Assert.Equal(HttpStatusCode.OK, (await alice.PostAsJsonAsync("/api/admins", new { login = "bruno", displayName = "Bruno Martin", password = "autre phrase de passe solide" })).StatusCode);
        HttpClient bruno = await server.Login("bruno", "autre phrase de passe solide");
        await Publish(alice);

        // Bruno prépare la bannière de Noël et la garde pour plus tard ; Alice modifie une affectation.
        string draftId = (await Json(await bruno.PostAsync("/api/ajouts", Body(Noel(draft: true)))))["rule"]!["id"]!.GetValue<string>();
        JsonNode ventes = (await Json(await alice.GetAsync("/api/rules")))["rules"]!.AsArray().Single(r => r!["id"]!.GetValue<string>() == "ventes")!.DeepClone();
        ventes["templateId"] = "classique";
        await Json(await alice.PutAsync("/api/rules/ventes", Body(ventes)));

        // Le bilan d'Alice : sa modification (signée par elle), le brouillon de Bruno à part, jamais envoyé.
        JsonNode review = await Json(await alice.GetAsync("/api/publications/review"));
        Assert.Contains(review["changes"]!["rules"]!["items"]!.AsArray(), i => i!["id"]!.GetValue<string>() == "ventes");
        Assert.DoesNotContain(review["changes"]!["rules"]!["items"]!.AsArray(), i => i!["id"]!.GetValue<string>() == draftId);
        Assert.Equal("Administratrice", review["stamps"]!["rule:ventes"]!["by"]!.GetValue<string>());
        Assert.Equal(review["currentUserId"]!.GetValue<string>(), review["stamps"]!["rule:ventes"]!["byId"]!.GetValue<string>());
        JsonNode draft = review["drafts"]!.AsArray().Single(d => d!["id"]!.GetValue<string>() == draftId)!;
        Assert.Equal("Bruno Martin", draft["by"]!.GetValue<string>());
        await Publish(alice, review);

        JsonNode kept = await Json(await bruno.GetAsync("/api/ajouts/" + draftId));
        Assert.True(kept["rule"]!["draft"]!.GetValue<bool>());
        Assert.Equal("Noël", kept["template"]!["name"]!.GetValue<string>());
        Assert.Equal(Jour("12-31"), kept["rule"]!["validUntil"]!.GetValue<string>());
        Assert.Equal("Bruno Martin", kept["stamp"]!["by"]!.GetValue<string>());
        Assert.False((await Json(await alice.GetAsync("/api/status")))["hasUnpublishedChanges"]!.GetValue<bool>());
    }
}
