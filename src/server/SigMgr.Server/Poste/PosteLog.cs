using System;
using System.Globalization;
using System.IO;
using SigMgr.Agent;

namespace SigMgr.Server.Poste;

/// <summary>
/// Journal de la console de ce PC quand elle tourne sans fenêtre (<c>%LOCALAPPDATA%\SignatureManager\console.log</c>) :
/// démarrages, arrêts, erreurs. Facultatif : une écriture impossible est ignorée.
/// </summary>
internal static class PosteLog
{
    private static readonly object Gate = new();

    public static string FilePath => LocalConsoleLayout.LogPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    public static void Write(string message)
    {
        lock (Gate)
        {
            try
            {
                string path = FilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length > 1_000_000)
                {
                    File.Move(path, path + ".1", overwrite: true);
                }

                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss  ", CultureInfo.InvariantCulture) + message + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // journal facultatif
            }
        }
    }
}
