using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SigMgr.Agent;

/// <summary>Ce que l'icône de l'agent propose pour la console, selon son adresse.</summary>
public enum ConsoleAccess
{
    /// <summary>Console partagée sur un serveur : rien n'est proposé (les agents ne sont pas envoyés vers la console d'administration).</summary>
    Hidden,

    /// <summary>Console locale en HTTPS (console partagée installée sur ce même PC) : ouverte dans le navigateur, jamais démarrée.</summary>
    OpenOnly,

    /// <summary>Console « mode poste » de ce PC (http://127.0.0.1) : démarrée en arrière-plan si elle ne répond pas.</summary>
    OpenOrStart,
}

/// <summary>Action choisie pour « Ouvrir la console de signatures ».</summary>
public enum ConsoleOpening
{
    /// <summary>Entrée non proposée (console partagée).</summary>
    None,

    /// <summary>Lancer la console installée sur ce PC avec <c>--ouvrir</c> (elle démarre si besoin, puis s'ouvre).</summary>
    StartInstalled,

    /// <summary>La console répond : l'ouvrir dans le navigateur par défaut.</summary>
    OpenBrowser,

    /// <summary>Console non installée : lancer SignatureManager.exe posé à côté de l'agent, avec <c>--ouvrir</c>.</summary>
    StartSibling,

    /// <summary>Aucune console à ouvrir ni à démarrer : message à la personne.</summary>
    Unavailable,
}

/// <summary>
/// Console « mode poste » installée pour l'utilisateur (sans droits d'administrateur) : emplacements et commandes partagés
/// par la console (<c>--installer-poste</c>, <c>--ouvrir</c>, <c>--arriere-plan</c>) et par l'icône de l'agent.
/// Les données restent dans <c>%LOCALAPPDATA%\SignatureManager\poste</c>, comme quand on lance SignatureManager.exe à la main.
/// </summary>
public static class LocalConsoleLayout
{
    public const string ExecutableName = "SignatureManager.exe";

    /// <summary>Nom de la valeur de démarrage automatique (clé « Run » de l'utilisateur) et de la tâche planifiée de relance.</summary>
    public const string AutoStartName = "SignatureManagerConsole";

    /// <summary>Console sans fenêtre et sans navigateur (démarrage automatique).</summary>
    public const string BackgroundArgument = "--arriere-plan";

    /// <summary>Ouvre la console dans le navigateur, en la démarrant d'abord si elle ne répond pas (raccourci du menu Démarrer).</summary>
    public const string OpenArgument = "--ouvrir";

    /// <summary>Fenêtre de messages demandée exprès (diagnostic) : l'ancien fonctionnement, fermer la fenêtre arrête le programme.</summary>
    public const string WindowArgument = "--fenetre";

    /// <summary>
    /// Comment se lance un programme (console ou agent) : <see cref="LaunchKind.Background"/> pour le démarrage
    /// automatique, le menu Démarrer et les options sans fenêtre ; <see cref="LaunchKind.Application"/> pour un double-clic
    /// sans option (démarré en arrière-plan comme une application : aucune fenêtre qu'on pourrait fermer par erreur) ;
    /// sinon <see cref="LaunchKind.Window"/> (messages dans l'invite de commandes ou le fichier .cmd d'où on l'a lancé, ou
    /// dans une fenêtre demandée par <see cref="WindowArgument"/>).
    /// </summary>
    public static LaunchKind DecideLaunch(IReadOnlyCollection<string> args, IEnumerable<string> silentOptions, Func<bool> hasParentConsole)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(silentOptions);
        ArgumentNullException.ThrowIfNull(hasParentConsole);
        var silent = new HashSet<string>(silentOptions, StringComparer.OrdinalIgnoreCase);
        if (args.Any(a => silent.Contains(a)))
        {
            return LaunchKind.Background;
        }

        if (args.Any(a => string.Equals(a, WindowArgument, StringComparison.OrdinalIgnoreCase)))
        {
            return LaunchKind.Window;
        }

        return args.Count == 0 && !hasParentConsole() ? LaunchKind.Application : LaunchKind.Window;
    }

    /// <summary>Raccourci du menu Démarrer de l'utilisateur.</summary>
    public const string ShortcutFileName = "Signature Manager (console).lnk";

    /// <summary>Dossier commun de Signature Manager dans le profil (adresse notée, journaux, données du mode poste).</summary>
    public static string Root(string localAppData) => Path.Combine(localAppData, "SignatureManager");

    public static string InstallDirectory(string localAppData) => Path.Combine(Root(localAppData), "console");

    public static string InstalledExecutable(string localAppData) => Path.Combine(InstallDirectory(localAppData), ExecutableName);

    /// <summary>Adresse notée par la console de ce PC à chaque démarrage (le port 5080 peut être pris).</summary>
    public static string NotedUrlPath(string localAppData) => Path.Combine(Root(localAppData), "console.url");

    /// <summary>Journal de la console lancée sans fenêtre.</summary>
    public static string LogPath(string localAppData) => Path.Combine(Root(localAppData), "console.log");

    /// <summary>Commande lancée à l'ouverture de session et par la tâche de relance.</summary>
    public static string AutoStartCommand(string executable) => "\"" + executable + "\" " + BackgroundArgument;

    /// <summary>Console de ce PC (adresse locale) ou console partagée sur un serveur.</summary>
    public static ConsoleAccess Access(Uri console)
    {
        ArgumentNullException.ThrowIfNull(console);
        if (!console.IsAbsoluteUri || !console.IsLoopback)
        {
            return ConsoleAccess.Hidden;
        }

        return console.Scheme == Uri.UriSchemeHttp ? ConsoleAccess.OpenOrStart : ConsoleAccess.OpenOnly;
    }

    /// <summary>
    /// Que faire quand la personne clique sur « Ouvrir la console de signatures » : la console installée s'en charge
    /// (elle sait se démarrer) ; sinon on ouvre celle qui répond ; sinon celle posée à côté de l'agent.
    /// </summary>
    /// <param name="installed">La console est installée sur ce PC (<see cref="InstalledExecutable"/> existe).</param>
    /// <param name="answers">La console de ce PC répond à son adresse (appelé seulement si elle n'est pas installée).</param>
    /// <param name="sibling">SignatureManager.exe est présent à côté de l'agent (dossier du paquet).</param>
    public static ConsoleOpening PlanOpening(ConsoleAccess access, bool installed, Func<bool> answers, bool sibling)
    {
        ArgumentNullException.ThrowIfNull(answers);
        switch (access)
        {
            case ConsoleAccess.Hidden:
                return ConsoleOpening.None;
            case ConsoleAccess.OpenOnly:
                // Console partagée installée sur ce même PC (HTTPS, certificat parfois auto-signé) : le navigateur s'en charge.
                return ConsoleOpening.OpenBrowser;
        }

        if (installed)
        {
            return ConsoleOpening.StartInstalled;
        }

        if (answers())
        {
            return ConsoleOpening.OpenBrowser;
        }

        return sibling ? ConsoleOpening.StartSibling : ConsoleOpening.Unavailable;
    }
}

/// <summary>Lancement d'un programme : sans fenêtre, comme une application (double-clic), ou avec des messages à l'écran.</summary>
public enum LaunchKind
{
    Background,
    Application,
    Window,
}
