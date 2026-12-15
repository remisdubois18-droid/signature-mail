using System;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;

namespace SigMgr.Agent;

/// <summary>
/// Identifiants du poste auprès d'une console partagée (mode serveur) : clé d'enrôlement (jusqu'au premier contact),
/// puis secret propre au poste reçu de la console. Chiffrés par DPAPI (portée utilisateur) sous Windows ; ailleurs (tests),
/// fichier lisible par le seul propriétaire. Absents en mode poste : l'agent fonctionne alors sans identifiant.
/// </summary>
public sealed class AgentCredentials
{
    private const string FileName = "identifiants.protege";
    private static readonly byte[] Entropy = "SignatureManager.Agent.Identifiants.v1"u8.ToArray();

    /// <summary>Clé d'enrôlement donnée à l'installation ; effacée dès que le poste a reçu son secret.</summary>
    public string? EnrollmentKey { get; set; }

    /// <summary>Secret du poste (reçu à l'enrôlement), présenté à chaque échange avec la console.</summary>
    public string? Secret { get; set; }

    public bool IsEmpty => string.IsNullOrEmpty(EnrollmentKey) && string.IsNullOrEmpty(Secret);

    public static AgentCredentials Load(string stateDirectory)
    {
        string path = Path.Combine(stateDirectory, FileName);
        if (!File.Exists(path))
        {
            return new AgentCredentials();
        }

        try
        {
            byte[] content = File.ReadAllBytes(path);
            byte[] clear = OperatingSystem.IsWindows() ? Unprotect(content) : content;
            return JsonSerializer.Deserialize<AgentCredentials>(clear, HttpAgentServer.Json) ?? new AgentCredentials();
        }
        catch (Exception ex) when (ex is JsonException or CryptographicException or IOException)
        {
            return new AgentCredentials();
        }
    }

    public void Save(string stateDirectory)
    {
        Directory.CreateDirectory(stateDirectory);
        string path = Path.Combine(stateDirectory, FileName);
        if (IsEmpty)
        {
            File.Delete(path);
            return;
        }

        byte[] clear = JsonSerializer.SerializeToUtf8Bytes(this, HttpAgentServer.Json);
        byte[] content = OperatingSystem.IsWindows() ? Protect(clear) : clear;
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

    /// <summary>
    /// Identifiant du poste, enregistré dès maintenant dans l'état de l'agent : l'enrôlement et les cycles suivants
    /// utilisent ainsi le même identifiant.
    /// </summary>
    public static string EnsureAgentId(string stateDirectory)
    {
        if (!File.Exists(Path.Combine(stateDirectory, "state.json")))
        {
            AgentState.Load(stateDirectory).Save(stateDirectory);
        }

        return AgentState.Load(stateDirectory).AgentId;
    }

    /// <summary>Nouvel identifiant de poste (le reste de l'état est gardé) : nouvel enregistrement auprès de la console.</summary>
    public static string RenewAgentId(string stateDirectory)
    {
        AgentState state = AgentState.Load(stateDirectory);
        state.AgentId = Guid.NewGuid().ToString("N");
        state.Save(stateDirectory);
        return state.AgentId;
    }

    /// <summary>Empreinte SHA-256 normalisée (64 caractères hexadécimaux majuscules), ou <c>null</c> si le texte n'en est pas une.</summary>
    public static string? NormalizePin(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string hex = new string(value.Where(c => c is not (':' or ' ' or '-')).ToArray()).ToUpperInvariant();
        return hex.Length == 64 && hex.All(Uri.IsHexDigit) ? hex : null;
    }

    [SupportedOSPlatform("windows")]
    private static byte[] Protect(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private static byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);
}
