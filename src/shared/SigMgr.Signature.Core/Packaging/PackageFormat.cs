using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SigMgr.Signature.Core.Packaging
{
    /// <summary>Constantes et utilitaires communs au format de paquet.</summary>
    internal static class PackageFormat
    {
        public const string ManifestFileName = "manifest.json";
        public const string SignatureFileName = "manifest.sig";

        private static readonly Regex SafeRelativePath = new Regex(
            "^[A-Za-z0-9_-][A-Za-z0-9._-]{0,127}(/[A-Za-z0-9_-][A-Za-z0-9._-]{0,127}){0,7}$",
            RegexOptions.CultureInvariant);

        public static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            ReadCommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
        };

        /// <summary>
        /// Un chemin de fichier de paquet est relatif, sans « .. », sans segment caché ni caractère spécial,
        /// et ne peut pas désigner les fichiers réservés du format.
        /// </summary>
        public static bool IsSafeRelativePath(string path)
        {
            if (string.IsNullOrEmpty(path) || !SafeRelativePath.IsMatch(path))
            {
                return false;
            }

            if (path.IndexOf("..", StringComparison.Ordinal) >= 0)
            {
                return false;
            }

            return !string.Equals(path, ManifestFileName, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(path, SignatureFileName, StringComparison.OrdinalIgnoreCase);
        }

        public static string ToFullPath(string root, string relativePath)
        {
            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        public static string Sha256Hex(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(data));
            }
        }

        public static string Sha256Hex(Stream stream)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(stream));
            }
        }

        private static string ToHex(byte[] digest)
        {
            var hex = new StringBuilder(digest.Length * 2);
            foreach (byte b in digest)
            {
                hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            }

            return hex.ToString();
        }
    }
}
