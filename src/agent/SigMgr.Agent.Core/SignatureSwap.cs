using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using SigMgr.Signature.Core.Fingerprinting;

namespace SigMgr.Agent;

/// <summary>Ce que le changement de signature a fait au message.</summary>
public enum SwapOutcome
{
    /// <summary>Rien à changer (signature de l'expéditeur déjà là, ou aucune de nos signatures à retirer).</summary>
    Unchanged,

    /// <summary>Notre signature du compte d'envoi remplacée par celle de l'expéditeur.</summary>
    Replaced,

    /// <summary>Aucune de nos signatures trouvée : celle de l'expéditeur ajoutée à l'endroit habituel.</summary>
    Inserted,

    /// <summary>Expéditeur avec la règle « aucune signature » : notre signature retirée.</summary>
    Removed,
}

/// <summary>Signature à mettre dans le message : HTML avec marqueurs (ADR-004) et texte (séparateur « -- » compris).</summary>
public sealed record SwapSignature(string VariantId, string Html, string Text);

/// <summary>Résultat : ce qui a été fait et le nouveau corps (<c>null</c> si rien ne change).</summary>
public sealed record SwapResult(SwapOutcome Outcome, string? Body);

/// <summary>
/// Remplace dans un message, au moment de l'envoi, la signature qu'Outlook y a mise par celle qui convient : celle de
/// l'adresse d'envoi quand une boîte partagée est choisie dans « De », celle des messages internes quand tous les
/// destinataires sont internes (et inversement, la signature habituelle quand un destinataire extérieur s'ajoute).
/// Fonction pure (testée hors Windows).
/// <list type="bullet">
/// <item>Notre bloc de signature est repéré dans la nouvelle rédaction (avant l'historique cité) : par ses marqueurs (et,
/// s'il est précédé du repère « _MailAutoSig » posé par Outlook, depuis ce repère : signature personnelle d'un complément
/// comprise), sinon par le repère « _MailAutoSig » seul quand ce qui suit est bien l'une de nos signatures (70 % de ses lignes).</item>
/// <item>Trouvé : il est remplacé par la signature de l'expéditeur, ou retiré si l'expéditeur a la règle « aucune signature ».</item>
/// <item>Pas trouvé : la signature de l'expéditeur est ajoutée sous la rédaction (comme le contrôle à l'envoi), sauf si
/// elle y est déjà ; la signature du compte n'est jamais remise.</item>
/// <item>Expéditeur avec un complément (« sous la signature de chacun ») : une boîte partagée n'a pas de signature
/// personnelle ; le complément seul prend la place de notre bloc.</item>
/// <item>Texte brut : même principe avec la version texte (lignes de la signature retrouvées telles qu'Outlook les a
/// insérées) ; à défaut, la signature de l'expéditeur est ajoutée sous le texte.</item>
/// </list>
/// Au moindre doute, rien n'est retiré : la signature de l'expéditeur est seulement ajoutée.
/// </summary>
public static partial class SignatureSwap
{
    /// <summary>Taille maximale (texte visible) d'une signature insérée par Outlook qu'on accepte de remplacer.</summary>
    public const int MaxBlockLength = 2500;

    private static readonly HashSet<string> VoidTags = new(StringComparer.Ordinal)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr",
    };

    /// <param name="body">Corps du message (HTML ou texte).</param>
    /// <param name="html">Vrai pour un message HTML.</param>
    /// <param name="sender">Signature de l'adresse d'envoi ; <c>null</c> : règle « aucune signature ».</param>
    /// <param name="ownVariantIds">Signatures du compte d'envoi (identifiants des variantes) qu'Outlook a pu insérer.</param>
    /// <param name="ownTexts">
    /// Version texte de nos signatures qu'Outlook a pu insérer (variantes du compte, fichiers installés par l'agent) : sert à
    /// reconnaître notre bloc quand les marqueurs ont été perdus. Jamais celle de l'expéditeur.
    /// </param>
    /// <param name="accepted">
    /// Autres signatures correctes pour ce message (signatures au choix du jour, insérées à la main) : jamais remplacées ; si
    /// l'une d'elles est déjà dans le message, rien n'est ajouté.
    /// </param>
    public static SwapResult Apply(string body, bool html, SwapSignature? sender, IReadOnlyCollection<string> ownVariantIds, IReadOnlyList<string> ownTexts,
        IReadOnlyCollection<SwapSignature>? accepted = null)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(ownVariantIds);
        ArgumentNullException.ThrowIfNull(ownTexts);
        List<SwapSignature> also = [.. (accepted ?? []).Where(a => a.VariantId != sender?.VariantId)];
        return html ? ApplyHtml(body, sender, ownVariantIds, ownTexts, also) : ApplyText(body, sender, ownTexts, also);
    }

    /// <summary>Texte visible du HTML d'une signature (entre ses marqueurs s'il en a).</summary>
    private static string VisibleHtmlText(string signatureHtml)
    {
        MarkerSearchResult inner = SignatureMarkers.Find(signatureHtml);
        return SignatureFingerprint.CanonicalizeHtml(inner.Status == MarkerSearchStatus.Found ? inner.InnerHtml! : signatureHtml).Text;
    }

    /// <summary>
    /// Adresse d'envoi réelle d'un message dont le champ « De » a été changé (« De la part de », boîte partagée) : adresse
    /// Exchange de l'expéditeur, sinon propriété MAPI de l'adresse représentée, sinon le nom lui-même s'il contient « @ ».
    /// <c>null</c> : envoyé par le compte lui-même. Les deux lectures ne sont faites que si nécessaire ; une erreur de
    /// lecture compte comme une valeur absente (à gérer par l'appelant : jamais d'exception ici).
    /// </summary>
    /// <param name="onBehalfName">Valeur de « De la part de » (SentOnBehalfOfName) ; vide : envoi par le compte.</param>
    /// <param name="exchangeAddress">Adresse SMTP principale de l'expéditeur dans Exchange.</param>
    /// <param name="mapiAddress">Adresse SMTP de l'adresse représentée (propriété MAPI 0x5D02).</param>
    public static string? EffectiveSender(string? onBehalfName, Func<string?>? exchangeAddress, Func<string?>? mapiAddress)
    {
        if (string.IsNullOrWhiteSpace(onBehalfName))
        {
            return null;
        }

        foreach (Func<string?>? source in new[] { exchangeAddress, mapiAddress })
        {
            if (source is not null && AddressIn(source()) is { } address)
            {
                return address;
            }
        }

        return AddressIn(onBehalfName);
    }

    /// <summary>Adresse e-mail contenue dans une valeur (« Nom &lt;adresse&gt; », « smtp:adresse », adresse seule), ou <c>null</c>.</summary>
    public static string? AddressIn(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string text = value.Trim();
        int open = text.LastIndexOf('<');
        int close = text.LastIndexOf('>');
        if (open >= 0 && close > open)
        {
            text = text[(open + 1)..close].Trim();
        }

        if (text.StartsWith("smtp:", StringComparison.OrdinalIgnoreCase))
        {
            text = text[5..].Trim();
        }

        return EmailPattern().IsMatch(text) ? text : null;
    }

    private static SwapResult ApplyHtml(string body, SwapSignature? sender, IReadOnlyCollection<string> ids, IReadOnlyList<string> texts, List<SwapSignature> accepted)
    {
        int quote = QuoteStartHtml(body);
        int zoneEnd = quote >= 0 ? quote : EndOfHtmlContent(body);
        string zone = body[..zoneEnd];
        MarkerSearchResult marker = SignatureMarkers.Find(zone);
        if (sender is not null && marker.Status == MarkerSearchStatus.Found
            && (string.Equals(marker.VariantId, sender.VariantId, StringComparison.Ordinal) || accepted.Any(a => a.VariantId == marker.VariantId)))
        {
            return new SwapResult(SwapOutcome.Unchanged, null);
        }

        string expected = sender is null ? string.Empty : VisibleHtmlText(sender.Html);
        List<string> correct = [.. accepted.Select(a => VisibleHtmlText(a.Html)).Prepend(expected).Where(t => t.Length > 0)];

        // Notre bloc d'abord : la signature d'une boîte partagée reprend souvent des lignes de celle de la personne.
        if (OwnBlock(body, zone, marker, ids, texts) is (int start, int end, int textEnd))
        {
            if (correct.Contains(SignatureFingerprint.CanonicalizeHtml(zone[start..end]).Text))
            {
                return new SwapResult(SwapOutcome.Unchanged, null); // c'est déjà une signature correcte (marqueurs perdus)
            }

            // Bonne signature déjà ailleurs dans la rédaction (insérée à la main) : notre bloc est seulement retiré.
            string rest = SignatureFingerprint.CanonicalizeHtml(zone[..start] + zone[end..]).Text;
            bool elsewhere = correct.Any(t => rest.Contains(t, StringComparison.Ordinal));
            return new SwapResult(sender is null ? SwapOutcome.Removed : SwapOutcome.Replaced,
                ReplaceBalanced(body, start, end, sender is null || elsewhere ? string.Empty : sender.Html, textEnd));
        }

        if (sender is null)
        {
            return new SwapResult(SwapOutcome.Unchanged, null);
        }

        string visible = SignatureFingerprint.CanonicalizeHtml(zone).Text;
        if (correct.Any(t => visible.Contains(t, StringComparison.Ordinal)))
        {
            return new SwapResult(SwapOutcome.Unchanged, null); // déjà là, marqueurs perdus par l'éditeur
        }

        return new SwapResult(SwapOutcome.Inserted, body[..zoneEnd] + "<br>" + sender.Html + body[zoneEnd..]);
    }

    /// <summary>Notre bloc de signature dans la rédaction : début, fin, fin du dernier texte visible ; ou <c>null</c>.</summary>
    private static (int Start, int End, int TextEnd)? OwnBlock(string body, string zone, MarkerSearchResult marker, IReadOnlyCollection<string> ids, IReadOnlyList<string> texts)
    {
        int anchor = SingleOutlookAnchor(body, zone.Length);
        if (marker.Status == MarkerSearchStatus.Found
            && (ids.Contains(marker.VariantId!) || texts.Any(t => Covers(SignatureFingerprint.CanonicalizeHtml(marker.InnerHtml!).Text, t))))
        {
            int start = marker.BlockStart;
            if (anchor >= 0 && anchor < start && SignatureFingerprint.CanonicalizeHtml(body[anchor..start]).Text.Length <= MaxBlockLength)
            {
                start = anchor; // signature insérée par Outlook : la partie personnelle d'un complément part avec
            }

            return (start, marker.BlockEnd, marker.BlockEnd);
        }

        if (anchor >= 0)
        {
            string canonical = SignatureFingerprint.CanonicalizeHtml(zone[anchor..]).Text;
            if (canonical.Length is > 0 and <= MaxBlockLength && texts.Any(t => Covers(canonical, t)))
            {
                return (anchor, zone.Length, LastTextEnd(zone, anchor));
            }
        }

        return null;
    }

    /// <summary>Au moins 70 % des lignes (de 3 caractères ou plus) de la signature se retrouvent dans le texte (même seuil que le contrôle à l'envoi).</summary>
    private static bool Covers(string canonicalText, string signatureText)
    {
        List<string> lines = [.. StripSeparator(signatureText).Split('\n')
            .Select(SignatureFingerprint.CanonicalizeText).Where(l => l.Length >= 3)];
        int found = lines.Count(l => canonicalText.Contains(l, StringComparison.Ordinal));
        return lines.Count > 0 && found * 10 >= lines.Count * 7;
    }

    /// <summary>Position du repère « _MailAutoSig » d'Outlook s'il est unique dans le message et dans la rédaction, sinon -1.</summary>
    private static int SingleOutlookAnchor(string body, int zoneEnd)
    {
        try
        {
            MatchCollection anchors = OutlookSignatureAnchor().Matches(body);
            return anchors.Count == 1 && anchors[0].Index < zoneEnd ? anchors[0].Index : -1;
        }
        catch (RegexMatchTimeoutException)
        {
            return -1;
        }
    }

    /// <summary>Fin du dernier caractère visible (hors balises, commentaires et espaces insécables) à partir de <paramref name="from"/>.</summary>
    private static int LastTextEnd(string html, int from)
    {
        int last = -1;
        int i = from;
        while (i < html.Length)
        {
            char c = html[i];
            if (c == '<')
            {
                if (string.CompareOrdinal(html, i, "<!--", 0, 4) == 0)
                {
                    int close = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                    i = close < 0 ? html.Length : close + 3;
                    continue;
                }

                int gt = html.IndexOf('>', i);
                i = gt < 0 ? html.Length : gt + 1;
                continue;
            }

            if (c == '&')
            {
                int semicolon = html.IndexOf(';', i);
                if (semicolon > i && semicolon - i <= 10)
                {
                    string entity = html[i..(semicolon + 1)];
                    if (!entity.Equals("&nbsp;", StringComparison.OrdinalIgnoreCase) && entity != "&#160;" && !entity.Equals("&#xa0;", StringComparison.OrdinalIgnoreCase))
                    {
                        last = semicolon + 1;
                    }

                    i = semicolon + 1;
                    continue;
                }
            }

            if (!char.IsWhiteSpace(c))
            {
                last = i + 1;
            }

            i++;
        }

        return last < 0 ? html.Length : last;
    }

    /// <summary>
    /// Remplace une portion de HTML en gardant les balises équilibrées : les éléments ouverts avant la portion et fermés
    /// dedans sont refermés avant le remplacement (après lui à partir de <paramref name="closeAfterFrom"/> : la signature
    /// reste dans le cadre de page d'Outlook) ; ceux ouverts dedans sont rouverts après.
    /// </summary>
    private static string ReplaceBalanced(string html, int start, int end, string replacement, int closeAfterFrom)
    {
        // Commentaires neutralisés à longueur égale : les positions restent celles du HTML d'origine.
        string removed = CommentPattern().Replace(html[start..end], m => new string(' ', m.Length));
        int split = Math.Clamp(closeAfterFrom, start, end) - start;
        var closers = new StringBuilder();
        var trailingClosers = new StringBuilder();
        var open = new List<(string Name, string Tag)>();
        foreach (Match m in TagPattern().Matches(removed))
        {
            string name = m.Groups[2].Value.ToLowerInvariant();
            if (VoidTags.Contains(name) || m.Groups[3].Value == "/")
            {
                continue;
            }

            if (m.Groups[1].Value.Length == 0)
            {
                open.Add((name, m.Value));
                continue;
            }

            int index = open.FindLastIndex(o => o.Name == name);
            if (index >= 0)
            {
                open.RemoveRange(index, open.Count - index);
            }
            else
            {
                (m.Index >= split ? trailingClosers : closers).Append("</").Append(name).Append('>');
            }
        }

        return html[..start] + closers + replacement + trailingClosers + string.Concat(open.Select(o => o.Tag)) + html[end..];
    }

    private static SwapResult ApplyText(string body, SwapSignature? sender, IReadOnlyList<string> texts, List<SwapSignature> accepted)
    {
        bool crlf = body.Contains("\r\n", StringComparison.Ordinal);
        string normalized = body.Replace("\r\n", "\n", StringComparison.Ordinal);
        int quote = QuoteStartText(normalized);
        int zoneEnd = quote >= 0 ? quote : normalized.Length;
        string zone = normalized[..zoneEnd];
        string plain = sender is null ? string.Empty : StripSeparator(sender.Text).Trim('\n');
        string expected = SignatureFingerprint.CanonicalizeText(plain);
        List<string> correct = [.. accepted.Select(a => SignatureFingerprint.CanonicalizeText(StripSeparator(a.Text))).Prepend(expected).Where(t => t.Length > 0)];

        // Notre bloc d'abord (la plus longue de nos signatures retrouvée : composée plutôt que le complément seul).
        (int Start, int End)? block = null;
        foreach (string text in texts)
        {
            if (FindLines(zone, text) is { } found && (block is null || found.End - found.Start > block.Value.End - block.Value.Start))
            {
                block = found;
            }
        }

        if (block is { } b)
        {
            if (correct.Contains(SignatureFingerprint.CanonicalizeText(zone[b.Start..b.End])))
            {
                return new SwapResult(SwapOutcome.Unchanged, null); // c'est déjà une signature correcte
            }

            string rest = SignatureFingerprint.CanonicalizeText(zone[..b.Start] + zone[b.End..]);
            bool elsewhere = correct.Any(t => rest.Contains(t, StringComparison.Ordinal));
            int start = b.Start;
            if ((sender is null || elsewhere) && SeparatorAbove(normalized, start) is int separator)
            {
                start = separator;
            }

            string result = normalized[..start] + (elsewhere ? string.Empty : plain) + normalized[b.End..];
            return new SwapResult(sender is null ? SwapOutcome.Removed : SwapOutcome.Replaced, crlf ? result.Replace("\n", "\r\n", StringComparison.Ordinal) : result);
        }

        string visible = SignatureFingerprint.CanonicalizeText(zone);
        if (sender is null || plain.Length == 0 || correct.Any(t => visible.Contains(t, StringComparison.Ordinal)))
        {
            return new SwapResult(SwapOutcome.Unchanged, null);
        }

        string signature = sender.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Trim('\n');
        string after = normalized[zoneEnd..];
        string inserted = zone.TrimEnd('\n', ' ') + "\n\n" + signature + "\n" + (after.Length > 0 ? "\n" + after : string.Empty);
        return new SwapResult(SwapOutcome.Inserted, crlf ? inserted.Replace("\n", "\r\n", StringComparison.Ordinal) : inserted);
    }

    /// <summary>
    /// Lignes d'une signature texte retrouvées dans la rédaction (dans l'ordre, lignes vides et espaces de bord tolérés) :
    /// dernière occurrence ; ou <c>null</c>.
    /// </summary>
    private static (int Start, int End)? FindLines(string zone, string signature)
    {
        List<string> lines = [.. StripSeparator(signature).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)];
        if (lines.Count == 0)
        {
            return null;
        }

        string pattern = @"^[ \t]*" + string.Join(@"[ \t]*\n(?:[ \t]*\n)*[ \t]*", lines.Select(Regex.Escape)) + @"[ \t]*$";
        try
        {
            MatchCollection matches = Regex.Matches(zone, pattern, RegexOptions.Multiline | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
            return matches.Count == 0 ? null : (matches[^1].Index, matches[^1].Index + matches[^1].Length);
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    /// <summary>Début de la ligne « -- » placée juste au-dessus de la position (séparateur de signature), ou <c>null</c>.</summary>
    private static int? SeparatorAbove(string text, int start)
    {
        if (start < 2 || text[start - 1] != '\n')
        {
            return null;
        }

        int lineEnd = start - 1; // retour à la ligne qui termine la ligne du dessus
        int lineStart = text.LastIndexOf('\n', lineEnd - 1) + 1;
        return text[lineStart..lineEnd].Trim() == "--" ? lineStart : null;
    }

    /// <summary>Texte d'une signature sans le séparateur « -- » du début, retours à la ligne normalisés.</summary>
    private static string StripSeparator(string text)
    {
        string normalized = (text ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal);
        string trimmed = normalized.TrimStart('\n');
        return trimmed.StartsWith("-- \n", StringComparison.Ordinal) ? trimmed[4..]
            : trimmed.StartsWith("--\n", StringComparison.Ordinal) ? trimmed[3..]
            : normalized;
    }

    // Début de l'historique cité (réponse, transfert) : mêmes repères que la passerelle et le contrôle à l'envoi
    // (comportements publics et documentés des logiciels de messagerie). La signature est cherchée avant.
    [GeneratedRegex(
        @"<div[^>]*\bid\s*=\s*[""']?(?:divRplyFwdMsg|appendonsend)\b"
        + @"|<div[^>]*border-top\s*:\s*solid\s+#(?:E1E1E1|B5C4DF)"
        + @"|<div[^>]*\bclass\s*=\s*[""']?[^""'>]*\bgmail_quote\b"
        + @"|<blockquote[^>]*\bclass\s*=\s*[""']?[^""'>]*\bgmail_quote\b"
        + @"|<div[^>]*\bclass\s*=\s*[""']?[^""'>]*\bmoz-cite-prefix\b"
        + @"|<blockquote[^>]*\btype\s*=\s*[""']?cite\b"
        + @"|<hr[^>]*\bid\s*=\s*[""']?stopSpelling\b"
        + @"|-----\s*(?:Original Message|Message d'origine|Message d&#39;origine|Message d&rsquo;origine)\s*-----",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 500)]
    private static partial Regex HtmlQuotePattern();

    [GeneratedRegex(
        @"^(?:-----\s*(?:Original Message|Message d'origine)\s*-----"
        + @"|_{20,}\s*$"
        + @"|(?:From|De)\s*:\s.+$(?=\r?\n(?:Sent|Envoy[ée])\s*:)"
        + @"|On .{5,200} wrote:\s*$"
        + @"|Le .{5,200} a [ée]crit\s*:\s*$"
        + @"|>)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline,
        matchTimeoutMilliseconds: 500)]
    private static partial Regex TextQuotePattern();

    private static int QuoteStartHtml(string html)
    {
        try
        {
            Match match = HtmlQuotePattern().Match(html);
            return match.Success ? match.Index : -1;
        }
        catch (RegexMatchTimeoutException)
        {
            return -1;
        }
    }

    private static int QuoteStartText(string text)
    {
        try
        {
            Match match = TextQuotePattern().Match(text);
            return match.Success ? match.Index : -1;
        }
        catch (RegexMatchTimeoutException)
        {
            return -1;
        }
    }

    /// <summary>Fin de la rédaction d'un nouveau message HTML : avant &lt;/body&gt; si présent, sinon la fin.</summary>
    private static int EndOfHtmlContent(string html)
    {
        int body = html.LastIndexOf("</body", StringComparison.OrdinalIgnoreCase);
        return body >= 0 ? body : html.Length;
    }

    /// <summary>Repère posé par l'éditeur d'Outlook classique au début de la signature qu'il insère (signet « _MailAutoSig »).</summary>
    [GeneratedRegex(@"<a\b[^>]*\bname\s*=\s*[""']?_MailAutoSig\b[^>]*>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 500)]
    private static partial Regex OutlookSignatureAnchor();

    [GeneratedRegex(@"<(/?)([A-Za-z][A-Za-z0-9:\-]*)\b[^>]*?(/?)>", RegexOptions.CultureInvariant)]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex CommentPattern();

    [GeneratedRegex(@"^[^@\s<>""]+@[^@\s<>""]+\.[^@\s<>""]+$", RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();
}
