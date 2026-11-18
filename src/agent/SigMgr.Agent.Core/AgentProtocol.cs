using System.Collections.Generic;

namespace SigMgr.Agent;

// Échanges entre l'agent de poste et la console (JSON, noms en camelCase). Les publications elles-mêmes
// restent des paquets signés : la console n'est pas une source de confiance pour leur contenu.

/// <summary>Premier contact : installation et clé publique de publication (mémorisées par l'agent, puis épinglées).</summary>
public sealed record AgentBootstrap(string InstallationId, AgentPublicKey PublicKey);

public sealed record AgentPublicKey(string KeyId, string X, string Y);

/// <summary>Présentation du poste à chaque cycle.</summary>
public sealed record AgentCheckIn(string AgentId, string Machine, string User, string? OfficeVersion, IReadOnlyList<string> Accounts, long ActiveVersion);

/// <summary>Réponse de la console : dernière version publiée et correspondances de comptes (compte Outlook → adresse de l'annuaire).</summary>
public sealed record AgentConfiguration(long LatestVersion, IReadOnlyDictionary<string, string> Mappings)
{
    /// <summary>Mode strict : masquer dans Outlook les autres signatures de l'utilisateur (mises de côté, jamais effacées).</summary>
    public bool HideOtherSignatures { get; init; }
}

public static class AgentAccountState
{
    public const string Installed = "Installed";
    public const string NoSignature = "NoSignature";
    public const string Unknown = "Unknown";
    public const string Error = "Error";
}

public sealed record AgentAccountStatus(string Account, string? AppliedAddress, string? SignatureName, string Status, string Detail);

/// <summary>Compte rendu après application : la console affiche l'état de chaque poste.</summary>
public sealed record AgentReport(string AgentId, long AppliedVersion, IReadOnlyList<AgentAccountStatus> Accounts, int Corrections, string Message);

/// <summary>Accès à la console (HTTP en production, simulé dans les tests).</summary>
public interface IAgentServer
{
    AgentBootstrap Bootstrap();

    AgentConfiguration CheckIn(AgentCheckIn checkIn);

    /// <summary>Archive ZIP du paquet signé de la version demandée.</summary>
    byte[] DownloadPackage(long version);

    void Report(AgentReport report);
}
