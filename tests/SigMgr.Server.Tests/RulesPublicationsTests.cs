using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using SigMgr.Agent;
using SigMgr.Publishing;
using SigMgr.Signature.Core.Packaging;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>Chantier « Règles et publications » : explications, historique détaillé, retour arrière, export.</summary>
public sealed class RulesPublicationsTests
{
    private static async Task<JsonNode> Json(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, response.StatusCode + " : " + body);
        return JsonNode.Parse(body)!;
    }

    private static StringContent Body(JsonNode node) => new(node.ToJsonString(), Encoding.UTF8, "application/json");

    private static async Task<JsonArray> Rules(HttpClient client) => (await Json(await client.GetAsync("/api/rules")))["rules"]!.AsArray();

    private static async Task PutRules(HttpClient client, JsonArray rules) => await Json(await client.PutAsync("/api/rules", Body(rules)));

    private static async Task<long> Publish(HttpClient client) => (await Json(await client.PostAsync("/api/publish", null)))["version"]!.GetValue<long>();

    private static async Task<JsonArray> History(HttpClient client) => (await Json(await client.GetAsync("/api/publications"))).AsArray();

    private static JsonNode Entry(JsonArray history, long version) => history.Single(e => e!["version"]!.GetValue<long>() == version)!;

    private static async Task<ServerFixture> Start()
    {
        var server = new ServerFixture();
        await server.InitializeAsync();
        return server;
    }

    [Fact]
    public async Task Historique_detaille_avec_ce_qui_a_change()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        Assert.Equal(1, await Publish(client));
        JsonNode first = Entry(await History(client), 1);
        Assert.Null(first["changes"]);
        Assert.True(first["canRestore"]!.GetValue<bool>());
        Assert.False((await Json(await client.GetAsync("/api/publications/pending")))["hasUnpublishedChanges"]!.GetValue<bool>());

        // Règle « Ventes » envoyée vers la signature classique, modèle renommé, nouvelle personne.
        JsonArray rules = await Rules(client);
        rules.Single(r => r!["id"]!.GetValue<string>() == "ventes")!["templateId"] = "classique";
        await PutRules(client, rules);
        JsonNode template = await Json(await client.GetAsync("/api/templates/boite-partagee"));
        template["name"] = "Boîte partagée (nouveau nom)";
        await Json(await client.PutAsync("/api/templates/boite-partagee", Body(template)));
        await Json(await client.PostAsync("/api/directory/person", Body(JsonNode.Parse("{\"email\":\"zoe@exemple.fr\",\"displayName\":\"Zoé Nouvelle\"}")!)));

        JsonNode pending = await Json(await client.GetAsync("/api/publications/pending"));
        Assert.True(pending["hasUnpublishedChanges"]!.GetValue<bool>());
        Assert.Equal(1, pending["changes"]!["rules"]!["modified"]!.GetValue<int>());
        Assert.Contains("bruno.leroy@exemple.fr", pending["addresses"]!["changedAddresses"]!.AsArray().Select(a => a!.GetValue<string>()));

        Assert.Equal(2, await Publish(client));
        JsonNode changes = Entry(await History(client), 2)["changes"]!;
        Assert.Equal(1, changes["comparedToVersion"]!.GetValue<long>());
        Assert.True(changes["hasBaseline"]!.GetValue<bool>());
        JsonNode rule = changes["rules"]!["items"]!.AsArray().Single()!;
        Assert.Equal("Modified", rule["kind"]!.GetValue<string>());
        Assert.Contains("signature", rule["details"]!.AsArray().Select(d => d!.GetValue<string>()));
        JsonNode tpl = changes["templates"]!["items"]!.AsArray().Single()!;
        Assert.Equal(["nom"], tpl["details"]!.AsArray().Select(d => d!.GetValue<string>()));
        JsonNode person = changes["persons"]!["items"]!.AsArray().Single()!;
        Assert.Equal("Added", person["kind"]!.GetValue<string>());
        Assert.Equal("Zoé Nouvelle", person["name"]!.GetValue<string>());
        Assert.Equal(1, changes["addresses"]!["added"]!.GetValue<int>());
        Assert.Contains("david.nguyen@exemple.fr", changes["addresses"]!["changedAddresses"]!.AsArray().Select(a => a!.GetValue<string>()));
        Assert.False((await Json(await client.GetAsync("/api/publications/pending")))["hasUnpublishedChanges"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Retour_arriere_cree_une_nouvelle_version_avec_l_ancien_contenu()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        await Publish(client);
        JsonArray original = await Rules(client);

        JsonArray rules = original.DeepClone().AsArray();
        rules.Single(r => r!["id"]!.GetValue<string>() == "ventes")!["templateId"] = "classique";
        await PutRules(client, rules);
        await Publish(client);

        // Brouillon non publié : il sera remplacé, mais sauvegardé.
        JsonArray draft = (await Rules(client)).DeepClone().AsArray();
        draft.Single(r => r!["id"]!.GetValue<string>() == "partagees")!["name"] = "Brouillon en cours";
        await PutRules(client, draft);

        JsonNode restored = await Json(await client.PostAsync("/api/publications/1/restore", null));
        Assert.Equal(3, restored["version"]!.GetValue<long>());

        JsonNode entry = Entry(await History(client), 3);
        Assert.Equal(1, entry["restoredFromVersion"]!.GetValue<long>());
        Assert.Equal(2, entry["changes"]!["comparedToVersion"]!.GetValue<long>());
        Assert.Equal(original.ToJsonString(), (await Rules(client)).ToJsonString());
        Assert.Equal(3, (await Json(await client.GetAsync("/api/status")))["lastPublishedVersion"]!.GetValue<long>());
        Assert.True(File.Exists(Path.Combine(server.Workspace, "publications", "3", "brouillon-remplace", "rules.json")));
        Assert.Contains("Brouillon en cours", File.ReadAllText(Path.Combine(server.Workspace, "publications", "3", "brouillon-remplace", "rules.json")), StringComparison.Ordinal);

        // Même contenu que la version 1, sous un numéro supérieur : le paquet est signé et accepté après la version 2.
        string package = Path.Combine(server.Workspace, "publications", "3", "package");
        var v1 = PublicationComparer.ReadAssignments(File.ReadAllBytes(Path.Combine(server.Workspace, "publications", "1", "package", PublicationCompiler.AssignmentsFile)));
        var v3 = PublicationComparer.ReadAssignments(File.ReadAllBytes(Path.Combine(package, PublicationCompiler.AssignmentsFile)));
        AssignmentDiff diff = PublicationComparer.Compare(v1, v3);
        Assert.Equal(0, diff.Added + diff.Removed + diff.Changed);
        string manifest = File.ReadAllText(Path.Combine(package, "manifest.json"));
        Assert.Contains("\"version\":3", manifest.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Retour_arriere_refuse_proprement()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/publications/1/restore", null)).StatusCode);
        await Publish(client);
        HttpResponseMessage latest = await client.PostAsync("/api/publications/1/restore", null);
        Assert.Equal(HttpStatusCode.Conflict, latest.StatusCode);
        Assert.Contains("déjà celui en place", await latest.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/publications/99/restore", null)).StatusCode);

        // Publication antérieure à l'historique détaillé (sans sources) : pas de retour arrière possible.
        await Publish(client);
        Directory.Delete(Path.Combine(server.Workspace, "publications", "1", "source"), recursive: true);
        Assert.False(Entry(await History(client), 1)["canRestore"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/publications/1/restore", null)).StatusCode);

        // Sans en-tête anti-CSRF : refusé.
        using HttpClient raw = server.Client(withCsrfHeader: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await raw.PostAsync("/api/publications/1/restore", null)).StatusCode);
    }

    [Fact]
    public async Task Version_toujours_superieure_meme_si_un_dossier_existe_deja()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        await Publish(client);
        // Arrêt brutal simulé : dossier de la version 2 présent mais compteur resté à 1.
        Directory.CreateDirectory(Path.Combine(server.Workspace, "publications", "2"));
        Assert.Equal(3, await Publish(client));
    }

    [Fact]
    public async Task Pourquoi_cette_personne_recoit_cette_signature()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        JsonNode bruno = await Json(await client.GetAsync("/api/rules/explain?address=bruno.leroy%40exemple.fr"));
        Assert.Equal("ventes", bruno["ruleId"]!.GetValue<string>());
        string summary = bruno["summary"]!.GetValue<string>();
        Assert.Contains("Bruno Leroy reçoit la signature « Équipe commerciale »", summary, StringComparison.Ordinal);
        Assert.Contains("groupe « Ventes »", summary, StringComparison.Ordinal);
        JsonArray steps = bruno["steps"]!.AsArray();
        Assert.Equal(["NotTargeted", "NotTargeted", "Applied", "NotReached"], steps.Select(s => s!["status"]!.GetValue<string>()));
        Assert.Contains("Concernerait aussi", steps[3]!["text"]!.GetValue<string>(), StringComparison.Ordinal);

        JsonNode robot = await Json(await client.GetAsync("/api/rules/explain?address=noreply%40exemple.fr"));
        Assert.Contains("ne reçoit aucune signature", robot["summary"]!.GetValue<string>(), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/rules/explain?address=inconnu%40exemple.fr")).StatusCode);
    }

    [Fact]
    public async Task Pour_qui_la_regle_s_applique_sur_le_brouillon()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        JsonArray rules = await Rules(client);
        var exception = JsonNode.Parse("{\"kind\":\"User\",\"value\":\"david.nguyen@exemple.fr\"}");
        rules.Single(r => r!["id"]!.GetValue<string>() == "ventes")!["exclusions"]!.AsArray().Add(exception);
        rules.Add(JsonNode.Parse("{\"id\":\"\",\"name\":\"Nouvelle\",\"priority\":50,\"enabled\":false,\"target\":{\"kind\":\"Group\",\"value\":\"Siège\"},\"exclusions\":[],\"action\":\"ApplyTemplate\",\"templateId\":\"classique\",\"lock\":\"Enforced\"}"));

        JsonArray coverage = (await Json(await client.PostAsync("/api/rules/coverage", Body(new JsonObject { ["rules"] = rules.DeepClone() })))).AsArray();
        Assert.Equal(rules.Count, coverage.Count);
        int ventesIndex = rules.Select((r, i) => (r, i)).Single(p => p.r!["id"]!.GetValue<string>() == "ventes").i;
        JsonNode ventes = coverage.Single(c => c!["index"]!.GetValue<int>() == ventesIndex)!;
        Assert.Equal(["Bruno Leroy"], ventes["applied"]!.AsArray().Select(p => p!["name"]!.GetValue<string>()));
        Assert.Equal(["David Nguyen"], ventes["excluded"]!.AsArray().Select(p => p!["name"]!.GetValue<string>()));

        JsonNode added = coverage.Single(c => c!["index"]!.GetValue<int>() == rules.Count - 1)!;
        Assert.False(added["active"]!.GetValue<bool>());
        Assert.Equal(3, added["shadowed"]!.AsArray().Count);

        JsonNode fallback = coverage.Single(c => c!["position"]!.GetValue<int>() == rules.Count)!;
        Assert.Contains(fallback["applied"]!.AsArray(), p => p!["name"]!.GetValue<string>() == "David Nguyen");
        Assert.Contains(fallback["shadowed"]!.AsArray(), s => s!["decidedBy"]!.GetValue<string>() == "Équipe commerciale");
    }

    [Fact]
    public async Task Regles_mal_formees_refusees()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        JsonArray rules = await Rules(client);

        JsonArray badId = rules.DeepClone().AsArray();
        badId[0]!["id"] = "<script>";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync("/api/rules", Body(badId))).StatusCode);

        JsonArray noTarget = rules.DeepClone().AsArray();
        noTarget[0]!["target"] = null;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync("/api/rules", Body(noTarget))).StatusCode);

        JsonArray nullExclusions = rules.DeepClone().AsArray();
        nullExclusions[0]!["exclusions"] = null;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync("/api/rules", Body(nullExclusions))).StatusCode);

        JsonArray longName = rules.DeepClone().AsArray();
        longName[0]!["name"] = new string('x', 201);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync("/api/rules", Body(longName))).StatusCode);

        var many = new JsonArray();
        for (int i = 0; i < 501; i++)
        {
            many.Add(JsonNode.Parse("{\"name\":\"r\",\"priority\":" + (i + 1) + ",\"target\":{\"kind\":\"All\"},\"templateId\":\"classique\"}"));
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync("/api/rules", Body(many))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/rules/coverage", Body(new JsonObject { ["rules"] = many }))).StatusCode);

        // Règle dupliquée dans la console (même identifiant) : nouvel identifiant attribué.
        JsonArray duplicated = rules.DeepClone().AsArray();
        JsonNode copy = duplicated[1]!.DeepClone();
        copy["priority"] = 2;
        duplicated.Add(copy);
        JsonArray saved = (await Json(await client.PutAsync("/api/rules", Body(duplicated))))["rules"]!.AsArray();
        Assert.Equal(saved.Count, saved.Select(r => r!["id"]!.GetValue<string>()).Distinct().Count());
        Assert.Equal((await Rules(client)).Count, rules.Count + 1);
    }

    [Fact]
    public async Task Export_qui_recoit_quoi_pour_excel_protege_contre_les_formules()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        JsonArray rules = await Rules(client);
        rules.Single(r => r!["id"]!.GetValue<string>() == "ventes")!["name"] = "=HYPERLINK(\"http://x\")";
        await PutRules(client, rules);

        HttpResponseMessage response = await client.GetAsync("/api/assignments/export?date=2026-11-19");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        Assert.Contains("signature-de-chacun-2026-11-19.csv", response.Content.Headers.ContentDisposition!.ToString(), StringComparison.Ordinal);
        byte[] bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        string csv = Encoding.UTF8.GetString(bytes[3..]);
        string[] lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("\"Nom\";\"Adresse\";\"Destinataires (ligne qui décide)\"", lines[0], StringComparison.Ordinal);
        Assert.Contains("\"'=HYPERLINK(\"\"http://x\"\")\"", csv, StringComparison.Ordinal);
        Assert.DoesNotContain(";\"=", csv, StringComparison.Ordinal);

        string filtered = Encoding.UTF8.GetString(await client.GetByteArrayAsync("/api/assignments/export?template=none"));
        Assert.Contains("noreply@exemple.fr", filtered, StringComparison.Ordinal);
        Assert.DoesNotContain("alice.martin@exemple.fr", filtered, StringComparison.Ordinal);
        string searched = Encoding.UTF8.GetString(await client.GetByteArrayAsync("/api/assignments/export?q=leroy"));
        Assert.Equal(2, searched.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
    }

    private sealed class FakeOutlook : IOutlookHost
    {
        public Dictionary<string, string> Settings { get; } = new(StringComparer.Ordinal);

        public string? OfficeVersion => "16.0";

        public string SignaturesDirectory { get; } = Path.Combine(Path.GetTempPath(), "sigmgr-outlook-" + Guid.NewGuid().ToString("N"), "Signatures");

        public IReadOnlyList<string> AccountAddresses() => ["bruno.leroy@exemple.fr"];

        public string? GetMailSetting(string name) => Settings.GetValueOrDefault(name);

        public void SetMailSetting(string name, string value) => Settings[name] = value;

        public void DeleteMailSetting(string name) => Settings.Remove(name);

        public string Html() => File.ReadAllText(Path.Combine(SignaturesDirectory, SignatureInstaller.BaseName + ".htm"));
    }

    [Fact]
    public async Task Poste_applique_la_version_du_retour_arriere()
    {
        await using ServerFixture server = await Start();
        using HttpClient client = server.Client();
        var outlook = new FakeOutlook();
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        var runner = new AgentRunner(outlook, http, Path.Combine(Path.GetTempPath(), "sigmgr-agent-" + Guid.NewGuid().ToString("N")), _ => { });

        await Publish(client);
        Assert.Equal(1, runner.RunCycle().AppliedVersion);
        Assert.Contains("nos offres sur exemple.fr", outlook.Html(), StringComparison.Ordinal);

        JsonArray rules = await Rules(client);
        rules.Single(r => r!["id"]!.GetValue<string>() == "ventes")!["templateId"] = "classique";
        await PutRules(client, rules);
        await Publish(client);
        Assert.Equal(2, runner.RunCycle().AppliedVersion);
        Assert.DoesNotContain("nos offres sur exemple.fr", outlook.Html(), StringComparison.Ordinal);

        await Json(await client.PostAsync("/api/publications/1/restore", null));
        CycleReport report = runner.RunCycle();
        Assert.Equal(3, report.AppliedVersion);
        Assert.Contains("nos offres sur exemple.fr", outlook.Html(), StringComparison.Ordinal);
        Assert.Contains("sm1-b.", outlook.Html(), StringComparison.Ordinal);
    }
}
