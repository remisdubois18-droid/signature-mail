using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace SigMgr.Windows;

/// <summary>
/// L'agent et la console sont des applications Windows sans fenêtre (démarrage automatique discret). Une fenêtre de
/// messages n'est ouverte que si on les lance à la main : double-clic ⇒ nouvelle fenêtre ; depuis un fichier .cmd ou une
/// invite de commandes ⇒ messages dans cette fenêtre ; sortie redirigée vers un fichier ou un tube ⇒ rien à faire.
/// Fichier source partagé (src/shared/Windows), compilé dans SignatureManagerAgent.exe et SignatureManager.exe.
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class ConsoleWindow
{
    private const int AttachParentProcess = -1;
    private const int StdOutputHandle = -11;
    private const uint FileTypeDisk = 1;
    private const uint FileTypePipe = 3;

    /// <summary>Vrai si une fenêtre a été créée pour ce lancement (option --fenetre).</summary>
    public static bool Created { get; private set; }

    private static bool attached;

    /// <summary>
    /// Vrai si les messages ont déjà où aller : sortie redirigée (fichier, tube) ou lancement depuis une invite de
    /// commandes ou un fichier .cmd (le programme s'attache alors à sa fenêtre). Faux pour un double-clic, un raccourci
    /// ou le démarrage automatique : le programme tourne alors sans aucune fenêtre (rien à fermer par erreur).
    /// </summary>
    public static bool HasParentConsole()
    {
        if (attached)
        {
            return true;
        }

        IntPtr output = GetStdHandle(StdOutputHandle);
        uint type = output == IntPtr.Zero || output == new IntPtr(-1) ? 0 : GetFileType(output);
        attached = type is FileTypeDisk or FileTypePipe || AttachConsole(AttachParentProcess);
        return attached;
    }

    /// <summary>Messages à l'écran : dans la fenêtre d'où l'on a lancé le programme, sinon dans une nouvelle fenêtre.</summary>
    public static void Show()
    {
        if (!HasParentConsole())
        {
            Created = AllocConsole();
        }

        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch (IOException)
        {
            // pas de console (sortie redirigée)
        }
    }

    /// <summary>Mode sans fenêtre : aucune écriture à l'écran (le journal reste écrit dans le fichier de l'agent).</summary>
    public static void Hide()
    {
        Console.SetOut(TextWriter.Null);
        Console.SetError(TextWriter.Null);
    }

    /// <summary>Laisse lire le message avant que la fenêtre créée pour ce lancement ne se ferme.</summary>
    public static void PauseIfCreated()
    {
        if (Created)
        {
            Console.WriteLine();
            Console.WriteLine("Appuyez sur Entrée pour fermer cette fenêtre.");
            Console.ReadLine();
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllocConsole();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr GetStdHandle(int handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint GetFileType(IntPtr handle);
}
