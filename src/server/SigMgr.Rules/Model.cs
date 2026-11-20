using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json.Serialization;

namespace SigMgr.Rules;

public enum TargetKind
{
    /// <summary>Tous les utilisateurs (règle par défaut).</summary>
    All,

    /// <summary>Membres d'un groupe (groupes d'annuaire déjà aplatis, ou groupe défini dans la console).</summary>
    Group,

    /// <summary>Une personne (identifiant) ou une adresse d'envoi précise (ex. boîte partagée).</summary>
    User,
}

public sealed class RuleTarget
{
    public TargetKind Kind { get; set; }

    /// <summary>Identifiant de groupe, identifiant de personne ou adresse. Vide pour <see cref="TargetKind.All"/>.</summary>
    public string? Value { get; set; }

    public static RuleTarget All() => new() { Kind = TargetKind.All };

    public static RuleTarget Group(string groupId) => new() { Kind = TargetKind.Group, Value = groupId };

    public static RuleTarget User(string personIdOrAddress) => new() { Kind = TargetKind.User, Value = personIdOrAddress };
}

public enum RuleAction
{
    /// <summary>Appliquer un modèle de signature.</summary>
    ApplyTemplate,

    /// <summary>Aucune signature gérée (comptes techniques, exceptions) : rien n'est ajouté, pas même une bannière.</summary>
    NoSignature,

    /// <summary>
    /// La personne garde la signature qu'elle a écrite dans Outlook. Rien n'est remplacé ; les ajouts (bannières, images
    /// retirées) s'y appliquent. Dans le paquet signé : « NoSignature » s'il n'y a aucun ajout, sinon un complément.
    /// </summary>
    KeepPersonal,
}

/// <summary>
/// Couche d'une règle. <see cref="Signature"/> : la signature de chacun (une seule, la première règle qui correspond).
/// <see cref="Addition"/> : un ajout sous cette signature (bannière, image retirée ou remplacée) ; tous les ajouts qui
/// correspondent s'empilent, dans l'ordre de priorité.
/// </summary>
public enum RuleLayer
{
    Signature,
    Addition,
}

/// <summary>Niveau de verrouillage (ADR-013).</summary>
public enum LockLevel
{
    /// <summary>Signature réécrite dans les logiciels et imposée à l'envoi (passerelle) lorsque disponible.</summary>
    Enforced,

    /// <summary>Signature remplie dans les logiciels uniquement ; l'utilisateur peut la modifier.</summary>
    FillOnly,
}

/// <summary>
/// Règle d'affectation. Les règles actives sont évaluées par priorité croissante
/// (<b>1 = évaluée en premier</b>) ; la première règle dont la cible correspond et dont aucune exclusion
/// ne s'applique décide. Une règle « Tous » active est obligatoire (règle par défaut).
/// </summary>
public sealed class SignatureRule
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public int Priority { get; set; }

    public bool Enabled { get; set; } = true;

    public RuleTarget Target { get; set; } = RuleTarget.All();

    public Collection<RuleTarget> Exclusions { get; init; } = [];

    /// <summary>
    /// Autres groupes ou personnes visés en plus de <see cref="Target"/> (« un ou plusieurs groupes », « des personnes
    /// précises ») : la règle concerne quiconque correspond à l'un d'eux. Absent : la seule cible.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Collection<RuleTarget>? AlsoTargets { get; set; }

    public RuleAction Action { get; set; } = RuleAction.ApplyTemplate;

    public string? TemplateId { get; set; }

    public LockLevel Lock { get; set; } = LockLevel.Enforced;

    /// <summary>Premier jour d'application (inclus) d'une règle temporaire ; <c>null</c> : sans début.</summary>
    public DateOnly? ValidFrom { get; set; }

    /// <summary>Dernier jour d'application (inclus) d'une règle temporaire ; <c>null</c> : sans fin.</summary>
    public DateOnly? ValidUntil { get; set; }

    /// <summary>Couche : signature (par défaut) ou ajout sous la signature (bannière, image retirée).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public RuleLayer Layer { get; set; }

    /// <summary>
    /// Brouillon gardé pour plus tard : jamais évalué, jamais envoyé aux postes, tant qu'il n'est pas marqué prêt.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Draft { get; set; }

    /// <summary>Vrai si la règle a une période (salon, congés, campagne…).</summary>
    public bool IsTemporary => ValidFrom is not null || ValidUntil is not null;

    /// <summary>Vraie si la règle compte pour l'envoi : active et pas en brouillon.</summary>
    public static bool IsLive(SignatureRule rule) => rule is not null && rule.Enabled && !rule.Draft;

    public bool IsActiveOn(DateOnly date) => (ValidFrom is null || date >= ValidFrom) && (ValidUntil is null || date <= ValidUntil);
}

public enum PersonKind
{
    User,
    SharedMailbox,
    Service,
}

/// <summary>Personne de l'annuaire normalisé, avec ses groupes déjà résolus (imbrication aplatie).</summary>
public sealed class DirectoryPerson
{
    public string Id { get; set; } = string.Empty;

    public PersonKind Kind { get; set; } = PersonKind.User;

    public bool Enabled { get; set; } = true;

    public string PrimaryAddress { get; set; } = string.Empty;

    public Collection<string> Aliases { get; init; } = [];

    public Collection<string> Groups { get; init; } = [];
}

/// <summary>Décision du moteur pour une personne.</summary>
/// <param name="RuleId">Règle ayant décidé.</param>
/// <param name="Action">Modèle ou aucune signature.</param>
/// <param name="TemplateId">Modèle appliqué (si <see cref="RuleAction.ApplyTemplate"/>).</param>
/// <param name="Lock">Niveau de verrouillage.</param>
public sealed record RuleDecision(string RuleId, RuleAction Action, string? TemplateId, LockLevel Lock)
{
    /// <summary>Ajouts sous la signature (bannières…), dans l'ordre de priorité. Vide pour « aucune signature ».</summary>
    public IReadOnlyList<RuleAddition> Additions { get; init; } = [];

    public bool Equals(RuleDecision? other) =>
        other is not null
        && string.Equals(RuleId, other.RuleId, StringComparison.Ordinal)
        && Action == other.Action
        && string.Equals(TemplateId, other.TemplateId, StringComparison.Ordinal)
        && Lock == other.Lock
        && Additions.SequenceEqual(other.Additions);

    public override int GetHashCode() => HashCode.Combine(RuleId, Action, TemplateId, Lock, Additions.Count);
}

/// <summary>Un ajout appliqué sous la signature d'une personne.</summary>
/// <param name="RuleId">Règle d'ajout.</param>
/// <param name="TemplateId">Bannière (modèle « sous la signature de chacun »).</param>
public sealed record RuleAddition(string RuleId, string TemplateId);

/// <summary>Affectation compilée pour une adresse d'envoi.</summary>
public sealed record AddressAssignment(string Address, string PersonId, bool IsPrimaryAddress, RuleDecision Decision);

public sealed record AddressConflict(string Address, string FirstPersonId, string SecondPersonId);

public enum RuleIssueSeverity
{
    Warning,
    Error,
}

public sealed record RuleIssue(RuleIssueSeverity Severity, string RuleId, string Message);

public sealed class RuleSetValidationException : Exception
{
    public RuleSetValidationException()
        : this([])
    {
    }

    public RuleSetValidationException(string message)
        : base(message)
    {
        Issues = [];
    }

    public RuleSetValidationException(string message, Exception innerException)
        : base(message, innerException)
    {
        Issues = [];
    }

    public RuleSetValidationException(System.Collections.Generic.IReadOnlyList<RuleIssue> issues)
        : base("L'ensemble de règles contient des erreurs.")
    {
        Issues = issues;
    }

    public System.Collections.Generic.IReadOnlyList<RuleIssue> Issues { get; }
}
