using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace SigMgr.Server;

/// <summary>
/// Point d'entrée. Usage : <c>SignatureManager.exe [--port 5080] [--workspace chemin] [--no-browser]</c>.
/// Démarre la console sur http://127.0.0.1:port et ouvre le navigateur.
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        ServerOptions options;
        try
        {
            options = ParseArguments(args);
        }
        catch (ArgumentException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 2;
        }

        if (options.Port != 0 && !IsPortFree(options.Port))
        {
            options.Port = 0;
        }

        await using WebApplication app = ServerApp.Build(options);
        await app.StartAsync().ConfigureAwait(false);
        string url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

        // L'agent Outlook du même PC retrouve ainsi la console, même si le port 5080 était pris.
        try
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SignatureManager");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "console.url"), url);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // facultatif : l'agent essaie alors l'adresse par défaut
        }

        Console.WriteLine("Signature Manager — mode poste (démonstration)");
        Console.WriteLine("Console : " + url);
        Console.WriteLine("Données : " + options.WorkspaceDirectory);
        Console.WriteLine("Fermez cette fenêtre pour arrêter.");
        if (options.OpenBrowser)
        {
            OpenBrowser(url);
        }

        await app.WaitForShutdownAsync().ConfigureAwait(false);
        return 0;
    }

    internal static ServerOptions ParseArguments(string[] args)
    {
        var options = new ServerOptions();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--port" when i + 1 < args.Length:
                    options.Port = int.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out int port) && port is >= 0 and <= 65535
                        ? port
                        : throw new ArgumentException("Port invalide : " + args[i]);
                    break;
                case "--workspace" when i + 1 < args.Length:
                    options.WorkspaceDirectory = args[++i];
                    break;
                case "--no-browser":
                    options.OpenBrowser = false;
                    break;
                default:
                    throw new ArgumentException("Argument inconnu : " + args[i] + ". Usage : SignatureManager [--port N] [--workspace chemin] [--no-browser]");
            }
        }

        return options;
    }

    private static bool IsPortFree(int port)
    {
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static void OpenBrowser(string url)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            }
            else if (OperatingSystem.IsLinux())
            {
                Process.Start("xdg-open", url)?.Dispose();
            }
            else if (OperatingSystem.IsMacOS())
            {
                Process.Start("open", url)?.Dispose();
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Console.WriteLine("Ouvrez manuellement : " + url);
        }
    }
}
