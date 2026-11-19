using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using SigMgr.Signature.Core.Packaging;

namespace SigMgr.Server.Workspace;

/// <summary>
/// Clé privée de publication (ECDSA P-256). Sous Windows, elle est chiffrée par DPAPI (portée utilisateur) :
/// le fichier est inexploitable sur une autre session ou une autre machine. Ailleurs (tests, Linux),
/// elle est stockée avec des droits restreints au propriétaire — acceptable en démonstration uniquement ;
/// le mode serveur utilisera un magasin de clés (ADR-006).
/// </summary>
internal sealed class KeyStore
{
    private static readonly byte[] Entropy = "SignatureManager.PublicationKey.v1"u8.ToArray();
    private readonly string directory;
    private readonly bool machineScope;

    /// <param name="machineScope">Mode serveur : portée machine (le service n'a pas de session utilisateur stable).</param>
    public KeyStore(string directory, bool machineScope = false)
    {
        this.directory = directory;
        this.machineScope = machineScope;
        Directory.CreateDirectory(directory);
    }

    private string KeyPath => Path.Combine(directory, OperatingSystem.IsWindows() ? "publication-key.dpapi" : "publication-key.pkcs8");

    private string PublicKeyPath => Path.Combine(directory, "publication-key.public.json");

    public ECDsa LoadOrCreate(out string keyId)
    {
        ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        try
        {
            if (File.Exists(KeyPath))
            {
                key.ImportPkcs8PrivateKey(Unprotect(File.ReadAllBytes(KeyPath)), out _);
            }
            else
            {
                WriteProtected(Protect(key.ExportPkcs8PrivateKey()));
            }

            keyId = KeyIdOf(key);
            File.WriteAllText(PublicKeyPath, PublicKeyJson(key, keyId));
            return key;
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    public TrustedKey PublicKey()
    {
        using ECDsa key = LoadOrCreate(out string keyId);
        return PackageWriter.ExportTrustedKey(key, keyId);
    }

    private static string KeyIdOf(ECDsa key)
    {
        byte[] digest = SHA256.HashData(key.ExportSubjectPublicKeyInfo());
        return "k-" + Convert.ToHexStringLower(digest, 0, 6);
    }

    /// <summary>Clé publique au format lu par la passerelle (<c>--trusted-key</c>).</summary>
    public string PublicKeyFileContent()
    {
        using ECDsa key = LoadOrCreate(out string keyId);
        return PublicKeyJson(key, keyId);
    }

    private static string PublicKeyJson(ECDsa key, string keyId)
    {
        ECParameters p = key.ExportParameters(false);
        return "{\n  \"keyId\": \"" + keyId + "\",\n  \"curve\": \"P-256\",\n  \"x\": \"" + Convert.ToBase64String(p.Q.X!)
            + "\",\n  \"y\": \"" + Convert.ToBase64String(p.Q.Y!) + "\"\n}\n";
    }

    private byte[] Protect(byte[] data) => OperatingSystem.IsWindows() ? ProtectWindows(data, Scope) : data;

    private byte[] Unprotect(byte[] data) => OperatingSystem.IsWindows() ? UnprotectWindows(data, Scope) : data;

    [SupportedOSPlatform("windows")]
    private DataProtectionScope Scope => machineScope ? DataProtectionScope.LocalMachine : DataProtectionScope.CurrentUser;

    [SupportedOSPlatform("windows")]
    private static byte[] ProtectWindows(byte[] data, DataProtectionScope scope) => ProtectedData.Protect(data, Entropy, scope);

    [SupportedOSPlatform("windows")]
    private static byte[] UnprotectWindows(byte[] data, DataProtectionScope scope) => ProtectedData.Unprotect(data, Entropy, scope);

    private void WriteProtected(byte[] content)
    {
        string temp = KeyPath + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            stream.Write(content);
        }

        File.Move(temp, KeyPath, overwrite: false);
    }
}
