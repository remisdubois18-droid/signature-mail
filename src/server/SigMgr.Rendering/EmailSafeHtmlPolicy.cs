using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace SigMgr.Rendering;

/// <summary>
/// Liste blanche du HTML « compatible clients mail » produit par le moteur : balises, attributs,
/// propriétés CSS en ligne et schémas de liens autorisés. Sert de garde-fou automatique en test
/// et, plus tard, de contrôle des HTML importés.
/// </summary>
public static partial class EmailSafeHtmlPolicy
{
    private static readonly Dictionary<string, HashSet<string>> AllowedAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["table"] = new(StringComparer.OrdinalIgnoreCase) { "cellpadding", "cellspacing", "border", "role", "style", "width" },
        ["tr"] = new(StringComparer.OrdinalIgnoreCase),
        ["td"] = new(StringComparer.OrdinalIgnoreCase) { "style", "valign", "width", "height" },
        ["span"] = new(StringComparer.OrdinalIgnoreCase) { "style" },
        ["a"] = new(StringComparer.OrdinalIgnoreCase) { "href", "style", "name" },
        ["img"] = new(StringComparer.OrdinalIgnoreCase) { "src", "alt", "width", "height", "border", "style" },
        ["br"] = new(StringComparer.OrdinalIgnoreCase),
    };

    private static readonly HashSet<string> AllowedCssProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "font-family", "font-size", "font-weight", "font-style", "color", "line-height", "padding", "padding-right",
        "border-collapse", "border-top", "border", "display", "outline", "text-decoration", "vertical-align", "height", "width",
    };

    [GeneratedRegex(@"<(?<close>/)?(?<name>[a-zA-Z][a-zA-Z0-9]*)(?<attrs>[^>]*)>", RegexOptions.CultureInvariant)]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"(?<name>[a-zA-Z_:][a-zA-Z0-9_:.\-]*)\s*=\s*""(?<value>[^""]*)""", RegexOptions.CultureInvariant)]
    private static partial Regex AttributePattern();

    public static IReadOnlyList<string> FindViolations(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var violations = new List<string>();
        if (html.Contains("<!--", StringComparison.Ordinal) || html.Contains("<style", StringComparison.OrdinalIgnoreCase)
            || html.Contains("<script", StringComparison.OrdinalIgnoreCase))
        {
            violations.Add("commentaire, feuille de style ou script interdit");
        }

        foreach (Match tag in TagPattern().Matches(html))
        {
            string name = tag.Groups["name"].Value;
            if (!AllowedAttributes.TryGetValue(name, out HashSet<string>? allowed))
            {
                violations.Add("balise interdite : " + name);
                continue;
            }

            if (tag.Groups["close"].Success)
            {
                continue;
            }

            string attrs = tag.Groups["attrs"].Value;
            string remaining = AttributePattern().Replace(attrs, string.Empty).Trim();
            if (remaining.Length > 0)
            {
                violations.Add("attribut non entre guillemets ou malformé dans <" + name + "> : " + remaining);
            }

            foreach (Match attribute in AttributePattern().Matches(attrs))
            {
                string attributeName = attribute.Groups["name"].Value;
                string value = attribute.Groups["value"].Value;
                if (!allowed.Contains(attributeName))
                {
                    violations.Add("attribut interdit : " + name + "." + attributeName);
                }
                else if (attributeName.Equals("style", StringComparison.OrdinalIgnoreCase))
                {
                    CheckStyle(name, value, violations);
                }
                else if (attributeName.Equals("href", StringComparison.OrdinalIgnoreCase) || attributeName.Equals("src", StringComparison.OrdinalIgnoreCase))
                {
                    CheckUrl(name, attributeName, value, violations);
                }
            }
        }

        return violations;
    }

    private static void CheckStyle(string tag, string style, List<string> violations)
    {
        foreach (string declaration in style.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = declaration.IndexOf(':', StringComparison.Ordinal);
            string property = colon > 0 ? declaration[..colon].Trim() : declaration;
            string value = colon > 0 ? declaration[(colon + 1)..] : string.Empty;
            if (!AllowedCssProperties.Contains(property))
            {
                violations.Add("propriété CSS interdite dans <" + tag + "> : " + property);
            }

            if (value.Contains("url(", StringComparison.OrdinalIgnoreCase) || value.Contains("expression(", StringComparison.OrdinalIgnoreCase))
            {
                violations.Add("valeur CSS interdite dans <" + tag + "> : " + value);
            }
        }
    }

    private static void CheckUrl(string tag, string attribute, string value, List<string> violations)
    {
        string decoded = System.Net.WebUtility.HtmlDecode(value).Trim();
        bool ok = attribute.Equals("src", StringComparison.OrdinalIgnoreCase)
            ? decoded.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            : decoded.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
              || decoded.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
              || decoded.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
              || decoded.StartsWith("tel:", StringComparison.OrdinalIgnoreCase);
        if (!ok)
        {
            violations.Add("schéma d'URL interdit dans <" + tag + " " + attribute + "> : " + decoded);
        }
    }
}
