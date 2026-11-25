using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SigMgr.Agent;
using SigMgr.Windows;

namespace SigMgr.Agent.Host;

/// <summary>
/// Agent de poste Signature Manager pour Outlook classique (CR-001).
/// <code>
/// SignatureManagerAgent                     double-clic : démarre l'agent en arrière-plan, sans fenêtre (icône à côté de l'horloge) ;
///                                           depuis une invite de commandes : tourne en continu dans cette fenêtre
/// SignatureManagerAgent --fenetre           tourne en continu dans une fenêtre de messages (diagnostic : la fermer arrête l'agent)
/// SignatureManagerAgent --installer [--console URL] [--cle CLÉ --empreinte EMPREINTE]  installe l'agent pour l'utilisateur : démarrage automatique sans fenêtre
///                                           (clé et empreinte : console partagée, commande à copier depuis la console)
/// SignatureManagerAgent --arriere-plan      mode sans fenêtre (lancé par le démarrage automatique), avec une icône à côté de l'horloge
///                                           (« Mes coordonnées… », « Ouvrir la console de signatures » si la console est sur ce PC, état)
/// SignatureManagerAgent --une-fois          un seul cycle, puis s'arrête
/// SignatureManagerAgent --diagnostic        affiche ce que l'agent voit d'Outlook (à envoyer au support)
/// SignatureManagerAgent --desinstaller      retire le démarrage automatique, les signatures installées, et rétablit les réglages d'origine
/// SignatureManagerAgent --mes-coordonnees   (alias --my-details) fenêtre « Mes coordonnées » (raccourci du menu Démarrer) : la personne
///                                           complète ou corrige les informations de sa signature ; sans fenêtre de messages
///   [--invitation]                          ouverte par l'agent lui-même, une fois, quand la console signale une fiche absente ou incomplète
/// Options : --serveur http://127.0.0.1:5080   --intervalle 60   --etat DOSSIER
/// </code>
/// « Mes coordonnées » : l'agent se présente à la console (comptes Outlook actuels du PC), démarre un relais local
/// (http://127.0.0.1:PORT/ouvrir?t=JETON, à usage unique) et ouvre Microsoft Edge en mode application (sinon le navigateur
/// par défaut) ; il s'arrête quand la fenêtre est fermée ou après quelques minutes sans nouvelles d'elle.
/// </summary>
public static partial class Program
{
    private static readonly object LogGate = new();
    private static string? logFile;

    public static int Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("L'agent Signature Manager fonctionne sous Windows, avec Outlook classique.");
            return 2;
        }

        // Démarrage automatique et « Mes coordonnées » : aucune fenêtre de messages. Double-clic : l'agent démarre en
        // arrière-plan comme une application (icône à côté de l'horloge) — plus de fenêtre noire qu'on fermerait par
        // erreur. --fenetre : l'ancienne fenêtre de messages (diagnostic).
        string[] normalized = [.. args.Select(a => "--" + a.TrimStart('-', '/'))];
        switch (LocalConsoleLayout.DecideLaunch(normalized, SilentOptions, ConsoleWindow.HasParentConsole))
        {
            case LaunchKind.Background:
                ConsoleWindow.Hide();
                break;
            case LaunchKind.Application:
                ConsoleWindow.Hide();
                return StartInBackground();
            default:
                ConsoleWindow.Show();
                break;
        }

        Dictionary<string, string> options;
        try
        {
            options = Parse(args);
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            ConsoleWindow.PauseIfCreated();
            return 2;
        }

        return Run(options);
    }

    private static readonly string[] SilentOptions = ["--arriere-plan", "--background", "--mes-coordonnees", "--my-details"];

    /// <summary>
    /// Double-clic sur l'agent : il tourne en arrière-plan, sans fenêtre (icône à côté de l'horloge). S'il tourne déjà, on
    /// le dit simplement ; sinon on le démarre, détaché, et on dit où le trouver.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static int StartInBackground()
    {
        const string Title = "Signature Manager";
        using (Mutex? probe = Installation.AcquireInstance())
        {
            if (probe is null)
            {
                MessageWindow.Information("L'agent Signature Manager tourne déjà en arrière-plan : son icône (enveloppe bleue) est à côté de l'horloge, "
                    + "parfois derrière la petite flèche « ^ ». Clic droit sur l'icône : « Mes coordonnées… », « Ouvrir la console de signatures ».", Title);
                return 0;
            }

            probe.ReleaseMutex();
        }

        string? executable = Environment.ProcessPath;
        if (executable is null)
        {
            return 1;
        }

        try
        {
            var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(executable)! };
            info.ArgumentList.Add("--arriere-plan");
            Process.Start(info)?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            MessageWindow.Warning("L'agent Signature Manager n'a pas pu démarrer : " + ex.Message, Title);
            return 1;
        }

        MessageWindow.Information("L'agent Signature Manager tourne maintenant en arrière-plan, sans fenêtre : son icône (enveloppe bleue) est à côté de l'horloge, "
            + "parfois derrière la petite flèche « ^ »."
            + (Installation.IsInstalled() ? string.Empty : " Pour qu'il démarre tout seul à chaque ouverture de session : double-cliquez sur « Installer l'agent »."), Title);
        return 0;
    }

    [SupportedOSPlatform("windows")]
    private static int Run(Dictionary<string, string> options)
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string state = options.GetValueOrDefault("etat") ?? AgentLayout.StateDirectory(localAppData);
        Directory.CreateDirectory(state);
        logFile = Path.Combine(state, "agent.log");
        if (options.ContainsKey("installer"))
        {
            int installed = Installation.Install(options.GetValueOrDefault("console") ?? options.GetValueOrDefault("serveur"), options.GetValueOrDefault("cle"), options.GetValueOrDefault("empreinte"), state, Log);
            ConsoleWindow.PauseIfCreated();
            return installed;
        }

        var host = new WindowsOutlookHost();
        bool explicitServer = options.ContainsKey("serveur");
        Uri serverUri = explicitServer ? new Uri(options["serveur"]) : AgentLayout.ResolveConsole(state, localAppData);

        if (options.ContainsKey("diagnostic"))
        {
            return Diagnostic(host, state, serverUri);
        }

        if (options.ContainsKey("mes-coordonnees"))
        {
            return MyDetails(host, state, serverUri, options.ContainsKey("invitation"));
        }

        if (options.ContainsKey("desinstaller"))
        {
            Installation.RemoveAutoStart(Log);
        }

        bool continuous = !options.ContainsKey("desinstaller") && !options.ContainsKey("une-fois");
        using Mutex? instance = continuous ? Installation.AcquireInstance() : null;
        if (continuous && instance is null)
        {
            // Un agent tourne déjà (installé, en arrière-plan) : on montre ce qu'il fait, sans en lancer un second.
            if (!options.ContainsKey("arriere-plan"))
            {
                Console.WriteLine("L'agent Signature Manager fonctionne déjà en arrière-plan sur ce PC : il n'y a rien à faire.");
                Console.WriteLine("Ce qu'il a fait récemment :");
                foreach (string line in LogTail(state, 15))
                {
                    Console.WriteLine("  " + line);
                }

                ConsoleWindow.PauseIfCreated();
            }

            return 0;
        }

        var server = Connect(serverUri, state);
        var runner = new AgentRunner(host, server, state, Log) { TrustNewConsole = TrustNewConsole(serverUri, state, localAppData) };
        try
        {
            int result = Loop(options, host, state, localAppData, ref server, ref runner, serverUri, explicitServer);
            if (!continuous)
            {
                ConsoleWindow.PauseIfCreated();
            }

            return result;
        }
        finally
        {
            server.Dispose();
            instance?.ReleaseMutex();
        }
    }

    /// <summary>Accès à la console : identifiants du poste et empreinte du certificat (console partagée), rien en mode poste.</summary>
    private static HttpAgentServer Connect(Uri console, string state) =>
        new(console, TimeSpan.FromSeconds(15), state, AgentConfig.Load(state).CertificatePin, Log);

    /// <summary>
    /// Console réinstallée (nouvelle clé) : reconnue seulement en mode poste — console sur ce PC, agent sans enrôlement — et
    /// si c'est bien celle de cet utilisateur (identité notée dans son profil). Console partagée : jamais (refus signalé).
    /// </summary>
    private static Func<AgentBootstrap, bool>? TrustNewConsole(Uri console, string state, string localAppData) =>
        console.IsLoopback && AgentCredentials.Load(state).IsEmpty && AgentConfig.Load(state).CertificatePin is null
            ? bootstrap => AgentLayout.IsLocalConsole(bootstrap, localAppData)
            : null;

    /// <summary>Dernières lignes du journal de l'agent (lecture partagée : l'agent peut être en train d'écrire).</summary>
    private static List<string> LogTail(string state, int count)
    {
        string journal = Path.Combine(state, "agent.log");
        if (!File.Exists(journal))
        {
            return [];
        }

        try
        {
            using var stream = new FileStream(journal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return [.. reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).TakeLast(count)];
        }
        catch (IOException ex)
        {
            return ["(journal illisible pour l'instant : " + ex.Message + ")"];
        }
    }

    [SupportedOSPlatform("windows")]
    private static int Loop(Dictionary<string, string> options, WindowsOutlookHost host, string state, string localAppData, ref HttpAgentServer server, ref AgentRunner runner, Uri serverUri, bool explicitServer)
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
        Console.WriteLine("Fermer cette fenêtre arrête l'agent. Pour qu'il tourne en arrière-plan, sans fenêtre : double-cliquez sur SignatureManagerAgent.exe (sans option) ou sur « Installer l'agent ».");
        if (!Installation.IsInstalled())
        {
            Console.WriteLine("Pour que l'agent démarre tout seul avec Windows, sans fenêtre : double-cliquez sur « Installer l'agent ».");
        }

        Console.WriteLine();
        Log(options.ContainsKey("arriere-plan") ? "Agent démarré (arrière-plan)." : "Agent démarré.");
        using EventWaitHandle stopSignal = Installation.StopSignal();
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

        // Suivi des envois dans Outlook (boîte partagée choisie dans « De » ; contrôle de la signature en mode strict) : suit
        // l'agent courant, même s'il est recréé (console trouvée ailleurs).
        AgentRunner active = runner;
        using var guard = new OutlookSendGuard(() => active, Log);
        // L'état du contrôle à l'envoi part dans le compte rendu de chaque cycle (écran « Postes » de la console).
        Func<bool, AgentSendCheck> probe = enabled =>
        {
            guard.Update(enabled || active.SendGuardWanted);
            return guard.Status;
        };
        runner.SendCheckProbe = probe;
        // Invitation à compléter ses coordonnées : fenêtre « Mes coordonnées » ouverte une fois par compte (agent en continu seulement).
        Func<IReadOnlyList<string>, bool> invite = _ => LaunchDetailsWindow(options, explicitServer, invitation: true);
        runner.DetailsInvitation = invite;

        // « Aujourd'hui je travaille pour… » (icône) : le choix est appliqué par cette boucle, aussitôt, sans la console.
        var dayRequests = new ConcurrentQueue<(string Address, string? VariantId)>();
        using var chosen = new AutoResetEvent(false);

        // En arrière-plan (démarrage automatique) : icône à côté de l'horloge. Pas d'icône dans la fenêtre de messages (double-clic).
        Uri consoleUri = serverUri;
        using TrayIcon? tray = options.ContainsKey("arriere-plan")
            ? TrayIcon.Start(LocalConsoleLayout.Access(serverUri) != ConsoleAccess.Hidden,
                () => LaunchDetailsWindow(options, explicitServer, invitation: false),
                () => OpenConsole(consoleUri),
                (address, variantId) =>
                {
                    dayRequests.Enqueue((address, variantId));
                    chosen.Set();
                },
                Log)
            : null;
        bool contactConsole = true;
        bool consoleReached = false;
        bool waiting = true;
        DateTimeOffset? nextChange = null;
        while (true)
        {
            try
            {
                CycleReport? chosenReport = null;
                while (dayRequests.TryDequeue(out (string Address, string? VariantId) request))
                {
                    chosenReport = runner.ChooseForToday(request.Address, request.VariantId) ?? chosenReport;
                }

                // Choix du jour appliqué : vérification locale, la console n'est pas contactée à ce passage.
                bool contacted = contactConsole && chosenReport is null;
                CycleReport report = chosenReport ?? runner.RunCycle(contacted);
                if (!report.ConsoleReached && contacted && !explicitServer && AgentLayout.ResolveConsole(state, localAppData) is var found && found != serverUri)
                {
                    // Console relancée sur une autre adresse : on la rejoint aussitôt.
                    serverUri = found;
                    server.Dispose();
                    server = Connect(serverUri, state);
                    runner = new AgentRunner(host, server, state, Log)
                    {
                        SendCheckProbe = probe,
                        TrustNewConsole = TrustNewConsole(serverUri, state, localAppData),
                        DetailsInvitation = invite,
                    };
                    active = runner;
                    consoleUri = serverUri;
                    tray?.OfferConsole(LocalConsoleLayout.Access(serverUri) != ConsoleAccess.Hidden);
                    Log("Console trouvée à l'adresse " + serverUri + ".");
                    report = runner.RunCycle();
                }

                // Vérification locale (signature modifiée dans Outlook, choix du jour) : la console n'a pas été contactée, son état est inchangé.
                consoleReached = contacted ? report.ConsoleReached : consoleReached;
                Guide(report);
                guard.Update(runner.SendGuardWanted);
                waiting = !report.ConsoleReached || report.AppliedVersion == 0 || report.Accounts.Count == 0
                    || report.Accounts.Any(a => a.Status == AgentAccountState.Unknown)
                    // Outlook pas encore rejoint : nouvel essai rapide (un envoi pourrait sinon échapper au contrôle).
                    || (runner.SendCheckEnabled && !guard.Attached);
                nextChange = report.NextChange;
                tray?.SetChoices(report.DayChoices);
                tray?.SetStatus(TrayStatus.Describe(report, consoleReached, NextWait(waiting ? quick : interval, nextChange)));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // L'agent ne s'arrête jamais sur une erreur : la signature installée reste en place, nouvel essai au prochain cycle.
                Log("Erreur pendant la vérification (" + ex.GetType().Name + ") : " + ex.Message + " — nouvel essai au prochain cycle.");
                waiting = true;
                nextChange = null;
                tray?.SetStatus(TrayStatus.Failure(TimeSpan.FromSeconds(quick)));
            }

            // Réveil au plus tard au changement prévu (minuit : jour de la semaine, choix du jour oublié ; début ou fin d'une
            // période), même sans nouvelle publication.
            int signal = WaitHandle.WaitAny([stop, stopSignal, changed, chosen], NextWait(waiting ? quick : interval, nextChange));
            if (signal is 0 or 1)
            {
                Log(signal == 1 ? "Agent arrêté (mise à jour ou désinstallation)." : "Agent arrêté.");
                return 0;
            }

            contactConsole = signal == WaitHandle.WaitTimeout;
            if (signal == 2)
            {
                Thread.Sleep(500); // laisser l'écriture en cours se terminer
            }
        }
    }

    /// <summary>Attente avant la prochaine vérification : l'intervalle habituel, ou moins si un changement est prévu avant.</summary>
    private static TimeSpan NextWait(int seconds, DateTimeOffset? nextChange)
    {
        TimeSpan wait = TimeSpan.FromSeconds(seconds);
        if (nextChange is { } next)
        {
            // Une seconde après le changement : la vérification tombe bien du bon côté de minuit.
            TimeSpan until = next - DateTimeOffset.UtcNow + TimeSpan.FromSeconds(1);
            if (until < wait)
            {
                wait = until < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : until;
            }
        }

        return wait;
    }

    /// <summary>
    /// Fenêtre « Mes coordonnées » : présentation à la console (comptes Outlook actuels de ce PC, sans rien installer),
    /// relais local, puis fenêtre du navigateur ; rend la main quand la fenêtre est fermée (ou oubliée quelques minutes).
    /// </summary>
    /// <param name="invitation">Ouverte par l'agent (fiche incomplète) : en cas de problème, rien n'est affiché.</param>
    [SupportedOSPlatform("windows")]
    private static int MyDetails(WindowsOutlookHost host, string state, Uri serverUri, bool invitation)
    {
        using HttpAgentServer server = Connect(serverUri, state);
        try
        {
            new AgentRunner(host, server, state, Log).CheckInOnly();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            Log("« Mes coordonnées » : console injoignable (" + ex.GetType().Name + ").");
            if (!invitation)
            {
                ShowMessage(ex is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized }
                    ? "Ce PC n'est pas autorisé par la console de signature. Prévenez la personne qui gère les signatures de votre organisation."
                    : serverUri.IsLoopback
                        ? "La console Signature Manager n'est pas ouverte sur ce PC. Ouvrez « Signature Manager (console) » dans le menu Démarrer "
                            + "(ou lancez SignatureManager.exe), puis rouvrez « Mes coordonnées »."
                        : "La console de signature ne répond pas pour l'instant. Réessayez dans un moment ; si cela continue, prévenez la personne qui gère les signatures de votre organisation.");
            }

            return 3;
        }

        DetailsRelay relay = DetailsRelay.Start(server, new DetailsRelayOptions { Invitation = invitation, Log = Log });
        try
        {
            if (!OpenWindow(relay.StartUrl))
            {
                if (!invitation)
                {
                    ShowMessage("Impossible d'ouvrir le navigateur pour afficher « Mes coordonnées ». Réessayez, ou prévenez la personne qui gère les signatures de votre organisation.");
                }

                return 4;
            }

            Log("Fenêtre « Mes coordonnées » ouverte" + (invitation ? " (invitation à compléter la fiche)." : "."));
            relay.Completion.GetAwaiter().GetResult();
            return 0;
        }
        finally
        {
            relay.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    /// <summary>
    /// Ouvre la page : Microsoft Edge en mode application (petite fenêtre sans barre d'adresse) s'il est présent, sinon le
    /// navigateur par défaut.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static bool OpenWindow(Uri url)
    {
        string[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        ];
        string? edge = roots.Where(r => r.Length > 0).Select(r => Path.Combine(r, "Microsoft", "Edge", "Application", "msedge.exe")).FirstOrDefault(File.Exists);
        if (edge is not null)
        {
            try
            {
                var info = new ProcessStartInfo(edge) { UseShellExecute = false };
                info.ArgumentList.Add("--app=" + url.AbsoluteUri);
                info.ArgumentList.Add("--window-size=780,900");
                Process.Start(info)?.Dispose();
                return true;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Log("Microsoft Edge n'a pas pu être lancé (" + ex.Message + ") : navigateur par défaut.");
            }
        }

        try
        {
            Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log("Navigateur introuvable pour « Mes coordonnées » (" + ex.Message + ").");
            return false;
        }
    }

    /// <summary>
    /// Lance la fenêtre « Mes coordonnées » (nouveau processus, comme le raccourci du menu Démarrer : l'agent continue sans
    /// l'attendre) ; <paramref name="invitation"/> : ouverte par l'agent lui-même (fiche incomplète).
    /// </summary>
    private static bool LaunchDetailsWindow(Dictionary<string, string> options, bool explicitServer, bool invitation)
    {
        string? executable = Environment.ProcessPath;
        if (executable is null)
        {
            return false;
        }

        var info = new ProcessStartInfo(executable) { UseShellExecute = false };
        info.ArgumentList.Add("--mes-coordonnees");
        if (invitation)
        {
            info.ArgumentList.Add("--invitation");
        }

        if (options.TryGetValue("etat", out string? folder))
        {
            info.ArgumentList.Add("--etat");
            info.ArgumentList.Add(folder);
        }

        if (explicitServer)
        {
            info.ArgumentList.Add("--serveur");
            info.ArgumentList.Add(options["serveur"]);
        }

        using Process? process = Process.Start(info);
        return process is not null;
    }

    /// <summary>
    /// « Ouvrir la console de signatures » (icône de la zone de notification) : la console installée sur ce PC s'en charge
    /// (<c>--ouvrir</c> : elle démarre en arrière-plan si besoin, puis s'ouvre) ; sinon la console qui répond est ouverte dans
    /// le navigateur ; sinon SignatureManager.exe posé à côté de l'agent. Jamais pour une console partagée sur un serveur.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static void OpenConsole(Uri console)
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string installed = LocalConsoleLayout.InstalledExecutable(localAppData);
        string? folder = Path.GetDirectoryName(Environment.ProcessPath);
        string? sibling = folder is null ? null : Path.Combine(folder, LocalConsoleLayout.ExecutableName);
        ConsoleOpening plan = LocalConsoleLayout.PlanOpening(LocalConsoleLayout.Access(console), File.Exists(installed), () => ConsoleAnswers(console),
            sibling is not null && File.Exists(sibling));
        Log("Icône : « Ouvrir la console de signatures » (" + plan + ").");
        switch (plan)
        {
            case ConsoleOpening.StartInstalled:
                StartConsole(installed);
                break;
            case ConsoleOpening.StartSibling:
                StartConsole(sibling!);
                break;
            case ConsoleOpening.OpenBrowser:
                try
                {
                    Process.Start(new ProcessStartInfo(console.AbsoluteUri) { UseShellExecute = true })?.Dispose();
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    MessageWindow.Warning("Le navigateur n'a pas pu s'ouvrir. Copiez cette adresse dans votre navigateur : " + console.AbsoluteUri, TrayStatus.Title);
                }

                break;
            case ConsoleOpening.Unavailable:
                MessageWindow.Warning("La console de signatures ne répond pas sur ce PC.\n\nPour l'installer comme une application : double-cliquez sur "
                    + "« Installer la console sur ce PC » dans le dossier Signature Manager. Ensuite, elle s'ouvre depuis le menu Démarrer "
                    + "(« Signature Manager (console) »).", TrayStatus.Title);
                break;
        }
    }

    /// <summary>La console de ce PC fait le reste (<c>--ouvrir</c>) : démarrage, attente, navigateur, message en cas d'échec.</summary>
    private static void StartConsole(string executable)
    {
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(executable)! };
        info.ArgumentList.Add(LocalConsoleLayout.OpenArgument);
        Process.Start(info)?.Dispose();
    }

    /// <summary>La console répond-elle à son adresse (délai court, sans proxy) ?</summary>
    private static bool ConsoleAnswers(Uri console)
    {
        try
        {
            using var handler = new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(3) };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(4) };
            using HttpResponseMessage response = client.GetAsync(new Uri(console, "/api/status")).GetAwaiter().GetResult();
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return false;
        }
    }

    /// <summary>Message à la personne (lancement sans fenêtre de messages, depuis le menu Démarrer).</summary>
    [SupportedOSPlatform("windows")]
    private static void ShowMessage(string text) => MessageWindow.Warning(text, "Mes coordonnées");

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
        foreach (AccountSignatureChoice choice in host.AccountSignatureChoices())
        {
            Console.WriteLine("  Compte Outlook           : " + choice.AccountKey.Split('\\')[^1] + " (" + (choice.Address ?? "adresse non lue") + ")"
                + " — nouveaux messages = " + (choice.NewSignature ?? "(aucune)") + " ; réponses = " + (choice.ReplySignature ?? "(aucune)"));
        }
        Console.WriteLine("  Console                  : " + serverUri);
        Console.WriteLine("  Dossier de l'agent       : " + state);
        AgentState saved = AgentState.Load(state);
        Console.WriteLine("  Mode strict              : " + (saved.HideOtherSignatures ? "oui" : "non") + " ; signatures installées : "
            + (saved.Installed.Count == 0 ? "aucune" : string.Join(", ", saved.Installed.Select(i => i.Name))));
        Console.WriteLine("  Signature par compte     : " + (saved.AccountDefaults is { Count: > 0 } perAccount
            ? "oui (plusieurs comptes) — " + string.Join(" ; ", perAccount.Select(a => a.Key.Split('\\')[^1] + " = " + a.Value))
            : "non (réglage commun à tous les comptes)"));
        DiagnosticDayChoices(host, state, serverUri, saved);
        Console.WriteLine("  Contrôle à l'envoi       : " + OutlookSendGuard.Probe());
        Console.WriteLine("  Agent lancé en administrateur : " + (Environment.IsPrivilegedProcess ? "oui" : "non"));
        Console.WriteLine("  Installé (démarrage auto.) : " + (Installation.IsInstalled() ? "oui (" + Installation.InstalledExecutable + ")" : "non"));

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

    /// <summary>Diagnostic : messages internes (domaines, signature interne de chaque compte) et signatures au choix du jour.</summary>
    [SupportedOSPlatform("windows")]
    private static void DiagnosticDayChoices(WindowsOutlookHost host, string state, Uri serverUri, AgentState saved)
    {
        try
        {
            using HttpAgentServer server = Connect(serverUri, state);
            var runner = new AgentRunner(host, server, state, _ => { });
            InternalOverview internals = runner.DescribeInternal();
            Console.WriteLine("  Messages internes        : " + (internals.Domains.Count == 0
                ? "aucun domaine interne publié (seul l'annuaire Exchange de l'organisation compte)"
                : internals.Domains.Count + " domaine(s) interne(s) : " + string.Join(", ", internals.Domains.Take(8)) + (internals.Domains.Count > 8 ? ", …" : string.Empty)));
            foreach (InternalSignatureInfo info in internals.Accounts)
            {
                Console.WriteLine("  Signature interne        : " + info.Account + " → " + (info.SignatureName is null
                    ? "aucune signature (règle) quand tous les destinataires sont internes"
                    : "« " + info.SignatureName + " »" + (info.VariantName is null ? string.Empty : " (" + info.VariantName + ")")));
            }

            if (internals.Accounts.Count == 0)
            {
                Console.WriteLine("  Signature interne        : aucune (même signature pour les messages internes et externes)");
            }

            IReadOnlyList<DayChoice> choices = runner.ChoicesForToday();
            if (choices.Count == 0)
            {
                Console.WriteLine("  Signature du jour        : pas de choix (une seule signature possible par compte)");
            }

            foreach (IGrouping<string, DayChoice> group in choices.GroupBy(c => c.Account, StringComparer.OrdinalIgnoreCase))
            {
                DayChoice? current = group.FirstOrDefault(c => c.IsCurrent);
                Console.WriteLine("  Signature du jour        : " + group.Key + " → « " + (current?.Name ?? "aucune") + " » "
                    + (group.Any(c => c.IsChosen) ? "(choisie par la personne pour aujourd'hui)" : "(automatique, selon le jour)")
                    + " ; au choix : " + string.Join(", ", group.Select(c => c.Name + (c.IsAutomatic ? " [prévue aujourd'hui]" : string.Empty))));
            }

            foreach (TodayChoice choice in saved.TodayChoices ?? [])
            {
                Console.WriteLine("  Choix noté               : " + choice.Address + " = " + choice.VariantId + " (le " + choice.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) + ")");
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            Console.WriteLine("  Signature du jour        : illisible pour l'instant (" + ex.GetType().Name + " : " + ex.Message + ")");
        }
    }

    private static string? lastGuidance;

    /// <summary>Ce que voit l'utilisateur dans la fenêtre : l'état et l'étape suivante, affichés seulement quand ils changent.</summary>
    private static void Guide(CycleReport report)
    {
        List<AgentAccountStatus> installed = [.. report.Accounts.Where(a => a.Status == AgentAccountState.Installed)];
        string next = "dans la console (fenêtre du navigateur), menu « Postes (Outlook) », bouton « Installer dans mon Outlook ».";
        string message;
        if (report.Refusal is not null)
        {
            message = "Attention : les signatures publiées par la console ne sont pas appliquées sur ce PC — " + report.Refusal;
        }
        else if (!report.ConsoleReached && report.AppliedVersion == 0)
        {
            message = "La console ne répond pas : lancez SignatureManager.exe (même dossier) et laissez sa fenêtre ouverte, ou ouvrez « Signature Manager (console) » "
                + "dans le menu Démarrer si elle est installée. Nouvel essai toutes les 10 secondes.";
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
            ["installer"] = "installer", ["install"] = "installer", ["arriere-plan"] = "arriere-plan", ["background"] = "arriere-plan",
            ["console"] = "console", ["cle"] = "cle", ["key"] = "cle", ["empreinte"] = "empreinte", ["fingerprint"] = "empreinte",
            ["mes-coordonnees"] = "mes-coordonnees", ["my-details"] = "mes-coordonnees", ["invitation"] = "invitation",
            ["fenetre"] = "fenetre", ["window"] = "fenetre",
        };
        string[] withValue = ["serveur", "intervalle", "etat", "console", "cle", "empreinte"];
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            string raw = args[i].TrimStart('-', '/');
            if (!aliases.TryGetValue(raw, out string? name))
            {
                throw new ArgumentException("Option inconnue : " + args[i] + " (options : --installer [--console URL] [--cle CLÉ --empreinte EMPREINTE], --une-fois, --diagnostic, --desinstaller, --mes-coordonnees [--invitation], --serveur URL, --intervalle N, --etat DOSSIER)");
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
