using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SigMgr.Gateway;

/// <summary>
/// Signature tapée à la main en fin de message (« Cordialement, » puis nom, fonction, téléphone…), repérée avec
/// prudence pour être remplacée par la signature officielle. Toutes les conditions doivent être réunies ; au moindre
/// doute, rien n'est retiré (la signature officielle est seulement ajoutée en dessous).
/// <list type="bullet">
/// <item>une formule de politesse seule sur sa ligne (« Cordialement », « Bien à vous »…) ou le séparateur « -- », parmi
/// les dernières lignes avant l'historique ;</item>
/// <item>après elle, 1 à 8 lignes courtes (80 caractères au plus, 400 en tout), sans question, sans « PS », sans phrase ;</item>
/// <item>la première ligne contient un mot du nom de la signature officielle, ou l'une des lignes contient un téléphone,
/// une adresse e-mail ou un site.</item>
/// </list>
/// La formule de politesse est conservée ; le séparateur « -- » est remplacé par celui de la signature officielle.
/// </summary>
internal static partial class HandwrittenSignature
{
    public const int MaxLines = 8;
    public const int MaxLineLength = 80;
    public const int MaxTotalLength = 400;
    private const int MaxWordsPerLine = 8;
    private const int LookBackLines = 12;

    private static readonly HashSet<string> Closings = new(StringComparer.Ordinal)
    {
        "cordialement", "bien cordialement", "tres cordialement", "bien a vous", "a vous lire",
        "salutations", "sinceres salutations", "meilleures salutations", "salutations distinguees", "bien sincerement",
        "amicalement", "bien amicalement",
        "regards", "best regards", "kind regards", "warm regards", "best wishes", "sincerely", "yours sincerely", "yours faithfully",
    };

    private static readonly HashSet<string> IgnoredNameWords = new(StringComparer.Ordinal)
    {
        "de", "du", "des", "la", "le", "les", "et", "of", "the", "and", "von", "van", "der", "da", "di",
    };

    private static readonly HashSet<string> BlockTags = new(StringComparer.Ordinal)
    {
        "p", "div", "br", "tr", "td", "th", "li", "ul", "ol", "table", "tbody", "thead", "h1", "h2", "h3", "h4", "h5", "h6",
        "blockquote", "hr", "pre", "section", "article", "header", "footer", "center", "dl", "dt", "dd", "body", "html",
    };

    private static readonly HashSet<string> VoidTags = new(StringComparer.Ordinal)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr",
    };

    [GeneratedRegex(@"[^\s@<>]+@[^\s@<>]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"(?:https?://|www\.)\S+|\b[\w-]+\.(?:fr|com|net|org|eu|be|ch|ca|io)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex WebPattern();

    [GeneratedRegex(@"(?:\+|\b)\d[\d\s.\-/()]{6,}\d", RegexOptions.CultureInvariant)]
    private static partial Regex PhonePattern();

    [GeneratedRegex(@"<(/?)([A-Za-z][A-Za-z0-9:\-]*)\b[^>]*?(/?)>", RegexOptions.CultureInvariant)]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex CommentPattern();

    /// <summary>Repère posé par l'éditeur d'Outlook classique au début de la signature qu'il insère (signet « _MailAutoSig »).</summary>
    [GeneratedRegex(@"<a\b[^>]*\bname\s*=\s*[""']?_MailAutoSig\b[^>]*>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex OutlookSignatureAnchor();

    public const int MaxOutlookSignatureLines = 25;
    public const int MaxOutlookSignatureLength = 2500;

    /// <summary>
    /// Signature insérée par Outlook classique (choisie dans son menu « Signature ») : du repère « _MailAutoSig » jusqu'à
    /// l'historique ou la fin du message (logo et lignes vides de l'ancienne signature compris). Prudence : un seul repère dans tout le message (pas celui d'un message cité),
    /// 25 lignes et 2 500 caractères au plus ; sinon <c>null</c> et rien n'est retiré.
    /// </summary>
    public static (int Start, int TextEnd, int End)? FindOutlookSignature(string html, string zone, IReadOnlyList<Line> zoneLines)
    {
        ArgumentNullException.ThrowIfNull(html);
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(zoneLines);
        MatchCollection anchors = OutlookSignatureAnchor().Matches(html);
        if (anchors.Count != 1 || anchors[0].Index >= zone.Length)
        {
            return null;
        }

        int start = anchors[0].Index;
        List<Line> after = [.. zoneLines.Where(l => l.End > start)];
        if (after.Count == 0 || after.Count > MaxOutlookSignatureLines || after.Sum(l => l.Text.Length) > MaxOutlookSignatureLength)
        {
            return null;
        }

        return (start, after[^1].End, zone.Length);
    }

    /// <summary>Ligne de texte visible et sa position dans le source (premier et dernier caractère visibles).</summary>
    public sealed record Line(string Text, int Start, int End);

    /// <summary>Lignes (non vides) à retirer : de <c>First</c> à <c>Last</c> inclus, ou <c>null</c>.</summary>
    public static (int First, int Last)? Find(IReadOnlyList<string> lines, string officialPlainSignature)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(officialPlainSignature);
        int n = lines.Count;
        for (int i = n - 2; i >= Math.Max(0, n - 1 - LookBackLines); i--)
        {
            bool separator = IsSeparator(lines[i]);
            if (!separator && !IsClosing(lines[i]))
            {
                continue;
            }

            int first = i + 1;
            return LooksLikeSignature(lines, first, n - 1, officialPlainSignature) ? (separator ? i : first, n - 1) : null;
        }

        return null;
    }

    /// <summary>Lignes visibles d'un fragment HTML (blocs, retours à la ligne et cellules séparent les lignes).</summary>
    public static List<Line> HtmlLines(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var lines = new List<Line>();
        var text = new StringBuilder();
        int start = -1;
        int end = -1;

        void Flush()
        {
            if (start >= 0)
            {
                string value = Clean(WebUtility.HtmlDecode(text.ToString()));
                if (value.Length > 0)
                {
                    lines.Add(new Line(value, start, end));
                }
            }

            text.Clear();
            start = -1;
            end = -1;
        }

        int i = 0;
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
                if (gt < 0)
                {
                    break;
                }

                string tag = TagName(html, i + 1);
                if (tag is "style" or "script" or "head" or "title" && html[i + 1] != '/')
                {
                    Flush();
                    int closing = html.IndexOf("</" + tag, gt, StringComparison.OrdinalIgnoreCase);
                    int after = closing < 0 ? -1 : html.IndexOf('>', closing);
                    i = after < 0 ? html.Length : after + 1;
                    continue;
                }

                if (BlockTags.Contains(tag))
                {
                    Flush();
                }

                i = gt + 1;
                continue;
            }

            if (start < 0 && !char.IsWhiteSpace(c))
            {
                start = i;
            }

            if (start >= 0)
            {
                text.Append(c);
                if (!char.IsWhiteSpace(c))
                {
                    end = i + 1;
                }
            }

            i++;
        }

        Flush();
        return lines;
    }

    /// <summary>
    /// Remplace, dans un HTML, la portion <paramref name="start"/>–<paramref name="end"/> par <paramref name="replacement"/>
    /// en gardant des balises équilibrées : les éléments fermés dans la portion retirée sont refermés avant le
    /// remplacement, ceux qui y sont ouverts sont rouverts après (la signature n'hérite pas d'un gras, d'un lien…).
    /// </summary>
    /// <param name="closeAfterFrom">
    /// Position à partir de laquelle les éléments refermés (ouverts avant la portion, comme le cadre de page d'Outlook) le
    /// sont <b>après</b> le remplacement : la signature reste à l'intérieur du même cadre.
    /// </param>
    public static string ReplaceBalanced(string html, int start, int end, string replacement, int? closeAfterFrom = null)
    {
        ArgumentNullException.ThrowIfNull(html);
        // Commentaires neutralisés à longueur égale : les positions restent celles du HTML d'origine.
        string removed = CommentPattern().Replace(html[start..end], m => new string(' ', m.Length));
        int split = (closeAfterFrom ?? end) - start;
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

    private static bool LooksLikeSignature(IReadOnlyList<string> lines, int first, int last, string official)
    {
        int count = last - first + 1;
        if (count < 1 || count > MaxLines)
        {
            return false;
        }

        int total = 0;
        bool contact = false;
        for (int i = first; i <= last; i++)
        {
            string line = lines[i];
            total += line.Length;
            int words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            string folded = Fold(line);
            if (line.Length > MaxLineLength || words > MaxWordsPerLine || line.EndsWith('?') || line.EndsWith('!')
                || (line.EndsWith('.') && words >= 5) || (folded.StartsWith("ps", StringComparison.Ordinal) && (folded.Length == 2 || !char.IsLetter(folded[2])))
                || folded.StartsWith("p.s", StringComparison.Ordinal) || folded.StartsWith("nb ", StringComparison.Ordinal) || folded.StartsWith("n.b", StringComparison.Ordinal)
                || IsClosing(line) || IsSeparator(line))
            {
                return false;
            }

            contact |= EmailPattern().IsMatch(line) || WebPattern().IsMatch(line) || HasPhone(line);
        }

        if (total > MaxTotalLength)
        {
            return false;
        }

        return contact || Words(lines[first]).Overlaps(NameWords(official));
    }

    private static bool HasPhone(string line) =>
        PhonePattern().Matches(line).Any(m => m.Value.Count(char.IsAsciiDigit) is >= 8 and <= 15);

    /// <summary>Mots du nom : première ligne non vide de la signature officielle (en général le nom affiché).</summary>
    private static HashSet<string> NameWords(string official) =>
        [.. official.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')
            .Select(l => l.Trim()).Where(l => l.Length > 0 && l != "--").Take(1)
            .SelectMany(Words)];

    private static HashSet<string> Words(string line) =>
        [.. Fold(line).Split((char[])[' ', ',', ';', ':', '.', '-', '\'', '’', '(', ')', '/', '|', '—', '–'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 2 && w.All(char.IsLetter) && !IgnoredNameWords.Contains(w))];

    private static bool IsClosing(string line)
    {
        string folded = Fold(line).TrimEnd(',', '.', '!', ';', ':', '…', ' ');
        return Closings.Contains(folded);
    }

    private static bool IsSeparator(string line) => line.Trim() is "--" or "—" or "__";

    /// <summary>Minuscules, sans accents, blancs normalisés.</summary>
    private static string Fold(string value)
    {
        string decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return Clean(builder.ToString());
    }

    private static string Clean(string value)
    {
        var builder = new StringBuilder(value.Length);
        bool space = false;
        foreach (char c in value)
        {
            if (c is '​' or '‌' or '‍' or '﻿')
            {
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                space = builder.Length > 0;
                continue;
            }

            if (space)
            {
                builder.Append(' ');
                space = false;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    private static string TagName(string html, int index)
    {
        if (index < html.Length && html[index] == '/')
        {
            index++;
        }

        int startName = index;
        while (index < html.Length && (char.IsAsciiLetterOrDigit(html[index]) || html[index] == ':'))
        {
            index++;
        }

        return html[startName..index].ToLowerInvariant();
    }
}
