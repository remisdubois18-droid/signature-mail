using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using SigMgr.Agent;

namespace SigMgr.Agent.Host;

/// <summary>
/// Agent de poste Signature Manager pour Outlook classique (CR-001).
/// <code>
/// SignatureManagerAgent                     tourne en continu (vérification chaque minute, et dès qu'une signature est modifiée)
/// SignatureManagerAgent --une-fois          un seul cycle, puis s'arrête
/// SignatureManagerAgent --diagnostic        affiche ce que l'agent voit d'Outlook (à envoyer au support)
/// SignatureManagerAgent --desinstaller      retire les signatures installées et rétablit les réglages d'origine
/// Options : --serveur http://127.0.0.1:5080   --intervalle 60   --etat DOSSIER
/// </code>
/// </summary>
public static class Program
{
    private static readonly object LogGate = new();
    private static string? logFile;

    public static int Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        Console.OutputEncoding = Encoding.UTF8;
        Dictionary<string, string> options;
        try
        {
            options = Parse(args);
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }

        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("L'agent Signature Manager fonctionne sous Windows, avec Outlook classique.");
            return 2;
        }

        return Run(options);
    }

    [SupportedOSPlatform("windows")]
    private static int Run(Dictionary<string, string> options)
    {
        string state = options.GetValueOrDefault("etat")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SignatureManager", "agent");
        Directory.CreateDirectory(state);
        logFile = Path.Combine(state, "agent.log");
        var host = new WindowsOutlookHost();
        var serverUri = new Uri(options.GetValueOrDefault("serveur") ?? "http://127.0.0.1:5080");

        if (options.ContainsKey("diagnostic"))
        {
            return Diagnostic(host, state, serverUri);
        }

        using var server = new HttpAgentServer(serverUri, TimeSpan.FromSeconds(15));
        var runner = new AgentRunner(host, server, state, Log);
        if (options.ContainsKey("desinstaller"))
        {
            runner.Uninstall();
            return 0;
        }

        if (options.ContainsKey("une-fois"))
        {
            CycleReport report = runner.RunCycle();
            Summary(report);
            return 0;
        }

        int interval = int.Parse(options.GetValueOrDefault("intervalle") ?? "60", CultureInfo.InvariantCulture);
        Console.WriteLine("Agent Signature Manager — console : " + serverUri + " — vérification toutes les " + interval + " s.");
        Console.WriteLine("Laissez cette fenêtre ouverte. Pour arrêter : fermez-la ou appuyez sur Ctrl+C.");
        Console.WriteLine();
        using var stop = new ManualResetEvent(false);
        using var changed = new AutoResetEvent(false);
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Set(); };
        Directory.CreateDirectory(host.SignaturesDirectory);
        using var watcher = new FileSystemWatcher(host.SignaturesDirectory, SignatureInstaller.BaseName + "*")
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            EnableRaisingEvents = true,
        };
        watcher.Changed += (_, _) => changed.Set();
        watcher.Deleted += (_, _) => changed.Set();
        watcher.Renamed += (_, _) => changed.Set();

        bool contactConsole = true;
        while (true)
        {
            try
            {
                Summary(runner.RunCycle(contactConsole));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Log("Erreur pendant la vérification (" + ex.GetType().Name + ") : " + ex.Message + " — nouvel essai au prochain cycle.");
            }

            int signal = WaitHandle.WaitAny([stop, changed], TimeSpan.FromSeconds(interval));
            if (signal == 0)
            {
                Log("Agent arrêté.");
                return 0;
            }

            contactConsole = signal == WaitHandle.WaitTimeout;
            if (!contactConsole)
            {
                Thread.Sleep(500); // laisser l'écriture en cours se terminer
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static int Diagnostic(WindowsOutlookHost host, string state, Uri serverUri)
    {
        Console.WriteLine("Diagnostic de l'agent Signature Manager (" + DateTimeOffset.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.GetCultureInfo("fr-FR")) + ")");
        Console.WriteLine("  Poste / utilisateur      : " + Environment.MachineName + " / " + Environment.UserName);
        Console.WriteLine("  Outlook classique        : " + (host.OfficeVersion is null ? "introuvable" : "version de registre " + host.OfficeVersion));
        Console.WriteLine("  Dossier des signatures   : " + host.SignaturesDirectory + (Directory.Exists(host.SignaturesDirectory) ? "" : " (n'existe pas encore)"));
        if (Directory.Exists(host.SignaturesDirectory))
        {
            foreach (string file in Directory.GetFiles(host.SignaturesDirectory).Select(Path.GetFileName).OrderBy(f => f, StringComparer.OrdinalIgnoreCase)!)
            {
                Console.WriteLine("      - " + file);
            }
        }

        IReadOnlyList<string> accounts = host.AccountAddresses();
        Console.WriteLine("  Comptes Outlook trouvés  : " + (accounts.Count == 0 ? "aucun" : string.Join(", ", accounts)));
        Console.WriteLine("  Signature par défaut     : nouveaux messages = " + (host.GetMailSetting(AgentRunner.NewSignatureSetting) ?? "(non définie)")
            + " ; réponses = " + (host.GetMailSetting(AgentRunner.ReplySignatureSetting) ?? "(non définie)"));
        Console.WriteLine("  Console                  : " + serverUri);
        Console.WriteLine("  Dossier de l'agent       : " + state);
        return 0;
    }

    private static void Summary(CycleReport report)
    {
        string accounts = report.Accounts.Count == 0
            ? "aucun compte traité"
            : string.Join(" ; ", report.Accounts.Select(a => a.Account + " → " + a.Status switch
            {
                AgentAccountState.Installed => "signature « " + a.SignatureName + " »",
                AgentAccountState.NoSignature => "aucune signature (règle)",
                AgentAccountState.Unknown => "inconnu de l'annuaire",
                _ => a.Detail,
            }));
        Log((report.ConsoleReached ? "Console jointe" : "Hors ligne") + " — publication n° " + report.AppliedVersion + " — " + accounts
            + (report.Corrections > 0 ? " — " + report.Corrections + " correction(s)" : string.Empty));
    }

    private static void Log(string message)
    {
        string line = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + message;
        lock (LogGate)
        {
            Console.WriteLine(line);
            if (logFile is not null)
            {
                try
                {
                    if (File.Exists(logFile) && new FileInfo(logFile).Length > 1_000_000)
                    {
                        File.Move(logFile, logFile + ".1", overwrite: true);
                    }

                    File.AppendAllText(logFile, DateTime.Now.ToString("yyyy-MM-dd ", CultureInfo.InvariantCulture) + line + Environment.NewLine);
                }
                catch (IOException)
                {
                    // journal local facultatif
                }
            }
        }
    }

    private static Dictionary<string, string> Parse(string[] args)
    {
        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["serveur"] = "serveur", ["server"] = "serveur", ["une-fois"] = "une-fois", ["once"] = "une-fois",
            ["intervalle"] = "intervalle", ["interval"] = "intervalle", ["diagnostic"] = "diagnostic",
            ["desinstaller"] = "desinstaller", ["uninstall"] = "desinstaller", ["etat"] = "etat", ["state"] = "etat",
        };
        string[] withValue = ["serveur", "intervalle", "etat"];
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            string raw = args[i].TrimStart('-', '/');
            if (!aliases.TryGetValue(raw, out string? name))
            {
                throw new ArgumentException("Option inconnue : " + args[i] + " (options : --serveur URL, --une-fois, --intervalle N, --diagnostic, --desinstaller, --etat DOSSIER)");
            }

            if (withValue.Contains(name))
            {
                if (i + 1 >= args.Length)
                {
                    throw new ArgumentException("Valeur manquante pour --" + name);
                }

                options[name] = args[++i];
            }
            else
            {
                options[name] = "true";
            }
        }

        return options;
    }
}
