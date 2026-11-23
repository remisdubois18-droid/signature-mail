using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SigMgr.Rendering;
using Xunit;

namespace SigMgr.Rendering.Tests;

/// <summary>Blocs ajoutés pour l'éditeur (bannière, réseaux sociaux) et affichage conditionnel.</summary>
public class EditorBlocksTests
{
    private static readonly JsonSerializerOptions ConsoleJson = CreateConsoleJson();

    private const string Icon = "asset:0123456789abcdef0123456789abcdef.png";

    private static JsonSerializerOptions CreateConsoleJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { AllowOutOfOrderMetadataProperties = true };
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        return options;
    }

    private static SignatureTemplate With(params TemplateBlock[] blocks)
    {
        var template = new SignatureTemplate();
        foreach (TemplateBlock block in blocks)
        {
            template.Blocks.Add(block);
        }

        return template;
    }

    private static bool HasError(SignatureTemplate template) =>
        TemplateValidator.Validate(template).Any(i => i.Severity == IssueSeverity.Error);

    private static BannerBlock Banner() => new() { Source = "https://cdn.exemple.fr/b.png", AltText = "Salon", WidthPx = 400, HeightPx = 80, LinkUrl = "https://www.exemple.fr/salon" };

    [Fact]
    public void Modele_campagne_valide() => Assert.Empty(TemplateValidator.Validate(Fixtures.Campaign()));

    [Fact]
    public void Banniere_cliquable_et_presente_dans_la_version_texte()
    {
        RenderedSignature rendered = SignatureRenderer.Render(With(Banner()), Fixtures.Alice());
        Assert.Contains("<a href=\"https://www.exemple.fr/salon\" style=\"text-decoration:none\"><img src=\"https://cdn.exemple.fr/b.png\" alt=\"Salon\" width=\"400\" height=\"80\"", rendered.Html, StringComparison.Ordinal);
        Assert.Contains("Salon (https://www.exemple.fr/salon)", rendered.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://")]
    public void Banniere_sans_lien_acceptee_et_non_cliquable(string link)
    {
        BannerBlock banner = Banner();
        banner.LinkUrl = link;
        Assert.False(HasError(With(banner)));
        RenderedSignature rendered = SignatureRenderer.Render(With(banner), Fixtures.Alice());
        Assert.Contains("alt=\"Salon\"", rendered.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("<a ", rendered.Html, StringComparison.Ordinal);
        Assert.Contains("Salon", rendered.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Salon (", rendered.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Banniere_image_du_pc_acceptee()
    {
        BannerBlock banner = Banner();
        banner.Source = Icon;
        RenderedSignature rendered = SignatureRenderer.Render(With(banner), Fixtures.Alice());
        Assert.Contains("src=\"" + Icon + "\"", rendered.Html, StringComparison.Ordinal);
        Assert.Equal(["0123456789abcdef0123456789abcdef.png"], AssetReference.Find(rendered.Html));
    }

    [Theory]
    [InlineData("", "Salon", 400, 80, "https://www.exemple.fr")]
    [InlineData("https://cdn.exemple.fr/b.png", "", 400, 80, "https://www.exemple.fr")]
    [InlineData("https://cdn.exemple.fr/b.png", "Salon", 700, 80, "https://www.exemple.fr")]
    [InlineData("https://cdn.exemple.fr/b.png", "Salon", 400, 500, "https://www.exemple.fr")]
    [InlineData("https://cdn.exemple.fr/b.png", "Salon", 400, 80, "javascript:alert(1)")]
    [InlineData("http://cdn.exemple.fr/b.png", "Salon", 400, 80, "https://www.exemple.fr")]
    public void Banniere_incomplete_refusee(string source, string alt, int width, int height, string link)
    {
        Assert.True(HasError(With(new BannerBlock { Source = source, AltText = alt, WidthPx = width, HeightPx = height, LinkUrl = link })));
    }

    [Fact]
    public void Reseaux_sans_icone_rendus_en_liens_texte()
    {
        var social = new SocialBlock { Items = { new SocialLink { Label = "LinkedIn", Url = "https://www.linkedin.com/company/x" }, new SocialLink { Label = "Facebook", Url = "https://www.facebook.com/x" } } };
        RenderedSignature rendered = SignatureRenderer.Render(With(social), Fixtures.Alice());
        Assert.DoesNotContain("<img", rendered.Html, StringComparison.Ordinal);
        Assert.Contains(">LinkedIn</a> | <a", rendered.Html, StringComparison.Ordinal);
        Assert.Contains("LinkedIn (https://www.linkedin.com/company/x) | Facebook (https://www.facebook.com/x)", rendered.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Reseau_avec_icone_rendu_en_image_cliquable_avec_texte_alternatif()
    {
        var social = new SocialBlock { IconSizePx = 24, Items = { new SocialLink { Label = "LinkedIn", Url = "https://www.linkedin.com/company/x", IconSource = Icon } } };
        RenderedSignature rendered = SignatureRenderer.Render(With(social), Fixtures.Alice());
        Assert.Contains("<a href=\"https://www.linkedin.com/company/x\" style=\"text-decoration:none\"><img src=\"" + Icon + "\" alt=\"LinkedIn\" width=\"24\" height=\"24\"", rendered.Html, StringComparison.Ordinal);
        Assert.Contains("LinkedIn (https://www.linkedin.com/company/x)", rendered.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "https://www.linkedin.com/x", null)]
    [InlineData("LinkedIn", "", null)]
    [InlineData("LinkedIn", "javascript:alert(1)", null)]
    [InlineData("LinkedIn", "https://www.linkedin.com/x", "http://cdn.exemple.fr/i.png")]
    [InlineData("LinkedIn", "https://www.linkedin.com/x", "asset:../../secret.png")]
    public void Reseau_invalide_refuse(string label, string url, string? icon)
    {
        Assert.True(HasError(With(new SocialBlock { Items = { new SocialLink { Label = label, Url = url, IconSource = icon } } })));
    }

    [Fact]
    public void Reseaux_vides_ou_trop_nombreux_refuses()
    {
        Assert.True(HasError(With(new SocialBlock())));
        var many = new SocialBlock();
        for (int i = 0; i < TemplateValidator.MaxLinkItems + 1; i++)
        {
            many.Items.Add(new SocialLink { Label = "R" + i, Url = "https://r.exemple.fr/" + i });
        }

        Assert.True(HasError(With(many)));
        Assert.True(HasError(With(new SocialBlock { IconSizePx = 100, Items = { new SocialLink { Label = "A", Url = "https://a.fr" } } })));
    }

    [Fact]
    public void Libelle_de_reseau_hostile_echappe()
    {
        var social = new SocialBlock { Items = { new SocialLink { Label = "<script>x</script>", Url = "https://a.fr", IconSource = Icon } } };
        RenderedSignature rendered = SignatureRenderer.Render(With(social), Fixtures.Alice());
        Assert.DoesNotContain("<script", rendered.Html, StringComparison.Ordinal);
        Assert.Contains("alt=\"&lt;script&gt;x&lt;/script&gt;\"", rendered.Html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ConditionOperator.NotEmpty, null, "Alice", true)]
    [InlineData(ConditionOperator.NotEmpty, null, "Bruno", false)]
    [InlineData(ConditionOperator.Empty, null, "Bruno", true)]
    [InlineData(ConditionOperator.EqualsValue, "chargée de communication", "Alice", true)]
    [InlineData(ConditionOperator.EqualsValue, " Chargée de communication ", "Alice", true)]
    [InlineData(ConditionOperator.EqualsValue, "Directrice", "Alice", false)]
    [InlineData(ConditionOperator.NotEqualsValue, "Directrice", "Alice", true)]
    [InlineData(ConditionOperator.NotEqualsValue, "Directrice", "Bruno", true)]
    public void Affichage_conditionnel_sur_la_fonction(ConditionOperator op, string? value, string person, bool shown)
    {
        var block = new TextBlock { Text = "MARQUEUR", Conditions = { new BlockCondition { Field = "jobTitle", Operator = op, Value = value } } };
        SignatureProfile profile = person == "Alice" ? Fixtures.Alice() : Fixtures.Bruno();
        RenderedSignature rendered = SignatureRenderer.Render(With(new TextBlock { Text = "{{displayName}}" }, block), profile);
        Assert.Equal(shown, rendered.Html.Contains("MARQUEUR", StringComparison.Ordinal));
        Assert.Equal(shown, rendered.Text.Contains("MARQUEUR", StringComparison.Ordinal));
    }

    [Fact]
    public void Plusieurs_conditions_doivent_toutes_etre_vraies()
    {
        var block = new TextBlock
        {
            Text = "MARQUEUR",
            Conditions =
            {
                new BlockCondition { Field = "department", Operator = ConditionOperator.EqualsValue, Value = "Communication" },
                new BlockCondition { Field = "mobile", Operator = ConditionOperator.NotEmpty },
            },
        };
        Assert.Contains("MARQUEUR", SignatureRenderer.Render(With(block), Fixtures.Alice()).Text, StringComparison.Ordinal);
        SignatureProfile noMobile = Fixtures.Alice().Set("mobile", string.Empty);
        Assert.DoesNotContain("MARQUEUR", SignatureRenderer.Render(With(new TextBlock { Text = "x" }, block), noMobile).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Condition_dans_une_colonne_respectee()
    {
        RenderedSignature alice = GoldenTests.RenderCase("colonnes-alice");
        RenderedSignature bruno = GoldenTests.RenderCase("colonnes-bruno");
        Assert.DoesNotContain("Équipe commerciale", alice.Text, StringComparison.Ordinal);
        Assert.Contains("Équipe commerciale", bruno.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ConditionOperator.EqualsValue, "")]
    [InlineData(ConditionOperator.NotEqualsValue, null)]
    [InlineData(ConditionOperator.EqualsValue, "   ")]
    public void Condition_de_comparaison_sans_valeur_refusee(ConditionOperator op, string? value)
    {
        IReadOnlyList<RenderIssue> issues = TemplateValidator.Validate(With(new TextBlock { Text = "x", Conditions = { new BlockCondition { Field = "department", Operator = op, Value = value } } }));
        Assert.Contains(issues, i => i.Severity == IssueSeverity.Error && i.Message.Contains("valeur à comparer", StringComparison.Ordinal));
    }

    [Fact]
    public void Conditions_trop_nombreuses_ou_trop_longues_refusees()
    {
        var block = new TextBlock { Text = "x" };
        for (int i = 0; i < TemplateValidator.MaxConditions + 1; i++)
        {
            block.Conditions.Add(new BlockCondition { Field = "department", Operator = ConditionOperator.NotEmpty });
        }

        Assert.True(HasError(With(block)));
        Assert.True(HasError(With(new TextBlock { Text = "x", Conditions = { new BlockCondition { Field = "department", Operator = ConditionOperator.EqualsValue, Value = new string('a', 201) } } })));
        Assert.True(HasError(With(new TextBlock { Text = "x", Conditions = { new BlockCondition { Field = "department", Operator = (ConditionOperator)42 } } })));
    }

    [Fact]
    public void Condition_dans_une_colonne_controlee_avec_son_emplacement()
    {
        var template = With(new ColumnsBlock
        {
            Columns =
            {
                new TemplateColumn { Blocks = { new TextBlock { Text = "a" } } },
                new TemplateColumn { Blocks = { new TextBlock { Text = "b", Conditions = { new BlockCondition { Field = "inconnu", Operator = ConditionOperator.NotEmpty } } } } },
            },
        });
        RenderIssue issue = Assert.Single(TemplateValidator.Validate(template));
        Assert.Equal("Bloc 1 › colonne 2 › Bloc 1", issue.Location);
    }

    [Fact]
    public void Nombre_de_blocs_compte_les_colonnes()
    {
        Assert.Equal(6, TemplateValidator.CountBlocks(Fixtures.Columns()));
    }

    [Fact]
    public void Nouveaux_blocs_relus_depuis_le_json_de_la_console()
    {
        const string json = """
            {"id":"x","name":"x","blocks":[
              {"type":"banner","source":"https://cdn.exemple.fr/b.png","altText":"Salon","widthPx":400,"heightPx":80,"linkUrl":"https://www.exemple.fr"},
              {"type":"social","iconSizePx":20,"items":[{"label":"LinkedIn","url":"https://www.linkedin.com/x","iconSource":null}]},
              {"type":"text","text":"x","conditions":[{"field":"department","operator":"EqualsValue","value":"Ventes"}]}
            ]}
            """;
        SignatureTemplate template = JsonSerializer.Deserialize<SignatureTemplate>(json, ConsoleJson)!;
        Assert.IsType<BannerBlock>(template.Blocks[0]);
        Assert.IsType<SocialBlock>(template.Blocks[1]);
        Assert.Equal(ConditionOperator.EqualsValue, template.Blocks[2].Conditions[0].Operator);
        Assert.Empty(TemplateValidator.Validate(template));
    }
}
