using System;
using System.Text.RegularExpressions;

namespace SigMgr.Signature.Core.Fingerprinting
{
    /// <summary>
    /// Délimiteurs du bloc de signature gérée (ADR-004, option D1 : signets nommés).
    /// Le marqueur sert uniquement à <b>délimiter</b> le bloc ; sa validité n'est jamais
    /// présumée : elle est établie en comparant l'empreinte du bloc à l'empreinte attendue.
    /// Le jeton ne contient aucune donnée personnelle.
    /// </summary>
    public static class SignatureMarkers
    {
        public const string FormatVersion = "sm1";

        private static readonly Regex VariantIdPattern = new Regex("^[A-Za-z0-9-]{1,64}$", RegexOptions.CultureInvariant);

        private static readonly Regex BeginPattern = new Regex(
            "<a\\s+name\\s*=\\s*[\"']?sm1-b\\.(?<variant>[A-Za-z0-9-]{1,64})\\.(?<version>[0-9]{1,18})[\"']?\\s*>\\s*</a>",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
            TimeSpan.FromMilliseconds(250));

        private static readonly Regex EndPattern = new Regex(
            "<a\\s+name\\s*=\\s*[\"']?sm1-e[\"']?\\s*>\\s*</a>",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
            TimeSpan.FromMilliseconds(250));

        /// <summary>Entoure un fragment HTML de signature des délimiteurs début/fin.</summary>
        public static string Wrap(string signatureHtml, string variantId, long publicationVersion)
        {
            if (signatureHtml is null)
            {
                throw new ArgumentNullException(nameof(signatureHtml));
            }

            if (variantId is null || !VariantIdPattern.IsMatch(variantId))
            {
                throw new ArgumentException("Identifiant de variante invalide (lettres, chiffres, tirets ; 64 caractères max).", nameof(variantId));
            }

            if (publicationVersion < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(publicationVersion));
            }

            return "<a name=\"sm1-b." + variantId + "." + publicationVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\"></a>"
                + signatureHtml
                + "<a name=\"sm1-e\"></a>";
        }

        /// <summary>
        /// Recherche le premier bloc délimité dans un corps HTML.
        /// Ne lève pas d'exception : en cas d'entrée pathologique (délai d'expression régulière dépassé),
        /// renvoie <see cref="MarkerSearchResult.NotFound"/> avec <see cref="MarkerSearchResult.TimedOut"/> à vrai.
        /// </summary>
        public static MarkerSearchResult Find(string html)
        {
            if (html is null)
            {
                throw new ArgumentNullException(nameof(html));
            }

            try
            {
                Match begin = BeginPattern.Match(html);
                if (!begin.Success)
                {
                    return EndPattern.IsMatch(html) ? MarkerSearchResult.EndWithoutBegin() : MarkerSearchResult.NotFound(false);
                }

                Match end = EndPattern.Match(html, begin.Index + begin.Length);
                long version = long.Parse(begin.Groups["version"].Value, System.Globalization.CultureInfo.InvariantCulture);
                string variant = begin.Groups["variant"].Value;
                if (!end.Success)
                {
                    return MarkerSearchResult.BeginWithoutEnd(variant, version, begin.Index);
                }

                int contentStart = begin.Index + begin.Length;
                return MarkerSearchResult.Found(
                    variant,
                    version,
                    begin.Index,
                    end.Index + end.Length,
                    html.Substring(contentStart, end.Index - contentStart));
            }
            catch (RegexMatchTimeoutException)
            {
                return MarkerSearchResult.NotFound(true);
            }
            catch (OverflowException)
            {
                return MarkerSearchResult.NotFound(false);
            }
        }
    }

    public enum MarkerSearchStatus
    {
        NotFound,
        Found,
        BeginWithoutEnd,
        EndWithoutBegin,
    }

    public sealed class MarkerSearchResult
    {
        private MarkerSearchResult(MarkerSearchStatus status, string? variantId, long version, int blockStart, int blockEnd, string? innerHtml, bool timedOut)
        {
            Status = status;
            VariantId = variantId;
            PublicationVersion = version;
            BlockStart = blockStart;
            BlockEnd = blockEnd;
            InnerHtml = innerHtml;
            TimedOut = timedOut;
        }

        public MarkerSearchStatus Status { get; }

        public string? VariantId { get; }

        public long PublicationVersion { get; }

        /// <summary>Index du début du délimiteur ouvrant (inclus).</summary>
        public int BlockStart { get; }

        /// <summary>Index de fin du délimiteur fermant (exclu).</summary>
        public int BlockEnd { get; }

        /// <summary>Contenu entre les délimiteurs.</summary>
        public string? InnerHtml { get; }

        public bool TimedOut { get; }

        internal static MarkerSearchResult NotFound(bool timedOut) => new MarkerSearchResult(MarkerSearchStatus.NotFound, null, 0, -1, -1, null, timedOut);

        internal static MarkerSearchResult EndWithoutBegin() => new MarkerSearchResult(MarkerSearchStatus.EndWithoutBegin, null, 0, -1, -1, null, false);

        internal static MarkerSearchResult BeginWithoutEnd(string variant, long version, int start) => new MarkerSearchResult(MarkerSearchStatus.BeginWithoutEnd, variant, version, start, -1, null, false);

        internal static MarkerSearchResult Found(string variant, long version, int start, int end, string inner) => new MarkerSearchResult(MarkerSearchStatus.Found, variant, version, start, end, inner, false);
    }
}
