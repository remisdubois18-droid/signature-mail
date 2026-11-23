using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SigMgr.Agent;
using SigMgr.Server.Poste;
using SigMgr.Server.Security;
using SigMgr.Server.Workspace;
using SigMgr.Windows;

namespace SigMgr.Server;

/// <summary>
/// Point d'entrée.
/// <code>
/// SignatureManager.exe [--port 5080] [--workspace chemin] [--no-browser]
///     mode poste (démonstration) : console sur http://127.0.0.1:port, sans identifiant, navigateur ouvert.
/// SignatureManager.exe --installer-poste     console de ce PC comme une application : copie dans %LOCALAPPDATA%\SignatureManager\console,
///                                            démarrage sans fenêtre à l'ouverture de session, « Signature Manager (console) » dans le menu Démarrer
/// SignatureManager.exe --ouvrir              ouvre la console de ce PC dans le navigateur (la démarre d'abord en arrière-plan si besoin)
/// SignatureManager.exe --arriere-plan        console de ce PC sans fenêtre ni navigateur (démarrage automatique) ; une seule à la fois
/// SignatureManager.exe --desinstaller-poste  retire le démarrage automatique et le raccourci, arrête la console en arrière-plan (données conservées)
/// SignatureManager.exe --installer-service [--port 5443] [--nom console.exemple.local]… [--certificat fichier.pfx [--mot-de-passe-certificat …]] [--nouveau-certificat] [--donnees dossier]
///     console partagée : installée comme service Windows (administrateur), HTTPS, comptes administrateur.
/// SignatureManager.exe --desinstaller-service [--supprimer-donnees]
/// SignatureManager.exe --importer-certificat fichier.pfx [--mot-de-passe-certificat …]
/// SignatureManager.exe --restaurer sauvegarde.zip
/// SignatureManager.exe --serveur [--port 5443] [--donnees dossier]     mode serveur dans une fenêtre (essai, tests)
/// </code>
/// Sous Windows, le programme n'a pas de fenêtre à lui (comme l'agent) : une fenêtre de messages s'ouvre quand on le lance
/// à la main (double-clic), les messages vont dans la fenêtre d'un fichier .cmd ou d'une invite de commandes ; le démarrage
/// automatique, le menu Démarrer et le service Windows n'en ouvrent aucune.
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (OperatingSystem.IsWindows())
        {
            // Démarrage automatique, menu Démarrer, service : aucune fenêtre. Double-clic : la console s'ouvre comme une
            // application (démarrée en arrière-plan, affichée dans le navigateur) — plus de fenêtre noire qu'on fermerait
            // par erreur. --fenetre : l'ancienne fenêtre de messages (diagnostic).
            switch (LocalConsoleLayout.DecideLaunch(args, SilentArguments, ConsoleWindow.HasParentConsole))
            {
                case LaunchKind.Background:
                    ConsoleWindow.Hide();
                    break;
                case LaunchKind.Application:
                    ConsoleWindow.Hide();
                    args = [LocalConsoleLayout.OpenArgument];
                    break;
                default:
                    ConsoleWindow.Show();
                    break;
            }
        }

        ServerOptions options;
        try
        {
            options = ParseArguments(args);
        }
        catch (ArgumentException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            PauseIfWindow();
            return 2;
        }

        switch (options.Command)
        {
            case ServerCommand.Help:
                Console.WriteLine(Usage);
                PauseIfWindow();
                return 0;
            case ServerCommand.InstallService or ServerCommand.UninstallService or ServerCommand.ImportCertificate or ServerCommand.Restore:
                return RunCommand(options);
            case ServerCommand.InstallPoste or ServerCommand.UninstallPoste or ServerCommand.OpenPoste:
                return await RunPosteCommandAsync(options).ConfigureAwait(false);
        }

        if (options.Mode == ConsoleMode.Serveur)
        {
            return await RunServerAsync(options).ConfigureAwait(false);
        }

        if (!options.Background)
        {
            return await RunPosteAsync(options).ConfigureAwait(false);
        }

        try
        {
            return await RunPosteAsync(options).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Sans fenêtre : jamais de message d'erreur de Windows à l'ouverture de session ; le détail va dans console.log.
            PosteLog.Write("Arrêt sur erreur : " + ex);
            return 1;
        }
    }

    /// <summary>Lancements sans fenêtre de messages : arrière-plan, menu Démarrer (<c>--ouvrir</c>), service Windows.</summary>
    internal static bool RunsWithoutWindow(string[] args) =>
        args.Any(a => SilentArguments.Contains(a));

    internal static readonly string[] SilentArguments = [LocalConsoleLayout.BackgroundArgument, LocalConsoleLayout.OpenArgument, "--service"];

    /// <summary>
    /// Mode poste : console sur 127.0.0.1, dans une fenêtre (double-clic) ou sans fenêtre (<c>--arriere-plan</c>). Une seule
    /// console par dossier de données dans la session Windows : si elle tourne déjà, on l'ouvre au lieu d'en lancer une autre.
    /// </summary>
    private static async Task<int> RunPosteAsync(ServerOptions options)
    {
        using EventWaitHandle? instance = OperatingSystem.IsWindows() ? LocalConsole.TryClaim(options.WorkspaceDirectory) : null;
        if (OperatingSystem.IsWindows())
        {
            // Pas de place (une console de ces données tourne dans la session), ou une version précédente répond déjà.
            bool start = await LocalConsole.ShouldStartAsync(instance is not null,
                () => LocalConsole.FindRunningAsync(options.WorkspaceDirectory, options.Port)).ConfigureAwait(false);
            if (!start)
            {
                return options.Background ? AlreadyRunningInBackground() : await ShowRunningConsoleAsync(options).ConfigureAwait(false);
            }
        }

        if (options.Port != 0 && !IsPortFree(options.Port))
        {
            options.Port = 0;
        }

        WebApplication app;
        try
        {
            app = ServerApp.Build(options);
            await app.StartAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (options.Background && ex is not OutOfMemoryException)
        {
            PosteLog.Write("Démarrage impossible : " + ex);
            return 1;
        }

        await using (app.ConfigureAwait(false))
        {
            string url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            NoteLocalConsole(app, url);
            if (options.Background)
            {
                PosteLog.Write("Console démarrée en arrière-plan : " + url + " (données : " + options.WorkspaceDirectory + ").");
                await WaitInBackgroundAsync(app, options).ConfigureAwait(false);
                PosteLog.Write("Console arrêtée.");
                return 0;
            }

            Console.WriteLine("Signature Manager — mode poste (démonstration)");
            Console.WriteLine("Console : " + url);
            Console.WriteLine("Données : " + options.WorkspaceDirectory);
            Console.WriteLine("Fermer cette fenêtre arrête la console. Pour qu'elle tourne en arrière-plan, sans fenêtre : double-cliquez sur SignatureManager.exe (sans option) ou sur « Installer la console sur ce PC ».");
            if (OperatingSystem.IsWindows() && ConsoleWindow.Created && !PosteInstaller.IsInstalled())
            {
                Console.WriteLine("Pour l'ouvrir comme une application (menu Démarrer, sans fenêtre noire) : double-cliquez sur « Installer la console sur ce PC ».");
            }

            if (options.OpenBrowser)
            {
                OpenBrowser(url);
            }

            await app.WaitForShutdownAsync().ConfigureAwait(false);
            return 0;
        }
    }

    /// <summary>L'agent Outlook du même PC retrouve ainsi la console, même si le port 5080 était pris.</summary>
    private static void NoteLocalConsole(WebApplication app, string url)
    {
        try
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            Directory.CreateDirectory(LocalConsoleLayout.Root(localAppData));
            File.WriteAllText(LocalConsoleLayout.NotedUrlPath(localAppData), url);
            // …et vérifie, si la console a été réinstallée (nouvelle clé), que c'est bien celle de ce PC et de cet utilisateur.
            File.WriteAllBytes(AgentLayout.LocalConsoleIdentityPath(localAppData),
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(app.Services.GetRequiredService<WorkspaceStore>().AgentBootstrap(), WorkspaceStore.Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // facultatif : l'agent essaie alors l'adresse par défaut
        }
    }

    /// <summary>Console sans fenêtre : tourne jusqu'à la fin de la session, ou jusqu'au signal d'arrêt (réinstallation, retrait).</summary>
    private static async Task WaitInBackgroundAsync(WebApplication app, ServerOptions options)
    {
        if (!OperatingSystem.IsWindows())
        {
            await app.WaitForShutdownAsync().ConfigureAwait(false);
            return;
        }

        using EventWaitHandle stop = LocalConsole.BackgroundStopSignal(options.WorkspaceDirectory);
        IHostApplicationLifetime lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
        RegisteredWaitHandle registration = ThreadPool.RegisterWaitForSingleObject(stop, (_, _) =>
        {
            PosteLog.Write("Arrêt demandé (réinstallation ou retrait de la console).");
            lifetime.StopApplication();
        }, null, Timeout.Infinite, executeOnlyOnce: true);
        try
        {
            await app.WaitForShutdownAsync().ConfigureAwait(false);
        }
        finally
        {
            registration.Unregister(null);
        }
    }

    private static int AlreadyRunningInBackground()
    {
        PosteLog.Write("Console déjà en marche sur ce PC : rien à démarrer.");
        return 0;
    }

    /// <summary>Double-clic alors que la console tourne déjà (en arrière-plan, ou dans une autre fenêtre) : on l'affiche au lieu d'en lancer une deuxième.</summary>
    private static async Task<int> ShowRunningConsoleAsync(ServerOptions options)
    {
        Console.WriteLine("La console Signature Manager est déjà en marche sur ce PC.");
        Uri? url = await LocalConsole.WaitAsync(
            cancellation => LocalConsole.FindRunningAsync(options.WorkspaceDirectory, options.Port, cancellation),
            () => false, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
        if (url is null)
        {
            Console.WriteLine("Elle ne répond pas pour l'instant : réessayez dans une minute.");
            PauseIfWindow();
            return 3;
        }

        Console.WriteLine("Console : " + url.AbsoluteUri);
        if (options.OpenBrowser)
        {
            Console.WriteLine("Elle s'affiche dans votre navigateur. Cette fenêtre se ferme toute seule dans 10 secondes.");
            OpenBrowser(url.AbsoluteUri);
        }

        if (OperatingSystem.IsWindows() && ConsoleWindow.Created)
        {
            await Task.Delay(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        }

        return 0;
    }

    /// <summary>Console de ce PC installée comme une application : installation, retrait, ouverture depuis le menu Démarrer.</summary>
    private static async Task<int> RunPosteCommandAsync(ServerOptions options)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("Cette commande installe la console sur un PC Windows : elle n'est disponible que sous Windows.");
            return 2;
        }

        int result;
        try
        {
            result = options.Command switch
            {
                ServerCommand.InstallPoste => await PosteInstaller.InstallAsync(options, Console.WriteLine).ConfigureAwait(false),
                ServerCommand.UninstallPoste => PosteInstaller.Uninstall(options, Console.WriteLine),
                _ => await PosteInstaller.OpenAsync(options).ConfigureAwait(false),
            };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Les commandes de ce PC ne doivent jamais se fermer sans un mot : message simple, détail dans le journal.
            PosteLog.Write("Erreur (" + options.Command + ") : " + ex);
            if (options.Command == ServerCommand.OpenPoste)
            {
                MessageWindow.Warning("La console Signature Manager n'a pas pu s'ouvrir. Réessayez dans un moment.", PosteInstaller.Caption);
            }
            else
            {
                Console.WriteLine("Erreur : " + ex.Message);
            }

            result = 1;
        }

        if (options.Command != ServerCommand.OpenPoste)
        {
            PauseIfWindow();
        }

        return result;
    }

    /// <summary>Laisse lire le message avant que la fenêtre ouverte pour ce lancement (double-clic) ne se ferme.</summary>
    private static void PauseIfWindow()
    {
        if (OperatingSystem.IsWindows())
        {
            ConsoleWindow.PauseIfCreated();
        }
    }

    private const string Usage = """
        Signature Manager — console
          (sans option)               mode poste : démonstration sur ce PC, sans identifiant
          --installer-poste           installe la console sur ce PC pour l'utilisateur : menu Démarrer, démarrage sans fenêtre
          --ouvrir                    ouvre la console de ce PC dans le navigateur (la démarre si besoin)
          --arriere-plan              console de ce PC sans fenêtre ni navigateur (démarrage automatique)
          --desinstaller-poste        retire la console de ce PC (données conservées)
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
                case LocalConsoleLayout.WindowArgument:
                    break; // fenêtre de messages demandée (voir Main)
                case "--no-browser":
                    options.OpenBrowser = false;
                    break;
                case LocalConsoleLayout.BackgroundArgument:
                    options.Background = true;
                    options.OpenBrowser = false;
                    break;
                case LocalConsoleLayout.OpenArgument:
                    options.Command = ServerCommand.OpenPoste;
                    break;
                case "--installer-poste":
                    options.Command = ServerCommand.InstallPoste;
                    break;
                case "--desinstaller-poste":
                    options.Command = ServerCommand.UninstallPoste;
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

        if (options.Mode == ConsoleMode.Serveur && (options.Background || options.Command is ServerCommand.InstallPoste or ServerCommand.UninstallPoste or ServerCommand.OpenPoste))
        {
            throw new ArgumentException("--arriere-plan, --ouvrir, --installer-poste et --desinstaller-poste concernent la console de ce PC (mode poste), pas la console partagée (--serveur).");
        }

        if (options.Mode == ConsoleMode.Serveur && !options.PortGiven)
        {
            options.Port = ServerSettings.DefaultPort;
        }

        return options;
    }

    private static bool IsPortFree(int port) => LocalConsole.IsPortFree(port);

    /// <summary>Ouvre l'adresse dans le navigateur par défaut ; faux si c'est impossible (l'adresse est alors affichée).</summary>
    internal static bool OpenBrowser(string url)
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

            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Console.WriteLine("Ouvrez manuellement : " + url);
            return false;
        }
    }
}
