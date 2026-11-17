using System;
using System.Text.RegularExpressions;

namespace SigMgr.Gateway;

/// <summary>
/// Détection heuristique du début de l'historique cité (réponse / transfert) pour insérer la signature
/// <b>sous la nouvelle rédaction</b> et ne jamais toucher aux messages cités (ADR-004, risque R-05).
/// Chaque motif correspond à un comportement observable et documenté publiquement des clients de messagerie.
/// </summary>
internal static partial class QuoteBoundary
{
    // Ordre sans importance : on retient la première position trouvée dans le corps.
    [GeneratedRegex(
        @"<div[^>]*\bid\s*=\s*[""']?(?:divRplyFwdMsg|appendonsend)\b"            // Outlook web / New Outlook
        + @"|<div[^>]*border-top\s*:\s*solid\s+#(?:E1E1E1|B5C4DF)"               // Outlook classique (en-tête de réponse)
        + @"|<div[^>]*\bclass\s*=\s*[""']?[^""'>]*\bgmail_quote\b"               // Gmail
        + @"|<blockquote[^>]*\bclass\s*=\s*[""']?[^""'>]*\bgmail_quote\b"
        + @"|<div[^>]*\bclass\s*=\s*[""']?[^""'>]*\bmoz-cite-prefix\b"           // Thunderbird
        + @"|<blockquote[^>]*\btype\s*=\s*[""']?cite\b"                           // Apple Mail, Thunderbird
        + @"|<hr[^>]*\bid\s*=\s*[""']?stopSpelling\b"                             // Outlook Web (ancien)
        + @"|-----\s*(?:Original Message|Message d'origine|Message d&#39;origine|Message d&rsquo;origine)\s*-----",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 500)]
    private static partial Regex HtmlPattern();

    [GeneratedRegex(
        @"^(?:-----\s*(?:Original Message|Message d'origine)\s*-----"
        + @"|_{20,}\s*$"
        + @"|(?:From|De)\s*:\s.+$(?=\r?\n(?:Sent|Envoy[ée])\s*:)"
        + @"|On .{5,200} wrote:\s*$"
        + @"|Le .{5,200} a [ée]crit\s*:\s*$"
        + @"|>)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline,
        matchTimeoutMilliseconds: 500)]
    private static partial Regex TextPattern();

    /// <summary>Index du début de l'historique cité dans un corps HTML, ou -1.</summary>
    public static int FindInHtml(string html)
    {
        Match match = HtmlPattern().Match(html);
        return match.Success ? match.Index : -1;
    }

    /// <summary>Index du début de l'historique cité dans un corps texte, ou -1.</summary>
    public static int FindInText(string text)
    {
        Match match = TextPattern().Match(text);
        return match.Success ? match.Index : -1;
    }

    /// <summary>Position d'insertion pour un nouveau message HTML : avant &lt;/body&gt; si présent, sinon à la fin.</summary>
    public static int EndOfHtmlContent(string html)
    {
        int body = html.LastIndexOf("</body", StringComparison.OrdinalIgnoreCase);
        return body >= 0 ? body : html.Length;
    }
}
