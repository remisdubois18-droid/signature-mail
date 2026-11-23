using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using SigMgr.Server.DirectoryImport.ActiveDirectory;
using SigMgr.Server.Workspace;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>API de l'écran Annuaire, contre le vrai serveur (Active Directory simulé).</summary>
public sealed class DirectoryApiTests
{
    private static async Task<JsonNode> Json(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync()) ?? throw new InvalidOperationException("Réponse vide");

    private static async Task<ServerFixture> Start()
    {
        var server = new ServerFixture();
        await server.InitializeAsync();
        return server;
    }

    private static object NewPerson(string email = "marie.durand@exemple.fr") => new
    {
        email,
        kind = "User",
        enabled = true,
        aliases = new[] { "m.durand@exemple.fr" },
        groups = new[] { "Finance", "Siège" },
        fields = new { givenName = "Marie", surname = "Durand", jobTitle = "Comptable", telephone = "+33 1 00 00 00 01" },
    };

    [Fact]
    public async Task Ajout_modification_desactivation_suppression()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();

        JsonNode created = await Json(await client.PostAsJsonAsync("/api/directory/people", NewPerson()));
        Assert.Equal("marie.durand@exemple.fr", created["id"]!.GetValue<string>());
        Assert.Equal("Marie Durand", created["fields"]!["displayName"]!.GetValue<string>());
        Assert.Equal("Manual", created["source"]!.GetValue<string>());

        // Doublon (adresse ou alias déjà utilisés) refusé.
        HttpResponseMessage duplicate = await client.PostAsJsonAsync("/api/directory/people", NewPerson("m.durand@exemple.fr"));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Contains("Marie Durand", (await Json(duplicate))["message"]!.GetValue<string>(), StringComparison.Ordinal);

        HttpResponseMessage updated = await client.PutAsJsonAsync("/api/directory/people/marie.durand%40exemple.fr", new
        {
            email = "marie.durand@exemple.fr",
            kind = "SharedMailbox",
            enabled = false,
            groups = new[] { "Finance" },
            fields = new { displayName = "Marie D.", jobTitle = "Cheffe comptable" },
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        JsonNode directory = await Json(await client.GetAsync("/api/directory"));
        JsonNode marie = directory.AsArray().Single(p => p!["email"]!.GetValue<string>() == "marie.durand@exemple.fr")!;
        Assert.Equal("Cheffe comptable", marie["fields"]!["jobTitle"]!.GetValue<string>());
        Assert.Null(marie["fields"]!["telephone"]);
        Assert.False(marie["enabled"]!.GetValue<bool>());
        Assert.Equal("SharedMailbox", marie["kind"]!.GetValue<string>());

        HttpResponseMessage invalid = await client.PutAsJsonAsync("/api/directory/people/marie.durand%40exemple.fr", new { email = "pas-une-adresse" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Contains("invalide", (await Json(invalid))["message"]!.GetValue<string>(), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync("/api/directory/people/marie.durand%40exemple.fr")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/directory/people/marie.durand%40exemple.fr")).StatusCode);
        Assert.Equal(7, (await Json(await client.GetAsync("/api/status")))["persons"]!.GetValue<int>());
    }

    [Fact]
    public async Task Suppression_refusee_si_la_personne_est_citee_dans_une_regle()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        const string rules = "[{\"id\":\"tous\",\"name\":\"Tous\",\"priority\":1000,\"target\":{\"kind\":\"All\"},\"templateId\":\"classique\","
            + "\"exclusions\":[{\"kind\":\"User\",\"value\":\"bruno.leroy@exemple.fr\"}]}]";
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync("/api/rules", new StringContent(rules, Encoding.UTF8, "application/json"))).StatusCode);
        HttpResponseMessage refused = await client.DeleteAsync("/api/directory/people/bruno.leroy%40exemple.fr");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("Tous", (await Json(refused))["message"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Modifications_sans_en_tete_anti_csrf_refusees()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client(withCsrfHeader: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/directory/people", NewPerson())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync("/api/directory/people/bruno.leroy%40exemple.fr")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/directory/ad", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/directory/ad/test", JsonContent.Create(new { }))).StatusCode);
    }

    [Fact]
    public async Task Import_avec_apercu_puis_validation()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        const string csv = "email;Fonction;Groupes\r\nalice.martin@exemple.fr;Directrice de la communication;Communication|Siège\r\nnouveau@exemple.fr;Stagiaire;\r\nfaux;;\r\n";

        JsonNode preview = await Json(await client.PostAsync("/api/directory/import/preview?mode=merge", new StringContent(csv, Encoding.UTF8)));
        Assert.Equal(1, preview["added"]!.GetValue<int>());
        Assert.Equal(1, preview["updated"]!.GetValue<int>());
        Assert.Equal(0, preview["removed"]!.GetValue<int>());
        Assert.Single(preview["errors"]!.AsArray());
        JsonNode change = preview["changes"]!.AsArray().Single(c => c!["kind"]!.GetValue<string>() == "Updated")!;
        Assert.Equal("Directrice de la communication", change["fields"]![0]!["after"]!.GetValue<string>());

        // Rien n'a changé tant que l'aperçu n'est pas validé.
        Assert.Equal(7, (await Json(await client.GetAsync("/api/status")))["persons"]!.GetValue<int>());

        string token = preview["token"]!.GetValue<string>();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/directory/changes/apply", new { token })).StatusCode);
        Assert.Equal(8, (await Json(await client.GetAsync("/api/status")))["persons"]!.GetValue<int>());

        // Un jeton ne sert qu'une fois.
        Assert.Equal(HttpStatusCode.Gone, (await client.PostAsJsonAsync("/api/directory/changes/apply", new { token })).StatusCode);
    }

    [Fact]
    public async Task Apercu_perime_si_l_annuaire_change_et_remplacement_massif_confirme()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        JsonNode preview = await Json(await client.PostAsync("/api/directory/import/preview?mode=replace", new StringContent("email\r\nalice.martin@exemple.fr\r\n", Encoding.UTF8)));
        Assert.Equal(6, preview["removed"]!.GetValue<int>());
        Assert.True(preview["requiresConfirmation"]!.GetValue<bool>());
        string token = preview["token"]!.GetValue<string>();

        HttpResponseMessage unconfirmed = await client.PostAsJsonAsync("/api/directory/changes/apply", new { token });
        Assert.Equal(HttpStatusCode.Conflict, unconfirmed.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/directory/people", NewPerson())).StatusCode);
        HttpResponseMessage stale = await client.PostAsJsonAsync("/api/directory/changes/apply", new { token, confirm = true });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains("modifié depuis l'aperçu", (await Json(stale))["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(8, (await Json(await client.GetAsync("/api/status")))["persons"]!.GetValue<int>());
    }

    [Fact]
    public async Task Export_csv_reimportable()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        HttpResponseMessage export = await client.GetAsync("/api/directory/export");
        Assert.Equal("text/csv", export.Content.Headers.ContentType!.MediaType);
        Assert.Equal("annuaire.csv", export.Content.Headers.ContentDisposition!.FileNameStar ?? export.Content.Headers.ContentDisposition.FileName);
        byte[] csv = await export.Content.ReadAsByteArrayAsync();
        Assert.Contains("Alice Martin", Encoding.UTF8.GetString(csv), StringComparison.Ordinal);

        JsonNode preview = await Json(await client.PostAsync("/api/directory/import/preview?mode=replace", new ByteArrayContent(csv)));
        Assert.Equal(0, preview["added"]!.GetValue<int>() + preview["updated"]!.GetValue<int>() + preview["removed"]!.GetValue<int>());
        Assert.Equal(7, preview["unchanged"]!.GetValue<int>());
    }

    [Fact]
    public async Task Reglages_AD_le_mot_de_passe_n_est_jamais_renvoye()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        var body = new
        {
            settings = new { enabled = true, server = "dc1.exemple.fr", port = 636, security = "Ldaps", bindUser = "lecture-signatures@exemple.fr", baseDn = "DC=exemple,DC=fr", syncIntervalHours = 4 },
            password = "Secret-Fictif-123",
        };
        HttpResponseMessage saved = await client.PutAsJsonAsync("/api/directory/ad", body);
        string text = await saved.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.DoesNotContain("Secret-Fictif-123", text, StringComparison.Ordinal);
        Assert.True(JsonNode.Parse(text)!["adPasswordSet"]!.GetValue<bool>());

        string state = await client.GetStringAsync("/api/directory/ad");
        Assert.DoesNotContain("Secret-Fictif-123", state, StringComparison.Ordinal);
        Assert.Equal("dc1.exemple.fr", JsonNode.Parse(state)!["settings"]!["server"]!.GetValue<string>());

        HttpResponseMessage invalid = await client.PutAsJsonAsync("/api/directory/ad", new { settings = new { server = "ldap://dc1", baseDn = "x" } });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.True((await Json(invalid))["problems"]!.AsArray().Count >= 2);
    }

    [Fact]
    public async Task Test_de_connexion_reutilise_le_mot_de_passe_seulement_pour_le_meme_serveur()
    {
        await using ServerFixture server = await Start();
        WorkspaceStore store = server.App.Services.GetRequiredService<WorkspaceStore>();
        string? passwordSeen = null;
        string? serverSeen = null;
        store.LdapFactory = (settings, password) =>
        {
            passwordSeen = password;
            serverSeen = settings.Server;
            return new FakeLdapDirectory().User("alice.martin", "Alice", "Martin");
        };
        using HttpClient client = server.Client();
        var settings = new { enabled = true, server = "dc1.exemple.fr", bindUser = "lecture@exemple.fr", baseDn = "DC=exemple,DC=fr" };
        await client.PutAsJsonAsync("/api/directory/ad", new { settings, password = "Secret-Fictif-123" });

        JsonNode ok = await Json(await client.PostAsJsonAsync("/api/directory/ad/test", new { settings }));
        Assert.True(ok["ok"]!.GetValue<bool>());
        Assert.Equal(1, ok["users"]!.GetValue<int>());
        Assert.Equal("Secret-Fictif-123", passwordSeen);

        // Autre serveur saisi dans le formulaire : le mot de passe enregistré n'y est pas envoyé.
        await client.PostAsJsonAsync("/api/directory/ad/test", new { settings = new { enabled = true, server = "autre.exemple.org", bindUser = "lecture@exemple.fr", baseDn = "DC=exemple,DC=fr" } });
        Assert.Equal("autre.exemple.org", serverSeen);
        Assert.Null(passwordSeen);
    }

    [Fact]
    public async Task Synchronisation_AD_simulee_apercu_validation_et_lecture_seule()
    {
        await using ServerFixture server = await Start();
        WorkspaceStore store = server.App.Services.GetRequiredService<WorkspaceStore>();
        var ad = new FakeLdapDirectory()
            .User("alice.martin", "Alice", "Martin", "Directrice de la communication", "Communication", guid: "11111111-1111-1111-1111-111111111111")
            .User("hugo.lambert", "Hugo", "Lambert", "Comptable", "Finance", guid: "22222222-2222-2222-2222-222222222222");
        ad.Group("Finance", ad.Dn("Hugo", "Lambert"));
        store.LdapFactory = (_, _) => ad;
        using HttpClient client = server.Client();

        // Sans réglages : aperçu refusé avec un message clair.
        HttpResponseMessage notConfigured = await client.PostAsync("/api/directory/ad/preview", null);
        Assert.Equal(HttpStatusCode.BadRequest, notConfigured.StatusCode);
        Assert.Contains("pas activée", (await Json(notConfigured))["message"]!.GetValue<string>(), StringComparison.Ordinal);

        await client.PutAsJsonAsync("/api/directory/ad", new { settings = new { enabled = true, server = "dc1.exemple.fr", bindUser = "lecture@exemple.fr", baseDn = "DC=exemple,DC=fr" }, password = "x" });
        JsonNode result = await Json(await client.PostAsync("/api/directory/ad/preview", null));
        JsonNode preview = result["preview"]!;
        Assert.Equal(1, preview["added"]!.GetValue<int>());
        Assert.Equal(1, preview["updated"]!.GetValue<int>());
        Assert.Equal(7, (await Json(await client.GetAsync("/api/status")))["persons"]!.GetValue<int>());

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/directory/changes/apply", new { token = preview["token"]!.GetValue<string>() })).StatusCode);
        JsonNode directory = await Json(await client.GetAsync("/api/directory"));
        JsonNode alice = directory.AsArray().Single(p => p!["email"]!.GetValue<string>() == "alice.martin@exemple.fr")!;
        Assert.Equal("ActiveDirectory", alice["source"]!.GetValue<string>());
        Assert.Contains("jobTitle", alice["managedFields"]!.AsArray().Select(f => f!.GetValue<string>()));
        Assert.Equal(["Finance"], directory.AsArray().Single(p => p!["email"]!.GetValue<string>() == "hugo.lambert@exemple.fr")!["groups"]!.AsArray().Select(g => g!.GetValue<string>()));

        // Coordonnée venue de l'AD : modifiable, la correction est gardée (valeur de l'AD notée) ; identité (groupes) : tenue par l'AD.
        string adTitle = alice["fields"]!["jobTitle"]!.GetValue<string>();
        HttpResponseMessage corrected = await client.PutAsJsonAsync("/api/directory/people/alice.martin%40exemple.fr", new
        {
            email = "alice.martin@exemple.fr",
            enabled = true,
            groups = alice["groups"]!.AsArray().Select(g => g!.GetValue<string>()).ToArray(),
            fields = new { displayName = "Alice Martin", givenName = "Alice", surname = "Martin", company = "Exemple SA", department = "Communication", jobTitle = "Autre fonction" },
        });
        Assert.Equal(HttpStatusCode.OK, corrected.StatusCode);
        Assert.Equal(adTitle, (await Json(corrected))["localFields"]!["jobTitle"]!["sourceValue"]!.GetValue<string>());

        HttpResponseMessage locked = await client.PutAsJsonAsync("/api/directory/people/alice.martin%40exemple.fr", new
        {
            email = "alice.martin@exemple.fr",
            enabled = true,
            groups = new[] { "Un autre groupe" },
            fields = new { displayName = "Alice Martin", givenName = "Alice", surname = "Martin", company = "Exemple SA", department = "Communication", jobTitle = "Autre fonction" },
        });
        Assert.Equal(HttpStatusCode.Conflict, locked.StatusCode);
        Assert.Contains("Groupes", (await Json(locked))["message"]!.GetValue<string>(), StringComparison.Ordinal);

        HttpResponseMessage allowed = await client.PutAsJsonAsync("/api/directory/people/alice.martin%40exemple.fr", new
        {
            email = "alice.martin@exemple.fr",
            kind = "SharedMailbox",
            enabled = true,
            groups = alice["groups"]!.AsArray().Select(g => g!.GetValue<string>()).ToArray(),
            fields = new System.Collections.Generic.Dictionary<string, string> { ["displayName"] = "Alice Martin", ["givenName"] = "Alice", ["surname"] = "Martin", ["company"] = "Exemple SA", ["department"] = "Communication", ["jobTitle"] = "Directrice de la communication", ["ext.badge"] = "B-42" },
        });
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        JsonNode allowedBody = await Json(allowed);
        Assert.Equal("B-42", allowedBody["fields"]!["ext.badge"]!.GetValue<string>());
        // Revenue à la valeur de l'AD : la correction n'a plus lieu d'être.
        Assert.Null(allowedBody["localFields"]);
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync("/api/directory/people/alice.martin%40exemple.fr")).StatusCode);

        // Deuxième passage : rien à faire ; historique tenu.
        JsonNode second = await Json(await client.PostAsync("/api/directory/ad/preview", null));
        Assert.Equal("aucun changement", second["report"]!["outcome"]!.GetValue<string>());
        JsonNode state = await Json(await client.GetAsync("/api/directory/ad"));
        Assert.Equal(["aucun changement", "appliquée"], state["history"]!.AsArray().Select(h => h!["outcome"]!.GetValue<string>()));

        // La publication fonctionne avec l'annuaire synchronisé.
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);
    }

    [Fact]
    public async Task Erreur_de_connexion_AD_rapportee_sans_secret()
    {
        await using ServerFixture server = await Start();
        WorkspaceStore store = server.App.Services.GetRequiredService<WorkspaceStore>();
        store.LdapFactory = (_, _) => throw new AdSyncException("Identifiant ou mot de passe du compte de lecture incorrect.");
        using HttpClient client = server.Client();
        await client.PutAsJsonAsync("/api/directory/ad", new { settings = new { enabled = true, server = "dc1.exemple.fr", bindUser = "lecture@exemple.fr", baseDn = "DC=exemple,DC=fr" }, password = "Secret-Fictif-123" });
        JsonNode test = await Json(await client.PostAsJsonAsync("/api/directory/ad/test", new { }));
        Assert.False(test["ok"]!.GetValue<bool>());
        Assert.Contains("mot de passe", test["message"]!.GetValue<string>(), StringComparison.Ordinal);
        HttpResponseMessage preview = await client.PostAsync("/api/directory/ad/preview", null);
        Assert.Equal(HttpStatusCode.BadRequest, preview.StatusCode);
        string history = await client.GetStringAsync("/api/directory/ad");
        Assert.Contains("erreur", history, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret-Fictif-123", history, StringComparison.Ordinal);
    }
}
