using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using SigMgr.Agent;
using SigMgr.Windows;

namespace SigMgr.Server.Poste;

/// <summary>
/// La console « mode poste » comme une application ordinaire du PC, pour l'utilisateur et sans droits d'administrateur :
/// copie dans <c>%LOCALAPPDATA%\SignatureManager\console</c>, démarrage sans fenêtre à l'ouverture de session (clé « Run »
/// de l'utilisateur), raccourci « Signature Manager (console) » dans le menu Démarrer (<c>--ouvrir</c>). Les données
/// restent dans <c>%LOCALAPPDATA%\SignatureManager\poste</c> : rien n'est perdu, rien n'est effacé à la désinstallation.
/// La console partagée (service Windows) n'est pas concernée.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class PosteInstaller
{
    public const string Caption = "Signature Manager";
    private const string ShortcutDescription = "Ouvrir la console Signature Manager (signatures de messagerie)";
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(500);

    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string InstalledExecutable => LocalConsoleLayout.InstalledExecutable(LocalAppData);

    public static string Shortcut => Path.Combine(WindowsStartup.StartMenuPrograms, LocalConsoleLayout.ShortcutFileName);

    public static bool IsInstalled() => WindowsStartup.HasRunValue(LocalConsoleLayout.AutoStartName);

    /// <summary><c>--installer-poste</c> : copie, démarrage à l'ouverture de session, menu Démarrer, puis démarrage immédiat.</summary>
    public static async Task<int> InstallAsync(ServerOptions options, Action<string> say)
    {
        string? source = Environment.ProcessPath;
        if (source is null)
        {
            say("Chemin du programme introuvable : installation impossible.");
            return 1;
        }

        string target = InstalledExecutable;
        string workspace = options.WorkspaceDirectory;
        StopBackground(workspace, target, say);
        try
        {
            if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                WindowsStartup.Retry(() => File.Copy(source, target, overwrite: true));
            }

            WindowsStartup.SetRunValue(LocalConsoleLayout.AutoStartName, LocalConsoleLayout.AutoStartCommand(target));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            PosteLog.Write("Installation impossible : " + ex);
            say("Installation impossible : " + ex.Message);
            say("Fermez les fenêtres de Signature Manager, puis relancez « Installer la console sur ce PC ».");
            return 1;
        }

        string? shortcutError = WindowsStartup.CreateShortcut(Shortcut, target, LocalConsoleLayout.OpenArgument, ShortcutDescription);
        if (shortcutError is not null)
        {
            PosteLog.Write("Raccourci du menu Démarrer non créé : " + shortcutError);
        }

        // Une console ouverte à la main (fenêtre noire) garde la place : la console en arrière-plan ne démarre pas en double.
        bool openInWindow = LocalConsole.IsRunning(workspace);
        Uri? url = await StartAndWaitAsync(target, options).ConfigureAwait(false);
        PosteLog.Write("Console installée dans " + Path.GetDirectoryName(target) + (url is null ? " (pas encore de réponse)." : " ; en marche : " + url));

        say("La console Signature Manager est installée sur ce PC.");
        say("Elle démarre toute seule à chaque ouverture de session Windows, sans fenêtre.");
        say(shortcutError is null
            ? "Pour l'ouvrir : menu Démarrer, « Signature Manager (console) »."
            : "Le raccourci du menu Démarrer n'a pas pu être créé (" + shortcutError + "). Pour ouvrir la console : « " + target + " " + LocalConsoleLayout.OpenArgument + " ».");
        say("Vos données sont conservées : " + workspace);
        if (url is not null)
        {
            if (options.OpenBrowser)
            {
                say("Elle est en marche : elle s'ouvre dans votre navigateur (" + url + ").");
                Program.OpenBrowser(url.AbsoluteUri);
            }
            else
            {
                say("Elle est en marche : " + url);
            }
        }
        else
        {
            say("Elle n'a pas encore répondu : ouvrez-la dans un moment avec « Signature Manager (console) » du menu Démarrer.");
            say("Si elle ne s'ouvre pas, envoyez le fichier " + PosteLog.FilePath + ".");
        }

        if (openInWindow)
        {
            say("La console est aussi ouverte dans une fenêtre noire : vous pouvez fermer cette fenêtre, la console reste accessible depuis le menu Démarrer.");
        }

        say("Pour la retirer : double-cliquez sur « Retirer la signature Outlook » (vos données sont conservées).");
        return 0;
    }

    /// <summary><c>--desinstaller-poste</c> : retire le démarrage automatique et le raccourci, arrête la console en arrière-plan ; données conservées.</summary>
    public static int Uninstall(ServerOptions options, Action<string> say)
    {
        string target = InstalledExecutable;
        string workspace = options.WorkspaceDirectory;
        bool installed = IsInstalled() || File.Exists(target) || File.Exists(Shortcut);
        try
        {
            WindowsStartup.DeleteRunValue(LocalConsoleLayout.AutoStartName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            say("Démarrage automatique non retiré (" + ex.Message + ").");
        }

        string? shortcutError = WindowsStartup.DeleteShortcut(Shortcut);
        if (shortcutError is not null)
        {
            say("Raccourci « Signature Manager (console) » non retiré (" + shortcutError + ") : vous pouvez le supprimer du menu Démarrer.");
        }

        bool stopped = StopBackground(workspace, target, say);
        if (File.Exists(target))
        {
            try
            {
                if (string.Equals(Environment.ProcessPath, target, StringComparison.OrdinalIgnoreCase))
                {
                    WindowsStartup.DeleteAfterExit(target);
                }
                else
                {
                    WindowsStartup.Retry(() => File.Delete(target));
                    DeleteFolderIfEmpty(Path.GetDirectoryName(target)!);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
            {
                say("Copie de la console non supprimée (" + ex.Message + ") : " + target);
            }
        }

        PosteLog.Write("Console retirée de ce PC (données conservées).");
        if (!installed && !stopped)
        {
            say("La console n'était pas installée sur ce PC : rien à retirer.");
            return 0;
        }

        say("Console retirée de ce PC : elle ne démarre plus avec Windows et n'est plus dans le menu Démarrer.");
        say("Vos données sont conservées : " + workspace);
        if (LocalConsole.IsRunning(workspace))
        {
            say("Une console est encore ouverte dans une fenêtre noire : fermez cette fenêtre pour l'arrêter.");
        }

        return 0;
    }

    /// <summary>
    /// <c>--ouvrir</c> (raccourci du menu Démarrer, icône de l'agent) : ouvre la console dans le navigateur, en la démarrant
    /// d'abord en arrière-plan si elle ne répond pas. Sans fenêtre de messages : un message seulement en cas d'échec.
    /// </summary>
    public static async Task<int> OpenAsync(ServerOptions options)
    {
        Uri? url = await LocalConsole.FindRunningAsync(options.WorkspaceDirectory, options.Port).ConfigureAwait(false);
        if (url is null)
        {
            string? executable = File.Exists(InstalledExecutable) ? InstalledExecutable : Environment.ProcessPath;
            PosteLog.Write("« Ouvrir la console » : console arrêtée, démarrage en arrière-plan (" + executable + ").");
            url = executable is null ? null : await StartAndWaitAsync(executable, options).ConfigureAwait(false);
            if (url is null)
            {
                PosteLog.Write("« Ouvrir la console » : pas de réponse après " + StartTimeout.TotalSeconds + " secondes.");
                MessageWindow.Warning("La console Signature Manager n'a pas pu démarrer. Réessayez dans un moment.\n\n"
                    + "Si cela continue, envoyez le fichier « console.log » du dossier " + Path.GetDirectoryName(PosteLog.FilePath)
                    + " à la personne qui vous aide.", Caption);
                return 3;
            }
        }

        if (!Program.OpenBrowser(url.AbsoluteUri))
        {
            MessageWindow.Information("La console Signature Manager est ouverte, mais le navigateur n'a pas pu s'afficher.\n\n"
                + "Copiez cette adresse dans votre navigateur : " + url.AbsoluteUri, Caption);
            return 4;
        }

        return 0;
    }

    /// <summary>Démarre la console en arrière-plan et attend qu'elle réponde (30 secondes au plus).</summary>
    private static async Task<Uri?> StartAndWaitAsync(string executable, ServerOptions options)
    {
        using Process? started = StartBackground(executable);
        if (started is null)
        {
            return null;
        }

        return await LocalConsole.WaitAsync(
            cancellation => LocalConsole.FindRunningAsync(options.WorkspaceDirectory, options.Port, cancellation),
            () => Failed(started),
            StartTimeout,
            Step).ConfigureAwait(false);
    }

    /// <summary>Console sans fenêtre (<c>--arriere-plan</c>) ; <c>null</c> si Windows refuse de la lancer.</summary>
    private static Process? StartBackground(string executable)
    {
        try
        {
            // Lancée par le shell : la console n'hérite pas de la sortie de l'installation, qu'un script de déploiement
            // (PowerShell, outil de télédistribution) attendrait sinon sans fin tant que la console reste en marche.
            var info = new ProcessStartInfo(executable, LocalConsoleLayout.BackgroundArgument)
            {
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = Path.GetDirectoryName(executable)!,
            };
            return Process.Start(info);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            PosteLog.Write("Console non démarrée (" + executable + ") : " + ex.Message);
            return null;
        }
    }

    /// <summary>Arrêtée en erreur (code 0 : une autre console de ces données tient déjà la place, on attend qu'elle réponde).</summary>
    private static bool Failed(Process process)
    {
        try
        {
            return process.HasExited && process.ExitCode != 0;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// Arrêt propre de la console en arrière-plan (signal nommé), puis fermeture de ce qui tourne encore depuis le dossier
    /// d'installation (version précédente). Une console ouverte à la main ailleurs n'est pas touchée. Vrai si quelque chose tournait.
    /// </summary>
    private static bool StopBackground(string workspace, string target, Action<string> say)
    {
        bool running = LocalConsole.RequestBackgroundStop(workspace);
        for (int i = 0; running && i < 30 && LocalConsole.IsBackgroundRunning(workspace); i++)
        {
            Thread.Sleep(500);
        }

        int killed = WindowsStartup.StopProcessesRunning(target, TimeSpan.FromSeconds(running ? 3 : 0));
        if (running || killed > 0)
        {
            PosteLog.Write("Console en arrière-plan arrêtée" + (killed > 0 ? " (" + killed + " fermée(s) de force)." : "."));
            say("Console en arrière-plan arrêtée.");
        }

        return running || killed > 0;
    }

    private static void DeleteFolderIfEmpty(string folder)
    {
        try
        {
            Directory.Delete(folder);
        }
        catch (IOException)
        {
            // dossier non vide : laissé en place
        }
    }
}
