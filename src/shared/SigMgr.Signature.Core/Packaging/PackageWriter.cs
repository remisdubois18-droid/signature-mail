using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SigMgr.Signature.Core.Packaging
{
    /// <summary>
    /// Construction et signature d'un paquet (côté serveur central). La signature porte sur les
    /// octets exacts de <c>manifest.json</c> : aucun consommateur n'a à reproduire une canonicalisation JSON.
    /// </summary>
    public static class PackageWriter
    {
        public static PackageManifest Write(
            string outputDirectory,
            string installationId,
            long version,
            IReadOnlyDictionary<string, byte[]> files,
            ECDsa signingKey,
            string keyId,
            DateTimeOffset issuedAtUtc)
        {
            if (outputDirectory is null)
            {
                throw new ArgumentNullException(nameof(outputDirectory));
            }

            if (files is null)
            {
                throw new ArgumentNullException(nameof(files));
            }

            if (signingKey is null)
            {
                throw new ArgumentNullException(nameof(signingKey));
            }

            if (string.IsNullOrWhiteSpace(installationId))
            {
                throw new ArgumentException("Identifiant d'installation obligatoire.", nameof(installationId));
            }

            if (string.IsNullOrWhiteSpace(keyId))
            {
                throw new ArgumentException("Identifiant de clé obligatoire.", nameof(keyId));
            }

            if (version <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(version), "La version doit être strictement positive.");
            }

            Directory.CreateDirectory(outputDirectory);
            var manifest = new PackageManifest
            {
                FormatVersion = PackageManifest.CurrentFormatVersion,
                InstallationId = installationId,
                Version = version,
                IssuedAtUtc = issuedAtUtc.ToUniversalTime(),
                KeyId = keyId,
            };

            foreach (KeyValuePair<string, byte[]> file in files.OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                if (!PackageFormat.IsSafeRelativePath(file.Key))
                {
                    throw new ArgumentException("Chemin de fichier de paquet invalide : " + file.Key, nameof(files));
                }

                string fullPath = PackageFormat.ToFullPath(outputDirectory, file.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                File.WriteAllBytes(fullPath, file.Value);
                manifest.Files.Add(new PackageFileEntry
                {
                    Path = file.Key,
                    Sha256 = PackageFormat.Sha256Hex(file.Value),
                    Size = file.Value.LongLength,
                });
            }

            byte[] manifestBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(manifest, PackageFormat.JsonOptions));
            byte[] signature = signingKey.SignData(manifestBytes, HashAlgorithmName.SHA256);
            File.WriteAllBytes(Path.Combine(outputDirectory, PackageFormat.ManifestFileName), manifestBytes);
            File.WriteAllText(Path.Combine(outputDirectory, PackageFormat.SignatureFileName), Convert.ToBase64String(signature), Encoding.ASCII);
            return manifest;
        }

        /// <summary>Exporte la clé publique d'une clé de signature P-256 sous forme de clé de confiance.</summary>
        public static TrustedKey ExportTrustedKey(ECDsa key, string keyId)
        {
            if (key is null)
            {
                throw new ArgumentNullException(nameof(key));
            }

            ECParameters parameters = key.ExportParameters(false);
            return new TrustedKey(keyId, parameters.Q.X!, parameters.Q.Y!);
        }
    }
}
