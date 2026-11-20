using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using SigMgr.Agent;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// Agent de poste contre la vraie console (HTTP, publications signées, correspondances de comptes).
/// Seul Outlook est simulé (dossier de signatures temporaire, réglages en mémoire) : le registre Windows réel
/// est couvert par le test de fumée Windows en CI et par le test sur poste.
/// </summary>
public sealed class AgentIntegrationTests
{
    private sealed class FakeOutlook : IOutlookHost
    {
        public Dictionary<string, string> Settings { get; } = new(StringComparer.Ordinal);

        public List<string> Accounts { get; } = [];

        public string? OfficeVersion { get; set; } = "16.0";

        public string SignaturesDirectory { get; } = Path.Combine(Path.GetTempPath(), "sigmgr-outlook-" + Guid.NewGuid().ToString("N"), "Signatures");

        public IReadOnlyList<string> AccountAddresses() => Accounts;

        public string? GetMailSetting(string name) => Settings.GetValueOrDefault(name);

        public void SetMailSetting(string name, string value) => Settings[name] = value;

        public void DeleteMailSetting(string name) => Settings.Remove(name);

        public string Html(string name = SignatureInstaller.BaseName) => File.ReadAllText(Path.Combine(SignaturesDirectory, name + ".htm"));
    }

    private static string StateDirectory() => Path.Combine(Path.GetTempPath(), "sigmgr-agent-" + Guid.NewGuid().ToString("N"));

    private static async Task Publish(ServerFixture server)
    {
        using HttpClient client = server.Client();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);
    }

    private static async Task<JsonNode> Agents(ServerFixture server)
    {
        using HttpClient client = server.Client();
        return JsonNode.Parse(await client.GetStringAsync("/api/agents"))!;
    }

    [Fact]
    public async Task Signature_installee_dans_outlook_puis_remise_en_place_si_modifiee()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        var outlook = new FakeOutlook { Accounts = { "alice.martin@exemple.fr" } };
        outlook.Settings[AgentRunner.NewSignatureSetting] = "Perso";
        var log = new List<string>();
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        string state = StateDirectory();
        var runner = new AgentRunner(outlook, http, state, log.Add);

        // Avant toute publication : la console est reconnue, rien n'est installé.
        CycleReport first = runner.RunCycle();
        Assert.True(first.ConsoleReached);
        Assert.Equal(0, first.AppliedVersion);
        Assert.False(Directory.Exists(outlook.SignaturesDirectory) && Directory.GetFiles(outlook.SignaturesDirectory).Length > 0);

        await Publish(server);
        CycleReport second = runner.RunCycle();
        Assert.Equal(1, second.AppliedVersion);
        AgentAccountStatus status = Assert.Single(second.Accounts);
        Assert.Equal(AgentAccountState.Installed, status.Status);
        string html = outlook.Html();
        Assert.Contains("Alice Martin", html, StringComparison.Ordinal);
        Assert.Contains("sm1-b.", html, StringComparison.Ordinal); // marqueurs conservés : la passerelle reconnaîtra la signature
        byte[] text = File.ReadAllBytes(Path.Combine(outlook.SignaturesDirectory, SignatureInstaller.BaseName + ".txt"));
        Assert.Equal(new byte[] { 0xFF, 0xFE }, text[..2]);
        Assert.StartsWith("Alice Martin", Encoding.Unicode.GetString(text[2..]), StringComparison.Ordinal);
        Assert.Equal(SignatureInstaller.BaseName, outlook.Settings[AgentRunner.NewSignatureSetting]);
        Assert.Equal(SignatureInstaller.BaseName, outlook.Settings[AgentRunner.ReplySignatureSetting]);

        // La console voit le poste et son état.
        JsonNode agents = await Agents(server);
        JsonNode agent = agents["agents"]!.AsArray().Single()!;
        Assert.Equal(1, agent["appliedVersion"]!.GetValue<long>());
        Assert.Equal("Installed", agent["statuses"]![0]!["status"]!.GetValue<string>());

        // L'utilisateur modifie sa signature dans Outlook, puis change la signature par défaut : tout est remis.
        File.WriteAllText(Path.Combine(outlook.SignaturesDirectory, SignatureInstaller.BaseName + ".htm"), "<p>Alice, Directrice générale</p>");
        outlook.Settings[AgentRunner.ReplySignatureSetting] = "Autre";
        CycleReport local = runner.RunCycle(contactConsole: false);
        Assert.False(local.ConsoleReached);
        Assert.Equal(2, local.Corrections);
        Assert.Equal(html, outlook.Html());
        Assert.Equal(SignatureInstaller.BaseName, outlook.Settings[AgentRunner.ReplySignatureSetting]);

        // Désinstallation : fichiers retirés, réglages d'origine rétablis.
        runner.Uninstall();
        Assert.False(File.Exists(Path.Combine(outlook.SignaturesDirectory, SignatureInstaller.BaseName + ".htm")));
        Assert.Equal("Perso", outlook.Settings[AgentRunner.NewSignatureSetting]);
        Assert.False(outlook.Settings.ContainsKey(AgentRunner.ReplySignatureSetting));
        Assert.False(Directory.Exists(state));
    }

    [Fact]
    public async Task Compte_hors_annuaire_associe_depuis_la_console()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        await Publish(server);
        var outlook = new FakeOutlook { Accounts = { "remi@perso.example" } };
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        var runner = new AgentRunner(outlook, http, StateDirectory(), _ => { });

        CycleReport unknown = runner.RunCycle();
        Assert.Equal(AgentAccountState.Unknown, Assert.Single(unknown.Accounts).Status);
        Assert.False(outlook.Settings.ContainsKey(AgentRunner.NewSignatureSetting));

        using HttpClient client = server.Client();
        HttpResponseMessage bad = await client.PutAsJsonAsync("/api/agents/mappings", new { account = "remi@perso.example", address = "personne@exemple.fr" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        HttpResponseMessage ok = await client.PutAsJsonAsync("/api/agents/mappings", new { account = "remi@perso.example", address = "bruno.leroy@exemple.fr" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        CycleReport mapped = runner.RunCycle();
        AgentAccountStatus status = Assert.Single(mapped.Accounts);
        Assert.Equal(AgentAccountState.Installed, status.Status);
        Assert.Equal("bruno.leroy@exemple.fr", status.AppliedAddress);
        Assert.Contains("Bruno Leroy", outlook.Html(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Plusieurs_comptes_aucune_signature_et_nouvelle_publication()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        await Publish(server);
        var outlook = new FakeOutlook { Accounts = { "alice.martin@exemple.fr", "bruno.leroy@exemple.fr", "noreply@exemple.fr" } };
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        var runner = new AgentRunner(outlook, http, StateDirectory(), _ => { });

        CycleReport report = runner.RunCycle();
        Assert.Equal([AgentAccountState.Installed, AgentAccountState.Installed, AgentAccountState.NoSignature], report.Accounts.Select(a => a.Status));
        Assert.Contains("Alice Martin", outlook.Html(SignatureInstaller.BaseName + " (alice.martin@exemple.fr)"), StringComparison.Ordinal);
        Assert.Contains("Bruno Leroy", outlook.Html(SignatureInstaller.BaseName + " (bruno.leroy@exemple.fr)"), StringComparison.Ordinal);
        Assert.Equal(SignatureInstaller.BaseName + " (alice.martin@exemple.fr)", outlook.Settings[AgentRunner.NewSignatureSetting]);

        // Nouvelle publication : le modèle classique change de couleur d'accent, l'agent installe la nouvelle version.
        using HttpClient client = server.Client();
        JsonNode template = JsonNode.Parse(await client.GetStringAsync("/api/templates/classique"))!;
        template["style"]!["accentColor"] = "#AA0000";
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync("/api/templates/classique", new StringContent(template.ToJsonString(), Encoding.UTF8, "application/json"))).StatusCode);
        await Publish(server);
        CycleReport updated = runner.RunCycle();
        Assert.Equal(2, updated.AppliedVersion);
        Assert.Equal(0, updated.Corrections);
        Assert.Contains("#AA0000", outlook.Html(SignatureInstaller.BaseName + " (alice.martin@exemple.fr)"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Console_injoignable_ou_etrangere_derniere_publication_valide_conservee()
    {
        string state = StateDirectory();
        var outlook = new FakeOutlook { Accounts = { "alice.martin@exemple.fr" } };
        Uri address;
        await using (var server = new ServerFixture())
        {
            await server.InitializeAsync();
            await Publish(server);
            address = server.BaseAddress;
            using var http = new HttpAgentServer(address, TimeSpan.FromSeconds(10));
            Assert.Equal(1, new AgentRunner(outlook, http, state, _ => { }).RunCycle().AppliedVersion);
        }

        // Console arrêtée : la signature reste appliquée et protégée.
        File.Delete(Path.Combine(outlook.SignaturesDirectory, SignatureInstaller.BaseName + ".htm"));
        using (var offline = new HttpAgentServer(address, TimeSpan.FromSeconds(2)))
        {
            CycleReport report = new AgentRunner(outlook, offline, state, _ => { }).RunCycle();
            Assert.False(report.ConsoleReached);
            Assert.Equal(1, report.AppliedVersion);
            Assert.Equal(1, report.Corrections);
            Assert.Contains("Alice Martin", outlook.Html(), StringComparison.Ordinal);
        }

        // Une autre console (autre clé de publication) : ses publications sont refusées, l'ancienne reste en place.
        await using var other = new ServerFixture();
        await other.InitializeAsync();
        await Publish(other);
        await Publish(other);
        var log = new List<string>();
        using var foreign = new HttpAgentServer(other.BaseAddress, TimeSpan.FromSeconds(10));
        CycleReport refused = new AgentRunner(outlook, foreign, state, log.Add).RunCycle();
        Assert.Equal(1, refused.AppliedVersion);
        Assert.NotNull(refused.Refusal);
        Assert.Contains(log, l => l.StartsWith("Publications refusées : la console n'est plus celle qui a installé ce poste", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Presentation_invalide_refusee()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/agent/checkin", new { agentId = "../../x", machine = "PC", user = "u", accounts = Array.Empty<string>(), activeVersion = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/agent/packages/7")).StatusCode);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }

    [Fact]
    public async Task Signature_temporaire_installee_pendant_sa_periode_puis_retiree()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        JsonNode rules = JsonNode.Parse(await client.GetStringAsync("/api/rules"))!["rules"]!;
        DateOnly today = DateOnly.FromDateTime(DateTime.Now);
        rules.AsArray().Add(JsonNode.Parse("{\"id\":\"\",\"name\":\"Salon\",\"priority\":7,\"enabled\":true,\"target\":{\"kind\":\"Group\",\"value\":\"Communication\"},"
            + "\"exclusions\":[],\"action\":\"ApplyTemplate\",\"templateId\":\"commercial\",\"lock\":\"Enforced\",\"validFrom\":\"" + today.AddDays(2).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + "\",\"validUntil\":\"" + today.AddDays(4).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + "\"}"));
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync("/api/rules", new StringContent(rules.ToJsonString(), Encoding.UTF8, "application/json"))).StatusCode);
        await Publish(server);

        var outlook = new FakeOutlook { Accounts = { "alice.martin@exemple.fr" } };
        string state = StateDirectory();
        DateTimeOffset Noon(int days) => new(DateTime.Today.AddDays(days).AddHours(12));
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));

        new AgentRunner(outlook, http, state, _ => { }, new FixedClock(Noon(0))).RunCycle();
        Assert.DoesNotContain("nos offres sur exemple.fr", outlook.Html(), StringComparison.Ordinal);

        CycleReport during = new AgentRunner(outlook, http, state, _ => { }, new FixedClock(Noon(3))).RunCycle(contactConsole: false);
        Assert.Equal(0, during.Corrections); // changement programmé, pas une correction
        Assert.Contains("nos offres sur exemple.fr", outlook.Html(), StringComparison.Ordinal);

        new AgentRunner(outlook, http, state, _ => { }, new FixedClock(Noon(5))).RunCycle(contactConsole: false);
        Assert.DoesNotContain("nos offres sur exemple.fr", outlook.Html(), StringComparison.Ordinal);
        Assert.Contains("Alice Martin", outlook.Html(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Image_du_pc_deposee_a_cote_de_la_signature_et_remise_si_supprimee()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        byte[] png = AssetTests.Png(150, 50);
        string name = (await AssetTests.Upload(client, png))["name"]!.GetValue<string>();
        await AssetTests.AddImageToDefaultTemplate(client, "asset:" + name);
        await Publish(server);

        var outlook = new FakeOutlook { Accounts = { "alice.martin@exemple.fr" } };
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        var runner = new AgentRunner(outlook, http, StateDirectory(), _ => { });
        runner.RunCycle();

        // Convention d'Outlook : images dans « <nom>_files », référencées en relatif depuis le .htm.
        string image = Path.Combine(outlook.SignaturesDirectory, SignatureInstaller.BaseName + "_files", name);
        Assert.Equal(png, File.ReadAllBytes(image));
        string html = outlook.Html();
        Assert.Contains("src=\"Signature%20Manager_files/" + name + "\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("asset:", html, StringComparison.Ordinal);

        // Image supprimée ou remplacée sur le poste : remise en place au cycle suivant (sans la console).
        File.Delete(image);
        Assert.Equal(1, runner.RunCycle(contactConsole: false).Corrections);
        Assert.Equal(png, File.ReadAllBytes(image));
        File.WriteAllBytes(image, [1, 2, 3]);
        Assert.Equal(1, runner.RunCycle(contactConsole: false).Corrections);
        Assert.Equal(png, File.ReadAllBytes(image));
        Assert.Equal(0, runner.RunCycle(contactConsole: false).Corrections);

        // Désinstallation : le dossier d'images part avec la signature.
        runner.Uninstall();
        Assert.False(Directory.Exists(Path.GetDirectoryName(image)));
    }

    [Fact]
    public async Task Essai_avec_mon_nom_adresse_lue_dans_outlook()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        var outlook = new FakeOutlook { Accounts = { "remi.essai@perso.example" } };
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        var runner = new AgentRunner(outlook, http, StateDirectory(), _ => { });
        Assert.True(runner.RunCycle().ConsoleReached); // l'agent se présente : la console connaît l'adresse lue dans Outlook

        // Association précédente à une personne de l'exemple : remplacée par la fiche « avec mon nom ».
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/agents/mappings", new { account = "remi.essai@perso.example", address = "alice.martin@exemple.fr" })).StatusCode);
        HttpResponseMessage saved = await client.PostAsJsonAsync("/api/directory/person", new { email = "remi.essai@perso.example", displayName = "  Remi   Essai ", jobTitle = "Gerant", company = "Ma Societe", telephone = "06 11 22 33 44" });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        JsonNode mappings = JsonNode.Parse(await client.GetStringAsync("/api/agents"))!["mappings"]!;
        Assert.Null(mappings["remi.essai@perso.example"]);
        await Publish(server);

        CycleReport report = runner.RunCycle();
        Assert.Equal(AgentAccountState.Installed, Assert.Single(report.Accounts).Status);
        string html = outlook.Html();
        Assert.Contains("Remi Essai", html, StringComparison.Ordinal);
        Assert.Contains("Gerant", html, StringComparison.Ordinal);
        Assert.Contains("06 11 22 33 44", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Alice Martin", html, StringComparison.Ordinal);

        // Mise à jour de la même fiche (pas de doublon) ; saisies refusées avec un message clair.
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/directory/person", new { email = "REMI.essai@perso.example", displayName = "Remi Essai", jobTitle = "Directeur" })).StatusCode);
        JsonNode directory = JsonNode.Parse(await client.GetStringAsync("/api/directory"))!;
        Assert.Single(directory.AsArray(), p => p!["email"]!.GetValue<string>().Equals("remi.essai@perso.example", StringComparison.OrdinalIgnoreCase));
        foreach (object bad in new object[]
        {
            new { email = "remi.essai@perso.example", displayName = " " },
            new { email = "pas-une-adresse", displayName = "Remi" },
            new { email = "remi.essai@perso.example", displayName = "Remi", telephone = "<script>" },
            new { email = "remi.essai@perso.example", displayName = new string('x', 101) },
        })
        {
            HttpResponseMessage refused = await client.PostAsJsonAsync("/api/directory/person", bad);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }
    }

    [Fact]
    public async Task Mode_strict_masque_les_autres_signatures_sans_les_effacer()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        await Publish(server);
        var outlook = new FakeOutlook { Accounts = { "alice.martin@exemple.fr" } };
        Directory.CreateDirectory(outlook.SignaturesDirectory);
        string signatures = outlook.SignaturesDirectory;
        File.WriteAllText(Path.Combine(signatures, "Perso.htm"), "<p>Ancienne signature</p>");
        File.WriteAllText(Path.Combine(signatures, "Perso.txt"), "Ancienne signature");
        Directory.CreateDirectory(Path.Combine(signatures, "Perso_fichiers"));
        File.WriteAllBytes(Path.Combine(signatures, "Perso_fichiers", "image001.png"), [1, 2, 3]);
        File.WriteAllText(Path.Combine(signatures, "Perso_2.htm"), "<p>Autre</p>");
        Directory.CreateDirectory(Path.Combine(signatures, "Perso_2_files"));
        var log = new List<string>();
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        var runner = new AgentRunner(outlook, http, StateDirectory(), log.Add);

        // Sans mode strict : rien n'est touché.
        runner.RunCycle();
        Assert.True(File.Exists(Path.Combine(signatures, "Perso.htm")));

        // Mode strict : les autres signatures quittent la liste d'Outlook, avec leurs dossiers d'images, sans rien effacer.
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/agents/settings", new { hideOtherSignatures = true })).StatusCode);
        Assert.True(JsonNode.Parse(await client.GetStringAsync("/api/agents"))!["settings"]!["hideOtherSignatures"]!.GetValue<bool>());
        runner.RunCycle();
        Assert.Equal([SignatureInstaller.BaseName + ".htm", SignatureInstaller.BaseName + ".txt"], Directory.GetFiles(signatures).Select(Path.GetFileName).Order().ToArray());
        Assert.Empty(Directory.GetDirectories(signatures));
        string hidden = runner.HiddenSignaturesRoot;
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(hidden, "Perso", "Perso_fichiers", "image001.png")));
        Assert.True(Directory.Exists(Path.Combine(hidden, "Perso_2", "Perso_2_files")));
        Assert.Contains(log, l => l.Contains("« Perso » masquée", StringComparison.Ordinal));

        // Une nouvelle signature créée ensuite est masquée à son tour (dossier distinct si le nom est repris).
        File.WriteAllText(Path.Combine(signatures, "Perso.htm"), "<p>Recréée</p>");
        runner.RunCycle(contactConsole: false);
        Assert.False(File.Exists(Path.Combine(signatures, "Perso.htm")));
        Assert.Equal("<p>Recréée</p>", File.ReadAllText(Path.Combine(hidden, "Perso (2)", "Perso.htm")));

        // Mode strict désactivé : tout revient ; la version recréée, dont le nom est déjà pris, reste de côté (pas d'écrasement).
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/agents/settings", new { hideOtherSignatures = false })).StatusCode);
        runner.RunCycle();
        Assert.Equal("<p>Ancienne signature</p>", File.ReadAllText(Path.Combine(signatures, "Perso.htm")));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(signatures, "Perso_fichiers", "image001.png")));
        Assert.True(File.Exists(Path.Combine(signatures, "Perso_2.htm")));
        Assert.True(File.Exists(Path.Combine(hidden, "Perso (2)", "Perso.htm")));

        // Désinstallation : ce qui reste de côté est conservé (jamais effacé).
        runner.Uninstall();
        Assert.True(File.Exists(Path.Combine(hidden, "Perso (2)", "Perso.htm")));
        Assert.True(File.Exists(Path.Combine(signatures, "Perso.htm")));
    }

    [Fact]
    public async Task Mode_strict_rien_n_est_masque_sans_signature_officielle_et_desinstallation_restaure()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/agents/settings", new { hideOtherSignatures = true })).StatusCode);
        var outlook = new FakeOutlook { Accounts = { "inconnu@perso.example" } };
        Directory.CreateDirectory(outlook.SignaturesDirectory);
        File.WriteAllText(Path.Combine(outlook.SignaturesDirectory, "Perso.htm"), "<p>Ancienne</p>");
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        var runner = new AgentRunner(outlook, http, StateDirectory(), _ => { });

        // Compte hors annuaire : aucune signature officielle installée, donc rien n'est masqué (jamais laisser sans signature).
        await Publish(server);
        runner.RunCycle();
        Assert.True(File.Exists(Path.Combine(outlook.SignaturesDirectory, "Perso.htm")));

        // Une fois la signature officielle en place, l'ancienne est masquée ; la désinstallation la remet.
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/agents/mappings", new { account = "inconnu@perso.example", address = "alice.martin@exemple.fr" })).StatusCode);
        runner.RunCycle();
        Assert.False(File.Exists(Path.Combine(outlook.SignaturesDirectory, "Perso.htm")));
        runner.Uninstall();
        Assert.Equal("<p>Ancienne</p>", File.ReadAllText(Path.Combine(outlook.SignaturesDirectory, "Perso.htm")));
        Assert.False(Directory.Exists(runner.HiddenSignaturesRoot));
    }

    [Fact]
    public async Task Controle_a_l_envoi_remet_la_signature_effacee_sans_jamais_la_doubler()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        byte[] png = AssetTests.Png(150, 50);
        string logo = (await AssetTests.Upload(client, png))["name"]!.GetValue<string>();
        await AssetTests.AddImageToDefaultTemplate(client, "asset:" + logo);
        await Publish(server);
        var outlook = new FakeOutlook { Accounts = { "alice.martin@exemple.fr" } };
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        var runner = new AgentRunner(outlook, http, StateDirectory(), _ => { });
        runner.RunCycle();
        const string erased = "<html><body><div class=WordSection1><p class=MsoNormal>Bonjour,<o:p></o:p></p><p class=MsoNormal>Voici le devis.<o:p></o:p></p></div></body></html>";

        // Sans mode strict : aucun contrôle.
        Assert.False(runner.SendCheckEnabled);
        Assert.Null(runner.CheckOutgoing(null, erased, html: true));

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/agents/settings", new { hideOtherSignatures = true })).StatusCode);
        runner.RunCycle();
        Assert.True(runner.SendCheckEnabled);

        // Signature effacée : remise, avec le logo à joindre au message.
        OutgoingCheck check = runner.CheckOutgoing(null, erased, html: true)!;
        Assert.Equal(SigMgr.Gateway.ApplyOutcome.Inserted, check.Outcome);
        Assert.Contains("Voici le devis.", check.NewBody, StringComparison.Ordinal);
        Assert.Contains("Alice Martin", check.NewBody, StringComparison.Ordinal);
        Assert.Contains("asset:" + logo, check.NewBody, StringComparison.Ordinal);
        Assert.Equal(png, File.ReadAllBytes(check.Images[logo]));

        // Signature présente, remise en forme par Outlook (marqueurs perdus, autre mise en page) : rien n'est ajouté.
        string installed = outlook.Html();
        string reformatted = "<html><body><p class=MsoNormal>Bonjour,</p>" + System.Text.RegularExpressions.Regex.Replace(
            installed[(installed.IndexOf("<body>", StringComparison.Ordinal) + 6)..installed.IndexOf("</body>", StringComparison.Ordinal)],
            "<a name=\"sm1-[^\"]*\"></a>", string.Empty).Replace("<td", "<td class=MsoNormal", StringComparison.Ordinal) + "</body></html>";
        Assert.DoesNotContain("sm1-b", reformatted, StringComparison.Ordinal);
        Assert.Equal(SigMgr.Gateway.ApplyOutcome.AlreadyValid, runner.CheckOutgoing(null, reformatted, html: true)!.Outcome);
        Assert.Null(runner.CheckOutgoing("alice.martin@exemple.fr", reformatted, html: true)!.NewBody);

        // Une ligne retouchée ne déclenche pas d'ajout (tolérance) : c'est la passerelle qui rétablira, sans doublon.
        string retouched = reformatted.Replace("Chargée de communication", "Directrice", StringComparison.Ordinal)
            .Replace("Charg&#233;e de communication", "Directrice", StringComparison.Ordinal);
        Assert.Equal(SigMgr.Gateway.ApplyOutcome.AlreadyValid, runner.CheckOutgoing(null, retouched, html: true)!.Outcome);

        // Texte brut : signature ajoutée sous le texte, avec le séparateur « -- ».
        OutgoingCheck text = runner.CheckOutgoing(null, "Bonjour,\r\n\r\nVoici le devis.\r\n\r\nCordialement,", html: false)!;
        Assert.Equal(SigMgr.Gateway.ApplyOutcome.Inserted, text.Outcome);
        Assert.Contains("Cordialement,\r\n\r\n-- \r\nAlice Martin", text.NewBody, StringComparison.Ordinal);
        Assert.Empty(text.Images);

        // Compte d'envoi inconnu de l'annuaire et sans association : rien à faire.
        Assert.Null(runner.CheckOutgoing("inconnu@ailleurs.example", erased, html: true));
    }

    [Fact]
    public void Adresse_de_la_console_installee_puis_notee_puis_par_defaut()
    {
        string root = Path.Combine(Path.GetTempPath(), "sigmgr-layout-" + Guid.NewGuid().ToString("N"));
        string state = AgentLayout.StateDirectory(root);
        Assert.Equal(new Uri(AgentLayout.DefaultConsole), AgentLayout.ResolveConsole(state, root));

        // Adresse notée par la console du PC (mode poste) : seulement locale.
        Directory.CreateDirectory(Path.Combine(root, "SignatureManager"));
        File.WriteAllText(Path.Combine(root, "SignatureManager", "console.url"), "http://127.0.0.1:5081\r\n");
        Assert.Equal(new Uri("http://127.0.0.1:5081"), AgentLayout.ResolveConsole(state, root));
        File.WriteAllText(Path.Combine(root, "SignatureManager", "console.url"), "http://autre-machine:5081");
        Assert.Equal(new Uri(AgentLayout.DefaultConsole), AgentLayout.ResolveConsole(state, root));

        // Adresse donnée à l'installation : prioritaire, peut être sur le réseau.
        new AgentConfig { Console = "https://console.exemple.local:5443" }.Save(state);
        Assert.Equal(new Uri("https://console.exemple.local:5443"), AgentLayout.ResolveConsole(state, root));
        Assert.Null(AgentLayout.TryConsole("ftp://x", allowRemote: true));
        Assert.Null(AgentLayout.TryConsole("https://user:pass@x", allowRemote: true));
        Assert.Null(AgentLayout.TryConsole("pas une adresse", allowRemote: true));

        Assert.Equal(Path.Combine(root, "Programs", "SignatureManager"), AgentLayout.InstallDirectory(root));
        Assert.Equal("\"C:\\Users\\Rémi D\\SignatureManagerAgent.exe\" --arriere-plan", AgentLayout.AutoStartCommand(@"C:\Users\Rémi D\SignatureManagerAgent.exe"));
        Directory.Delete(root, recursive: true);
    }
}
