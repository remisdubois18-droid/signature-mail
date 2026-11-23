using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using Microsoft.Win32;

namespace SigMgr.Agent;

/// <summary>
/// Installation « pour l'utilisateur », sans droits d'administrateur, commune à l'agent et à la console du PC :
/// démarrage à l'ouverture de session (clé « Run » de l'utilisateur), tâche planifiée de relance, raccourcis du menu
/// Démarrer (WScript.Shell), programmes en cours lancés depuis un dossier donné. Chaque appel est facultatif pour
/// l'appelant : les échecs sont rendus (texte ou booléen), jamais propagés.
/// </summary>
[SupportedOSPlatform("windows")]
public static class WindowsStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Menu Démarrer de l'utilisateur (%APPDATA%\Microsoft\Windows\Start Menu\Programs).</summary>
    public static string StartMenuPrograms => Environment.GetFolderPath(Environment.SpecialFolder.Programs);

    public static bool HasRunValue(string name)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(name) is string;
    }

    public static void SetRunValue(string name, string command)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.SetValue(name, command, RegistryValueKind.String);
    }

    public static void DeleteRunValue(string name)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    /// <summary>Tâche planifiée de l'utilisateur (schtasks.exe) ; vrai si la commande a réussi.</summary>
    public static bool Schtasks(params string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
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

    /// <summary>Crée (ou remplace) un raccourci ; rend la raison de l'échec, ou <c>null</c> s'il est créé.</summary>
    /// <param name="icon">Fichier de l'icône (le programme lui-même par défaut).</param>
    public static string? CreateShortcut(string path, string target, string arguments, string description, string? icon = null)
    {
        object? shell = null;
        object? link = null;
        try
        {
            Type type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell introuvable sur ce PC.");
            shell = Activator.CreateInstance(type) ?? throw new InvalidOperationException("WScript.Shell indisponible.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            link = Invoke(shell, "CreateShortcut", BindingFlags.InvokeMethod, path) ?? throw new InvalidOperationException("Raccourci non créé.");
            Invoke(link, "TargetPath", BindingFlags.SetProperty, target);
            Invoke(link, "Arguments", BindingFlags.SetProperty, arguments);
            Invoke(link, "WorkingDirectory", BindingFlags.SetProperty, Path.GetDirectoryName(target)!);
            Invoke(link, "Description", BindingFlags.SetProperty, description);
            Invoke(link, "IconLocation", BindingFlags.SetProperty, (icon ?? target) + ",0");
            Invoke(link, "Save", BindingFlags.InvokeMethod);
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return (ex.InnerException ?? ex).Message;
        }
        finally
        {
            if (link is not null && Marshal.IsComObject(link))
            {
                Marshal.FinalReleaseComObject(link);
            }

            if (shell is not null && Marshal.IsComObject(shell))
            {
                Marshal.FinalReleaseComObject(shell);
            }
        }
    }

    /// <summary>Supprime un raccourci s'il existe ; rend la raison de l'échec, ou <c>null</c>.</summary>
    public static string? DeleteShortcut(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }

    /// <summary>Programmes de cette session Windows lancés depuis ce fichier exact (à libérer par l'appelant).</summary>
    public static List<Process> ProcessesRunning(string executable)
    {
        ArgumentNullException.ThrowIfNull(executable);
        string full = Path.GetFullPath(executable);
        int session;
        using (Process current = Process.GetCurrentProcess())
        {
            session = current.SessionId;
        }

        var found = new List<Process>();
        foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(full)))
        {
            bool keep = false;
            try
            {
                keep = process.Id != Environment.ProcessId && process.SessionId == session
                    && string.Equals(process.MainModule?.FileName, full, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
            {
                // programme d'un autre compte, ou déjà arrêté
            }

            if (keep)
            {
                found.Add(process);
            }
            else
            {
                process.Dispose();
            }
        }

        return found;
    }

    /// <summary>
    /// Laisse <paramref name="grace"/> aux programmes lancés depuis ce fichier pour s'arrêter (après un signal d'arrêt
    /// envoyé par l'appelant), puis ferme les autres. Rend le nombre de programmes fermés de force.
    /// </summary>
    public static int StopProcessesRunning(string executable, TimeSpan grace)
    {
        int killed = 0;
        DateTime limit = DateTime.UtcNow + grace;
        foreach (Process process in ProcessesRunning(executable))
        {
            using (process)
            {
                try
                {
                    TimeSpan left = limit - DateTime.UtcNow;
                    if (left > TimeSpan.Zero && process.WaitForExit(left))
                    {
                        continue;
                    }

                    process.Kill();
                    process.WaitForExit(5000);
                    killed++;
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // déjà arrêté
                }
            }
        }

        return killed;
    }

    /// <summary>Un programme ne peut pas s'effacer lui-même : suppression du fichier (et du dossier vide) quelques secondes après sa fermeture.</summary>
    public static void DeleteAfterExit(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        string folder = Path.GetDirectoryName(file)!;
        Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 4 127.0.0.1 >nul & del /f /q \"" + file + "\" & rmdir \"" + folder + "\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        })?.Dispose();
    }

    /// <summary>Nouvel essai (fichier encore ouvert par un programme qui se ferme).</summary>
    public static void Retry(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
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

    private static object? Invoke(object target, string member, BindingFlags flags, params object[] arguments) =>
        target.GetType().InvokeMember(member, flags, null, target, arguments, System.Globalization.CultureInfo.InvariantCulture);
}
