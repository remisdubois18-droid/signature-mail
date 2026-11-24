using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace SigMgr.Agent;

/// <summary>État local de l'agent (dossier de l'utilisateur) : confiance épinglée, signatures installées, réglages d'origine.</summary>
public sealed class AgentState
{
    private const string FileName = "state.json";

    public string AgentId { get; set; } = Guid.NewGuid().ToString("N");

    public string? InstallationId { get; set; }

    public AgentPublicKey? PublicKey { get; set; }

    /// <summary>Dernières correspondances reçues (appliquées aussi quand la console est injoignable).</summary>
    public Dictionary<string, string> Mappings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public List<InstalledSignature> Installed { get; set; } = [];

    /// <summary>Signature par défaut posée par l'agent (null : aucune).</summary>
    public string? DefaultSignatureName { get; set; }

    /// <summary>Vrai une fois les réglages d'origine sauvegardés (à restaurer à la désinstallation).</summary>
    public bool DefaultsSaved { get; set; }

    public string? PreviousNewSignature { get; set; }

    public string? PreviousReplySignature { get; set; }

    /// <summary>Signature par défaut de chaque compte Outlook avant l'agent (rétablie à la désinstallation).</summary>
    public List<AccountSignatureChoice>? PreviousAccountSignatures { get; set; }

    public int CorrectionsTotal { get; set; }

    /// <summary>Mode strict demandé par la console (dernière valeur reçue, appliquée aussi hors ligne).</summary>
    public bool HideOtherSignatures { get; set; }

    /// <summary>
    /// Signature personnelle (écrite par l'utilisateur dans Outlook) sous laquelle un complément est ajouté : celle qui
    /// était choisie par défaut avant l'agent. Jamais modifiée ni masquée.
    /// </summary>
    public string? PersonalSignature { get; set; }

    /// <summary>Dossiers où des signatures de l'utilisateur ont été mises de côté (à restaurer).</summary>
    public List<string> HiddenSignatures { get; set; } = [];

    /// <summary>
    /// Comptes Outlook déjà invités à compléter leurs coordonnées (fenêtre « Mes coordonnées » ouverte une fois) : jamais
    /// réinvités. Absent des fichiers d'état plus anciens : liste vide.
    /// </summary>
    public List<string> DetailsInvited { get; set; } = [];

    /// <summary>
    /// Signatures choisies par la personne pour la journée (« Aujourd'hui je travaille pour… »), une par adresse ; un choix
    /// d'un autre jour est oublié. Absent des fichiers d'état plus anciens : liste vide.
    /// </summary>
    public List<TodayChoice> TodayChoices { get; set; } = [];

    /// <summary>
    /// Plusieurs comptes Outlook (boîte partagée ajoutée comme compte) : signature par défaut posée par l'agent dans chaque
    /// compte (clé du compte → nom de la signature) ; <c>null</c> quand l'agent règle la signature commune à tous les comptes.
    /// </summary>
    public Dictionary<string, string>? AccountDefaults { get; set; }

    public static AgentState Load(string directory)
    {
        string path = Path.Combine(directory, FileName);
        return File.Exists(path)
            ? JsonSerializer.Deserialize<AgentState>(File.ReadAllBytes(path), HttpAgentServer.Json) ?? new AgentState()
            : new AgentState();
    }

    public void Save(string directory)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, FileName);
        string temporary = path + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(this, HttpAgentServer.Json));
        File.Move(temporary, path, overwrite: true);
    }
}

/// <summary>Signature choisie par la personne pour une journée (date du PC) et une adresse.</summary>
/// <param name="Date">Jour du choix, à l'heure du PC : le lendemain, le choix est oublié.</param>
/// <param name="Address">Adresse de l'annuaire (celle du compte Outlook, ou celle qui lui est associée dans la console).</param>
/// <param name="VariantId">Signature choisie (doit faire partie des signatures au choix de l'adresse).</param>
public sealed record TodayChoice(DateOnly Date, string Address, string VariantId);

/// <summary>
/// Une signature proposée dans « Aujourd'hui je travaille pour… » pour un compte Outlook.
/// </summary>
/// <param name="Account">Compte Outlook.</param>
/// <param name="Address">Adresse de l'annuaire du compte.</param>
/// <param name="VariantId">Signature proposée.</param>
/// <param name="Name">Nom affiché (ex. « Pôle Culture »).</param>
/// <param name="IsAutomatic">Signature prévue aujourd'hui par les règles de la console.</param>
/// <param name="IsChosen">Choisie à la main par la personne pour aujourd'hui.</param>
/// <param name="IsCurrent">Utilisée aujourd'hui : celle choisie, sinon la signature automatique.</param>
public sealed record DayChoice(string Account, string Address, string VariantId, string Name, bool IsAutomatic, bool IsChosen, bool IsCurrent);
