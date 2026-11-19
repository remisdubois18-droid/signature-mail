using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace SigMgr.Server.DirectoryImport.ActiveDirectory;

/// <summary>
/// Mot de passe du compte de lecture de l'annuaire. Sous Windows : chiffré par DPAPI (portée du compte Windows qui
/// exécute la console — utilisateur en mode poste, compte du service en mode serveur), illisible sur une autre
/// machine ou par un autre compte. Ailleurs (tests, Linux) : fichier lisible par le seul propriétaire.
/// Le mot de passe n'est jamais renvoyé à la console, jamais journalisé, jamais écrit dans les réglages.
/// </summary>
public sealed class AdSecretStore
{
    private static readonly byte[] Entropy = "SignatureManager.LdapBindPassword.v1"u8.ToArray();
    private readonly string directory;
    private readonly bool machineScope;

    /// <param name="machineScope">Console partagée (service Windows) : DPAPI portée machine, comme les autres secrets du serveur.</param>
    public AdSecretStore(string directory, bool machineScope = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        this.directory = directory;
        this.machineScope = machineScope;
    }

    private string PathOnDisk => Path.Combine(directory, OperatingSystem.IsWindows() ? "ldap-bind.dpapi" : "ldap-bind.secret");

    public bool HasPassword => File.Exists(PathOnDisk);

    public void Save(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        Directory.CreateDirectory(directory);
        byte[] plain = Encoding.UTF8.GetBytes(password);
        try
        {
            byte[] content = OperatingSystem.IsWindows() ? ProtectWindows(plain) : plain;
            string temp = PathOnDisk + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }

                stream.Write(content);
            }

            File.Move(temp, PathOnDisk, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <returns>Le mot de passe, ou null s'il n'est pas enregistré ou plus lisible (autre machine, autre compte).</returns>
    public string? Load()
    {
        if (!File.Exists(PathOnDisk))
        {
            return null;
        }

        byte[] content = File.ReadAllBytes(PathOnDisk);
        try
        {
            byte[] plain = OperatingSystem.IsWindows() ? UnprotectWindows(content) : content;
            try
            {
                return Encoding.UTF8.GetString(plain);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public void Clear()
    {
        if (File.Exists(PathOnDisk))
        {
            File.Delete(PathOnDisk);
        }
    }

    [SupportedOSPlatform("windows")]
    private byte[] ProtectWindows(byte[] data) => ProtectedData.Protect(data, Entropy, machineScope ? DataProtectionScope.LocalMachine : DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private byte[] UnprotectWindows(byte[] data) => ProtectedData.Unprotect(data, Entropy, machineScope ? DataProtectionScope.LocalMachine : DataProtectionScope.CurrentUser);
}
