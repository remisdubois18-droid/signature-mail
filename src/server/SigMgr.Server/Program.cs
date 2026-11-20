using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.ServiceProcess;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SigMgr.Server.Security;
using SigMgr.Server.Workspace;

namespace SigMgr.Server;

/// <summary>
/// Point d'entrée.
/// <code>
/// SignatureManager.exe [--port 5080] [--workspace chemin] [--no-browser]
///     mode poste (démonstration) : console sur http://127.0.0.1:port, sans identifiant, navigateur ouvert.
/// SignatureManager.exe --installer-service [--port 5443] [--nom console.exemple.local]… [--certificat fichier.pfx [--mot-de-passe-certificat …]] [--nouveau-certificat] [--donnees dossier]
///     console partagée : installée comme service Windows (administrateur), HTTPS, comptes administrateur.
/// SignatureManager.exe --desinstaller-service [--supprimer-donnees]
/// SignatureManager.exe --importer-certificat fichier.pfx [--mot-de-passe-certificat …]
/// SignatureManager.exe --restaurer sauvegarde.zip
/// SignatureManager.exe --serveur [--port 5443] [--donnees dossier]     mode serveur dans une fenêtre (essai, tests)
/// </code>
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        ServerOptions options;
        try
        {
            options = ParseArguments(args);
        }
        catch (ArgumentException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 2;
        }

        switch (options.Command)
        {
            case ServerCommand.Help:
                Console.WriteLine(Usage);
                return 0;
            case ServerCommand.InstallService or ServerCommand.UninstallService or ServerCommand.ImportCertificate or ServerCommand.Restore:
                return RunCommand(options);
        }

        if (options.Mode == ConsoleMode.Serveur)
        {
            return await RunServerAsync(options).ConfigureAwait(false);
        }

        if (options.Port != 0 && !IsPortFree(options.Port))
        {
            options.Port = 0;
        }

        await using WebApplication app = ServerApp.Build(options);
        await app.StartAsync().ConfigureAwait(false);
        string url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

        // L'agent Outlook du même PC retrouve ainsi la console, même si le port 5080 était pris.
        try
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SignatureManager");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "console.url"), url);
            // …et vérifie, si la console a été réinstallée (nouvelle clé), que c'est bien celle de ce PC et de cet utilisateur.
            File.WriteAllBytes(SigMgr.Agent.AgentLayout.LocalConsoleIdentityPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(app.Services.GetRequiredService<WorkspaceStore>().AgentBootstrap(), WorkspaceStore.Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // facultatif : l'agent essaie alors l'adresse par défaut
        }

        Console.WriteLine("Signature Manager — mode poste (démonstration)");
        Console.WriteLine("Console : " + url);
        Console.WriteLine("Données : " + options.WorkspaceDirectory);
        Console.WriteLine("Fermez cette fenêtre pour arrêter.");
        if (options.OpenBrowser)
        {
            OpenBrowser(url);
        }

        await app.WaitForShutdownAsync().ConfigureAwait(false);
        return 0;
    }

    private const string Usage = """
        Signature Manager — console
          (sans option)               mode poste : démonstration sur ce PC, sans identifiant
          --installer-service         installe la console partagée comme service Windows (administrateur)
                [--port 5443] [--nom nom-dns]… [--certificat fichier.pfx] [--mot-de-passe-certificat …] [--nouveau-certificat] [--donnees dossier]
          --desinstaller-service      retire le service (données conservées ; --supprimer-donnees pour tout effacer)
          --importer-certificat F.pfx remplace le certificat HTTPS de la console
          --restaurer F.zip           restaure une sauvegarde (le service est arrêté puis relancé)
          --serveur                   mode serveur dans cette fenêtre (essai)
        """;

    private static int RunCommand(ServerOptions options)
    {
        if (!OperatingSystem.IsWindows())
        {
            if (options.Command == ServerCommand.Restore)
            {
                // Hors Windows (essais) : restauration simple, console arrêtée.
                var layout = new ServerLayout(options.ServerRoot ?? ServerLayout.DefaultRoot());
                string? previous = BackupManager.Restore(options.RestoreArchive!, layout.DataDirectory);
                Console.WriteLine("Sauvegarde restaurée dans " + layout.DataDirectory + (previous is null ? "." : " ; anciennes données : " + previous));
                return 0;
            }

            Console.Error.WriteLine("Cette commande concerne le service Windows : elle n'est disponible que sous Windows.");
            return 2;
        }

        return options.Command switch
        {
            ServerCommand.InstallService => WindowsServiceInstaller.Install(options, Console.WriteLine),
            ServerCommand.UninstallService => WindowsServiceInstaller.Uninstall(options, Console.WriteLine),
            ServerCommand.ImportCertificate => WindowsServiceInstaller.ImportCertificate(options, Console.WriteLine),
            _ => WindowsServiceInstaller.Restore(options, Console.WriteLine),
        };
    }

    private static async Task<int> RunServerAsync(ServerOptions options)
    {
        if (options.AsService)
        {
            if (!OperatingSystem.IsWindows())
            {
                Console.Error.WriteLine("--service : réservé au gestionnaire de services Windows.");
                return 2;
            }

            RunAsWindowsService(options);
            return 0;
        }

        ServerContext server = ServerApp.PrepareServer(options, Console.WriteLine);
        options.Server = server;
        await using WebApplication app = ServerApp.Build(options);
        await app.StartAsync().ConfigureAwait(false);
        WorkspaceStore store = app.Services.GetRequiredService<WorkspaceStore>();
        Console.WriteLine("Signature Manager — console partagée (mode serveur)");
        Console.WriteLine("Console : " + server.SuggestedConsoleUrl());
        Console.WriteLine("Empreinte du certificat (SHA-256) : " + server.Thumbprint);
        Console.WriteLine("Données : " + server.Layout.Root);
        if (server.SetupCode(store) is { } code)
        {
            Console.WriteLine("Code du premier compte administrateur : " + code);
        }

        Console.WriteLine("Fermez cette fenêtre (ou Ctrl+C) pour arrêter.");
        await app.WaitForShutdownAsync().ConfigureAwait(false);
        return 0;
    }

    [SupportedOSPlatform("windows")]
    private static void RunAsWindowsService(ServerOptions options)
    {
        // Le service démarre dans C:\Windows\System32 : le dossier de travail devient celui du programme.
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        using var service = new ConsoleWindowsService(options);
        ServiceBase.Run(service);
    }

    internal static ServerOptions ParseArguments(string[] args)
    {
        var options = new ServerOptions();
        string Value(ref int i, string name) =>
            i + 1 < args.Length ? args[++i] : throw new ArgumentException("Valeur manquante pour " + name + ".");

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--port" when i + 1 < args.Length:
                    options.Port = int.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out int port) && port is >= 0 and <= 65535
                        ? port
                        : throw new ArgumentException("Port invalide : " + args[i]);
                    options.PortGiven = true;
                    break;
                case "--workspace" when i + 1 < args.Length:
                    options.WorkspaceDirectory = args[++i];
                    break;
                case "--no-browser":
                    options.OpenBrowser = false;
                    break;
                case "--serveur":
                    options.Mode = ConsoleMode.Serveur;
                    break;
                case "--service":
                    options.Mode = ConsoleMode.Serveur;
                    options.AsService = true;
                    break;
                case "--donnees":
                    options.ServerRoot = Path.GetFullPath(Value(ref i, "--donnees"));
                    break;
                case "--nom":
                    string name = Value(ref i, "--nom");
                    options.Names.Add(ServerLayout.IsValidHostName(name) ? name : throw new ArgumentException("Nom de serveur invalide : " + name));
                    break;
                case "--installer-service":
                    options.Command = ServerCommand.InstallService;
                    break;
                case "--desinstaller-service":
                    options.Command = ServerCommand.UninstallService;
                    break;
                case "--supprimer-donnees":
                    options.DeleteData = true;
                    break;
                case "--certificat":
                    options.CertificateFile = Value(ref i, "--certificat");
                    break;
                case "--mot-de-passe-certificat":
                    options.CertificatePassword = Value(ref i, "--mot-de-passe-certificat");
                    break;
                case "--nouveau-certificat":
                    options.NewCertificate = true;
                    break;
                case "--importer-certificat":
                    options.Command = ServerCommand.ImportCertificate;
                    options.CertificateFile = Value(ref i, "--importer-certificat");
                    break;
                case "--restaurer":
                    options.Command = ServerCommand.Restore;
                    options.RestoreArchive = Path.GetFullPath(Value(ref i, "--restaurer"));
                    break;
                case "--aide" or "--help" or "/?":
                    options.Command = ServerCommand.Help;
                    break;
                default:
                    throw new ArgumentException("Argument inconnu : " + args[i] + ". Aide : SignatureManager --aide");
            }
        }

        if (options.Mode == ConsoleMode.Serveur && !options.PortGiven)
        {
            options.Port = ServerSettings.DefaultPort;
        }

        return options;
    }

    private static bool IsPortFree(int port)
    {
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static void OpenBrowser(string url)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            }
            else if (OperatingSystem.IsLinux())
            {
                Process.Start("xdg-open", url)?.Dispose();
            }
            else if (OperatingSystem.IsMacOS())
            {
                Process.Start("open", url)?.Dispose();
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Console.WriteLine("Ouvrez manuellement : " + url);
        }
    }
}
