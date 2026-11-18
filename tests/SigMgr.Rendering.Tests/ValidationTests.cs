using System.Linq;
using SigMgr.Rendering;
using Xunit;

namespace SigMgr.Rendering.Tests;

public class ValidationTests
{
    private static SignatureTemplate With(TemplateBlock block) => new() { Blocks = { block } };

    private static bool HasError(SignatureTemplate template) =>
        TemplateValidator.Validate(template).Any(i => i.Severity == IssueSeverity.Error);

    [Fact]
    public void Modeles_de_reference_valides()
    {
        Assert.Empty(TemplateValidator.Validate(Fixtures.Classic()));
        Assert.Empty(TemplateValidator.Validate(Fixtures.Columns()));
    }

    [Fact]
    public void Modele_vide_refuse() => Assert.True(HasError(new SignatureTemplate()));

    [Theory]
    [InlineData("red")]
    [InlineData("#FFF")]
    [InlineData("#12345G")]
    [InlineData("#000000;background:url(x)")]
    public void Couleur_invalide_refusee(string color)
    {
        Assert.True(HasError(With(new TextBlock { Text = "x", Color = color })));
    }

    [Fact]
    public void Police_avec_caracteres_speciaux_refusee()
    {
        var template = With(new TextBlock { Text = "x" });
        template.Style.FontFamily = "Arial;\"><script>";
        Assert.True(HasError(template));
    }

    [Theory]
    [InlineData("http://cdn.exemple.fr/logo.png")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:image/png;base64,AAAA")]
    [InlineData("https://user:pass@cdn.exemple.fr/logo.png")]
    [InlineData("")]
    public void Image_non_https_refusee(string source)
    {
        Assert.True(HasError(With(new ImageBlock { Source = source, AltText = "Logo", WidthPx = 10, HeightPx = 10 })));
    }

    [Theory]
    [InlineData("asset:0123456789abcdef0123456789abcdef.png", false)]
    [InlineData("asset:0123456789abcdef0123456789abcdef.jpg", false)]
    [InlineData("asset:0123456789ABCDEF0123456789ABCDEF.png", true)]
    [InlineData("asset:0123456789abcdef0123456789abcdef.svg", true)]
    [InlineData("asset:../workspace.json", true)]
    [InlineData("asset:", true)]
    public void Image_du_pc_reference_controlee(string source, bool error)
    {
        Assert.Equal(error, HasError(With(new ImageBlock { Source = source, AltText = "Logo", WidthPx = 10, HeightPx = 10 })));
    }

    [Fact]
    public void Image_du_pc_rendue_avec_sa_reference()
    {
        const string source = "asset:0123456789abcdef0123456789abcdef.png";
        RenderedSignature rendered = SignatureRenderer.Render(With(new ImageBlock { Source = source, AltText = "Logo", WidthPx = 120, HeightPx = 40 }), new SignatureProfile());
        Assert.Contains("src=\"" + source + "\"", rendered.Html, System.StringComparison.Ordinal);
        Assert.Equal(["0123456789abcdef0123456789abcdef.png"], AssetReference.Find(rendered.Html));
    }

    [Fact]
    public void Image_du_pc_conservee_en_mode_expert()
    {
        const string html = "<p>{{displayName}}</p><img src=\"asset:0123456789abcdef0123456789abcdef.gif\" alt=\"Logo\" width=\"50\" height=\"20\"><img src=\"file:///c:/x.png\" alt=\"x\">";
        RenderedSignature rendered = SignatureRenderer.Render(new SignatureTemplate { CustomHtml = html }, new SignatureProfile());
        Assert.Contains("asset:0123456789abcdef0123456789abcdef.gif", rendered.Html, System.StringComparison.Ordinal);
        Assert.DoesNotContain("file:", rendered.Html, System.StringComparison.Ordinal);
    }

    [Fact]
    public void Image_sans_texte_alternatif_refusee()
    {
        Assert.True(HasError(With(new ImageBlock { Source = "https://x.fr/a.png", AltText = " ", WidthPx = 10, HeightPx = 10 })));
    }

    [Fact]
    public void Colonnes_imbriquees_refusees()
    {
        var inner = new ColumnsBlock { Columns = { new TemplateColumn { Blocks = { new TextBlock { Text = "x" } } } } };
        var outer = new ColumnsBlock { Columns = { new TemplateColumn { Blocks = { inner } } } };
        Assert.True(HasError(With(outer)));
    }

    [Fact]
    public void Trop_de_colonnes_refuse()
    {
        var block = new ColumnsBlock();
        for (int i = 0; i < 4; i++)
        {
            block.Columns.Add(new TemplateColumn { Blocks = { new TextBlock { Text = "x" } } });
        }

        Assert.True(HasError(With(block)));
    }

    [Fact]
    public void Champ_inconnu_signale_en_avertissement()
    {
        var issues = TemplateValidator.Validate(With(new TextBlock { Text = "{{fonctionn}}" }));
        Assert.Contains(issues, i => i.Severity == IssueSeverity.Warning && i.Message.Contains("fonctionn", System.StringComparison.Ordinal));
        Assert.DoesNotContain(issues, i => i.Severity == IssueSeverity.Error);
    }

    [Fact]
    public void Champ_personnalise_accepte()
    {
        Assert.Empty(TemplateValidator.Validate(With(new TextBlock { Text = "{{ext.matricule}}" })));
    }

    [Fact]
    public void Condition_sur_champ_inconnu_refusee()
    {
        Assert.True(HasError(With(new TextBlock { Text = "x", Conditions = { new BlockCondition { Field = "inconnu" } } })));
    }

    [Fact]
    public void Lien_invalide_refuse()
    {
        Assert.True(HasError(With(new LinksBlock { Items = { new LinkItem { Label = "X", Url = "javascript:alert(1)" } } })));
    }

    [Fact]
    public void Rendu_d_un_modele_invalide_leve_une_exception_explicite()
    {
        var ex = Assert.Throws<TemplateValidationException>(() =>
            SignatureRenderer.Render(With(new TextBlock { Text = "x", Color = "rouge" }), new SignatureProfile()));
        Assert.NotEmpty(ex.Issues);
    }
}
