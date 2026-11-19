using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace SigMgr.Agent.Host;

/// <summary>
/// L'agent est une application Windows sans fenêtre (démarrage automatique discret). Une fenêtre de messages n'est
/// ouverte que si on le lance à la main : double-clic ⇒ nouvelle fenêtre ; depuis un fichier .cmd ⇒ messages dans la
/// fenêtre de ce fichier ; sortie redirigée vers un fichier (diagnostic) ⇒ rien à faire.
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class ConsoleWindow
{
    private const int AttachParentProcess = -1;
    private const int StdOutputHandle = -11;
    private const uint FileTypeDisk = 1;
    private const uint FileTypePipe = 3;

    /// <summary>Vrai si une fenêtre a été créée pour ce lancement (double-clic).</summary>
    public static bool Created { get; private set; }

    public static void Show()
    {
        IntPtr output = GetStdHandle(StdOutputHandle);
        uint type = output == IntPtr.Zero || output == new IntPtr(-1) ? 0 : GetFileType(output);
        if (type is not (FileTypeDisk or FileTypePipe) && !AttachConsole(AttachParentProcess))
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
