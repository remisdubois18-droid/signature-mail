using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using Microsoft.Win32;

namespace SigMgr.Agent.Host;

/// <summary>
/// Installation de l'agent pour l'utilisateur, sans droits d'administrateur : copie dans
/// %LOCALAPPDATA%\Programs\SignatureManager, démarrage à l'ouverture de session (clé « Run » de l'utilisateur), relance
/// toutes les 5 minutes s'il a été arrêté (tâche planifiée de l'utilisateur), sans fenêtre. Une seule instance tourne.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class Installation
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string InstanceName = @"Local\SignatureManagerAgent";
    private const string StopEventName = @"Local\SignatureManagerAgent.Stop";

    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string InstalledExecutable => Path.Combine(AgentLayout.InstallDirectory(LocalAppData), AgentLayout.ExecutableName);

    public static bool IsInstalled()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(AgentLayout.AutoStartName) is string;
    }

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

    public static int Install(string? console, string state, Action<string> log)
    {
        string source = Environment.ProcessPath ?? throw new InvalidOperationException("Chemin de l'agent introuvable.");
        string target = InstalledExecutable;
        if (console is not null)
        {
            if (AgentLayout.TryConsole(console, allowRemote: true) is null)
            {
                log("Adresse de console invalide : " + console + " (exemple : https://console.exemple.local:5443).");
                return 2;
            }

            var config = AgentConfig.Load(state);
            config.Console = console;
            config.Save(state);
        }

        StopRunningAgent(log);
        if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Retry(() => File.Copy(source, target, overwrite: true));
        }

        string command = AgentLayout.AutoStartCommand(target);
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            key.SetValue(AgentLayout.AutoStartName, command, RegistryValueKind.String);
        }

        bool watchdog = Schtasks("/Create", "/F", "/SC", "MINUTE", "/MO", "5", "/TN", AgentLayout.AutoStartName, "/TR", command);
        Process.Start(new ProcessStartInfo(target, AgentLayout.BackgroundArgument) { UseShellExecute = false, CreateNoWindow = true })?.Dispose();

        log("Agent installé dans " + Path.GetDirectoryName(target) + ".");
        log("Il démarre tout seul à chaque ouverture de session Windows, sans fenêtre"
            + (watchdog ? ", et redémarre dans les 5 minutes s'il est arrêté." : " (relance automatique non disponible sur ce PC : tâche planifiée refusée)."));
        log("Console : " + AgentLayout.ResolveConsole(state, LocalAppData) + ". Il est déjà en marche : vous pouvez fermer cette fenêtre.");
        log("Pour tout retirer : double-cliquez sur « Retirer la signature Outlook ».");
        return 0;
    }

    /// <summary>Retire le démarrage automatique, arrête l'agent en cours et supprime la copie installée.</summary>
    public static void RemoveAutoStart(Action<string> log)
    {
        using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true))
        {
            key?.DeleteValue(AgentLayout.AutoStartName, throwOnMissingValue: false);
        }

        Schtasks("/Delete", "/F", "/TN", AgentLayout.AutoStartName);
        StopRunningAgent(log);
        string target = InstalledExecutable;
        if (!File.Exists(target))
        {
            return;
        }

        if (string.Equals(Environment.ProcessPath, target, StringComparison.OrdinalIgnoreCase))
        {
            // Un programme ne peut pas s'effacer lui-même : suppression quelques secondes après sa fermeture.
            string folder = Path.GetDirectoryName(target)!;
            Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 4 127.0.0.1 >nul & del /f /q \"" + target + "\" & rmdir \"" + folder + "\"")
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
                Directory.Delete(Path.GetDirectoryName(target)!);
            }
            catch (IOException)
            {
                // dossier non vide : laissé en place
            }
        }

        log("Démarrage automatique retiré.");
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

    private static bool Schtasks(params string[] arguments)
    {
        try
        {
            var info = new ProcessStartInfo("schtasks.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }

            using Process process = Process.Start(info)!;
            process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit(15000);
            return process.HasExited && process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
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
            catch (IOException) when (attempt < 10)
            {
                Thread.Sleep(500);
            }
            catch (UnauthorizedAccessException) when (attempt < 10)
            {
                Thread.Sleep(500);
            }
        }
    }
}
