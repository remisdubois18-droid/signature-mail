using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.ServiceProcess;
using System.Threading;
using Microsoft.AspNetCore.Builder;
using SigMgr.Server.Workspace;

namespace SigMgr.Server.Security;

/// <summary>La console en service Windows (<c>SignatureManager.exe --service</c>, lancé par le gestionnaire de services).</summary>
[SupportedOSPlatform("windows")]
internal sealed class ConsoleWindowsService : ServiceBase
{
    private readonly ServerOptions options;
    private WebApplication? app;

    public ConsoleWindowsService(ServerOptions options)
    {
        this.options = options;
        ServiceName = ServerLayout.ServiceName;
        CanStop = true;
        CanShutdown = true;
    }

    protected override void OnStart(string[] args)
    {
        try
        {
            app = ServerApp.Build(options);
            app.StartAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            ServiceLog(options, "Démarrage impossible : " + ex);
            throw;
        }
    }

    protected override void OnStop() => StopApp();

    protected override void OnShutdown() => StopApp();

    private void StopApp()
    {
        if (app is null)
        {
            return;
        }

        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
        {
            app.StopAsync(timeout.Token).GetAwaiter().GetResult();
        }

        app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        app = null;
    }

    /// <summary>Journal du service (le service n'a pas de fenêtre) : <c>service.log</c> dans le dossier du serveur.</summary>
    internal static void ServiceLog(ServerOptions options, string message)
    {
        try
        {
            string root = options.ServerRoot ?? ServerLayout.DefaultRoot();
            Directory.CreateDirectory(root);
            string path = Path.Combine(root, "service.log");
            if (File.Exists(path) && new FileInfo(path).Length > 2_000_000)
            {
                File.Move(path, path + ".1", overwrite: true);
            }

            File.AppendAllText(path, DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss ", CultureInfo.InvariantCulture) + message + Environment.NewLine);
        }
        catch (IOException)
        {
            // journal facultatif
        }
        catch (UnauthorizedAccessException)
        {
            // journal facultatif
        }
    }
}

/// <summary>
/// Installation de la console comme service Windows (droits d'administrateur requis) :
/// copie dans <c>%ProgramFiles%\SignatureManager</c>, données dans <c>%ProgramData%\SignatureManager</c> (droits restreints
/// aux administrateurs, au système et au service), service à démarrage automatique sous un compte virtuel
/// (<c>NT SERVICE\SignatureManager</c>), relance automatique en cas d'arrêt, règle du pare-feu Windows pour le port HTTPS.
/// Commandes Windows utilisées : <c>sc.exe</c>, <c>icacls.exe</c>, <c>netsh advfirewall</c> (documentation Microsoft).
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsServiceInstaller
{
    private const string DisplayName = "Signature Manager (console)";
    private const string FirewallRule = "Signature Manager (console)";
    private const string ServiceAccount = @"NT SERVICE\" + ServerLayout.ServiceName;

    public static string ProgramDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "SignatureManager");

    public static bool ServiceExists() => ServiceController.GetServices().Any(s => s.ServiceName.Equals(ServerLayout.ServiceName, StringComparison.OrdinalIgnoreCase));

    private static bool RequireAdministrator(Action<string> log)
    {
        if (Environment.IsPrivilegedProcess)
        {
            return true;
        }

        log("Cette commande demande les droits d'administrateur : clic droit sur l'invite de commandes (ou sur le fichier .cmd), « Exécuter en tant qu'administrateur ».");
        return false;
    }

    public static int Install(ServerOptions options, Action<string> log)
    {
        if (!RequireAdministrator(log))
        {
            return 5;
        }

        var layout = new ServerLayout(options.ServerRoot ?? ServerLayout.DefaultRoot());
        ServerSettings settings = layout.LoadSettings();
        if (options.PortGiven)
        {
            settings.Port = options.Port;
        }

        foreach (string name in options.Names)
        {
            if (!ServerLayout.IsValidHostName(name))
            {
                log("Nom invalide : " + name);
                return 2;
            }

            if (!settings.Names.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                settings.Names.Add(name);
            }
        }

        // 1. Arrêt de l'ancienne version, copie du programme.
        StopService(log);
        string source = Environment.ProcessPath ?? throw new InvalidOperationException("Chemin du programme introuvable.");
        string target = Path.Combine(ProgramDirectory, "SignatureManager.exe");
        if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
        {
            Directory.CreateDirectory(ProgramDirectory);
            Retry(() => File.Copy(source, target, overwrite: true));
        }

        // 2. Dossier des données et réglages.
        Directory.CreateDirectory(layout.Root);
        layout.SaveSettings(settings);

        // 3. Service (créé ou mis à jour), compte virtuel, relance automatique.
        string binPath = "\"" + target + "\" --service" + (options.ServerRoot is null ? string.Empty : " --donnees \"" + layout.Root + "\"");
        bool created = ServiceExists()
            ? Run(log, "sc.exe", "config", ServerLayout.ServiceName, "binPath=", binPath, "start=", "delayed-auto", "obj=", ServiceAccount, "DisplayName=", DisplayName)
            : Run(log, "sc.exe", "create", ServerLayout.ServiceName, "binPath=", binPath, "start=", "delayed-auto", "obj=", ServiceAccount, "DisplayName=", DisplayName);
        if (!created)
        {
            log("Création du service impossible (voir le message ci-dessus).");
            return 1;
        }

        Run(log, "sc.exe", "description", ServerLayout.ServiceName, "Console partagée Signature Manager : signatures e-mail, postes Outlook (HTTPS, port "
            + settings.Port.ToString(CultureInfo.InvariantCulture) + ").");
        Run(log, "sc.exe", "failure", ServerLayout.ServiceName, "reset=", "86400", "actions=", "restart/60000/restart/60000/restart/60000");

        // 4. Droits : administrateurs et système (contrôle total), service (modification) ; pas d'héritage des droits de ProgramData.
        Run(log, "icacls.exe", layout.Root, "/inheritance:r", "/grant:r", "*S-1-5-18:(OI)(CI)F", "*S-1-5-32-544:(OI)(CI)F", ServiceAccount + ":(OI)(CI)M");

        // 5. Certificat : importé, nouveau, ou celui déjà en place.
        if (options.CertificateFile is not null)
        {
            try
            {
                string thumbprint = ConsoleCertificate.Import(layout, File.ReadAllBytes(options.CertificateFile), options.CertificatePassword ?? AskPassword());
                log("Certificat importé (empreinte " + thumbprint + ").");
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
                log(ex.Message);
                return 2;
            }
        }
        else if (options.NewCertificate && File.Exists(layout.CertificateFile))
        {
            File.Delete(layout.CertificateFile);
        }

        string url;
        string thumbprintText;
        string? setupCode;
        options.Mode = ConsoleMode.Serveur;
        ServerContext context = ServerApp.PrepareServer(options, log);
        using (context.Certificate)
        using (var store = new WorkspaceStore(layout.DataDirectory, machineScopeKeys: true))
        {
            url = context.SuggestedConsoleUrl();
            thumbprintText = context.Thumbprint;
            setupCode = context.SetupCode(store);
        }

        // 6. Pare-feu : port HTTPS ouvert sur les réseaux de domaine et privés.
        Run(null, "netsh.exe", "advfirewall", "firewall", "delete", "rule", "name=" + FirewallRule);
        Run(log, "netsh.exe", "advfirewall", "firewall", "add", "rule", "name=" + FirewallRule, "dir=in", "action=allow", "protocol=TCP",
            "localport=" + settings.Port.ToString(CultureInfo.InvariantCulture), "profile=domain,private");

        // 7. Démarrage.
        if (!StartService(log))
        {
            log("Le service est installé mais n'a pas démarré : voir " + Path.Combine(layout.Root, "service.log") + ".");
            return 1;
        }

        log(string.Empty);
        log("Console Signature Manager installée et démarrée (service « " + DisplayName + " », démarrage automatique).");
        log("  Adresse de la console : " + url);
        log("  Empreinte du certificat (SHA-256) : " + thumbprintText);
        log("  Données : " + layout.Root + " (sauvegarde automatique chaque jour dans « sauvegardes »)");
        if (setupCode is not null)
        {
            log("  Code du premier compte : " + setupCode);
            log("Ouvrez l'adresse ci-dessus dans un navigateur et créez le premier compte administrateur avec ce code");
            log("(il est aussi dans " + layout.SetupCodeFile + ").");
        }

        return 0;
    }

    public static int Uninstall(ServerOptions options, Action<string> log)
    {
        if (!RequireAdministrator(log))
        {
            return 5;
        }

        var layout = new ServerLayout(options.ServerRoot ?? ServerLayout.DefaultRoot());
        StopService(log);
        if (ServiceExists())
        {
            Run(log, "sc.exe", "delete", ServerLayout.ServiceName);
        }

        Run(null, "netsh.exe", "advfirewall", "firewall", "delete", "rule", "name=" + FirewallRule);
        string target = Path.Combine(ProgramDirectory, "SignatureManager.exe");
        if (File.Exists(target))
        {
            if (string.Equals(Environment.ProcessPath, target, StringComparison.OrdinalIgnoreCase))
            {
                // Un programme ne peut pas s'effacer lui-même : suppression quelques secondes après sa fermeture.
                Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 4 127.0.0.1 >nul & del /f /q \"" + target + "\" & rmdir \"" + ProgramDirectory + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                })?.Dispose();
            }
            else
            {
                Retry(() => File.Delete(target));
                try
                {
                    Directory.Delete(ProgramDirectory);
                }
                catch (IOException)
                {
                    // dossier non vide : laissé en place
                }
            }
        }

        if (options.DeleteData)
        {
            Retry(() => Directory.Delete(layout.Root, recursive: true));
            log("Service retiré. Les données ont été supprimées (" + layout.Root + ").");
        }
        else
        {
            log("Service retiré. Les données sont conservées dans " + layout.Root + " (pour les supprimer aussi : --supprimer-donnees).");
        }

        return 0;
    }

    /// <summary>Remplace le certificat de la console, puis redémarre le service s'il existe.</summary>
    public static int ImportCertificate(ServerOptions options, Action<string> log)
    {
        if (ServiceExists() && !RequireAdministrator(log))
        {
            return 5;
        }

        var layout = new ServerLayout(options.ServerRoot ?? ServerLayout.DefaultRoot());
        try
        {
            string thumbprint = ConsoleCertificate.Import(layout, File.ReadAllBytes(options.CertificateFile!), options.CertificatePassword ?? AskPassword());
            log("Certificat importé. Nouvelle empreinte (SHA-256) : " + thumbprint);
            log("Les postes équipés de l'agent l'acceptent s'il est reconnu par Windows (autorité de l'entreprise) ; sinon, réinstallez l'agent avec la nouvelle empreinte.");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            log(ex.Message);
            return 2;
        }

        if (ServiceExists())
        {
            StopService(log);
            return StartService(log) ? 0 : 1;
        }

        return 0;
    }

    /// <summary>Restauration d'une sauvegarde : arrêt du service, remplacement des données (les anciennes sont gardées), redémarrage.</summary>
    public static int Restore(ServerOptions options, Action<string> log)
    {
        bool service = ServiceExists();
        if (service && !RequireAdministrator(log))
        {
            return 5;
        }

        var layout = new ServerLayout(options.ServerRoot ?? ServerLayout.DefaultRoot());
        if (service)
        {
            StopService(log);
        }

        try
        {
            string? previous = BackupManager.Restore(options.RestoreArchive!, layout.DataDirectory);
            log("Sauvegarde restaurée dans " + layout.DataDirectory + ".");
            if (previous is not null)
            {
                log("Les données remplacées sont conservées dans " + previous + ".");
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            log("Restauration impossible : " + ex.Message);
            if (service)
            {
                StartService(log);
            }

            return 2;
        }

        return !service || StartService(log) ? 0 : 1;
    }

    private static void StopService(Action<string> log)
    {
        if (!ServiceExists())
        {
            return;
        }

        using var controller = new ServiceController(ServerLayout.ServiceName);
        if (controller.Status is ServiceControllerStatus.Stopped)
        {
            return;
        }

        try
        {
            controller.Stop();
            controller.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
            log("Service arrêté.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ServiceProcess.TimeoutException)
        {
            log("Arrêt du service : " + ex.Message);
        }
    }

    private static bool StartService(Action<string> log)
    {
        using var controller = new ServiceController(ServerLayout.ServiceName);
        try
        {
            controller.Start();
            controller.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(60));
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ServiceProcess.TimeoutException)
        {
            log("Démarrage du service : " + ex.Message);
            return false;
        }
    }

    /// <summary>Mot de passe du fichier .pfx demandé à l'écran (caractères masqués), s'il n'est pas sur la ligne de commande.</summary>
    private static string? AskPassword()
    {
        if (Console.IsInputRedirected)
        {
            return null;
        }

        Console.Write("Mot de passe du certificat (vide s'il n'y en a pas) : ");
        var text = new System.Text.StringBuilder();
        while (true)
        {
            ConsoleKeyInfo key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return text.Length == 0 ? null : text.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (text.Length > 0)
                {
                    text.Length--;
                }
            }
            else if (!char.IsControl(key.KeyChar))
            {
                text.Append(key.KeyChar);
            }
        }
    }

    private static bool Run(Action<string>? log, string program, params string[] arguments)
    {
        try
        {
            var info = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }

            using Process process = Process.Start(info)!;
            string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit(60_000);
            bool ok = process.HasExited && process.ExitCode == 0;
            if (!ok && log is not null)
            {
                log(program + " " + arguments.FirstOrDefault() + " : " + output.Trim());
            }

            return ok;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            log?.Invoke(program + " : " + ex.Message);
            return false;
        }
    }

    private static void Retry(Action action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < 10)
            {
                Thread.Sleep(500);
            }
        }
    }
}
