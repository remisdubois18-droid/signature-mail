using System;
using System.IO;
using System.Text.Json;

namespace SigMgr.Agent;

/// <summary>Réglages de l'agent installé : adresse de la console et empreinte de son certificat (fournies à l'installation).</summary>
public sealed class AgentConfig
{
    private const string FileName = "config.json";

    /// <summary>Adresse de la console, ex. <c>http://127.0.0.1:5080</c> ou <c>https://console.exemple.local:5443</c>.</summary>
    public string? Console { get; set; }

    /// <summary>
    /// Empreinte SHA-256 du certificat de la console partagée (<c>--empreinte</c>) : certificat auto-signé accepté s'il correspond.
    /// Absente en mode poste.
    /// </summary>
    public string? CertificatePin { get; set; }

    public static AgentConfig Load(string stateDirectory)
    {
        string path = Path.Combine(stateDirectory, FileName);
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<AgentConfig>(File.ReadAllBytes(path), HttpAgentServer.Json) ?? new AgentConfig() : new AgentConfig();
        }
        catch (JsonException)
        {
            return new AgentConfig();
        }
    }

    public void Save(string stateDirectory)
    {
        Directory.CreateDirectory(stateDirectory);
        string path = Path.Combine(stateDirectory, FileName);
        File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(this, HttpAgentServer.Json));
        File.Move(path + ".tmp", path, overwrite: true);
    }
}

/// <summary>Emplacements et commandes de l'agent installé (par utilisateur, sans droits d'administrateur).</summary>
public static class AgentLayout
{
    public const string ExecutableName = "SignatureManagerAgent.exe";

    /// <summary>Nom de la valeur de démarrage automatique (clé « Run » de l'utilisateur) et de la tâche planifiée de relance.</summary>
    public const string AutoStartName = "SignatureManagerAgent";

    /// <summary>Argument du mode sans fenêtre (démarrage automatique).</summary>
    public const string BackgroundArgument = "--arriere-plan";

    public const string DefaultConsole = "http://127.0.0.1:5080";

    public static string InstallDirectory(string localAppData) => Path.Combine(localAppData, "Programs", "SignatureManager");

    public static string StateDirectory(string localAppData) => Path.Combine(localAppData, "SignatureManager", "agent");

    /// <summary>Commande lancée à l'ouverture de session et par la tâche de relance.</summary>
    public static string AutoStartCommand(string executable) => "\"" + executable + "\" " + BackgroundArgument;

    /// <summary>
    /// Adresse de la console : celle donnée à l'installation, sinon celle notée par la console de ce PC au démarrage
    /// (mode poste), sinon l'adresse par défaut.
    /// </summary>
    public static Uri ResolveConsole(string stateDirectory, string localAppData)
    {
        if (TryConsole(AgentConfig.Load(stateDirectory).Console, allowRemote: true) is { } configured)
        {
            return configured;
        }

        try
        {
            string noted = Path.Combine(localAppData, "SignatureManager", "console.url");
            if (File.Exists(noted) && TryConsole(File.ReadAllText(noted).Trim(), allowRemote: false) is { } local)
            {
                return local;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // adresse par défaut
        }

        return new Uri(DefaultConsole);
    }

    /// <summary>
    /// Identité (installation et clé publique) notée par la console en mode poste dans le profil de l'utilisateur, à côté de
    /// son adresse : seuls cet utilisateur et ses programmes peuvent l'écrire.
    /// </summary>
    public static string LocalConsoleIdentityPath(string localAppData) => Path.Combine(localAppData, "SignatureManager", "console-identite.json");

    /// <summary>
    /// Vrai quand <paramref name="bootstrap"/> est celle de la console de ce PC lancée par cet utilisateur (identité notée
    /// dans son profil) : l'agent peut alors reconnaître une console réinstallée. Une console d'un autre utilisateur du même
    /// PC, ou d'un autre PC, ne peut pas écrire ce fichier.
    /// </summary>
    public static bool IsLocalConsole(AgentBootstrap bootstrap, string localAppData)
    {
        ArgumentNullException.ThrowIfNull(bootstrap);
        try
        {
            string path = LocalConsoleIdentityPath(localAppData);
            if (!File.Exists(path))
            {
                return false;
            }

            AgentBootstrap? noted = System.Text.Json.JsonSerializer.Deserialize<AgentBootstrap>(File.ReadAllBytes(path), HttpAgentServer.Json);
            return noted is not null && string.Equals(noted.InstallationId, bootstrap.InstallationId, StringComparison.Ordinal)
                && noted.PublicKey == bootstrap.PublicKey;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return false;
        }
    }

    /// <summary>Adresse de console acceptée : http(s) absolue ; locale uniquement pour l'adresse notée par la console du PC.</summary>
    public static Uri? TryConsole(string? value, bool allowRemote) =>
        Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
        && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment) && string.IsNullOrEmpty(uri.UserInfo)
        && (allowRemote || uri.IsLoopback)
            ? uri
            : null;
}
