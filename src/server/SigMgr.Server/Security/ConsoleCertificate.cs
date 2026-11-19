using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SigMgr.Server.Security;

/// <summary>
/// Certificat HTTPS de la console en mode serveur : créé à l'installation (auto-signé, RSA 3072, valable 10 ans) ou importé
/// (fichier .pfx fourni par le service informatique du client). Conservé chiffré (<see cref="SecretProtector"/>).
/// L'empreinte SHA-256 du certificat est affichée dans la console et épinglée par les agents (<c>--empreinte</c>).
/// </summary>
public static class ConsoleCertificate
{
    private const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";

    /// <summary>Certificat auto-signé couvrant les noms et adresses donnés.</summary>
    public static X509Certificate2 CreateSelfSigned(IEnumerable<string> names, IEnumerable<IPAddress> addresses, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(addresses);
        List<string> dnsNames = [.. names.Where(n => !IPAddress.TryParse(n, out _)).Distinct(StringComparer.OrdinalIgnoreCase)];
        string commonName = dnsNames.FirstOrDefault(n => n.Contains('.', StringComparison.Ordinal)) ?? dnsNames.FirstOrDefault() ?? "localhost";
        using RSA key = RSA.Create(3072);
        var request = new CertificateRequest(new X500DistinguishedName("CN=" + commonName.Replace(",", string.Empty, StringComparison.Ordinal) + ", O=Signature Manager (console)"),
            key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        foreach (string name in dnsNames)
        {
            san.AddDnsName(name);
        }

        foreach (IPAddress address in addresses.Concat(names.Select(n => IPAddress.TryParse(n, out IPAddress? ip) ? ip : null).OfType<IPAddress>()).Distinct())
        {
            san.AddIpAddress(address);
        }

        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(ServerAuthOid)], false));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        return request.CreateSelfSigned(now.AddDays(-1), now.AddYears(10));
    }

    /// <summary>Contenu PKCS#12 (sans mot de passe : le fichier est chiffré par <see cref="SecretProtector"/>).</summary>
    public static byte[] Export(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return certificate.Export(X509ContentType.Pkcs12);
    }

    /// <summary>Charge un PKCS#12 ; vérifie qu'il contient une clé privée et qu'il est utilisable pour un serveur.</summary>
    /// <exception cref="ArgumentException">Fichier illisible, mot de passe faux, clé absente ou certificat expiré.</exception>
    public static X509Certificate2 Load(byte[] pkcs12, string? password, DateTimeOffset now, bool exportable = false)
    {
        X509Certificate2 certificate;
        try
        {
            // Clé de la machine sous Windows : le service (compte virtuel) n'a pas forcément de profil chargé.
            X509KeyStorageFlags flags = OperatingSystem.IsWindows() ? X509KeyStorageFlags.MachineKeySet : X509KeyStorageFlags.DefaultKeySet;
            if (exportable)
            {
                flags |= X509KeyStorageFlags.Exportable;
            }

            certificate = X509CertificateLoader.LoadPkcs12(pkcs12, password, flags);
        }
        catch (CryptographicException ex)
        {
            throw new ArgumentException("Certificat illisible (fichier .pfx attendu, ou mot de passe incorrect) : " + ex.Message, ex);
        }

        if (!certificate.HasPrivateKey)
        {
            certificate.Dispose();
            throw new ArgumentException("Le certificat ne contient pas de clé privée : exportez-le au format .pfx avec sa clé.");
        }

        if (certificate.NotAfter.ToUniversalTime() < now.UtcDateTime)
        {
            certificate.Dispose();
            throw new ArgumentException("Le certificat a expiré le " + certificate.NotAfter.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) + ".");
        }

        return certificate;
    }

    /// <summary>Empreinte SHA-256 du certificat, en hexadécimal majuscule groupé par deux (« AB:CD:… »), comme l'affichent les navigateurs.</summary>
    public static string Thumbprint(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return string.Join(':', Convert.ToHexString(SHA256.HashData(certificate.RawData)).Chunk(2).Select(c => new string(c)));
    }

    public static bool IsSelfSigned(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return certificate.SubjectName.RawData.AsSpan().SequenceEqual(certificate.IssuerName.RawData);
    }

    /// <summary>Certificat de la console : celui conservé dans le dossier du serveur, sinon un nouveau certificat auto-signé.</summary>
    public static X509Certificate2 LoadOrCreate(ServerLayout layout, ServerSettings settings, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(log);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        byte[]? stored = SecretProtector.Read(layout.CertificateFile);
        if (stored is not null)
        {
            try
            {
                return Load(stored, null, now);
            }
            catch (ArgumentException ex)
            {
                log("Certificat de la console inutilisable (" + ex.Message + ") : un nouveau certificat est créé. "
                    + "Les postes déjà installés devront être réinstallés avec la nouvelle empreinte.");
            }
        }
        else if (System.IO.File.Exists(layout.CertificateFile))
        {
            log("Certificat de la console illisible sur cette machine : un nouveau certificat est créé. "
                + "Les postes déjà installés devront être réinstallés avec la nouvelle empreinte.");
        }

        using X509Certificate2 created = CreateSelfSigned(ServerLayout.MachineNames().Concat(settings.Names).Append("localhost"), ServerLayout.MachineAddresses(), now);
        byte[] pkcs12 = Export(created);
        SecretProtector.Write(layout.CertificateFile, pkcs12);
        return Load(pkcs12, null, now);
    }

    /// <summary>Remplace le certificat de la console par un fichier .pfx (vérifié avant d'être enregistré).</summary>
    /// <exception cref="ArgumentException">Certificat inutilisable.</exception>
    public static string Import(ServerLayout layout, byte[] pkcs12, string? password)
    {
        ArgumentNullException.ThrowIfNull(layout);
        using X509Certificate2 certificate = Load(pkcs12, password, DateTimeOffset.UtcNow, exportable: true);
        SecretProtector.Write(layout.CertificateFile, Export(certificate));
        return Thumbprint(certificate);
    }
}
