using System;
using System.Linq;
using SigMgr.Rendering;
using Xunit;

namespace SigMgr.Rendering.Tests;

/// <summary>Mode expert : HTML saisi à la main, assaini (il part dans chaque e-mail).</summary>
public sealed class ExpertHtmlTests
{
    private static SignatureProfile Profile(string name = "Alice Martin") => new SignatureProfile()
        .Set(ProfileFields.DisplayName, name).Set(ProfileFields.JobTitle, "Chargée de communication").Set(ProfileFields.Email, "alice@exemple.fr");

    private static SignatureTemplate Expert(string html, string? text = null) => new() { Id = "x", Name = "Expert", CustomHtml = html, CustomText = text };

    [Fact]
    public void Mise_en_page_email_conservee_et_champs_remplaces()
    {
        const string html = "<table cellpadding=\"0\" cellspacing=\"0\"><tr><td style=\"font-family:Arial;color:#0B5394\"><b>{{displayName}}</b><br>{{jobTitle}}<br>"
            + "<a href=\"mailto:{{email}}\">{{email}}</a> · <a href=\"tel:+33123456789\">01 23 45 67 89</a> · <a href=\"https://www.exemple.fr\">exemple.fr</a></td></tr></table>";
        RenderedSignature result = SignatureRenderer.Render(Expert(html), Profile());
        Assert.Contains("<b>Alice Martin</b>", result.Html, StringComparison.Ordinal);
        Assert.Contains("href=\"mailto:alice@exemple.fr\"", result.Html, StringComparison.Ordinal);
        Assert.Contains("href=\"tel:+33123456789\"", result.Html, StringComparison.Ordinal);
        Assert.Contains("font-family", result.Html, StringComparison.Ordinal); // styles en ligne conservés
        Assert.Contains("color", result.Html, StringComparison.Ordinal);
        Assert.Empty(result.Warnings);
        Assert.Equal(["-- ", "Alice Martin", "Chargée de communication", "alice@exemple.fr · 01 23 45 67 89 · exemple.fr"], result.Text.Split('\n'));
    }

    [Fact]
    public void Valeurs_de_l_annuaire_echappees()
    {
        RenderedSignature result = SignatureRenderer.Render(Expert("<p>{{displayName}}</p>"), Profile("<img src=x onerror=alert(1)>Pirate"));
        Assert.DoesNotContain("<img", result.Html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;img", result.Html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<p onclick=\"vol()\">Alice</p>", "attribut « onclick »")]
    [InlineData("<script>alert(1)</script><p>Alice</p>", "balise <script>")]
    [InlineData("<a href=\"javascript:alert(1)\">clic</a>", "attribut « href »")]
    [InlineData("<style>p{color:red}</style><p>Alice</p>", "balise <style>")]
    [InlineData("<iframe src=\"https://exemple.fr\"></iframe><p>Alice</p>", "balise <iframe>")]
    [InlineData("<form action=\"https://pirate.example\"><input name=\"mdp\"></form>", "balise <form>")]
    public void Contenu_dangereux_retire_et_signale(string html, string removed)
    {
        RenderedSignature result = SignatureRenderer.Render(Expert(html), Profile());
        Assert.DoesNotContain("script", result.Html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onclick", result.Html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", result.Html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<style", result.Html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<iframe", result.Html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<form", result.Html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(result.Warnings, w => w.Message.Contains(removed, StringComparison.Ordinal));
    }

    [Fact]
    public void Conseils_de_compatibilite()
    {
        RenderedSignature result = SignatureRenderer.Render(Expert("<div style=\"display:flex;border-radius:8px\"><img src=\"https://exemple.fr/logo.svg\"></div>"), Profile());
        string[] messages = result.Warnings.Select(w => w.Message).ToArray();
        Assert.Contains(messages, m => m.Contains("flex", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("border-radius", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("SVG", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("alt", StringComparison.Ordinal));
    }

    [Fact]
    public void Texte_saisi_prioritaire_et_marqueurs_poses()
    {
        RenderedSignature result = SignatureRenderer.Render(Expert("<p>{{displayName}}</p>", "{{displayName}}\n{{jobTitle|Collaborateur}}"), Profile(),
            new RenderOptions { VariantId = "v-1", PublicationVersion = 3, IncludeTextSeparator = true });
        Assert.Equal("-- \nAlice Martin\nChargée de communication", result.Text);
        Assert.StartsWith("<a name=\"sm1-b.v-1.3\"></a>", result.Html, StringComparison.Ordinal);
        Assert.Equal(SignatureRenderer.Render(Expert("<p>{{displayName}}</p>"), Profile()).HtmlFingerprint, result.HtmlFingerprint);
    }

    [Fact]
    public void Validation_du_mode_expert()
    {
        Assert.DoesNotContain(TemplateValidator.Validate(Expert("<p>{{displayName}}</p>")), i => i.Severity == IssueSeverity.Error); // blocs vides acceptés
        Assert.Contains(TemplateValidator.Validate(Expert("<p>{{inconnu}}</p>")), i => i.Severity == IssueSeverity.Warning && i.Message.Contains("inconnu", StringComparison.Ordinal));
        Assert.Contains(TemplateValidator.Validate(Expert(new string('x', ExpertHtml.MaxLength + 1))), i => i.Severity == IssueSeverity.Error);
    }
}
