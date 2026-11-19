using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace SigMgr.Server.Security;

/// <summary>
/// Secrets du mode serveur sur disque (certificat de la console, clé d'enrôlement des postes).
/// Sous Windows : chiffrés par DPAPI, portée <b>machine</b> (le service et les administrateurs de la machine peuvent les lire,
/// le fichier copié sur une autre machine est inexploitable), dans un dossier dont les droits sont restreints à l'installation.
/// Ailleurs (tests Linux) : fichier lisible par le seul propriétaire.
/// </summary>
public static class SecretProtector
{
    private static readonly byte[] Entropy = "SignatureManager.Serveur.v1"u8.ToArray();

    public static void Write(string path, byte[] secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        string? folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        byte[] content = OperatingSystem.IsWindows() ? ProtectWindows(secret) : secret;
        string temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            stream.Write(content);
        }

        File.Move(temp, path, overwrite: true);
    }

    /// <summary><c>null</c> si le fichier est absent ou illisible (copié depuis une autre machine, par exemple).</summary>
    public static byte[]? Read(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        byte[] content = File.ReadAllBytes(path);
        if (!OperatingSystem.IsWindows())
        {
            return content;
        }

        try
        {
            return UnprotectWindows(content);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static byte[] ProtectWindows(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.LocalMachine);

    [SupportedOSPlatform("windows")]
    private static byte[] UnprotectWindows(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.LocalMachine);
}
