using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SigMgr.Signature.Core.Assets
{
    /// <summary>
    /// Images envoyées depuis le PC dans la console : référencées dans le HTML publié par
    /// <c>asset:&lt;32 caractères hexadécimaux&gt;.png|jpg|gif</c> et embarquées dans le paquet signé (dossier
    /// <c>assets/</c>). Chaque destination résout la référence : l'agent Outlook dépose l'image à côté de la
    /// signature, la passerelle utilise une adresse d'hébergement configurée ou retire l'image.
    /// </summary>
    public static class SignatureAssets
    {
        public const string Scheme = "asset:";

        /// <summary>Dossier des images dans un paquet de publication.</summary>
        public const string PackageDirectory = "assets";

        private static readonly Regex NamePattern = new Regex(
            "^[0-9a-f]{32}\\.(png|jpg|gif)$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        private static readonly Regex ReferencePattern = new Regex(
            "asset:(?<name>[0-9a-f]{32}\\.(?:png|jpg|gif))", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        private static readonly Regex ImageWithReference = new Regex(
            "<img\\b[^>]*asset:[0-9a-f]{32}\\.(?:png|jpg|gif)[^>]*>",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

        public static bool IsValidName(string? name) => name != null && NamePattern.IsMatch(name);

        /// <summary>Images référencées dans un HTML (sans doublon, dans l'ordre d'apparition).</summary>
        public static IReadOnlyList<string> Find(string html)
        {
            if (html is null)
            {
                throw new ArgumentNullException(nameof(html));
            }

            return ReferencePattern.Matches(html).Cast<Match>().Select(m => m.Groups["name"].Value).Distinct(StringComparer.Ordinal).ToList();
        }

        /// <summary>Remplace chaque référence par l'adresse calculée à partir du nom de l'image.</summary>
        public static string Rewrite(string html, Func<string, string> address)
        {
            if (html is null)
            {
                throw new ArgumentNullException(nameof(html));
            }

            if (address is null)
            {
                throw new ArgumentNullException(nameof(address));
            }

            return ReferencePattern.Replace(html, m => address(m.Groups["name"].Value));
        }

        /// <summary>Retire les balises <c>&lt;img&gt;</c> qui pointent vers une image du PC (aucune adresse pour l'afficher).</summary>
        public static string RemoveImages(string html)
        {
            if (html is null)
            {
                throw new ArgumentNullException(nameof(html));
            }

            return ImageWithReference.Replace(html, string.Empty);
        }
    }
}
