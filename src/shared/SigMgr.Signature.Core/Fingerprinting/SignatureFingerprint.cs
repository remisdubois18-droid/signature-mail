using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace SigMgr.Signature.Core.Fingerprinting
{
    /// <summary>
    /// Empreinte canonique d'un bloc de signature (ADR-004).
    /// L'empreinte ne dépend que du texte visible et de la liste ordonnée des cibles de liens :
    /// elle absorbe les variations cosmétiques introduites par les éditeurs (balises, styles,
    /// espaces insécables, retours à la ligne) mais change dès que le contenu lisible change.
    /// </summary>
    public static class SignatureFingerprint
    {
        private const string FormatPrefix = "sm-fp-v1";

        /// <summary>Calcule l'empreinte d'un fragment HTML.</summary>
        public static string FromHtml(string html)
        {
            CanonicalSignature canonical = CanonicalizeHtml(html);
            return Hash(canonical.Text, canonical.Links);
        }

        /// <summary>Calcule l'empreinte d'une signature en texte brut.</summary>
        public static string FromPlainText(string text)
        {
            if (text is null)
            {
                throw new ArgumentNullException(nameof(text));
            }

            return Hash(CanonicalizeText(text), Array.Empty<string>());
        }

        /// <summary>Forme canonique d'un fragment HTML (exposée pour le diagnostic et les tests).</summary>
        public static CanonicalSignature CanonicalizeHtml(string html)
        {
            if (html is null)
            {
                throw new ArgumentNullException(nameof(html));
            }

            var links = new List<string>();
            string rawText = HtmlTextExtractor.Extract(html, links);
            var normalizedLinks = new List<string>(links.Count);
            foreach (string link in links)
            {
                string normalized = NormalizeLink(link);
                if (normalized.Length > 0)
                {
                    normalizedLinks.Add(normalized);
                }
            }

            return new CanonicalSignature(CanonicalizeText(rawText), normalizedLinks);
        }

        /// <summary>
        /// Normalisation du texte : NFC, suppression des caractères de largeur nulle,
        /// tous les blancs (dont l'espace insécable) ramenés à un espace unique, bords supprimés.
        /// </summary>
        public static string CanonicalizeText(string text)
        {
            if (text is null)
            {
                throw new ArgumentNullException(nameof(text));
            }

            string normalized = text.Normalize(NormalizationForm.FormC);
            var builder = new StringBuilder(normalized.Length);
            bool pendingSpace = false;
            foreach (char c in normalized)
            {
                if (IsZeroWidth(c))
                {
                    continue;
                }

                if (char.IsWhiteSpace(c))
                {
                    pendingSpace = builder.Length > 0;
                    continue;
                }

                if (pendingSpace)
                {
                    builder.Append(' ');
                    pendingSpace = false;
                }

                builder.Append(c);
            }

            return builder.ToString();
        }

        internal static string NormalizeLink(string href)
        {
            string decoded = WebUtility.HtmlDecode(href ?? string.Empty).Trim();
            if (decoded.Length == 0)
            {
                return string.Empty;
            }

            int colon = decoded.IndexOf(':');
            if (colon <= 0)
            {
                return decoded;
            }

            string scheme = decoded.Substring(0, colon).ToLowerInvariant();
            string rest = decoded.Substring(colon + 1);
            switch (scheme)
            {
                case "tel":
                    var digits = new StringBuilder(rest.Length);
                    foreach (char c in rest)
                    {
                        if (char.IsDigit(c) || c == '+')
                        {
                            digits.Append(c);
                        }
                    }

                    return "tel:" + digits;
                case "mailto":
                    return "mailto:" + rest.Trim().ToLowerInvariant();
                default:
                    return scheme + ":" + rest;
            }
        }

        private static bool IsZeroWidth(char c)
        {
            return c == '​' || c == '‌' || c == '‍' || c == '⁠' || c == '﻿' || c == '­';
        }

        private static string Hash(string canonicalText, IReadOnlyList<string> links)
        {
            var payload = new StringBuilder();
            payload.Append(FormatPrefix).Append('\n').Append(canonicalText);
            foreach (string link in links)
            {
                payload.Append('\n').Append(link);
            }

            using (SHA256 sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(payload.ToString()));
                var hex = new StringBuilder(digest.Length * 2);
                foreach (byte b in digest)
                {
                    hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                }

                return hex.ToString();
            }
        }
    }

    /// <summary>Forme canonique : texte visible normalisé et cibles de liens normalisées, dans l'ordre.</summary>
    public sealed class CanonicalSignature
    {
        public CanonicalSignature(string text, IReadOnlyList<string> links)
        {
            Text = text ?? throw new ArgumentNullException(nameof(text));
            Links = links ?? throw new ArgumentNullException(nameof(links));
        }

        public string Text { get; }

        public IReadOnlyList<string> Links { get; }
    }
}
