using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;

namespace SigMgr.Agent.Host;

/// <summary>
/// Installation de l'agent pour l'utilisateur, sans droits d'administrateur : copie dans
/// %LOCALAPPDATA%\Programs\SignatureManager, démarrage à l'ouverture de session (clé « Run » de l'utilisateur), relance
/// toutes les 5 minutes s'il a été arrêté (tâche planifiée de l'utilisateur), sans fenêtre. Une seule instance tourne.
/// Raccourci « Mes coordonnées (signature) » dans le menu Démarrer de l'utilisateur (fenêtre où chacun complète sa signature).
/// En arrière-plan, l'agent affiche son icône dans la zone de notification (<see cref="TrayIcon"/>).
/// </summary>
[SupportedOSPlatform("windows")]
internal static class Installation
{
    private const string InstanceName = @"Local\SignatureManagerAgent";
    private const string StopEventName = @"Local\SignatureManagerAgent.Stop";

    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string InstalledExecutable => Path.Combine(AgentLayout.InstallDirectory(LocalAppData), AgentLayout.ExecutableName);

    /// <summary>Raccourci du menu Démarrer de l'utilisateur (%APPDATA%\Microsoft\Windows\Start Menu\Programs).</summary>
    public static string DetailsShortcut => Path.Combine(WindowsStartup.StartMenuPrograms, "Mes coordonnées (signature).lnk");

    public static bool IsInstalled() => WindowsStartup.HasRunValue(AgentLayout.AutoStartName);

    /// <summary>Instance unique : <c>null</c> si un autre agent tourne déjà dans la session.</summary>
    public static Mutex? AcquireInstance()
    {
        var mutex = new Mutex(false, InstanceName);
        try
        {
            if (mutex.WaitOne(0))
            {
                return mutex;
            }
        }
        catch (AbandonedMutexException)
        {
            return mutex; // l'agent précédent s'est arrêté brutalement : la place est libre
        }

        mutex.Dispose();
        return null;
    }

    /// <summary>Signal d'arrêt propre envoyé à l'agent en cours (installation d'une nouvelle version, désinstallation).</summary>
    public static EventWaitHandle StopSignal()
    {
        var handle = new EventWaitHandle(false, EventResetMode.ManualReset, StopEventName);
        handle.Reset();
        return handle;
    }

    /// <param name="console">Adresse de la console (<c>--console</c>).</param>
    /// <param name="enrollmentKey">Clé d'enrôlement d'une console partagée (<c>--cle</c>) ; <c>null</c> en mode poste.</param>
    /// <param name="pin">Empreinte SHA-256 du certificat de la console partagée (<c>--empreinte</c>).</param>
    public static int Install(string? console, string? enrollmentKey, string? pin, string state, Action<string> log)
    {
        string source = Environment.ProcessPath ?? throw new InvalidOperationException("Chemin de l'agent introuvable.");
        string target = InstalledExecutable;
        if (console is not null)
        {
            Uri? uri = AgentLayout.TryConsole(console, allowRemote: true);
            if (uri is null)
            {
                log("Adresse de console invalide : " + console + " (exemple : https://console.exemple.local:5443).");
                return 2;
            }

            string? normalizedPin = AgentCredentials.NormalizePin(pin);
            if (pin is not null && normalizedPin is null)
            {
                log("Empreinte invalide : copiez-la telle qu'affichée dans la console (64 caractères, par exemple AB:CD:…).");
                return 2;
            }

            if ((enrollmentKey is not null || normalizedPin is not null) && uri.Scheme != Uri.UriSchemeHttps)
            {
                log("Avec une clé d'enrôlement, l'adresse de la console doit commencer par https:// (copiez la commande affichée dans la console).");
                return 2;
            }

            var config = AgentConfig.Load(state);
            // Même console (adresse et empreinte) : seul cas où le secret actuel est présenté. Sinon il n'est pas envoyé ; si
            // la console connaît pourtant ce poste, il s'y enregistre sous une nouvelle identité.
            bool sameConsole = SameConsole(config.Console, console) && string.Equals(config.CertificatePin, normalizedPin, StringComparison.Ordinal);
            config.Console = console;
            config.CertificatePin = normalizedPin;
            config.Save(state);
            if (enrollmentKey is not null)
            {
                // Installation auprès d'une console partagée : enrôlement avec la clé donnée. Réinstallation auprès de la
                // même console (script d'ouverture de session) : le secret actuel est gardé et présenté, sans quoi la console
                // refuse de réenregistrer un poste qu'elle connaît déjà.
                string? previousSecret = sameConsole ? AgentCredentials.Load(state).Secret : null;
                new AgentCredentials { EnrollmentKey = enrollmentKey.Trim(), Secret = previousSecret }.Save(state);
                using var server = new HttpAgentServer(uri, TimeSpan.FromSeconds(20), state, normalizedPin, log);
                switch (server.Enroll())
                {
                    case EnrollmentOutcome.KeyRefused:
                        log("La console refuse cette clé d'enrôlement : copiez à nouveau la commande affichée dans la console (la clé a peut-être expiré ou été changée).");
                        return 3;
                    case EnrollmentOutcome.CertificateMismatch:
                        log("Le certificat de la console ne correspond pas à l'empreinte donnée : vérifiez la commande copiée depuis la console. Installation annulée.");
                        return 3;
                    case EnrollmentOutcome.Unreachable:
                        log("Console injoignable pour l'instant : le poste sera enregistré automatiquement dès qu'elle répondra.");
                        break;
                }
            }
            else if (normalizedPin is null)
            {
                new AgentCredentials().Save(state);
            }
        }

        StopRunningAgent(log);
        if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            WindowsStartup.Retry(() => File.Copy(source, target, overwrite: true));
        }

        string command = AgentLayout.AutoStartCommand(target);
        WindowsStartup.SetRunValue(AgentLayout.AutoStartName, command);
        bool watchdog = WindowsStartup.Schtasks("/Create", "/F", "/SC", "MINUTE", "/MO", "5", "/TN", AgentLayout.AutoStartName, "/TR", command);
        CreateDetailsShortcut(target, log);
        // Lancé par le shell : l'agent n'hérite pas de la sortie de l'installation. Sinon un script de déploiement qui lit
        // cette sortie (PowerShell, outil de télédistribution) attend sans fin que l'agent, resté en marche, la referme.
        Process.Start(new ProcessStartInfo(target, AgentLayout.BackgroundArgument) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden })?.Dispose();

        log("Agent installé dans " + Path.GetDirectoryName(target) + ".");
        log("Il démarre tout seul à chaque ouverture de session Windows, sans fenêtre"
            + (watchdog ? ", et redémarre dans les 5 minutes s'il est arrêté." : " (relance automatique non disponible sur ce PC : tâche planifiée refusée)."));
        log("Console : " + AgentLayout.ResolveConsole(state, LocalAppData) + ". Il est déjà en marche : vous pouvez fermer cette fenêtre.");
        log("Son icône apparaît à côté de l'horloge (si elle est cachée : flèche « ^ » de la barre des tâches).");
        log("Pour tout retirer : double-cliquez sur « Retirer la signature Outlook ».");
        return 0;
    }

    /// <summary>Retire le démarrage automatique, arrête l'agent en cours et supprime la copie installée.</summary>
    public static void RemoveAutoStart(Action<string> log)
    {
        WindowsStartup.DeleteRunValue(AgentLayout.AutoStartName);
        WindowsStartup.Schtasks("/Delete", "/F", "/TN", AgentLayout.AutoStartName);
        RemoveDetailsShortcut(log);
        StopRunningAgent(log);
        string target = InstalledExecutable;
        if (!File.Exists(target))
        {
            return;
        }

        if (string.Equals(Environment.ProcessPath, target, StringComparison.OrdinalIgnoreCase))
        {
            WindowsStartup.DeleteAfterExit(target);
        }
        else
        {
            WindowsStartup.Retry(() => File.Delete(target));
            try
            {
                Directory.Delete(Path.GetDirectoryName(target)!);
            }
            catch (IOException)
            {
                // dossier non vide : laissé en place
            }
        }

        log("Démarrage automatique retiré.");
    }

    /// <summary>
    /// Raccourci « Mes coordonnées (signature) » du menu Démarrer vers l'agent installé (<c>--mes-coordonnees</c>).
    /// Facultatif : en cas d'échec, une ligne dans le journal et l'installation continue.
    /// </summary>
    /// <summary>Même console : mêmes schéma, hôte et port (casse et barre finale ignorées).</summary>
    internal static bool SameConsole(string? previous, string current)
    {
        Uri? before = previous is null ? null : AgentLayout.TryConsole(previous, allowRemote: true);
        Uri? after = AgentLayout.TryConsole(current, allowRemote: true);
        return before is not null && after is not null
            && Uri.Compare(before, after, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;
    }

    private static void CreateDetailsShortcut(string target, Action<string> log)
    {
        string? error = WindowsStartup.CreateShortcut(DetailsShortcut, target, "--mes-coordonnees", "Compléter ou corriger les informations de ma signature de messagerie");
        log(error is null
            ? "Raccourci « Mes coordonnées (signature) » ajouté au menu Démarrer."
            : "Raccourci « Mes coordonnées (signature) » non créé dans le menu Démarrer (" + error + ") : la fenêtre reste accessible avec « "
                + AgentLayout.ExecutableName + " --mes-coordonnees ».");
    }

    private static void RemoveDetailsShortcut(Action<string> log)
    {
        if (!File.Exists(DetailsShortcut))
        {
            return;
        }

        string? error = WindowsStartup.DeleteShortcut(DetailsShortcut);
        log(error is null
            ? "Raccourci « Mes coordonnées (signature) » retiré du menu Démarrer."
            : "Raccourci « Mes coordonnées (signature) » non retiré (" + error + ") : vous pouvez le supprimer du menu Démarrer.");
    }

    /// <summary>Arrête l'agent qui tourne déjà (signal d'arrêt, puis fermeture forcée des anciennes versions sans ce signal).</summary>
    private static void StopRunningAgent(Action<string> log)
    {
        using var probe = new Mutex(false, InstanceName);
        bool free;
        try
        {
            free = probe.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            free = true;
        }

        if (free)
        {
            probe.ReleaseMutex();
        }
        else
        {
            using (var stop = new EventWaitHandle(false, EventResetMode.ManualReset, StopEventName))
            {
                stop.Set();
            }

            try
            {
                free = probe.WaitOne(TimeSpan.FromSeconds(10));
            }
            catch (AbandonedMutexException)
            {
                free = true;
            }

            if (free)
            {
                probe.ReleaseMutex();
                log("Agent en cours arrêté.");
            }
        }

        // Fenêtres d'anciennes versions (sans signal d'arrêt) : fermées pour libérer le fichier.
        int session = Process.GetCurrentProcess().SessionId;
        foreach (Process other in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(AgentLayout.ExecutableName))
            .Where(p => p.Id != Environment.ProcessId && p.SessionId == session))
        {
            using (other)
            {
                try
                {
                    other.Kill();
                    other.WaitForExit(5000);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // déjà arrêté
                }
            }
        }
    }
}
