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
        bool explicitServer = options.ContainsKey("serveur");
        Uri serverUri = explicitServer ? new Uri(options["serveur"]) : LocalConsole();

        if (options.ContainsKey("diagnostic"))
        {
            return Diagnostic(host, state, serverUri);
        }

        var server = new HttpAgentServer(serverUri, TimeSpan.FromSeconds(15));
        var runner = new AgentRunner(host, server, state, Log);
        try
        {
            return Loop(options, host, state, ref server, ref runner, serverUri, explicitServer);
        }
        finally
        {
            server.Dispose();
        }
    }

    /// <summary>Adresse de la console de ce PC : notée par SignatureManager.exe au démarrage, sinon l'adresse par défaut.</summary>
    private static Uri LocalConsole()
    {
        try
        {
            string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SignatureManager", "console.url");
            if (File.Exists(file) && Uri.TryCreate(File.ReadAllText(file).Trim(), UriKind.Absolute, out Uri? uri)
                && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)
            {
                return uri;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // adresse par défaut
        }

        return new Uri("http://127.0.0.1:5080");
    }

    [SupportedOSPlatform("windows")]
    private static int Loop(Dictionary<string, string> options, WindowsOutlookHost host, string state, ref HttpAgentServer server, ref AgentRunner runner, Uri serverUri, bool explicitServer)
    {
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
        // Tant que la signature n'est pas en place (console fermée, rien choisi), vérification plus fréquente.
        int quick = Math.Min(10, interval);
        Console.WriteLine("Agent Signature Manager (console : " + serverUri + ")");
        Console.WriteLine("Laissez cette fenêtre ouverte (vous pouvez la réduire). Pour arrêter : fermez-la.");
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

        // Contrôle à l'envoi (mode strict) : suit l'agent courant, même s'il est recréé (console trouvée ailleurs).
        AgentRunner active = runner;
        using var guard = new OutlookSendGuard(() => active, Log);
        bool contactConsole = true;
        bool waiting = true;
        while (true)
        {
            try
            {
                CycleReport report = runner.RunCycle(contactConsole);
                if (!report.ConsoleReached && contactConsole && !explicitServer && LocalConsole() is var found && found != serverUri)
                {
                    // Console relancée sur une autre adresse : on la rejoint aussitôt.
                    serverUri = found;
                    server.Dispose();
                    server = new HttpAgentServer(serverUri, TimeSpan.FromSeconds(15));
                    runner = new AgentRunner(host, server, state, Log);
                    active = runner;
                    Log("Console trouvée à l'adresse " + serverUri + ".");
                    report = runner.RunCycle();
                }

                Guide(report);
                guard.Update(runner.SendCheckEnabled);
                waiting = !report.ConsoleReached || report.AppliedVersion == 0 || report.Accounts.Count == 0
                    || report.Accounts.Any(a => a.Status == AgentAccountState.Unknown)
                    // Outlook pas encore rejoint : nouvel essai rapide (un envoi pourrait sinon échapper au contrôle).
                    || (runner.SendCheckEnabled && !guard.Attached);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Log("Erreur pendant la vérification (" + ex.GetType().Name + ") : " + ex.Message + " — nouvel essai au prochain cycle.");
            }

            int signal = WaitHandle.WaitAny([stop, changed], TimeSpan.FromSeconds(waiting ? quick : interval));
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
        AgentState saved = AgentState.Load(state);
        Console.WriteLine("  Mode strict              : " + (saved.HideOtherSignatures ? "oui" : "non") + " ; signatures installées : "
            + (saved.Installed.Count == 0 ? "aucune" : string.Join(", ", saved.Installed.Select(i => i.Name))));
        Console.WriteLine("  Contrôle à l'envoi       : " + OutlookSendGuard.Probe());
        Console.WriteLine("  Agent lancé en administrateur : " + (Environment.IsPrivilegedProcess ? "oui" : "non"));

        // Dernières lignes du journal de l'agent (sans contenu de message).
        string journal = Path.Combine(state, "agent.log");
        if (File.Exists(journal))
        {
            Console.WriteLine();
            Console.WriteLine("Dernières lignes du journal de l'agent :");
            try
            {
                using var stream = new FileStream(journal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                foreach (string line in reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).TakeLast(40))
                {
                    Console.WriteLine("  " + line);
                }
            }
            catch (IOException ex)
            {
                Console.WriteLine("  (journal illisible pour l'instant : " + ex.Message + ")");
            }
        }

        return 0;
    }

    private static string? lastGuidance;

    /// <summary>Ce que voit l'utilisateur dans la fenêtre : l'état et l'étape suivante, affichés seulement quand ils changent.</summary>
    private static void Guide(CycleReport report)
    {
        List<AgentAccountStatus> installed = [.. report.Accounts.Where(a => a.Status == AgentAccountState.Installed)];
        string next = "dans la console (fenêtre du navigateur), menu « Postes (Outlook) », bouton « Installer dans mon Outlook ».";
        string message;
        if (!report.ConsoleReached && report.AppliedVersion == 0)
        {
            message = "La console ne répond pas : lancez SignatureManager.exe (même dossier) et laissez sa fenêtre ouverte. Nouvel essai toutes les 10 secondes.";
        }
        else if (report.Accounts.Count == 0)
        {
            message = "Aucun compte de messagerie trouvé dans Outlook classique sur ce PC. Ouvrez Outlook une fois avec votre compte, puis relancez l'agent.";
        }
        else if (installed.Count > 0)
        {
            message = "C'est fait : signature installée dans Outlook pour " + string.Join(", ", installed.Select(a => a.Account))
                + ". Fermez complètement Outlook, rouvrez-le, puis cliquez sur « Nouveau message »."
                + (report.ConsoleReached ? string.Empty : " (Console fermée : la signature reste en place et protégée.)");
        }
        else if (report.Accounts.All(a => a.Status == AgentAccountState.NoSignature))
        {
            message = "La règle de cette adresse est « aucune signature » : rien n'est installé. Pour en changer : " + next;
        }
        else
        {
            message = "Agent connecté. Adresse trouvée dans votre Outlook : " + string.Join(", ", report.Accounts.Select(a => a.Account))
                + ". Étape suivante : " + next;
        }

        if (message != lastGuidance)
        {
            lastGuidance = message;
            Log(message);
        }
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
