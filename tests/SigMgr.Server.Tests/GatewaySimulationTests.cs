using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>« Tester la passerelle » : le moteur réel de la passerelle, exécuté par la console sur les données de démonstration.</summary>
public sealed class GatewaySimulationTests : IClassFixture<ServerFixture>
{
    private readonly ServerFixture server;

    public GatewaySimulationTests(ServerFixture server) => this.server = server;

    private async Task<JsonNode> Simulate(object request)
    {
        using HttpClient client = server.Client();
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/gateway/simulate", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonNode body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.True(body["ok"]!.GetValue<bool>());
        return body["simulation"]!;
    }

    [Fact]
    public async Task Nouveau_message_signature_ajoutee()
    {
        JsonNode s = await Simulate(new { from = "alice.martin@exemple.fr", scenario = "new", format = "html", subject = "Devis", message = "Bonjour,\n\nVoici le devis." });
        Assert.Equal("Inserted", s["outcome"]!.GetValue<string>());
        Assert.Equal("Signature ajoutée", s["verdict"]!.GetValue<string>());
        Assert.Equal("Tous les utilisateurs", s["ruleName"]!.GetValue<string>());
        Assert.DoesNotContain("Alice Martin</span>", s["before"]!["html"]!.GetValue<string>(), StringComparison.Ordinal);
        string after = s["after"]!["html"]!.GetValue<string>();
        Assert.Contains("Voici le devis.", after, StringComparison.Ordinal);
        Assert.Contains("Alice Martin", after, StringComparison.Ordinal);
        Assert.Contains("sm1-b.", after, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Signature_modifiee_a_la_main_retablie()
    {
        JsonNode s = await Simulate(new { from = "alice.martin@exemple.fr", scenario = "modified", format = "html", message = "Bonjour" });
        Assert.Equal("Replaced", s["outcome"]!.GetValue<string>());
        Assert.Contains("modifié à la main", s["before"]!["html"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.DoesNotContain("modifié à la main", s["after"]!["html"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("html")]
    [InlineData("text")]
    public async Task Signature_tapee_a_la_main_remplacee(string format)
    {
        JsonNode s = await Simulate(new { from = "alice.martin@exemple.fr", scenario = "handwritten", format, message = "Bonjour,\n\nVoici le devis.\n\nBien à vous," });
        Assert.Equal("ReplacedHandwritten", s["outcome"]!.GetValue<string>());
        Assert.Equal("Signature tapée à la main remplacée", s["verdict"]!.GetValue<string>());
        string before = s["before"]![format]!.GetValue<string>();
        string after = s["after"]![format]!.GetValue<string>();
        Assert.Contains("Alice M.", before, StringComparison.Ordinal);
        Assert.Contains("06 99 99 99 99", before, StringComparison.Ordinal);
        Assert.DoesNotContain("06 99 99 99 99", after, StringComparison.Ordinal);
        Assert.DoesNotContain("Directeur général", after, StringComparison.Ordinal);
        Assert.Contains(" vous,", after, StringComparison.Ordinal); // formule gardée (accent encodé en HTML)
        Assert.Contains("Alice Martin", after, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ancienne_signature_choisie_dans_outlook_remplacee()
    {
        JsonNode s = await Simulate(new { from = "alice.martin@exemple.fr", scenario = "outlook", format = "html", message = "Bonjour,\n\nVoici le devis.\n\nCordialement," });
        Assert.Equal("ReplacedOutlookSignature", s["outcome"]!.GetValue<string>());
        Assert.Equal("Ancienne signature remplacée", s["verdict"]!.GetValue<string>());
        Assert.Contains("ancien-site", s["before"]!["html"]!.GetValue<string>(), StringComparison.Ordinal);
        string after = s["after"]!["html"]!.GetValue<string>();
        Assert.DoesNotContain("ancien-site", after, StringComparison.Ordinal);
        Assert.Contains("Voici le devis.", after, StringComparison.Ordinal);
        Assert.Contains("Alice Martin", after, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reponse_signature_au_dessus_de_l_historique()
    {
        JsonNode s = await Simulate(new { from = "bruno.leroy@exemple.fr", scenario = "reply", format = "html", message = "Oui, c'est possible." });
        string after = s["after"]!["html"]!.GetValue<string>();
        Assert.Equal("Équipe commerciale", s["ruleName"]!.GetValue<string>());
        Assert.True(after.IndexOf("sm1-b.", StringComparison.Ordinal) < after.IndexOf("divRplyFwdMsg", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Texte_brut_signature_texte_ajoutee()
    {
        JsonNode s = await Simulate(new { from = "emma.petit@exemple.fr", scenario = "new", format = "text", message = "Bonjour" });
        Assert.Equal("Inserted", s["outcome"]!.GetValue<string>());
        Assert.Contains("-- \nEmma Petit", s["after"]!["text"]!.GetValue<string>().Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("noreply@exemple.fr", "new", "SkippedNoSignatureRule")]
    [InlineData("alice.martin@exemple.fr", "protected", "SkippedProtected")]
    [InlineData("inconnu@ailleurs.example", "new", "SkippedNoAssignment")]
    public async Task Messages_laisses_intacts(string from, string scenario, string outcome)
    {
        JsonNode s = await Simulate(new { from, scenario, format = "html", message = "Bonjour" });
        Assert.Equal(outcome, s["outcome"]!.GetValue<string>());
        Assert.DoesNotContain("sm1-b.", s["after"]!["raw"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pas-une-adresse", "new")]
    [InlineData("alice.martin@exemple.fr", "inconnu")]
    public async Task Demande_invalide_refusee_avec_explication(string from, string scenario)
    {
        using HttpClient client = server.Client();
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/gateway/simulate", new { from, scenario });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(JsonNode.Parse(await response.Content.ReadAsStringAsync())!["message"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Simulation_sans_en_tete_anti_csrf_refusee()
    {
        using HttpClient client = server.Client(withCsrfHeader: false);
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/gateway/simulate", new { from = "alice.martin@exemple.fr" });
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }
}
