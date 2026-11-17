using System;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace SigMgr.Signature.Core.Fingerprinting
{
    /// <summary>
    /// Extraction tolérante du texte visible d'un fragment HTML, sans dépendance tierce.
    /// Ce n'est pas un parseur HTML complet : il vise les fragments de signature produits par
    /// notre moteur puis réécrits par les éditeurs de mail. Il ne lève jamais d'exception sur
    /// une entrée malformée (le texte restant est simplement conservé).
    /// </summary>
    internal static class HtmlTextExtractor
    {
        private static readonly HashSet<string> SkippedContentTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "script", "style", "head", "title", "xml", "template",
        };

        private static readonly HashSet<string> BlockTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "br", "p", "div", "tr", "td", "th", "table", "tbody", "thead", "li", "ul", "ol",
            "h1", "h2", "h3", "h4", "h5", "h6", "hr", "blockquote", "section", "center",
        };

        public static string Extract(string html, List<string> links)
        {
            var text = new StringBuilder(html.Length);
            int i = 0;
            while (i < html.Length)
            {
                char c = html[i];
                if (c != '<')
                {
                    text.Append(c);
                    i++;
                    continue;
                }

                if (string.CompareOrdinal(html, i, "<!--", 0, 4) == 0)
                {
                    int endComment = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                    i = endComment < 0 ? html.Length : endComment + 3;
                    continue;
                }

                int tagEnd = FindTagEnd(html, i + 1);
                if (tagEnd < 0)
                {
                    // '<' isolé (texte) : conservé tel quel.
                    text.Append(c);
                    i++;
                    continue;
                }

                string tag = html.Substring(i + 1, tagEnd - i - 1);
                bool closing = tag.StartsWith("/", StringComparison.Ordinal);
                string name = ReadTagName(closing ? tag.Substring(1) : tag);
                i = tagEnd + 1;

                if (name.Length == 0 || tag.StartsWith("!", StringComparison.Ordinal) || tag.StartsWith("?", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!closing && SkippedContentTags.Contains(name))
                {
                    int close = html.IndexOf("</" + name, i, StringComparison.OrdinalIgnoreCase);
                    if (close < 0)
                    {
                        i = html.Length;
                    }
                    else
                    {
                        int closeEnd = html.IndexOf('>', close);
                        i = closeEnd < 0 ? html.Length : closeEnd + 1;
                    }

                    continue;
                }

                if (BlockTags.Contains(name))
                {
                    text.Append(' ');
                }

                if (!closing && string.Equals(name, "a", StringComparison.OrdinalIgnoreCase))
                {
                    string? href = ReadAttribute(tag, "href");
                    if (href != null)
                    {
                        links.Add(href);
                    }
                }
            }

            return WebUtility.HtmlDecode(text.ToString());
        }

        private static int FindTagEnd(string html, int start)
        {
            if (start >= html.Length)
            {
                return -1;
            }

            char first = html[start];
            if (!(char.IsLetter(first) || first == '/' || first == '!' || first == '?'))
            {
                return -1;
            }

            char quote = '\0';
            for (int j = start; j < html.Length; j++)
            {
                char c = html[j];
                if (quote != '\0')
                {
                    if (c == quote)
                    {
                        quote = '\0';
                    }
                }
                else if (c == '"' || c == '\'')
                {
                    quote = c;
                }
                else if (c == '>')
                {
                    return j;
                }
            }

            return -1;
        }

        private static string ReadTagName(string tag)
        {
            int k = 0;
            while (k < tag.Length && (char.IsLetterOrDigit(tag[k]) || tag[k] == ':' || tag[k] == '-'))
            {
                k++;
            }

            string name = tag.Substring(0, k);
            int colon = name.IndexOf(':');
            return colon >= 0 ? name.Substring(colon + 1) : name;
        }

        internal static string? ReadAttribute(string tag, string attribute)
        {
            int index = 0;
            while (index < tag.Length)
            {
                int found = tag.IndexOf(attribute, index, StringComparison.OrdinalIgnoreCase);
                if (found < 0)
                {
                    return null;
                }

                bool boundaryBefore = found == 0 || char.IsWhiteSpace(tag[found - 1]);
                int after = found + attribute.Length;
                while (after < tag.Length && char.IsWhiteSpace(tag[after]))
                {
                    after++;
                }

                if (!boundaryBefore || after >= tag.Length || tag[after] != '=')
                {
                    index = found + attribute.Length;
                    continue;
                }

                after++;
                while (after < tag.Length && char.IsWhiteSpace(tag[after]))
                {
                    after++;
                }

                if (after >= tag.Length)
                {
                    return string.Empty;
                }

                char quote = tag[after];
                if (quote == '"' || quote == '\'')
                {
                    int close = tag.IndexOf(quote, after + 1);
                    return close < 0 ? tag.Substring(after + 1) : tag.Substring(after + 1, close - after - 1);
                }

                int end = after;
                while (end < tag.Length && !char.IsWhiteSpace(tag[end]) && tag[end] != '/')
                {
                    end++;
                }

                return tag.Substring(after, end - after);
            }

            return null;
        }
    }
}
