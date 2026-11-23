using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using SigMgr.Signature.Core.Fingerprinting;

namespace SigMgr.Rendering;

public sealed class RenderOptions
{
    /// <summary>Identifiant de variante : si renseigné, le HTML est délimité par les marqueurs de signature gérée (ADR-004).</summary>
    public string? VariantId { get; set; }

    public long PublicationVersion { get; set; }

    /// <summary>Ajoute le séparateur de signature standard « -- » (RFC 3676) en tête de la version texte.</summary>
    public bool IncludeTextSeparator { get; set; } = true;
}

/// <summary>Signature rendue pour un profil : HTML compatible clients mail, texte brut et empreintes canoniques.</summary>
public sealed class RenderedSignature
{
    internal RenderedSignature(string html, string text, string htmlFingerprint, string textFingerprint, IReadOnlyList<RenderIssue> warnings)
    {
        Html = html;
        Text = text;
        HtmlFingerprint = htmlFingerprint;
        TextFingerprint = textFingerprint;
        Warnings = warnings;
    }

    public string Html { get; }

    public string Text { get; }

    public string HtmlFingerprint { get; }

    public string TextFingerprint { get; }

    /// <summary>Avertissements propres au profil (ex. lien ignoré car invalide).</summary>
    public IReadOnlyList<RenderIssue> Warnings { get; }
}

/// <summary>
/// Moteur de rendu : modèle + profil → HTML conservateur (tableaux, styles en ligne, aucune feuille de style,
/// aucun script) et texte brut. Déterministe : mêmes entrées, mêmes octets.
/// </summary>
public static class SignatureRenderer
{
    private const string TableOpen = "<table cellpadding=\"0\" cellspacing=\"0\" border=\"0\" role=\"presentation\" style=\"border-collapse:collapse\">";

    public static RenderedSignature Render(SignatureTemplate template, SignatureProfile profile, RenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(profile);
        options ??= new RenderOptions();

        IReadOnlyList<RenderIssue> issues = TemplateValidator.Validate(template);
        RenderIssue[] errors = issues.Where(i => i.Severity == IssueSeverity.Error).ToArray();
        if (errors.Length > 0)
        {
            throw new TemplateValidationException(errors);
        }

        var context = new Context(template.Style, profile);
        string innerHtml;
        if (template.IsExpert)
        {
            ExpertHtml.Result expert = ExpertHtml.Render(template.CustomHtml!, profile);
            innerHtml = expert.Html;
            context.Warnings.AddRange(expert.Warnings);
            context.TextLines.AddRange(string.IsNullOrWhiteSpace(template.CustomText)
                ? ExpertHtml.ToTextLines(expert.Html)
                : ExpertHtml.CustomTextLines(template.CustomText, profile));
        }
        else
        {
            RenderBlocks(template.Blocks, context, out string rowsHtml, context.TextLines, "");
            innerHtml = WrapTable(rowsHtml, context.BaseStyle);
        }

        string text = BuildText(context.TextLines, options.IncludeTextSeparator);

        string html = options.VariantId is null
            ? innerHtml
            : SignatureMarkers.Wrap(innerHtml, options.VariantId, options.PublicationVersion);

        return new RenderedSignature(
            html,
            text,
            SignatureFingerprint.FromHtml(innerHtml),
            SignatureFingerprint.FromPlainText(text),
            context.Warnings);
    }

    /// <summary>
    /// Signatures rendues mises bout à bout (signature puis ajouts : bannière…) : HTML concaténé, texte réuni sous un
    /// seul séparateur « -- », empreintes recalculées. Déterministe.
    /// </summary>
    public static RenderedSignature Concat(IReadOnlyList<RenderedSignature> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Count == 0)
        {
            throw new ArgumentException("Au moins une signature est nécessaire.", nameof(parts));
        }

        if (parts.Count == 1)
        {
            return parts[0];
        }

        string html = string.Concat(parts.Select(p => p.Html));
        bool separator = parts[0].Text.StartsWith("-- \n", StringComparison.Ordinal) || parts[0].Text == "-- ";
        IEnumerable<string> texts = parts.Select(p => p.Text.StartsWith("-- \n", StringComparison.Ordinal) ? p.Text[4..] : p.Text == "-- " ? string.Empty : p.Text)
            .Where(t => t.Length > 0);
        string text = (separator ? "-- \n" : string.Empty) + string.Join("\n\n", texts);
        return new RenderedSignature(
            html,
            text,
            SignatureFingerprint.FromHtml(html),
            SignatureFingerprint.FromPlainText(text),
            parts.SelectMany(p => p.Warnings).ToList());
    }

    private static string WrapTable(string rowsHtml, string baseStyle)
    {
        return "<table cellpadding=\"0\" cellspacing=\"0\" border=\"0\" role=\"presentation\" style=\"border-collapse:collapse;" + baseStyle + "\">"
            + rowsHtml + "</table>";
    }

    /// <returns>Nombre de blocs visibles.</returns>
    private static int RenderBlocks(Collection<TemplateBlock> blocks, Context context, out string rowsHtml, List<string> textLines, string location)
    {
        var html = new StringBuilder();
        int visible = 0;
        for (int i = 0; i < blocks.Count; i++)
        {
            TemplateBlock block = blocks[i];
            string blockLocation = location + "Bloc " + (i + 1).ToString(CultureInfo.InvariantCulture);
            if (!ConditionsHold(block, context.Profile))
            {
                continue;
            }

            string? cell = RenderBlock(block, context, textLines, blockLocation);
            if (cell is null)
            {
                continue;
            }

            visible++;
            html.Append("<tr><td style=\"padding:0 0 2px 0;").Append(context.BaseStyle).Append("\">").Append(cell).Append("</td></tr>");
        }

        rowsHtml = html.ToString();
        return visible;
    }

    private static string? RenderBlock(TemplateBlock block, Context context, List<string> textLines, string location)
    {
        return block switch
        {
            TextBlock text => RenderText(text, context, textLines),
            FieldBlock field => RenderField(field, context, textLines, location),
            ImageBlock image => RenderImage(image),
            SeparatorBlock separator => RenderSeparator(separator, context, textLines),
            SpacerBlock spacer => RenderSpacer(spacer, textLines),
            LinksBlock links => RenderLinks(links, context, textLines),
            DisclaimerBlock disclaimer => RenderDisclaimer(disclaimer, context, textLines),
            ColumnsBlock columns => RenderColumns(columns, context, textLines, location),
            BannerBlock banner => RenderBanner(banner, textLines),
            SocialBlock social => RenderSocial(social, context, textLines),
            _ => null,
        };
    }

    private static string? RenderText(TextBlock block, Context context, List<string> textLines)
    {
        TokenText.Result result = TokenText.Interpolate(block.Text, context.Profile);
        if (result.AllTokensEmpty || result.Text.Length == 0)
        {
            return null;
        }

        string? color = block.Color ?? (block.UseAccentColor ? context.Style.AccentColor : null);
        string style = context.TextStyle(
            fontSizePx: block.FontSizePx,
            color: color,
            bold: block.Bold,
            italic: block.Italic);

        textLines.AddRange(result.Text.Split('\n'));
        return "<span style=\"" + style + "\">" + EncodeMultiline(result.Text) + "</span>";
    }

    private static string? RenderField(FieldBlock block, Context context, List<string> textLines, string location)
    {
        TokenText.Result value = TokenText.Interpolate(block.Value, context.Profile);
        if (value.AllTokensEmpty || value.Text.Length == 0)
        {
            return null;
        }

        string label = TokenText.Interpolate(block.Label, context.Profile).Text;
        string? href = block.Link switch
        {
            FieldLinkKind.Phone => SafeValues.PhoneHref(value.Text),
            FieldLinkKind.Email => SafeValues.MailtoHref(value.Text),
            FieldLinkKind.Url => SafeValues.TryHttpUrl(value.Text, requireHttps: false, out string url) ? url : null,
            _ => null,
        };

        if (block.Link != FieldLinkKind.None && href is null)
        {
            context.Warnings.Add(new RenderIssue(IssueSeverity.Warning, location, "Valeur non reconnue comme lien, affichée en texte simple : « " + value.Text + " »."));
        }

        string valueHtml = href is null
            ? Encode(value.Text)
            : "<a href=\"" + Encode(href) + "\" style=\"color:" + context.Style.LinkColor + ";text-decoration:none\">" + Encode(value.Text) + "</a>";

        textLines.Add(label.Length > 0 ? label + " " + value.Text : value.Text);
        string labelHtml = label.Length > 0 ? Encode(label) + " " : string.Empty;
        return "<span style=\"" + context.BaseStyle + "\">" + labelHtml + valueHtml + "</span>";
    }

    private static string RenderImage(ImageBlock block) => ImageTag(block.Source, block.AltText, block.WidthPx, block.HeightPx, block.LinkUrl);

    /// <summary>Image (référence <c>asset:</c> ou https), éventuellement cliquable.</summary>
    private static string ImageTag(string source, string altText, int widthPx, int heightPx, string? linkUrl)
    {
        string img = "<img src=\"" + Encode(ImageSource(source)) + "\" alt=\"" + Encode(altText.Trim()) + "\" width=\"" + Int(widthPx)
            + "\" height=\"" + Int(heightPx) + "\" border=\"0\" style=\"display:block;border:0;outline:none;text-decoration:none;width:"
            + Px(widthPx) + ";height:" + Px(heightPx) + "\">";

        if (linkUrl is not null && SafeValues.TryHttpUrl(linkUrl, requireHttps: false, out string link))
        {
            return "<a href=\"" + Encode(link) + "\" style=\"text-decoration:none\">" + img + "</a>";
        }

        return img;
    }

    private static string ImageSource(string? source)
    {
        if (AssetReference.TryParse(source, out string asset))
        {
            return AssetReference.Scheme + asset;
        }

        SafeValues.TryHttpUrl(source, requireHttps: true, out string url);
        return url;
    }

    private static string RenderBanner(BannerBlock block, List<string> textLines)
    {
        bool linked = SafeValues.TryHttpUrl(block.LinkUrl, requireHttps: false, out string link);
        textLines.Add(string.Empty);
        textLines.Add(block.AltText.Trim() + (linked ? " (" + link + ")" : string.Empty));
        return ImageTag(block.Source, block.AltText, block.WidthPx, block.HeightPx, linked ? block.LinkUrl : null);
    }

    /// <summary>
    /// Sans icône : liens texte sur une ligne, séparés par « | » (comme le bloc Liens).
    /// Avec au moins une icône : une ligne de tableau, une cellule par réseau (rendu stable dans Outlook).
    /// </summary>
    private static string RenderSocial(SocialBlock block, Context context, List<string> textLines)
    {
        var text = new List<string>();
        bool anyIcon = false;
        var items = new List<(string Url, string Label, string? Icon)>();
        foreach (SocialLink item in block.Items)
        {
            SafeValues.TryHttpUrl(item.Url, requireHttps: false, out string url);
            string label = item.Label.Trim();
            string? icon = string.IsNullOrWhiteSpace(item.IconSource) ? null : item.IconSource.Trim();
            anyIcon |= icon is not null;
            items.Add((url, label, icon));
            text.Add(label + " (" + url + ")");
        }

        textLines.Add(string.Join(" | ", text));
        if (!anyIcon)
        {
            var line = new StringBuilder();
            foreach ((string url, string label, _) in items)
            {
                if (line.Length > 0)
                {
                    line.Append(" | ");
                }

                line.Append(TextLink(url, label, context));
            }

            return "<span style=\"" + context.BaseStyle + "\">" + line + "</span>";
        }

        var cells = new StringBuilder();
        for (int i = 0; i < items.Count; i++)
        {
            (string url, string label, string? icon) = items[i];
            bool last = i == items.Count - 1;
            cells.Append("<td valign=\"middle\" style=\"vertical-align:middle;padding-right:").Append(Px(last ? 0 : 6)).Append("\">");
            if (icon is not null)
            {
                cells.Append(ImageTag(icon, label, block.IconSizePx, block.IconSizePx, url));
            }
            else
            {
                cells.Append("<span style=\"").Append(context.BaseStyle).Append("\">").Append(TextLink(url, label, context)).Append("</span>");
            }

            cells.Append("</td>");
        }

        return TableOpen + "<tr>" + cells + "</tr></table>";
    }

    private static string TextLink(string url, string label, Context context) =>
        "<a href=\"" + Encode(url) + "\" style=\"color:" + context.Style.LinkColor + ";text-decoration:none\">" + Encode(label) + "</a>";

    private static string RenderSeparator(SeparatorBlock block, Context context, List<string> textLines)
    {
        textLines.Add(string.Empty);
        string color = block.Color ?? context.Style.AccentColor;
        return "<table width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" role=\"presentation\" style=\"border-collapse:collapse;width:100%\">"
            + "<tr><td style=\"border-top:" + Px(block.ThicknessPx) + " solid " + color
            + ";font-size:1px;line-height:1px\">&nbsp;</td></tr></table>";
    }

    private static string RenderSpacer(SpacerBlock block, List<string> textLines)
    {
        textLines.Add(string.Empty);
        return TableOpen + "<tr><td style=\"height:" + Px(block.HeightPx) + ";font-size:1px;line-height:" + Px(block.HeightPx) + "\">&nbsp;</td></tr></table>";
    }

    private static string RenderLinks(LinksBlock block, Context context, List<string> textLines)
    {
        var html = new StringBuilder();
        var text = new List<string>();
        foreach (LinkItem item in block.Items)
        {
            SafeValues.TryHttpUrl(item.Url, requireHttps: false, out string url);
            if (html.Length > 0)
            {
                html.Append(" | ");
            }

            html.Append("<a href=\"").Append(Encode(url)).Append("\" style=\"color:").Append(context.Style.LinkColor)
                .Append(";text-decoration:none\">").Append(Encode(item.Label.Trim())).Append("</a>");
            text.Add(item.Label.Trim() + " (" + url + ")");
        }

        textLines.Add(string.Join(" | ", text));
        return "<span style=\"" + context.BaseStyle + "\">" + html + "</span>";
    }

    private static string? RenderDisclaimer(DisclaimerBlock block, Context context, List<string> textLines)
    {
        TokenText.Result result = TokenText.Interpolate(block.Text, context.Profile);
        if (result.AllTokensEmpty || result.Text.Length == 0)
        {
            return null;
        }

        textLines.Add(string.Empty);
        textLines.AddRange(result.Text.Split('\n'));
        string style = context.TextStyle(fontSizePx: block.FontSizePx, color: block.Color, lineHeight: "1.3");
        return "<span style=\"" + style + "\">" + EncodeMultiline(result.Text) + "</span>";
    }

    private static string? RenderColumns(ColumnsBlock block, Context context, List<string> textLines, string location)
    {
        var cells = new StringBuilder();
        int visibleColumns = 0;
        for (int c = 0; c < block.Columns.Count; c++)
        {
            TemplateColumn column = block.Columns[c];
            int visible = RenderBlocks(column.Blocks, context, out string rows, textLines, location + " › colonne " + (c + 1).ToString(CultureInfo.InvariantCulture) + " › ");
            if (visible > 0)
            {
                visibleColumns++;
            }

            string valign = column.VerticalAlign switch
            {
                VerticalAlignment.Middle => "middle",
                VerticalAlignment.Bottom => "bottom",
                _ => "top",
            };

            bool last = c == block.Columns.Count - 1;
            cells.Append("<td valign=\"").Append(valign).Append('"');
            if (column.WidthPx.HasValue)
            {
                cells.Append(" width=\"").Append(Int(column.WidthPx.Value)).Append('"');
            }

            cells.Append(" style=\"vertical-align:").Append(valign).Append(";padding-right:").Append(Px(last ? 0 : column.PaddingRightPx)).Append("\">")
                .Append(WrapTable(rows, context.BaseStyle))
                .Append("</td>");
        }

        return visibleColumns == 0 ? null : TableOpen + "<tr>" + cells + "</tr></table>";
    }

    private static bool ConditionsHold(TemplateBlock block, SignatureProfile profile)
    {
        foreach (BlockCondition condition in block.Conditions)
        {
            string value = profile.Get(condition.Field);
            bool holds = condition.Operator switch
            {
                ConditionOperator.NotEmpty => value.Length > 0,
                ConditionOperator.Empty => value.Length == 0,
                ConditionOperator.EqualsValue => string.Equals(value, (condition.Value ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase),
                ConditionOperator.NotEqualsValue => !string.Equals(value, (condition.Value ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase),
                _ => false,
            };

            if (!holds)
            {
                return false;
            }
        }

        return true;
    }

    private static string BuildText(List<string> lines, bool includeSeparator)
    {
        var result = new List<string>();
        foreach (string line in lines)
        {
            string trimmed = line.TrimEnd();
            if (trimmed.Length == 0 && (result.Count == 0 || result[^1].Length == 0))
            {
                continue;
            }

            result.Add(trimmed);
        }

        while (result.Count > 0 && result[^1].Length == 0)
        {
            result.RemoveAt(result.Count - 1);
        }

        if (includeSeparator)
        {
            result.Insert(0, "-- ");
        }

        return string.Join("\n", result);
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    private static string EncodeMultiline(string value) => string.Join("<br>", value.Split('\n').Select(Encode));

    private static string Px(int value) => value.ToString(CultureInfo.InvariantCulture) + "px";

    private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);

    private sealed class Context
    {
        public Context(TemplateStyle style, SignatureProfile profile)
        {
            Style = style;
            Profile = profile;
            BaseStyle = TextStyle();
        }

        /// <summary>Style typographique complet, sans propriété dupliquée (une seule déclaration par propriété).</summary>
        public string TextStyle(int? fontSizePx = null, string? color = null, bool bold = false, bool italic = false, string lineHeight = "1.4")
        {
            var css = new StringBuilder();
            css.Append("font-family:").Append(Style.FontFamily).Append(';')
                .Append("font-size:").Append(Px(fontSizePx ?? Style.FontSizePx)).Append(';')
                .Append("color:").Append(color ?? Style.TextColor).Append(';')
                .Append("line-height:").Append(lineHeight).Append(';');
            if (bold)
            {
                css.Append("font-weight:bold;");
            }

            if (italic)
            {
                css.Append("font-style:italic;");
            }

            return css.ToString();
        }

        public TemplateStyle Style { get; }

        public SignatureProfile Profile { get; }

        public string BaseStyle { get; }

        public List<string> TextLines { get; } = [];

        public List<RenderIssue> Warnings { get; } = [];
    }
}
