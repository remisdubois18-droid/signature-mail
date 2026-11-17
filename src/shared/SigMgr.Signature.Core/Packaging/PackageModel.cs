using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace SigMgr.Signature.Core.Packaging
{
    /// <summary>Manifeste d'un paquet de configuration signé (ADR-006).</summary>
    public sealed class PackageManifest
    {
        public const int CurrentFormatVersion = 1;

        [JsonPropertyName("formatVersion")]
        public int FormatVersion { get; set; }

        [JsonPropertyName("installationId")]
        public string InstallationId { get; set; } = string.Empty;

        /// <summary>Numéro de publication strictement croissant. Un rollback fonctionnel est une nouvelle version.</summary>
        [JsonPropertyName("version")]
        public long Version { get; set; }

        [JsonPropertyName("issuedAtUtc")]
        public DateTimeOffset IssuedAtUtc { get; set; }

        [JsonPropertyName("keyId")]
        public string KeyId { get; set; } = string.Empty;

        [JsonPropertyName("files")]
        public IList<PackageFileEntry> Files { get; set; } = new List<PackageFileEntry>();
    }

    public sealed class PackageFileEntry
    {
        /// <summary>Chemin relatif, séparateur '/', caractères limités (validé à la vérification).</summary>
        [JsonPropertyName("path")]
        public string Path { get; set; } = string.Empty;

        /// <summary>SHA-256 en hexadécimal minuscule.</summary>
        [JsonPropertyName("sha256")]
        public string Sha256 { get; set; } = string.Empty;

        [JsonPropertyName("size")]
        public long Size { get; set; }
    }

    /// <summary>Clé publique de confiance (ECDSA P-256), installée avec la passerelle ou le connecteur.</summary>
    public sealed class TrustedKey
    {
        public TrustedKey(string keyId, byte[] x, byte[] y)
        {
            if (string.IsNullOrWhiteSpace(keyId))
            {
                throw new ArgumentException("Identifiant de clé obligatoire.", nameof(keyId));
            }

            if (x is null || x.Length != 32)
            {
                throw new ArgumentException("Coordonnée X P-256 invalide (32 octets attendus).", nameof(x));
            }

            if (y is null || y.Length != 32)
            {
                throw new ArgumentException("Coordonnée Y P-256 invalide (32 octets attendus).", nameof(y));
            }

            KeyId = keyId;
            X = (byte[])x.Clone();
            Y = (byte[])y.Clone();
        }

        public string KeyId { get; }

        internal byte[] X { get; }

        internal byte[] Y { get; }
    }

    /// <summary>Règles de vérification d'un paquet par un consommateur (passerelle, connecteur).</summary>
    public sealed class PackagePolicy
    {
        public PackagePolicy(string installationId, IEnumerable<TrustedKey> trustedKeys)
        {
            if (string.IsNullOrWhiteSpace(installationId))
            {
                throw new ArgumentException("Identifiant d'installation obligatoire.", nameof(installationId));
            }

            if (trustedKeys is null)
            {
                throw new ArgumentNullException(nameof(trustedKeys));
            }

            InstallationId = installationId;
            var keys = new Dictionary<string, TrustedKey>(StringComparer.Ordinal);
            foreach (TrustedKey key in trustedKeys)
            {
                keys[key.KeyId] = key;
            }

            TrustedKeys = keys;
        }

        public string InstallationId { get; }

        public IReadOnlyDictionary<string, TrustedKey> TrustedKeys { get; }

        public int MaxManifestBytes { get; set; } = 4 * 1024 * 1024;

        public int MaxFiles { get; set; } = 1000;

        public long MaxTotalBytes { get; set; } = 256L * 1024 * 1024;
    }

    public enum PackageRejectionReason
    {
        None,
        MissingManifest,
        MissingSignature,
        ManifestTooLarge,
        MalformedManifest,
        UnsupportedFormat,
        UnknownKey,
        InvalidSignature,
        WrongInstallation,
        NotNewerThanActive,
        TooManyFiles,
        TooLarge,
        InvalidFilePath,
        DuplicateFile,
        MissingFile,
        UnexpectedFile,
        SizeMismatch,
        HashMismatch,
        AlreadyInstalled,
        IoError,
    }

    public sealed class PackageVerificationResult
    {
        private PackageVerificationResult(PackageRejectionReason reason, string detail, PackageManifest? manifest)
        {
            Reason = reason;
            Detail = detail;
            Manifest = manifest;
        }

        public bool IsValid => Reason == PackageRejectionReason.None;

        public PackageRejectionReason Reason { get; }

        public string Detail { get; }

        public PackageManifest? Manifest { get; }

        internal static PackageVerificationResult Valid(PackageManifest manifest) => new PackageVerificationResult(PackageRejectionReason.None, string.Empty, manifest);

        internal static PackageVerificationResult Reject(PackageRejectionReason reason, string detail) => new PackageVerificationResult(reason, detail, null);
    }
}
