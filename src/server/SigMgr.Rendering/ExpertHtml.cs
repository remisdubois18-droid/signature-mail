using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Ganss.Xss;

namespace SigMgr.Rendering;

/// <summary>
/// Mode expert : HTML de signature saisi à la main. Les champs (<c>{{displayName}}</c>, <c>{{jobTitle|repli}}</c>)
/// sont insérés <b>échappés</b>, puis le HTML est assaini par liste blanche adaptée aux e-mails (HtmlSanitizer) :
/// ni script, ni gestionnaire d'événement, ni feuille de style, ni lien autre que https / http / mailto / tel.
/// Tout ce qui est retiré est signalé, ainsi que ce que les logiciels de messagerie affichent mal.
/// </summary>
public static partial class ExpertHtml
{
    public const int MaxLength = 50_000;

    private static readonly string[] Tags =
    [
        "table", "thead", "tbody", "tfoot", "tr", "td", "th", "p", "div", "span", "br", "hr", "a", "img", "b", "strong",
        "i", "em", "u", "s", "small", "big", "font", "center", "ul", "ol", "li", "h1", "h2", "h3", "h4", "h5", "h6",
        "blockquote", "sup", "sub",
    ];

    private static readonly string[] Attributes =
    [
        "style", "href", "src", "alt", "title", "width", "height", "border", "cellpadding", "cellspacing", "align",
        "valign", "bgcolor", "color", "face", "size", "colspan", "rowspan", "role", "name", "target",
    ];

    [GeneratedRegex(@"\{\{\s*(?<field>[A-Za-z][A-Za-z0-9]*)\s*(?:\|(?<fallback>[^{}]*))?\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Token();

    [GeneratedRegex(@"<(br|/p|/div|/tr|/h[1-6]|/li|/table|hr)\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LineBreaks();

    [GeneratedRegex("<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex AnyTag();

    private static readonly (Regex Pattern, string Message)[] Advice =
    [
        (new Regex(@"display\s*:\s*(flex|grid|inline-flex)", RegexOptions.IgnoreCase), "Mise en page « flex » ou « grid » : ignorée par Outlook. Préférez un tableau."),
        (new Regex(@"border-radius", RegexOptions.IgnoreCase), "Coins arrondis (border-radius) : ignorés par Outlook."),
        (new Regex(@"background(-image)?\s*:[^;""]*url\(", RegexOptions.IgnoreCase), "Image d'arrière-plan : non affichée par Outlook et par certains webmails."),
        (new Regex(@"position\s*:", RegexOptions.IgnoreCase), "Positionnement (position) : non pris en charge par les messageries."),
        (new Regex(@"\.svg\b|<svg", RegexOptions.IgnoreCase), "Image SVG : non affichée par Outlook ni par Gmail. Utilisez PNG ou JPG."),
        (new Regex(@"max-width|min-width", RegexOptions.IgnoreCase), "max-width / min-width : ignorés par Outlook ; fixez les largeurs (attribut width)."),
        (new Regex(@"float\s*:", RegexOptions.IgnoreCase), "Flottants (float) : mal rendus par Outlook. Préférez un tableau à plusieurs colonnes."),
        (new Regex(@"src\s*=\s*""http:", RegexOptions.IgnoreCase), "Image en http : souvent bloquée. Utilisez une adresse https."),
        (new Regex(@"<img(?![^>]*\balt=)", RegexOptions.IgnoreCase), "Image sans texte alternatif (alt) : rien ne s'affiche si l'image est bloquée."),
    ];

    /// <summary>Résultat : HTML assaini prêt à insérer, et avertissements (retraits, compatibilité).</summary>
    public sealed record Result(string Html, IReadOnlyList<RenderIssue> Warnings);

    public static Result Render(string customHtml, SignatureProfile profile)
    {
        ArgumentNullException.ThrowIfNull(customHtml);
        ArgumentNullException.ThrowIfNull(profile);
        string interpolated = Token().Replace(customHtml, match =>
        {
            string value = profile.Get(match.Groups["field"].Value);
            return WebUtility.HtmlEncode(value.Length > 0 ? value : match.Groups["fallback"].Value);
        });

        var warnings = new List<RenderIssue>();
        var removed = new SortedSet<string>(StringComparer.Ordinal);
        var sanitizer = new HtmlSanitizer();
        sanitizer.AllowedTags.Clear();
        sanitizer.AllowedTags.UnionWith(Tags);
        sanitizer.AllowedAttributes.Clear();
        sanitizer.AllowedAttributes.UnionWith(Attributes);
        sanitizer.AllowedSchemes.Clear();
        sanitizer.AllowedSchemes.UnionWith(["https", "http", "mailto", "tel", "asset"]);
        sanitizer.AllowedAtRules.Clear();
        sanitizer.AllowedClasses.Clear();
        sanitizer.AllowDataAttributes = false;
        sanitizer.RemovingTag += (_, e) => removed.Add("balise <" + e.Tag.NodeName.ToLowerInvariant() + ">");
        sanitizer.RemovingAttribute += (_, e) => removed.Add("attribut « " + e.Attribute.Name + " »");
        sanitizer.RemovingStyle += (_, e) => removed.Add("style « " + e.Style.Name + " »");
        sanitizer.RemovingComment += (_, _) => removed.Add("commentaire HTML");
        string html = sanitizer.Sanitize(interpolated);
        foreach (string item in removed)
        {
            warnings.Add(new RenderIssue(IssueSeverity.Warning, "Mode expert", "Retiré pour la sécurité ou la compatibilité : " + item + "."));
        }

        warnings.AddRange(Advise(customHtml));
        return new Result(html, warnings);
    }

    /// <summary>Conseils de compatibilité sur le HTML saisi (Outlook, Gmail, webmails).</summary>
    public static IReadOnlyList<RenderIssue> Advise(string customHtml)
    {
        ArgumentNullException.ThrowIfNull(customHtml);
        return [.. Advice.Where(a => a.Pattern.IsMatch(customHtml)).Select(a => new RenderIssue(IssueSeverity.Warning, "Mode expert", a.Message))];
    }

    /// <summary>Version texte déduite du HTML assaini (sauts de ligne aux fins de paragraphe, de ligne de tableau…).</summary>
    public static IReadOnlyList<string> ToTextLines(string sanitizedHtml)
    {
        ArgumentNullException.ThrowIfNull(sanitizedHtml);
        string withBreaks = LineBreaks().Replace(sanitizedHtml.Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal), "\n");
        string text = WebUtility.HtmlDecode(AnyTag().Replace(withBreaks, " "));
        return [.. text.Split('\n').Select(l => Regex.Replace(l, @"[ \t ]+", " ").Trim())];
    }

    /// <summary>Texte saisi pour le mode expert, champs remplacés (sans échappement : c'est du texte brut).</summary>
    public static IReadOnlyList<string> CustomTextLines(string customText, SignatureProfile profile)
    {
        ArgumentNullException.ThrowIfNull(customText);
        ArgumentNullException.ThrowIfNull(profile);
        string text = Token().Replace(customText, m =>
        {
            string value = profile.Get(m.Groups["field"].Value);
            return value.Length > 0 ? value : m.Groups["fallback"].Value;
        });
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
    }
}
