using System.Collections.Generic;

namespace SigMgr.Agent;

// Échanges entre l'agent de poste et la console (JSON, noms en camelCase). Les publications elles-mêmes
// restent des paquets signés : la console n'est pas une source de confiance pour leur contenu.

/// <summary>Premier contact : installation et clé publique de publication (mémorisées par l'agent, puis épinglées).</summary>
public sealed record AgentBootstrap(string InstallationId, AgentPublicKey PublicKey);

public sealed record AgentPublicKey(string KeyId, string X, string Y);

/// <summary>Présentation du poste à chaque cycle.</summary>
public sealed record AgentCheckIn(string AgentId, string Machine, string User, string? OfficeVersion, IReadOnlyList<string> Accounts, long ActiveVersion)
{
    /// <summary>Version de l'agent (ajout compatible : absente chez les agents plus anciens).</summary>
    public string? AgentVersion { get; init; }
}

/// <summary>Réponse de la console : dernière version publiée et correspondances de comptes (compte Outlook → adresse de l'annuaire).</summary>
public sealed record AgentConfiguration(long LatestVersion, IReadOnlyDictionary<string, string> Mappings)
{
    /// <summary>Mode strict : masquer dans Outlook les autres signatures de l'utilisateur (mises de côté, jamais effacées).</summary>
    public bool HideOtherSignatures { get; init; }

    /// <summary>
    /// Identifiant d'installation de la console (ajout compatible : absent chez une console plus ancienne). S'il diffère de
    /// celui que l'agent a épinglé, la console a été réinstallée sans sa sauvegarde : nouvelle clé de signature.
    /// </summary>
    public string? InstallationId { get; init; }

    /// <summary>
    /// Comptes de ce poste dont la personne est invitée à compléter ses coordonnées (fiche absente ou incomplète) :
    /// l'agent ouvre une fois la fenêtre « Mes coordonnées ». Absent chez une console plus ancienne.
    /// </summary>
    public IReadOnlyList<string>? CompleteDetails { get; init; }

    /// <summary>
    /// Console partagée : empreinte du périmètre du paquet de ce poste (ses comptes et les boîtes partagées). Différente
    /// de celle du paquet installé : l'agent reprend le paquet de la même publication. Absent en mode poste et chez une
    /// console plus ancienne.
    /// </summary>
    public string? PackageScope { get; init; }

    /// <summary>
    /// Console partagée avec comptes vérifiés par Windows : l'agent prouve la session Windows ouverte (authentification
    /// Windows, <see cref="IAgentIdentityServer"/>) ; sans cette preuve, le poste ne reçoit que les boîtes partagées.
    /// </summary>
    public bool VerifyWindowsUser { get; init; }
}

/// <summary>Réponse de la console à la preuve d'une session Windows.</summary>
public sealed record AgentIdentityResponse(bool Verified, string? Person, string? Message);

/// <summary>Console capable de vérifier la session Windows du poste (Kerberos).</summary>
public interface IAgentIdentityServer
{
    /// <summary>Prouve la session Windows ouverte sur ce poste ; <c>null</c> si la console n'a pas pu la vérifier.</summary>
    AgentIdentityResponse? VerifyWindowsUser();
}

public static class AgentAccountState
{
    public const string Installed = "Installed";
    public const string NoSignature = "NoSignature";
    public const string Unknown = "Unknown";
    public const string Error = "Error";
}

public sealed record AgentAccountStatus(string Account, string? AppliedAddress, string? SignatureName, string Status, string Detail);

/// <summary>État du contrôle à l'envoi (mode strict) tel que l'agent le voit.</summary>
public static class AgentSendCheckState
{
    /// <summary>Abonné à l'envoi dans Outlook : une signature effacée est remise au moment de l'envoi.</summary>
    public const string Active = "Active";

    /// <summary>Prêt, en attente d'Outlook (fermé) : il s'activera à son ouverture.</summary>
    public const string Waiting = "Waiting";

    /// <summary>Demandé mais impossible (Outlook refuse la connexion, événement introuvable…) : à examiner.</summary>
    public const string Unavailable = "Unavailable";

    /// <summary>Non demandé (mode strict désactivé) ou sans objet (aucune signature officielle en place).</summary>
    public const string Inactive = "Inactive";
}

/// <summary>Contrôle à l'envoi : état et raison en français simple.</summary>
public sealed record AgentSendCheck(string State, string Detail);

/// <summary>Compte rendu après application : la console affiche l'état de chaque poste.</summary>
public sealed record AgentReport(string AgentId, long AppliedVersion, IReadOnlyList<AgentAccountStatus> Accounts, int Corrections, string Message)
{
    // Ajouts compatibles : une console plus ancienne les ignore, un agent plus ancien ne les envoie pas (null).

    /// <summary>Version de l'agent.</summary>
    public string? AgentVersion { get; init; }

    /// <summary>Mode strict appliqué sur le poste (dernière valeur reçue de la console).</summary>
    public bool? StrictMode { get; init; }

    /// <summary>Contrôle à l'envoi (null : inconnu, agent sans contrôle à l'envoi).</summary>
    public AgentSendCheck? SendCheck { get; init; }

    /// <summary>
    /// Publications refusées par le poste (signées par une clé inconnue, autre installation…) : raison en français simple.
    /// Null : rien de refusé à ce passage.
    /// </summary>
    public string? Refusal { get; init; }
}

/// <summary>Version de l'agent, envoyée à la console (écran « Postes »).</summary>
public static class AgentVersionInfo
{
    /// <summary>Version du produit (« 0.1.0 »), sans l'empreinte de compilation éventuelle.</summary>
    public static string Current { get; } = Read();

    private static string Read()
    {
        System.Reflection.Assembly assembly = typeof(AgentVersionInfo).Assembly;
        string? version = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(assembly)?.InformationalVersion
            ?? assembly.GetName().Version?.ToString(3);
        if (string.IsNullOrEmpty(version))
        {
            return "inconnue";
        }

        int plus = version.IndexOf('+', System.StringComparison.Ordinal);
        return plus > 0 ? version[..plus] : version;
    }
}

/// <summary>Accès à la console (HTTP en production, simulé dans les tests).</summary>
public interface IAgentServer
{
    AgentBootstrap Bootstrap();

    AgentConfiguration CheckIn(AgentCheckIn checkIn);

    /// <summary>Archive ZIP du paquet signé de la version demandée.</summary>
    byte[] DownloadPackage(long version);

    void Report(AgentReport report);
}
