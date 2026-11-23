using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace SigMgr.Rendering;

public enum IssueSeverity
{
    Warning,
    Error,
}

/// <summary>Problème détecté dans un modèle, formulé pour un utilisateur non technique.</summary>
/// <param name="Severity">Gravité : une erreur empêche la publication.</param>
/// <param name="Location">Emplacement lisible (ex. « Bloc 3 », « Bloc 2 › colonne 1 › bloc 1 »).</param>
/// <param name="Message">Message en français.</param>
public sealed record RenderIssue(IssueSeverity Severity, string Location, string Message);

public sealed class TemplateValidationException : Exception
{
    public TemplateValidationException()
        : this([])
    {
    }

    public TemplateValidationException(string message)
        : base(message)
    {
        Issues = [];
    }

    public TemplateValidationException(string message, Exception innerException)
        : base(message, innerException)
    {
        Issues = [];
    }

    public TemplateValidationException(IReadOnlyList<RenderIssue> issues)
        : base("La signature contient des erreurs.")
    {
        Issues = issues;
    }

    public IReadOnlyList<RenderIssue> Issues { get; }
}

/// <summary>Validation d'un modèle avant enregistrement, aperçu ou publication.</summary>
public static class TemplateValidator
{
    public const int MaxBlocks = 60;
    public const int MaxTextLength = 2000;
    public const int MaxColumns = 3;
    public const int MaxLinkItems = 12;
    public const int MaxConditions = 5;
    public const int MaxConditionValueLength = 200;

    /// <summary>Nombre total de blocs, colonnes comprises (contrôle de taille avant enregistrement).</summary>
    public static int CountBlocks(SignatureTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return Count(template.Blocks);

        static int Count(Collection<TemplateBlock>? blocks)
        {
            int total = 0;
            foreach (TemplateBlock? block in blocks ?? [])
            {
                total++;
                if (block is ColumnsBlock columns)
                {
                    foreach (TemplateColumn? column in columns.Columns ?? [])
                    {
                        total += Count(column?.Blocks);
                    }
                }
            }

            return total;
        }
    }

    /// <summary>Nombre maximal d'images à retirer d'une signature personnelle.</summary>
    public const int MaxRemovedImages = 10;

    public static IReadOnlyList<RenderIssue> Validate(SignatureTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        var issues = new List<RenderIssue>();
        TemplateStyle style = template.Style ?? new TemplateStyle();

        if (!SafeValues.IsFontFamily(style.FontFamily))
        {
            issues.Add(Error("Style", "Police invalide (lettres, chiffres, espaces, virgules, tirets et apostrophes uniquement)."));
        }

        CheckRange(issues, "Style", "Taille de police", style.FontSizePx, 8, 24);
        CheckColor(issues, "Style", "Couleur du texte", style.TextColor);
        CheckColor(issues, "Style", "Couleur d'accent", style.AccentColor);
        CheckColor(issues, "Style", "Couleur des liens", style.LinkColor);

        // Images à retirer de la signature personnelle (complément) : fichiers déposés dans la console, en nombre limité.
        if (template.RemoveImages is { Count: > 0 } removed)
        {
            if (template.Placement != TemplatePlacement.AppendToPersonal)
            {
                issues.Add(Error("Images à retirer", "Seule une bannière ajoutée sous la signature de chacun peut retirer des images de sa signature."));
            }

            if (removed.Count > MaxRemovedImages)
            {
                issues.Add(Error("Images à retirer", $"{removed.Count} images : {MaxRemovedImages} au plus."));
            }

            foreach (string name in removed.Where(n => !AssetReference.IsValidName(n)))
            {
                issues.Add(Error("Images à retirer", "Image invalide : choisissez-la de nouveau sur le PC."));
            }
        }

        if (template.RemoveAllImages && template.Placement != TemplatePlacement.AppendToPersonal)
        {
            issues.Add(Error("Images à retirer", "Seule une bannière ajoutée sous la signature de chacun peut retirer des images de sa signature."));
        }

        if (template.IsExpert)
        {
            // Mode expert : les blocs sont conservés mais ignorés ; le HTML est assaini au rendu.
            if (template.CustomHtml!.Length > ExpertHtml.MaxLength)
            {
                issues.Add(Error("Mode expert", $"HTML trop long ({template.CustomHtml.Length} caractères, maximum {ExpertHtml.MaxLength})."));
            }

            CheckFields(issues, "Mode expert", template.CustomHtml);
            if (!string.IsNullOrWhiteSpace(template.CustomText))
            {
                CheckFields(issues, "Mode expert (texte)", template.CustomText);
            }

            return issues;
        }

        int total = 0;
        ValidateBlocks(template.Blocks, string.Empty, allowColumns: true, issues, ref total);
        // Un complément peut seulement retirer des images (ancien logo, toutes les images) sans rien ajouter.
        if (total == 0 && !(template.Placement == TemplatePlacement.AppendToPersonal && (template.RemoveAllImages || template.RemoveImages is { Count: > 0 })))
        {
            issues.Add(Error("Signature", "La signature ne contient aucun élément."));
        }

        if (total > MaxBlocks)
        {
            issues.Add(Error("Signature", $"Trop d'éléments ({total}, maximum {MaxBlocks})."));
        }

        return issues;
    }

    private static void ValidateBlocks(Collection<TemplateBlock>? blocks, string prefix, bool allowColumns, List<RenderIssue> issues, ref int total)
    {
        if (blocks is null)
        {
            return;
        }

        for (int i = 0; i < blocks.Count; i++)
        {
            total++;
            string location = prefix + "Bloc " + (i + 1).ToString(CultureInfo.InvariantCulture);
            TemplateBlock? block = blocks[i];
            if (block is null)
            {
                issues.Add(Error(location, "Bloc vide."));
                continue;
            }

            ValidateConditions(block.Conditions, location, issues);

            switch (block)
            {
                case TextBlock text:
                    CheckText(issues, location, text.Text, required: true);
                    CheckOptionalRange(issues, location, "Taille de police", text.FontSizePx, 8, 32);
                    CheckOptionalColor(issues, location, text.Color);
                    break;
                case FieldBlock field:
                    CheckText(issues, location, field.Label, required: false);
                    CheckText(issues, location, field.Value, required: true);
                    break;
                case ImageBlock image:
                    CheckImageSource(issues, location, image.Source);

                    if (string.IsNullOrWhiteSpace(image.AltText))
                    {
                        issues.Add(Error(location, "Texte alternatif obligatoire (affiché si l'image est bloquée, lu par les lecteurs d'écran)."));
                    }

                    CheckText(issues, location, image.AltText, required: false);
                    CheckRange(issues, location, "Largeur", image.WidthPx, 1, 600);
                    CheckRange(issues, location, "Hauteur", image.HeightPx, 1, 400);
                    if (image.LinkUrl is not null && !SafeValues.TryHttpUrl(image.LinkUrl, requireHttps: false, out _))
                    {
                        issues.Add(Error(location, "Lien de l'image invalide (adresse http ou https attendue)."));
                    }

                    break;
                case SeparatorBlock separator:
                    CheckOptionalColor(issues, location, separator.Color);
                    CheckRange(issues, location, "Épaisseur", separator.ThicknessPx, 1, 4);
                    break;
                case SpacerBlock spacer:
                    CheckRange(issues, location, "Hauteur", spacer.HeightPx, 1, 40);
                    break;
                case BannerBlock banner:
                    CheckImageSource(issues, location, banner.Source);
                    if (string.IsNullOrWhiteSpace(banner.AltText))
                    {
                        issues.Add(Error(location, "Texte de la bannière obligatoire (affiché si l'image est bloquée et dans la version texte)."));
                    }

                    CheckText(issues, location, banner.AltText, required: false);
                    CheckRange(issues, location, "Largeur", banner.WidthPx, 50, 600);
                    CheckRange(issues, location, "Hauteur", banner.HeightPx, 10, 300);
                    // Lien facultatif : une bannière peut n'être qu'une image ; s'il est indiqué, il doit être valide.
                    if (!string.IsNullOrWhiteSpace(banner.LinkUrl) && banner.LinkUrl.Trim() != "https://" && !SafeValues.TryHttpUrl(banner.LinkUrl, requireHttps: false, out _))
                    {
                        issues.Add(Error(location, "Adresse ouverte au clic invalide (http ou https), ou laissez-la vide : la bannière ne sera pas cliquable."));
                    }

                    break;
                case SocialBlock social:
                    if (social.Items is null || social.Items.Count == 0)
                    {
                        issues.Add(Error(location, "Ajoutez au moins un réseau social."));
                        break;
                    }

                    if (social.Items.Count > MaxLinkItems)
                    {
                        issues.Add(Error(location, $"Trop de réseaux ({social.Items.Count}, maximum {MaxLinkItems})."));
                    }

                    CheckRange(issues, location, "Taille des icônes", social.IconSizePx, 12, 48);
                    foreach (SocialLink item in social.Items)
                    {
                        if (item is null || string.IsNullOrWhiteSpace(item.Label))
                        {
                            issues.Add(Error(location, "Chaque réseau doit avoir un libellé (ex. « LinkedIn »)."));
                            continue;
                        }

                        CheckText(issues, location, item.Label, required: false);
                        if (!SafeValues.TryHttpUrl(item.Url, requireHttps: false, out _))
                        {
                            issues.Add(Error(location, "Adresse invalide pour « " + item.Label.Trim() + " » (exemple : https://www.linkedin.com/company/…)."));
                        }

                        if (!string.IsNullOrWhiteSpace(item.IconSource) && !AssetReference.TryParse(item.IconSource.Trim(), out _)
                            && !SafeValues.TryHttpUrl(item.IconSource, requireHttps: true, out _))
                        {
                            issues.Add(Error(location, "Icône de « " + item.Label.Trim() + " » invalide : choisissez une image sur le PC ou une adresse https."));
                        }
                    }

                    break;
                case LinksBlock links:
                    if (links.Items is null || links.Items.Count == 0)
                    {
                        issues.Add(Error(location, "Ajoutez au moins un lien."));
                        break;
                    }

                    if (links.Items.Count > MaxLinkItems)
                    {
                        issues.Add(Error(location, $"Trop de liens ({links.Items.Count}, maximum {MaxLinkItems})."));
                    }

                    foreach (LinkItem item in links.Items)
                    {
                        if (item is null || string.IsNullOrWhiteSpace(item.Label))
                        {
                            issues.Add(Error(location, "Chaque lien doit avoir un libellé."));
                            continue;
                        }

                        if (!SafeValues.TryHttpUrl(item.Url, requireHttps: false, out _))
                        {
                            issues.Add(Error(location, "Adresse invalide pour le lien « " + item.Label + " »."));
                        }
                    }

                    break;
                case DisclaimerBlock disclaimer:
                    CheckText(issues, location, disclaimer.Text, required: true);
                    CheckRange(issues, location, "Taille de police", disclaimer.FontSizePx, 8, 14);
                    CheckColor(issues, location, "Couleur", disclaimer.Color);
                    break;
                case ColumnsBlock columns:
                    if (!allowColumns)
                    {
                        issues.Add(Error(location, "Les colonnes ne peuvent pas être imbriquées."));
                        break;
                    }

                    if (columns.Columns is null || columns.Columns.Count is 0 or > MaxColumns)
                    {
                        issues.Add(Error(location, $"Entre 1 et {MaxColumns} colonnes."));
                        break;
                    }

                    for (int c = 0; c < columns.Columns.Count; c++)
                    {
                        TemplateColumn column = columns.Columns[c];
                        string columnLocation = location + " › colonne " + (c + 1).ToString(CultureInfo.InvariantCulture) + " › ";
                        CheckOptionalRange(issues, columnLocation.TrimEnd(' ', '›'), "Largeur", column?.WidthPx, 20, 600);
                        CheckRange(issues, columnLocation.TrimEnd(' ', '›'), "Marge", column?.PaddingRightPx ?? 0, 0, 40);
                        ValidateBlocks(column?.Blocks, columnLocation, allowColumns: false, issues, ref total);
                    }

                    break;
                default:
                    issues.Add(Error(location, "Type de bloc non supporté."));
                    break;
            }
        }
    }

    private static void ValidateConditions(Collection<BlockCondition>? conditions, string location, List<RenderIssue> issues)
    {
        if (conditions is null)
        {
            return;
        }

        if (conditions.Count > MaxConditions)
        {
            issues.Add(Error(location, $"Trop de conditions d'affichage ({conditions.Count}, maximum {MaxConditions})."));
        }

        foreach (BlockCondition? condition in conditions)
        {
            if (condition is null || string.IsNullOrWhiteSpace(condition.Field) || !ProfileFields.IsKnown(condition.Field))
            {
                issues.Add(Error(location, "Condition d'affichage sur un champ inconnu : " + condition?.Field));
                continue;
            }

            if (!Enum.IsDefined(condition.Operator))
            {
                issues.Add(Error(location, "Condition d'affichage invalide."));
                continue;
            }

            bool needsValue = condition.Operator is ConditionOperator.EqualsValue or ConditionOperator.NotEqualsValue;
            if (needsValue && string.IsNullOrWhiteSpace(condition.Value))
            {
                issues.Add(Error(location, "Condition d'affichage : indiquez la valeur à comparer (par exemple « Ventes »)."));
            }

            if (condition.Value is { Length: > MaxConditionValueLength })
            {
                issues.Add(Error(location, $"Condition d'affichage : valeur trop longue (maximum {MaxConditionValueLength} caractères)."));
            }
        }
    }

    private static void CheckImageSource(List<RenderIssue> issues, string location, string? source)
    {
        if (!AssetReference.TryParse(source, out _) && !SafeValues.TryHttpUrl(source, requireHttps: true, out _))
        {
            issues.Add(Error(location, "Choisissez une image sur le PC ou indiquez une adresse https valide."));
        }
    }

    private static void CheckFields(List<RenderIssue> issues, string location, string value)
    {
        foreach (string field in TokenText.ReferencedFields(value))
        {
            if (!ProfileFields.IsKnown(field))
            {
                issues.Add(new RenderIssue(IssueSeverity.Warning, location, "Champ inconnu : {{" + field + "}} (il restera vide)."));
            }
        }
    }

    private static void CheckText(List<RenderIssue> issues, string location, string? value, bool required)
    {
        if (required && string.IsNullOrWhiteSpace(value))
        {
            issues.Add(Error(location, "Texte obligatoire."));
            return;
        }

        if (value is null)
        {
            return;
        }

        if (value.Length > MaxTextLength)
        {
            issues.Add(Error(location, $"Texte trop long (maximum {MaxTextLength} caractères)."));
        }

        foreach (string field in TokenText.ReferencedFields(value))
        {
            if (!ProfileFields.IsKnown(field))
            {
                issues.Add(new RenderIssue(IssueSeverity.Warning, location, "Champ inconnu : {{" + field + "}} (il restera vide)."));
            }
        }
    }

    private static void CheckColor(List<RenderIssue> issues, string location, string label, string? value)
    {
        if (!SafeValues.IsColor(value))
        {
            issues.Add(Error(location, label + " invalide (format #RRGGBB attendu)."));
        }
    }

    private static void CheckOptionalColor(List<RenderIssue> issues, string location, string? value)
    {
        if (value is not null)
        {
            CheckColor(issues, location, "Couleur", value);
        }
    }

    private static void CheckRange(List<RenderIssue> issues, string location, string label, int value, int min, int max)
    {
        if (value < min || value > max)
        {
            issues.Add(Error(location, $"{label} hors limites ({min} à {max})."));
        }
    }

    private static void CheckOptionalRange(List<RenderIssue> issues, string location, string label, int? value, int min, int max)
    {
        if (value.HasValue)
        {
            CheckRange(issues, location, label, value.Value, min, max);
        }
    }

    private static RenderIssue Error(string location, string message) => new(IssueSeverity.Error, location, message);
}
