using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using SigMgr.Server.Workspace;

namespace SigMgr.Server.Security;

/// <summary>Mode de fonctionnement de la console.</summary>
public enum ConsoleMode
{
    /// <summary>Démonstration sur un PC : 127.0.0.1, sans identifiant (ADR-016). Comportement inchangé.</summary>
    Poste,

    /// <summary>Console partagée : HTTPS sur le réseau, comptes administrateur, postes enrôlés.</summary>
    Serveur,
}

/// <summary>Ce que la sécurité du mode serveur doit connaître : noms acceptés, certificat, code du premier compte.</summary>
public sealed class ServerContext
{
    private readonly HashSet<string> allowedHosts = new(StringComparer.OrdinalIgnoreCase);

    public ServerContext(ServerLayout layout, ServerSettings settings, X509Certificate2 certificate)
    {
        Layout = layout ?? throw new ArgumentNullException(nameof(layout));
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Certificate = certificate ?? throw new ArgumentNullException(nameof(certificate));
        Thumbprint = ConsoleCertificate.Thumbprint(certificate);
        foreach (string name in ServerLayout.MachineNames().Concat(settings.Names).Concat(["localhost"]))
        {
            allowedHosts.Add(name);
        }

        foreach (IPAddress address in ServerLayout.MachineAddresses())
        {
            allowedHosts.Add(address.ToString());
        }

        // Noms présents dans le certificat (importé par le client, avec ses propres noms DNS).
        foreach (X509Extension extension in certificate.Extensions)
        {
            if (extension is X509SubjectAlternativeNameExtension san)
            {
                foreach (string dns in san.EnumerateDnsNames().Where(n => !n.StartsWith('*')))
                {
                    allowedHosts.Add(dns);
                }
            }
        }
    }

    public ServerLayout Layout { get; }

    public ServerSettings Settings { get; }

    public X509Certificate2 Certificate { get; }

    public string Thumbprint { get; }

    public IReadOnlyCollection<string> AllowedHosts => allowedHosts;

    public bool IsAllowedHost(string host) => allowedHosts.Contains(host.Trim('[', ']'));

    /// <summary>Adresse à donner aux postes : premier nom configuré, sinon nom complet de la machine.</summary>
    public string SuggestedConsoleUrl()
    {
        IReadOnlyList<string> machine = ServerLayout.MachineNames();
        string name = Settings.Names.Count > 0 ? Settings.Names[0] : machine.Count > 0 ? machine[^1] : Environment.MachineName;
        return "https://" + name + (Settings.Port == 443 ? string.Empty : ":" + Settings.Port.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Code du premier compte : tant qu'aucun administrateur n'existe, il est exigé pour créer le premier compte
    /// (affiché à l'installation et écrit dans <c>code-premier-compte.txt</c>, dossier réservé aux administrateurs de la machine).
    /// </summary>
    public string? SetupCode(WorkspaceStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (store.HasAdmins)
        {
            DeleteSetupCode();
            return null;
        }

        if (File.Exists(Layout.SetupCodeFile))
        {
            string existing = File.ReadAllLines(Layout.SetupCodeFile).Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? string.Empty;
            if (WorkspaceStore.NormalizeCode(existing).Length >= 12)
            {
                return existing;
            }
        }

        string code = WorkspaceStore.RandomCode(3);
        Directory.CreateDirectory(Layout.Root);
        File.WriteAllText(Layout.SetupCodeFile,
            "Code demandé par la console Signature Manager pour créer le premier compte administrateur." + Environment.NewLine
            + "Ce fichier est supprimé automatiquement une fois le compte créé." + Environment.NewLine + Environment.NewLine + code + Environment.NewLine);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(Layout.SetupCodeFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        return code;
    }

    public void DeleteSetupCode()
    {
        try
        {
            File.Delete(Layout.SetupCodeFile);
        }
        catch (IOException)
        {
            // sans conséquence : le code n'est plus accepté dès qu'un compte existe
        }
    }
}
