using SigMgr.Rendering;

namespace SigMgr.Rendering.Tests;

/// <summary>Modèles et profils de référence (données fictives).</summary>
internal static class Fixtures
{
    public static SignatureTemplate Classic() => new()
    {
        Id = "classique",
        Name = "Signature classique",
        Blocks =
        {
            new TextBlock { Text = "{{displayName}}", Bold = true, FontSizePx = 15, UseAccentColor = true },
            new TextBlock { Text = "{{jobTitle|Collaborateur}}" },
            new TextBlock { Text = "{{department}} — {{company}}", Italic = true },
            new SpacerBlock { HeightPx = 6 },
            new FieldBlock { Label = "Tél. :", Value = "{{telephone}}", Link = FieldLinkKind.Phone },
            new FieldBlock { Label = "Mobile :", Value = "{{mobile}}", Link = FieldLinkKind.Phone },
            new FieldBlock { Label = "E-mail :", Value = "{{email}}", Link = FieldLinkKind.Email },
            new FieldBlock { Label = "Site :", Value = "{{website}}", Link = FieldLinkKind.Url },
            new SeparatorBlock(),
            new ImageBlock { Source = "https://cdn.exemple.fr/logo.png", AltText = "Logo Exemple SA", WidthPx = 120, HeightPx = 40, LinkUrl = "https://www.exemple.fr" },
            new LinksBlock { Items = { new LinkItem { Label = "LinkedIn", Url = "https://www.linkedin.com/company/exemple" }, new LinkItem { Label = "Site", Url = "https://www.exemple.fr" } } },
            new DisclaimerBlock { Text = "Ce message et ses pièces jointes sont confidentiels.\nS'il ne vous est pas destiné, merci de le supprimer." },
        },
    };

    public static SignatureTemplate Columns() => new()
    {
        Id = "colonnes",
        Name = "Logo à gauche",
        Style = new TemplateStyle { FontFamily = "Verdana, sans-serif", FontSizePx = 12, TextColor = "#222222", AccentColor = "#C00000", LinkColor = "#C00000" },
        Blocks =
        {
            new ColumnsBlock
            {
                Columns =
                {
                    new TemplateColumn
                    {
                        WidthPx = 90,
                        VerticalAlign = VerticalAlignment.Middle,
                        Blocks = { new ImageBlock { Source = "https://cdn.exemple.fr/logo-carre.png", AltText = "Exemple SA", WidthPx = 80, HeightPx = 80 } },
                    },
                    new TemplateColumn
                    {
                        Blocks =
                        {
                            new TextBlock { Text = "{{givenName}} {{surname}}", Bold = true },
                            new TextBlock { Text = "{{jobTitle}}" },
                            new FieldBlock { Label = "T.", Value = "{{telephone}}", Link = FieldLinkKind.Phone },
                            new TextBlock { Text = "Équipe commerciale", Conditions = { new BlockCondition { Field = "department", Operator = ConditionOperator.EqualsValue, Value = "Ventes" } } },
                        },
                    },
                },
            },
        },
    };

    public static SignatureProfile Alice() => new SignatureProfile()
        .Set(ProfileFields.DisplayName, "Alice Martin")
        .Set(ProfileFields.GivenName, "Alice")
        .Set(ProfileFields.Surname, "Martin")
        .Set(ProfileFields.JobTitle, "Chargée de communication")
        .Set(ProfileFields.Department, "Communication")
        .Set(ProfileFields.Company, "Exemple SA")
        .Set(ProfileFields.Email, "alice.martin@exemple.fr")
        .Set(ProfileFields.Telephone, "+33 1 23 45 67 89")
        .Set(ProfileFields.Mobile, "+33 6 12 34 56 78")
        .Set(ProfileFields.Website, "https://www.exemple.fr");

    /// <summary>Profil incomplet : pas de fonction, pas de téléphone, pas de site.</summary>
    public static SignatureProfile Bruno() => new SignatureProfile()
        .Set(ProfileFields.DisplayName, "Bruno Leroy")
        .Set(ProfileFields.GivenName, "Bruno")
        .Set(ProfileFields.Surname, "Leroy")
        .Set(ProfileFields.Department, "Ventes")
        .Set(ProfileFields.Company, "Exemple SA")
        .Set(ProfileFields.Email, "bruno.leroy@exemple.fr");
}
