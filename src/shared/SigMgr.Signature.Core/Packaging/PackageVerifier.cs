using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace SigMgr.Signature.Core.Packaging
{
    /// <summary>
    /// Vérification complète d'un paquet : taille, signature ECDSA P-256 sur les octets exacts du manifeste,
    /// clé connue, format, installation, version strictement supérieure, chemins sûrs, fichiers complets
    /// et intègres, aucun fichier non déclaré. Ne lève pas d'exception : tout échec est un rejet motivé.
    /// </summary>
    public static class PackageVerifier
    {
        /// <param name="packageDirectory">Répertoire du paquet.</param>
        /// <param name="policy">Clés de confiance, installation attendue, limites.</param>
        /// <param name="activeVersion">Version active ; le paquet doit être strictement plus récent. <c>null</c> si aucune.</param>
        public static PackageVerificationResult Verify(string packageDirectory, PackagePolicy policy, long? activeVersion)
        {
            if (packageDirectory is null)
            {
                throw new ArgumentNullException(nameof(packageDirectory));
            }

            if (policy is null)
            {
                throw new ArgumentNullException(nameof(policy));
            }

            try
            {
                return VerifyCore(packageDirectory, policy, activeVersion, exactVersion: null);
            }
            catch (IOException ex)
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.IoError, ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.IoError, ex.Message);
            }
        }

        /// <summary>Re-vérifie un paquet déjà installé (défense en profondeur au chargement).</summary>
        public static PackageVerificationResult VerifyInstalled(string packageDirectory, PackagePolicy policy, long expectedVersion)
        {
            if (packageDirectory is null)
            {
                throw new ArgumentNullException(nameof(packageDirectory));
            }

            if (policy is null)
            {
                throw new ArgumentNullException(nameof(policy));
            }

            try
            {
                return VerifyCore(packageDirectory, policy, activeVersion: null, exactVersion: expectedVersion);
            }
            catch (IOException ex)
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.IoError, ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.IoError, ex.Message);
            }
        }

        private static PackageVerificationResult VerifyCore(string directory, PackagePolicy policy, long? activeVersion, long? exactVersion)
        {
            string manifestPath = Path.Combine(directory, PackageFormat.ManifestFileName);
            string signaturePath = Path.Combine(directory, PackageFormat.SignatureFileName);
            if (!File.Exists(manifestPath))
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.MissingManifest, "manifest.json absent");
            }

            if (!File.Exists(signaturePath))
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.MissingSignature, "manifest.sig absent");
            }

            if (new FileInfo(manifestPath).Length > policy.MaxManifestBytes)
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.ManifestTooLarge, "manifeste trop volumineux");
            }

            byte[] manifestBytes = File.ReadAllBytes(manifestPath);
            byte[] signature;
            try
            {
                signature = Convert.FromBase64String(File.ReadAllText(signaturePath).Trim());
            }
            catch (FormatException)
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.InvalidSignature, "signature illisible");
            }

            // Lecture minimale du seul identifiant de clé avant vérification : le reste du manifeste
            // n'est utilisé qu'après validation de la signature.
            string? keyId = ReadKeyId(manifestBytes);
            if (keyId is null)
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.MalformedManifest, "identifiant de clé absent ou manifeste illisible");
            }

            if (!policy.TrustedKeys.TryGetValue(keyId, out TrustedKey? key))
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.UnknownKey, "clé inconnue : " + keyId);
            }

            if (!VerifySignature(key, manifestBytes, signature))
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.InvalidSignature, "signature invalide");
            }

            PackageManifest? manifest;
            try
            {
                manifest = JsonSerializer.Deserialize<PackageManifest>(manifestBytes, PackageFormat.JsonOptions);
            }
            catch (JsonException ex)
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.MalformedManifest, ex.Message);
            }

            if (manifest is null || manifest.Files is null)
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.MalformedManifest, "manifeste vide");
            }

            if (manifest.FormatVersion != PackageManifest.CurrentFormatVersion)
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.UnsupportedFormat, "format " + manifest.FormatVersion);
            }

            if (!string.Equals(manifest.InstallationId, policy.InstallationId, StringComparison.Ordinal))
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.WrongInstallation, "paquet destiné à une autre installation");
            }

            if (manifest.Version <= 0
                || (activeVersion.HasValue && manifest.Version <= activeVersion.Value)
                || (exactVersion.HasValue && manifest.Version != exactVersion.Value))
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.NotNewerThanActive, "version " + manifest.Version + " refusée");
            }

            if (manifest.Files.Count > policy.MaxFiles)
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.TooManyFiles, manifest.Files.Count + " fichiers");
            }

            return VerifyFiles(directory, manifest, policy);
        }

        private static PackageVerificationResult VerifyFiles(string directory, PackageManifest manifest, PackagePolicy policy)
        {
            var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (PackageFileEntry entry in manifest.Files)
            {
                if (entry is null || !PackageFormat.IsSafeRelativePath(entry.Path))
                {
                    return PackageVerificationResult.Reject(PackageRejectionReason.InvalidFilePath, entry?.Path ?? "(null)");
                }

                if (!declared.Add(entry.Path))
                {
                    return PackageVerificationResult.Reject(PackageRejectionReason.DuplicateFile, entry.Path);
                }

                total += Math.Max(0, entry.Size);
                if (entry.Size < 0 || total > policy.MaxTotalBytes)
                {
                    return PackageVerificationResult.Reject(PackageRejectionReason.TooLarge, "taille totale excessive");
                }

                string fullPath = PackageFormat.ToFullPath(directory, entry.Path);
                if (!File.Exists(fullPath))
                {
                    return PackageVerificationResult.Reject(PackageRejectionReason.MissingFile, entry.Path);
                }

                if (new FileInfo(fullPath).Length != entry.Size)
                {
                    return PackageVerificationResult.Reject(PackageRejectionReason.SizeMismatch, entry.Path);
                }

                string actualHash;
                using (FileStream stream = File.OpenRead(fullPath))
                {
                    actualHash = PackageFormat.Sha256Hex(stream);
                }

                if (!string.Equals(actualHash, entry.Sha256, StringComparison.Ordinal))
                {
                    return PackageVerificationResult.Reject(PackageRejectionReason.HashMismatch, entry.Path);
                }
            }

            foreach (string file in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
            {
                string relative = file.Substring(directory.TrimEnd(Path.DirectorySeparatorChar).Length + 1)
                    .Replace(Path.DirectorySeparatorChar, '/');
                if (string.Equals(relative, PackageFormat.ManifestFileName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(relative, PackageFormat.SignatureFileName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!declared.Contains(relative))
                {
                    return PackageVerificationResult.Reject(PackageRejectionReason.UnexpectedFile, relative);
                }
            }

            return PackageVerificationResult.Valid(manifest);
        }

        private static string? ReadKeyId(byte[] manifestBytes)
        {
            try
            {
                using (JsonDocument document = JsonDocument.Parse(manifestBytes))
                {
                    if (document.RootElement.ValueKind == JsonValueKind.Object
                        && document.RootElement.TryGetProperty("keyId", out JsonElement keyId)
                        && keyId.ValueKind == JsonValueKind.String)
                    {
                        return keyId.GetString();
                    }
                }
            }
            catch (JsonException)
            {
                return null;
            }

            return null;
        }

        private static bool VerifySignature(TrustedKey key, byte[] data, byte[] signature)
        {
            var parameters = new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = key.X, Y = key.Y },
            };

            try
            {
                using (ECDsa ecdsa = ECDsa.Create(parameters))
                {
                    return ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256);
                }
            }
            catch (CryptographicException)
            {
                return false;
            }
        }
    }
}
