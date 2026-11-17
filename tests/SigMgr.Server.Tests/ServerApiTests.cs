using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using SigMgr.Signature.Core.Packaging;
using Xunit;

namespace SigMgr.Server.Tests;

public sealed class ServerApiTests : IClassFixture<ServerFixture>
{
    private readonly ServerFixture server;

    public ServerApiTests(ServerFixture server) => this.server = server;

    private static async Task<JsonNode> Json(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        return JsonNode.Parse(body) ?? throw new InvalidOperationException("Réponse vide");
    }

    [Fact]
    public async Task Donnees_de_demonstration_presentes_au_premier_lancement()
    {
        using HttpClient client = server.Client();
        JsonNode status = await Json(await client.GetAsync("/api/status"));
        Assert.Equal(7, status["persons"]!.GetValue<int>());
        Assert.Equal(3, status["templates"]!.GetValue<int>());
        Assert.StartsWith("inst-", status["installationId"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Console_servie_avec_en_tetes_de_securite()
    {
        using HttpClient client = server.Client();
        HttpResponseMessage response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
        string csp = response.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("script-src 'self'", csp, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", csp, StringComparison.Ordinal);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Theory]
    [InlineData("../workspace.json")]
    [InlineData("..%2Fworkspace.json")]
    [InlineData("inconnu.js")]
    public async Task Fichiers_hors_console_inaccessibles(string file)
    {
        using HttpClient client = server.Client();
        HttpResponseMessage response = await client.GetAsync("/assets/" + file);
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Modification_sans_en_tete_anti_csrf_refusee()
    {
        using HttpClient client = server.Client(withCsrfHeader: false);
        HttpResponseMessage response = await client.PostAsync("/api/publish", null);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Modification_depuis_une_origine_etrangere_refusee()
    {
        using HttpClient client = server.Client();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/publish");
        request.Headers.Add("Origin", "https://site-malveillant.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Hote_etranger_refuse()
    {
        using HttpClient client = server.Client();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/status");
        request.Headers.Host = "attaquant.example";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Apercu_d_un_modele_sur_une_personne()
    {
        using HttpClient client = server.Client();
        JsonNode template = await Json(await client.GetAsync("/api/templates/classique"));
        var body = new JsonObject { ["template"] = template.DeepClone(), ["personId"] = "chloe.dubois@exemple.fr" };
        JsonNode preview = await Json(await client.PostAsync("/api/preview", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")));
        Assert.True(preview["ok"]!.GetValue<bool>());
        Assert.Contains("Chloé Dubois", preview["text"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains("Collaborateur", preview["text"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apercu_d_un_modele_invalide_renvoie_les_erreurs()
    {
        using HttpClient client = server.Client();
        const string body = "{\"template\":{\"name\":\"x\",\"blocks\":[{\"color\":\"rouge\",\"text\":\"x\",\"type\":\"text\"}]}}";
        JsonNode preview = await Json(await client.PostAsync("/api/preview", new StringContent(body, Encoding.UTF8, "application/json")));
        Assert.False(preview["ok"]!.GetValue<bool>());
        Assert.NotEmpty(preview["issues"]!.AsArray());
    }

    [Fact]
    public async Task Attribution_par_regles_visible_avant_publication()
    {
        using HttpClient client = server.Client();
        JsonNode result = await Json(await client.GetAsync("/api/assignments"));
        Assert.True(result["ok"]!.GetValue<bool>());
        JsonArray rows = result["rows"]!.AsArray();
        JsonNode bruno = rows.Single(r => r!["address"]!.GetValue<string>() == "bruno.leroy@exemple.fr")!;
        Assert.Equal("Équipe commerciale", bruno["templateName"]!.GetValue<string>());
        JsonNode robot = rows.Single(r => r!["address"]!.GetValue<string>() == "noreply@exemple.fr")!;
        Assert.Equal("NoSignature", robot["action"]!.GetValue<string>());
    }

    [Fact]
    public async Task Import_csv_excel_francais_puis_publication_signee_et_verifiable()
    {
        // Ce test modifie l'annuaire : il utilise son propre serveur pour ne pas perturber les autres.
        await using var own = new ServerFixture();
        await own.InitializeAsync();
        using HttpClient client = own.Client();

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        const string csv = "Adresse e-mail;Prénom;Nom;Fonction;Service;Téléphone;Groupes\r\n"
            + "marie.durand@exemple.fr;Marie;Durand;Comptable;Finance;+33 1 00 00 00 01;Finance|Siège\r\n"
            + "\"paul.henri@exemple.fr\";Paul;\"Henri; dit \"\"PH\"\"\";Commercial;Ventes;;Ventes\r\n"
            + "adresse-invalide;X;Y;;;;\r\n";
        byte[] cp1252 = Encoding.GetEncoding(1252).GetBytes(csv);
        HttpResponseMessage import = await client.PostAsync("/api/directory/import", new ByteArrayContent(cp1252));
        JsonNode imported = await Json(import);
        Assert.Equal(2, imported["imported"]!.GetValue<int>());
        Assert.Single(imported["errors"]!.AsArray());

        JsonNode directory = await Json(await client.GetAsync("/api/directory"));
        JsonNode paul = directory.AsArray().Single(p => p!["email"]!.GetValue<string>() == "paul.henri@exemple.fr")!;
        Assert.Equal("Henri; dit \"PH\"", paul["fields"]!["surname"]!.GetValue<string>());
        JsonNode marie = directory.AsArray().Single(p => p!["email"]!.GetValue<string>() == "marie.durand@exemple.fr")!;
        Assert.Equal("Comptable", marie["fields"]!["jobTitle"]!.GetValue<string>());
        Assert.Equal("Marie Durand", marie["fields"]!["displayName"]!.GetValue<string>());

        HttpResponseMessage publish = await client.PostAsync("/api/publish", null);
        Assert.Equal(HttpStatusCode.OK, publish.StatusCode);
        JsonNode summary = await Json(publish);
        Assert.Equal(1, summary["version"]!.GetValue<long>());

        // Le paquet publié est vérifiable avec la clé publique de l'espace de travail.
        using var store = new SigMgr.Server.Workspace.WorkspaceStore(own.Workspace);
        var policy = new PackagePolicy(store.Info.InstallationId, [store.PublicKey()]);
        PackageVerificationResult verification = PackageVerifier.VerifyInstalled(store.PackageDirectory(1), policy, 1);
        Assert.True(verification.IsValid, verification.Detail);

        JsonNode second = await Json(await client.PostAsync("/api/publish", null));
        Assert.Equal(2, second["version"]!.GetValue<long>());
        Assert.Equal(2, (await Json(await client.GetAsync("/api/publications"))).AsArray().Count);
    }

    [Fact]
    public async Task Import_sans_colonne_email_refuse_avec_explication()
    {
        await using var own = new ServerFixture();
        await own.InitializeAsync();
        using HttpClient client = own.Client();
        HttpResponseMessage response = await client.PostAsync("/api/directory/import", new StringContent("Nom;Prénom\r\nDurand;Marie\r\n"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("email", (await Json(response))["errors"]![0]!["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(7, (await Json(await client.GetAsync("/api/status")))["persons"]!.GetValue<int>());
    }

    [Fact]
    public async Task Regles_invalides_enregistrees_mais_publication_bloquee()
    {
        await using var own = new ServerFixture();
        await own.InitializeAsync();
        using HttpClient client = own.Client();
        const string rules = "[{\"id\":\"ventes\",\"name\":\"Ventes\",\"priority\":10,\"target\":{\"kind\":\"Group\",\"value\":\"Ventes\"},\"templateId\":\"commercial\"}]";
        JsonNode saved = await Json(await client.PutAsync("/api/rules", new StringContent(rules, Encoding.UTF8, "application/json")));
        Assert.Contains(saved["issues"]!.AsArray(), i => i!["severity"]!.GetValue<string>() == "Error");

        HttpResponseMessage publish = await client.PostAsync("/api/publish", null);
        Assert.Equal(HttpStatusCode.BadRequest, publish.StatusCode);
        Assert.Contains("défaut", (await publish.Content.ReadAsStringAsync()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Creation_modification_et_suppression_d_un_modele()
    {
        await using var own = new ServerFixture();
        await own.InitializeAsync();
        using HttpClient client = own.Client();
        JsonNode created = await Json(await client.PostAsJsonAsync("/api/templates", new { name = "Événement", copyFrom = "classique" }));
        string id = created["id"]!.GetValue<string>();
        Assert.Equal("Événement", created["name"]!.GetValue<string>());

        created["blocks"]!.AsArray().Add(new JsonObject { ["type"] = "text", ["text"] = "Salon 2027 : stand B12" });
        JsonNode saved = await Json(await client.PutAsync("/api/templates/" + id, new StringContent(created.ToJsonString(), Encoding.UTF8, "application/json")));
        Assert.Empty(saved["issues"]!.AsArray());

        JsonNode reloaded = await Json(await client.GetAsync("/api/templates/" + id));
        Assert.Contains(reloaded["blocks"]!.AsArray(), b => b!["text"]?.GetValue<string>() == "Salon 2027 : stand B12");

        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync("/api/templates/" + id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync("/api/templates/classique")).StatusCode);
    }

    [Fact]
    public void Arguments_de_ligne_de_commande()
    {
        ServerOptions options = Program.ParseArguments(["--port", "6000", "--workspace", "x", "--no-browser"]);
        Assert.Equal(6000, options.Port);
        Assert.Equal("x", options.WorkspaceDirectory);
        Assert.False(options.OpenBrowser);
        Assert.Throws<ArgumentException>(() => Program.ParseArguments(["--port", "abc"]));
        Assert.Throws<ArgumentException>(() => Program.ParseArguments(["--inconnu"]));
    }
}
