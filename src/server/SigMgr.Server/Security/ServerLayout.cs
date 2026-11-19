using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SigMgr.Server.Security;

/// <summary>Réglages du mode serveur, dans <c>serveur.json</c> (écrit à l'installation du service).</summary>
public sealed class ServerSettings
{
    public const int DefaultPort = 5443;

    /// <summary>Port HTTPS d'écoute (tous les réseaux de la machine).</summary>
    public int Port { get; set; } = DefaultPort;

    /// <summary>Noms supplémentaires par lesquels la console est jointe (alias DNS) : acceptés dans l'en-tête Host et ajoutés au certificat créé.</summary>
    public List<string> Names { get; set; } = [];

    /// <summary>Nombre de sauvegardes automatiques quotidiennes conservées.</summary>
    public int BackupsKept { get; set; } = 14;
}

/// <summary>
/// Emplacements du mode serveur. Racine par défaut : <c>%ProgramData%\SignatureManager</c>.
/// <code>
/// serveur.json                 réglages (port, noms)
/// donnees\                     espace de travail (modèles, règles, annuaire, publications, comptes, postes)
/// certificat\console.pfx.protege   certificat HTTPS et sa clé privée (DPAPI machine)
/// sauvegardes\                 sauvegardes automatiques quotidiennes et manuelles
/// code-premier-compte.txt      code demandé pour créer le premier administrateur (supprimé ensuite)
/// </code>
/// </summary>
public sealed partial class ServerLayout
{
    public const string ServiceName = "SignatureManager";

    public ServerLayout(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
    }

    public string Root { get; }

    public static string DefaultRoot() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SignatureManager");

    public string SettingsFile => Path.Combine(Root, "serveur.json");

    public string DataDirectory => Path.Combine(Root, "donnees");

    public string CertificateFile => Path.Combine(Root, "certificat", "console.pfx.protege");

    public string BackupDirectory => Path.Combine(Root, "sauvegardes");

    public string SetupCodeFile => Path.Combine(Root, "code-premier-compte.txt");

    public ServerSettings LoadSettings()
    {
        if (!File.Exists(SettingsFile))
        {
            return new ServerSettings();
        }

        try
        {
            ServerSettings settings = JsonSerializer.Deserialize<ServerSettings>(File.ReadAllText(SettingsFile), Workspace.WorkspaceStore.Json) ?? new ServerSettings();
            settings.Names = [.. settings.Names.Where(IsValidHostName).Distinct(StringComparer.OrdinalIgnoreCase)];
            settings.BackupsKept = Math.Clamp(settings.BackupsKept, 1, 365);
            return settings;
        }
        catch (JsonException)
        {
            return new ServerSettings();
        }
    }

    public void SaveSettings(ServerSettings settings)
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(SettingsFile + ".tmp", JsonSerializer.Serialize(settings, Workspace.WorkspaceStore.Json));
        File.Move(SettingsFile + ".tmp", SettingsFile, overwrite: true);
    }

    [GeneratedRegex(@"^(?=.{1,253}$)[A-Za-z0-9](?:[A-Za-z0-9-]{0,62})(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,62}))*$", RegexOptions.CultureInvariant)]
    private static partial Regex HostNamePattern();

    /// <summary>Nom DNS ou adresse IP acceptable comme nom de la console.</summary>
    public static bool IsValidHostName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && (HostNamePattern().IsMatch(name) || IPAddress.TryParse(name.Trim('[', ']'), out _));

    /// <summary>Nom de la machine, nom complet (FQDN) si le DNS le connaît.</summary>
    public static IReadOnlyList<string> MachineNames()
    {
        var names = new List<string> { Environment.MachineName };
        try
        {
            string fqdn = Dns.GetHostEntry(Environment.MachineName).HostName;
            if (IsValidHostName(fqdn))
            {
                names.Add(fqdn);
            }
        }
        catch (SocketException)
        {
            // DNS indisponible : nom court seulement
        }

        try
        {
            string domain = IPGlobalProperties.GetIPGlobalProperties().DomainName;
            if (!string.IsNullOrEmpty(domain) && IsValidHostName(Environment.MachineName + "." + domain))
            {
                names.Add(Environment.MachineName + "." + domain);
            }
        }
        catch (NetworkInformationException)
        {
            // pas de domaine
        }

        return [.. names.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Adresses IP de la machine (hors adresses de liaison locale IPv6).</summary>
    public static IReadOnlyList<IPAddress> MachineAddresses()
    {
        var addresses = new List<IPAddress> { IPAddress.Loopback, IPAddress.IPv6Loopback };
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up))
            {
                addresses.AddRange(nic.GetIPProperties().UnicastAddresses.Select(u => u.Address).Where(a => !a.IsIPv6LinkLocal));
            }
        }
        catch (NetworkInformationException)
        {
            // adresses de bouclage seulement
        }

        return [.. addresses.Distinct()];
    }
}
