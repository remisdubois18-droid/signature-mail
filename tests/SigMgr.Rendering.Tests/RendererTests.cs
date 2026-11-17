using System;
using System.Linq;
using System.Text.Json;
using SigMgr.Rendering;
using SigMgr.Signature.Core.Fingerprinting;
using Xunit;

namespace SigMgr.Rendering.Tests;

public class RendererTests
{
    [Fact]
    public void Valeur_de_repli_utilisee_si_champ_vide()
    {
        RenderedSignature rendered = SignatureRenderer.Render(Fixtures.Classic(), Fixtures.Bruno());
        Assert.Contains("Collaborateur", rendered.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Ligne_masquee_si_champ_vide()
    {
        RenderedSignature rendered = SignatureRenderer.Render(Fixtures.Classic(), Fixtures.Bruno());
        Assert.DoesNotContain("Tél.", rendered.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Tél.", rendered.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("Site :", rendered.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Espaces_et_separateurs_orphelins_nettoyes()
    {
        var template = new SignatureTemplate { Blocks = { new TextBlock { Text = "{{givenName}}   {{surname}}" } } };
        RenderedSignature rendered = SignatureRenderer.Render(template, new SignatureProfile().Set("surname", "Martin"));
        Assert.Equal("-- \nMartin", rendered.Text);
    }

    [Fact]
    public void Condition_d_affichage_respectee()
    {
        Assert.Contains("Équipe commerciale", SignatureRenderer.Render(Fixtures.Columns(), Fixtures.Bruno()).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Équipe commerciale", SignatureRenderer.Render(Fixtures.Columns(), Fixtures.Alice()).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Lien_telephone_ne_contient_que_des_chiffres()
    {
        RenderedSignature rendered = SignatureRenderer.Render(Fixtures.Classic(), Fixtures.Alice());
        Assert.Contains("href=\"tel:+33123456789\"", rendered.Html, StringComparison.Ordinal);
    }

    [Fact]
    public void Rendu_deterministe()
    {
        RenderedSignature a = SignatureRenderer.Render(Fixtures.Classic(), Fixtures.Alice());
        RenderedSignature b = SignatureRenderer.Render(Fixtures.Classic(), Fixtures.Alice());
        Assert.Equal(a.Html, b.Html);
        Assert.Equal(a.Text, b.Text);
        Assert.Equal(a.HtmlFingerprint, b.HtmlFingerprint);
    }

    [Fact]
    public void Texte_commence_par_le_separateur_standard_sans_lignes_vides_doublees()
    {
        string text = SignatureRenderer.Render(Fixtures.Classic(), Fixtures.Alice()).Text;
        Assert.StartsWith("-- \n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\n\n\n", text, StringComparison.Ordinal);
        Assert.False(text.EndsWith('\n'));
    }

    [Fact]
    public void Attributs_d_annuaire_hostiles_echappes()
    {
        SignatureProfile hostile = Fixtures.Alice()
            .Set(ProfileFields.DisplayName, "<script>alert(1)</script>")
            .Set(ProfileFields.JobTitle, "\"><img src=x onerror=alert(1)>")
            .Set(ProfileFields.Website, "javascript:alert(1)")
            .Set(ProfileFields.Email, "x@y.fr\" onclick=\"alert(1)");

        RenderedSignature rendered = SignatureRenderer.Render(Fixtures.Classic(), hostile);

        Assert.Empty(EmailSafeHtmlPolicy.FindViolations(rendered.Html));
        Assert.DoesNotContain("<script", rendered.Html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img src=x", rendered.Html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("href=\"javascript", rendered.Html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;", rendered.Html, StringComparison.Ordinal);
        Assert.Equal(2, rendered.Warnings.Count);
    }

    [Fact]
    public void Marqueurs_ajoutes_et_retrouvables()
    {
        RenderedSignature rendered = SignatureRenderer.Render(Fixtures.Classic(), Fixtures.Alice(), new RenderOptions { VariantId = "alice-new", PublicationVersion = 12 });
        MarkerSearchResult found = SignatureMarkers.Find("<p>Bonjour</p>" + rendered.Html);
        Assert.Equal(MarkerSearchStatus.Found, found.Status);
        Assert.Equal("alice-new", found.VariantId);
        Assert.Equal(12, found.PublicationVersion);
        Assert.Equal(rendered.HtmlFingerprint, SignatureFingerprint.FromHtml(found.InnerHtml!));
    }

    [Fact]
    public void Empreinte_identique_avec_ou_sans_marqueurs()
    {
        RenderedSignature plain = SignatureRenderer.Render(Fixtures.Classic(), Fixtures.Alice());
        RenderedSignature marked = SignatureRenderer.Render(Fixtures.Classic(), Fixtures.Alice(), new RenderOptions { VariantId = "v1", PublicationVersion = 1 });
        Assert.Equal(plain.HtmlFingerprint, marked.HtmlFingerprint);
        Assert.Equal(plain.HtmlFingerprint, SignatureFingerprint.FromHtml(marked.Html));
    }

    [Fact]
    public void Profils_differents_empreintes_differentes()
    {
        Assert.NotEqual(
            SignatureRenderer.Render(Fixtures.Classic(), Fixtures.Alice()).HtmlFingerprint,
            SignatureRenderer.Render(Fixtures.Classic(), Fixtures.Bruno()).HtmlFingerprint);
    }

    [Fact]
    public void Modele_serialise_en_json_puis_relu_donne_le_meme_rendu()
    {
        string json = JsonSerializer.Serialize(Fixtures.Classic());
        SignatureTemplate reloaded = JsonSerializer.Deserialize<SignatureTemplate>(json)!;
        Assert.Contains("\"type\":\"field\"", json, StringComparison.Ordinal);
        Assert.Equal(
            SignatureRenderer.Render(Fixtures.Classic(), Fixtures.Alice()).Html,
            SignatureRenderer.Render(reloaded, Fixtures.Alice()).Html);
    }

    [Fact]
    public void Type_de_bloc_inconnu_refuse_a_la_lecture()
    {
        const string json = "{\"Id\":\"x\",\"Blocks\":[{\"type\":\"html\",\"Raw\":\"<script>\"}]}";
        Assert.ThrowsAny<JsonException>(() => JsonSerializer.Deserialize<SignatureTemplate>(json));
    }
}
