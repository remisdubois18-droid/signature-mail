using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SigMgr.Agent;
using SigMgr.Server.Poste;
using SigMgr.Server.Security;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// Programmes du PC comme des applications ordinaires : console de ce PC installée pour l'utilisateur (menu Démarrer,
/// démarrage sans fenêtre, une seule à la fois) et icône de l'agent dans la zone de notification. Ce qui est testable hors
/// Windows : la ligne de commande, les textes de l'icône, les décisions (console locale ou non, déjà en marche ou non).
/// </summary>
public sealed class ArrierePlanTests : IClassFixture<ServerFixture>
{
    private readonly ServerFixture fixture;

    public ArrierePlanTests(ServerFixture fixture) => this.fixture = fixture;

    private static readonly Uri Local = new("http://127.0.0.1:5080");

    private static string Status(string workspace) =>
        System.Text.Json.JsonSerializer.Serialize(new { installationId = "abc", keyId = "k", workspace, persons = 7 });

    // ---------- Ligne de commande de la console ----------

    [Fact]
    public void Nouvelles_options_de_la_console_du_PC()
    {
        Assert.Equal(ServerCommand.InstallPoste, Program.ParseArguments(["--installer-poste"]).Command);
        Assert.Equal(ServerCommand.UninstallPoste, Program.ParseArguments(["--desinstaller-poste"]).Command);
        Assert.Equal(ServerCommand.OpenPoste, Program.ParseArguments(["--ouvrir"]).Command);

        ServerOptions background = Program.ParseArguments(["--arriere-plan"]);
        Assert.Equal(ServerCommand.Run, background.Command);
        Assert.Equal(ConsoleMode.Poste, background.Mode);
        Assert.True(background.Background);
        Assert.False(background.OpenBrowser);
        Assert.Equal(5080, background.Port);
        // Mêmes données qu'un lancement par double-clic : rien n'est perdu en passant à l'installation.
        Assert.Equal(ServerOptions.DefaultWorkspace(), background.WorkspaceDirectory);
        Assert.Equal(ServerOptions.DefaultWorkspace(), Program.ParseArguments([]).WorkspaceDirectory);

        Assert.Equal("essai", Path.GetFileName(Program.ParseArguments(["--arriere-plan", "--workspace", "essai"]).WorkspaceDirectory));
        Assert.False(Program.ParseArguments([]).Background);
        Assert.True(Program.ParseArguments([]).OpenBrowser);
    }

    [Fact]
    public void La_console_partagee_ne_se_lance_pas_en_arriere_plan_de_poste()
    {
        Assert.Throws<ArgumentException>(() => Program.ParseArguments(["--serveur", "--arriere-plan"]));
        Assert.Throws<ArgumentException>(() => Program.ParseArguments(["--ouvrir", "--serveur"]));
        Assert.Throws<ArgumentException>(() => Program.ParseArguments(["--installer-poste", "--serveur"]));
        // Le service Windows et son installation sont inchangés.
        Assert.Equal(ServerCommand.InstallService, Program.ParseArguments(["--installer-service"]).Command);
        Assert.False(Program.ParseArguments(["--service"]).Background);
    }

    [Fact]
    public void Fenetre_de_messages_seulement_quand_on_lance_la_console_a_la_main()
    {
        Assert.True(Program.RunsWithoutWindow(["--arriere-plan"]));
        Assert.True(Program.RunsWithoutWindow(["--ouvrir"]));
        Assert.True(Program.RunsWithoutWindow(["--service", "--donnees", "x"]));
        Assert.False(Program.RunsWithoutWindow([]));
        Assert.False(Program.RunsWithoutWindow(["--serveur"]));
        Assert.False(Program.RunsWithoutWindow(["--installer-poste"]));
        Assert.False(Program.RunsWithoutWindow(["--desinstaller-poste"]));
        Assert.False(Program.RunsWithoutWindow(["--installer-service", "--port", "5443"]));
    }

    [Fact]
    public void Emplacements_de_la_console_installee()
    {
        string root = Path.Combine("C:", "Users", "marie", "AppData", "Local");
        Assert.Equal(Path.Combine(root, "SignatureManager", "console", "SignatureManager.exe"), LocalConsoleLayout.InstalledExecutable(root));
        Assert.Equal(Path.Combine(root, "SignatureManager", "console.url"), LocalConsoleLayout.NotedUrlPath(root));
        Assert.Equal(Path.Combine(root, "SignatureManager", "console.log"), LocalConsoleLayout.LogPath(root));
        Assert.Equal("\"C:\\Signature Manager\\SignatureManager.exe\" --arriere-plan", LocalConsoleLayout.AutoStartCommand(@"C:\Signature Manager\SignatureManager.exe"));
        Assert.NotEqual(AgentLayout.AutoStartName, LocalConsoleLayout.AutoStartName);
        Assert.Equal("Signature Manager (console).lnk", LocalConsoleLayout.ShortcutFileName);
    }

    // ---------- Console déjà en marche : où la chercher, comment la reconnaître ----------

    [Fact]
    public void Adresses_essayees_adresse_notee_puis_port_par_defaut()
    {
        Assert.Equal([new Uri("http://127.0.0.1:5123"), Local], LocalConsole.Candidates("http://127.0.0.1:5123\r\n", 5080));
        Assert.Equal([Local], LocalConsole.Candidates("http://127.0.0.1:5080", 5080));
        Assert.Equal([Local], LocalConsole.Candidates(null, 5080));
        Assert.Equal([Local], LocalConsole.Candidates("n'importe quoi", 5080));
        // Une adresse notée qui n'est pas celle de ce PC, ou en HTTPS (console partagée), n'est pas essayée.
        Assert.Equal([Local], LocalConsole.Candidates("http://serveur.exemple.local:5080", 5080));
        Assert.Equal([Local], LocalConsole.Candidates("https://localhost:5443", 5080));
        Assert.Equal([new Uri("http://127.0.0.1:5123")], LocalConsole.Candidates("http://127.0.0.1:5123", 0));
    }

    [Fact]
    public void Reconnait_la_console_de_ces_donnees_seulement()
    {
        string workspace = Path.Combine(Path.GetTempPath(), "sigmgr-poste");
        Assert.True(LocalConsole.ServesWorkspace(Status(workspace), workspace));
        Assert.True(LocalConsole.ServesWorkspace(Status(workspace + Path.DirectorySeparatorChar), workspace));
        Assert.False(LocalConsole.ServesWorkspace(Status(Path.Combine(Path.GetTempPath(), "autre")), workspace));
        Assert.False(LocalConsole.ServesWorkspace("""{"workspace":"x"}""", "x"));
        Assert.False(LocalConsole.ServesWorkspace("<html>autre programme</html>", workspace));
        Assert.False(LocalConsole.ServesWorkspace("[]", workspace));
        Assert.False(LocalConsole.ServesWorkspace(null, workspace));
    }

    [Fact]
    public async Task Cherche_la_premiere_adresse_qui_repond_avec_ces_donnees()
    {
        string workspace = Path.Combine(Path.GetTempPath(), "sigmgr-poste");
        var noted = new Uri("http://127.0.0.1:5123");
        var asked = new List<Uri>();
        Uri? found = await LocalConsole.FindAsync([noted, Local], workspace, (uri, _) =>
        {
            asked.Add(uri);
            return Task.FromResult<string?>(uri == noted ? Status(Path.Combine(Path.GetTempPath(), "essai-e2e")) : Status(workspace));
        });
        Assert.Equal(Local, found);
        Assert.Equal([noted, Local], asked);

        Assert.Null(await LocalConsole.FindAsync([noted, Local], workspace, (_, _) => Task.FromResult<string?>(null)));
    }

    [Fact]
    public async Task Ne_demarre_pas_deux_fois()
    {
        int probes = 0;
        Task<Uri?> NoneRunning()
        {
            probes++;
            return Task.FromResult<Uri?>(null);
        }

        Assert.True(await LocalConsole.ShouldStartAsync(claimed: true, NoneRunning));
        Assert.Equal(1, probes);

        // Une autre console de ces données tient la place (double-clic, arrière-plan) : rien n'est démarré, sans même chercher.
        Assert.False(await LocalConsole.ShouldStartAsync(claimed: false, NoneRunning));
        Assert.Equal(1, probes);

        // Une version précédente (sans marqueur) répond déjà sur ce PC.
        Assert.False(await LocalConsole.ShouldStartAsync(claimed: true, () => Task.FromResult<Uri?>(Local)));
    }

    [Fact]
    public async Task Attend_que_la_console_reponde_puis_abandonne()
    {
        int calls = 0;
        Uri? found = await LocalConsole.WaitAsync(_ => Task.FromResult(++calls == 3 ? Local : null), () => false,
            TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(500), (_, _) => Task.CompletedTask);
        Assert.Equal(Local, found);
        Assert.Equal(3, calls);

        // Programme lancé arrêté en erreur : on n'attend pas les 30 secondes.
        calls = 0;
        Assert.Null(await LocalConsole.WaitAsync(_ => Task.FromResult<Uri?>(null), () => ++calls >= 2,
            TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(500), (_, _) => Task.CompletedTask));
        Assert.Equal(2, calls);

        // Délai écoulé : 30 s par pas de 10 s = 1 essai, puis 3 nouveaux essais.
        calls = 0;
        Assert.Null(await LocalConsole.WaitAsync(_ =>
        {
            calls++;
            return Task.FromResult<Uri?>(null);
        }, () => false, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(10), (_, _) => Task.CompletedTask));
        Assert.Equal(4, calls);
    }

    [Fact]
    public void Une_seule_console_par_dossier_de_donnees_dans_la_session()
    {
        string workspace = Path.Combine(Path.GetTempPath(), "SigMgr-Poste");
        string name = LocalConsole.InstanceName(workspace);
        Assert.StartsWith(@"Local\SignatureManagerConsole-", name, StringComparison.Ordinal);
        Assert.Equal(name, LocalConsole.InstanceName(workspace + Path.DirectorySeparatorChar));
        Assert.Equal(name, LocalConsole.InstanceName(workspace.ToUpperInvariant()));
        Assert.NotEqual(name, LocalConsole.InstanceName(Path.Combine(Path.GetTempPath(), "autre")));
        Assert.NotEqual(name, LocalConsole.BackgroundStopName(workspace));
        Assert.StartsWith(name, LocalConsole.BackgroundStopName(workspace), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reconnait_une_vraie_console_qui_tourne()
    {
        // Le vrai /api/status : mêmes noms de champs que ceux attendus par --ouvrir et --arriere-plan.
        Assert.Equal(fixture.BaseAddress, await LocalConsole.FindAsync([fixture.BaseAddress], fixture.Workspace, LocalConsole.ReadStatusAsync, TestContext.Current.CancellationToken));
        Assert.Null(await LocalConsole.FindAsync([fixture.BaseAddress], Path.Combine(Path.GetTempPath(), "autres-donnees"), LocalConsole.ReadStatusAsync, TestContext.Current.CancellationToken));
        Assert.False(LocalConsole.IsPortFree(fixture.BaseAddress.Port));

        // Rien n'écoute : réponse immédiate, sans attendre de délai réseau.
        int free = FreePort();
        Assert.True(LocalConsole.IsPortFree(free));
        Assert.Null(await LocalConsole.ReadStatusAsync(new Uri("http://127.0.0.1:" + free), TestContext.Current.CancellationToken));
    }

    private static int FreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    // ---------- Icône de l'agent : « Ouvrir la console de signatures » ----------

    [Fact]
    public void La_console_n_est_proposee_que_sur_ce_PC()
    {
        Assert.Equal(ConsoleAccess.OpenOrStart, LocalConsoleLayout.Access(Local));
        Assert.Equal(ConsoleAccess.OpenOrStart, LocalConsoleLayout.Access(new Uri("http://localhost:5123")));
        Assert.Equal(ConsoleAccess.OpenOnly, LocalConsoleLayout.Access(new Uri("https://localhost:5443")));
        // Console partagée sur un serveur : les agents n'y envoient pas les employés.
        Assert.Equal(ConsoleAccess.Hidden, LocalConsoleLayout.Access(new Uri("https://signatures.mairie.local:5443")));
        Assert.Equal(ConsoleAccess.Hidden, LocalConsoleLayout.Access(new Uri("http://192.168.1.20:5080")));
    }

    [Fact]
    public void Ouvrir_la_console_depuis_l_icone()
    {
        bool probed = false;
        bool Answers()
        {
            probed = true;
            return true;
        }

        // Console installée : elle se démarre elle-même (--ouvrir), sans attendre ici.
        Assert.Equal(ConsoleOpening.StartInstalled, LocalConsoleLayout.PlanOpening(ConsoleAccess.OpenOrStart, installed: true, Answers, sibling: true));
        Assert.False(probed);

        // Pas installée : celle qui répond (fenêtre noire ouverte), sinon celle posée à côté de l'agent, sinon un message.
        Assert.Equal(ConsoleOpening.OpenBrowser, LocalConsoleLayout.PlanOpening(ConsoleAccess.OpenOrStart, installed: false, Answers, sibling: true));
        Assert.True(probed);
        Assert.Equal(ConsoleOpening.StartSibling, LocalConsoleLayout.PlanOpening(ConsoleAccess.OpenOrStart, installed: false, () => false, sibling: true));
        Assert.Equal(ConsoleOpening.Unavailable, LocalConsoleLayout.PlanOpening(ConsoleAccess.OpenOrStart, installed: false, () => false, sibling: false));

        // Console partagée installée sur ce même PC (HTTPS) : seulement le navigateur, jamais de démarrage.
        Assert.Equal(ConsoleOpening.OpenBrowser, LocalConsoleLayout.PlanOpening(ConsoleAccess.OpenOnly, installed: true, () => false, sibling: true));
        Assert.Equal(ConsoleOpening.None, LocalConsoleLayout.PlanOpening(ConsoleAccess.Hidden, installed: true, () => true, sibling: true));
    }

    // ---------- Icône de l'agent : ligne d'état ----------

    private static AgentAccountStatus Account(string status) => new("alice.martin@exemple.fr", "alice.martin@exemple.fr", "Signature classique", status, "détail");

    private static CycleReport Report(bool reached, long version, params string[] statuses) =>
        new(reached, version, [.. statuses.Select(Account)], 0);

    [Fact]
    public void Ligne_d_etat_courte_et_en_francais()
    {
        TimeSpan minute = TimeSpan.FromSeconds(60);
        Assert.Equal("Signature à jour (envoi n° 3)", TrayStatus.Describe(Report(true, 3, AgentAccountState.Installed), true, minute));
        Assert.Equal("Console injoignable : nouvel essai dans 1 minute", TrayStatus.Describe(Report(false, 3, AgentAccountState.Installed), false, minute));
        Assert.Equal("Console injoignable : nouvel essai dans 10 secondes", TrayStatus.Describe(Report(false, 0, "Pending"), false, TimeSpan.FromSeconds(10)));
        Assert.Equal("Aucun compte Outlook trouvé", TrayStatus.Describe(Report(true, 3), true, minute));
        Assert.Equal("Aucune signature prévue pour votre adresse", TrayStatus.Describe(Report(true, 3, AgentAccountState.NoSignature), true, minute));
        Assert.Equal("Votre adresse est inconnue de la console", TrayStatus.Describe(Report(true, 3, AgentAccountState.Unknown), true, TimeSpan.FromSeconds(10)));
        Assert.Equal("Signature non installée : nouvel essai dans 10 secondes", TrayStatus.Describe(Report(true, 3, AgentAccountState.Error), true, TimeSpan.FromSeconds(10)));
        Assert.Equal("Connecté : signature à choisir dans la console", TrayStatus.Describe(Report(true, 0, "Pending"), true, minute));
        Assert.Equal("Envoi de la console refusé : signature inchangée",
            TrayStatus.Describe(Report(true, 3, AgentAccountState.Installed) with { Refusal = "signature invalide" }, true, minute));
        Assert.Equal("Vérification impossible : nouvel essai dans 10 secondes", TrayStatus.Failure(TimeSpan.FromSeconds(10)));

        // Toutes les lignes tiennent dans l'info-bulle (127 caractères) avec le titre.
        Assert.All(new[] { TrayStatus.Starting, TrayStatus.Failure(minute), TrayStatus.Describe(Report(true, 123456, AgentAccountState.Installed), true, minute) },
            line => Assert.True(TrayStatus.Tooltip(line).Length < 80, line));
    }

    [Fact]
    public void Une_verification_locale_ne_fait_pas_croire_a_une_console_injoignable()
    {
        // Signature modifiée dans Outlook : vérification sans la console (ConsoleReached faux), la console reste « jointe ».
        Assert.Equal("Signature à jour (envoi n° 4)", TrayStatus.Describe(Report(false, 4, AgentAccountState.Installed), consoleReached: true, TimeSpan.FromSeconds(60)));
    }

    [Fact]
    public void Delais_et_info_bulle()
    {
        Assert.Equal("1 seconde", TrayStatus.Delay(TimeSpan.FromMilliseconds(200)));
        Assert.Equal("10 secondes", TrayStatus.Delay(TimeSpan.FromSeconds(10)));
        Assert.Equal("1 minute", TrayStatus.Delay(TimeSpan.FromSeconds(60)));
        Assert.Equal("1 minute", TrayStatus.Delay(TimeSpan.FromSeconds(80)));
        Assert.Equal("5 minutes", TrayStatus.Delay(TimeSpan.FromMinutes(5)));

        Assert.Equal("Signature Manager", TrayStatus.Tooltip(null));
        Assert.Equal("Signature Manager\nSignature à jour (envoi n° 3)", TrayStatus.Tooltip(" Signature à jour (envoi n° 3) "));
        string tooltip = TrayStatus.Tooltip(new string('x', 300));
        Assert.Equal(TrayStatus.TooltipLimit, tooltip.Length);
        Assert.EndsWith("…", tooltip, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new string[0], false, LaunchKind.Application)]
    [InlineData(new string[0], true, LaunchKind.Window)]
    [InlineData(new[] { "--fenetre" }, false, LaunchKind.Window)]
    [InlineData(new[] { "--arriere-plan" }, false, LaunchKind.Background)]
    [InlineData(new[] { "--ouvrir" }, true, LaunchKind.Background)]
    [InlineData(new[] { "--installer-poste" }, false, LaunchKind.Window)]
    [InlineData(new[] { "--serveur" }, true, LaunchKind.Window)]
    public void Double_clic_sans_fenetre_a_fermer_par_erreur(string[] args, bool parentConsole, LaunchKind expected)
    {
        // Double-clic (aucune option, aucune invite de commandes) : comme une application, en arrière-plan.
        Assert.Equal(expected, LocalConsoleLayout.DecideLaunch(args, Program.SilentArguments, () => parentConsole));
    }

    [Fact]
    public void Double_clic_ne_cherche_pas_l_invite_de_commandes_pour_un_lancement_sans_fenetre()
    {
        bool asked = false;
        Assert.Equal(LaunchKind.Background, LocalConsoleLayout.DecideLaunch(["--arriere-plan"], Program.SilentArguments, () => asked = true));
        Assert.False(asked);
    }
}
