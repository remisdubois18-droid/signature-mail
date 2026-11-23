using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SigMgr.Windows;

/// <summary>
/// Message à la personne quand le programme tourne sans fenêtre de messages (menu Démarrer, zone de notification).
/// Fichier source partagé (src/shared/Windows), compilé dans SignatureManagerAgent.exe et SignatureManager.exe.
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class MessageWindow
{
    private const uint IconWarning = 0x30;
    private const uint IconInformation = 0x40;
    private const uint SetForeground = 0x10000;

    public static void Warning(string text, string caption) => _ = MessageBoxW(IntPtr.Zero, text, caption, IconWarning | SetForeground);

    public static void Information(string text, string caption) => _ = MessageBoxW(IntPtr.Zero, text, caption, IconInformation | SetForeground);

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(IntPtr owner, string text, string caption, uint type);
}
