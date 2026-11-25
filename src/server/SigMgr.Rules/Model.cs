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
/// Couche d'une règle. <see cref="Signature"/> : la signature de chacun (une seule : « le plus précis l'emporte », voir
/// <see cref="SignatureRule"/>). <see cref="Addition"/> : un ajout sous cette signature (bannière, image retirée ou
/// remplacée) ; tous les ajouts qui correspondent s'empilent, dans l'ordre de priorité.
/// </summary>
public enum RuleLayer
{
    Signature,
    Addition,
}

/// <summary>Messages auxquels une règle est réservée (<see cref="SignatureRule.Messages"/>).</summary>
public enum MessageScope
{
    /// <summary>Messages internes : tous les destinataires sont dans les domaines de l'organisation.</summary>
    Internal,

    /// <summary>Messages vers l'extérieur : au moins un destinataire hors de l'organisation (ou inconnu).</summary>
    External,
}

/// <summary>Sorte de message pour laquelle on évalue les règles ; <see cref="External"/> par défaut (affectation de base).</summary>
public enum MessageKind
{
    /// <summary>Au moins un destinataire hors de l'organisation (ou inconnu) : la signature habituelle.</summary>
    External,

    /// <summary>Tous les destinataires sont dans les domaines de l'organisation.</summary>
    Internal,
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
/// Règle d'affectation. Pour une personne, un jour et une sorte de message (interne ou vers l'extérieur), les règles de
/// signature actives ce jour-là (dates et jours de la semaine), valables pour ces messages, dont une cible concerne la
/// personne sans qu'une exclusion l'écarte sont candidates ; <b>le plus précis l'emporte</b>
/// (<see cref="RulesEngine.Candidates"/>) :
/// <list type="number">
/// <item>« aucune signature » visant la personne ou son groupe passe toujours en premier (compte « sans signature ») ;</item>
/// <item>une règle réservée à cette sorte de messages (<see cref="Messages"/>) passe avant les règles sans réserve ;</item>
/// <item>une règle limitée dans le temps (dates ou jours de la semaine) passe avant une règle permanente ;</item>
/// <item>la personne nommée passe avant son groupe, qui passe avant « tout le personnel » ;</item>
/// <item>à égalité, une règle battue par une autre (<see cref="WinsOver"/>, choix fait dans « À décider ») perd ;
/// puis la priorité croissante (<b>1 = la première</b>) et l'identifiant départagent.</item>
/// </list>
/// Une règle « Tous » active, permanente, valable tous les jours et pour tous les messages est obligatoire (règle par
/// défaut).
/// </summary>
public sealed class SignatureRule
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Départage (1 = la première) entre règles du même rang (même précision, toutes deux permanentes ou toutes deux
    /// limitées dans le temps), quand aucun choix n'a été fait dans « À décider ». Unique par couche ; pour les ajouts,
    /// ordre d'empilement des bannières.
    /// </summary>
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

    /// <summary>
    /// Jours de la semaine (date locale) où la règle s'applique, par exemple lundi et mardi ; <c>null</c> : tous les jours.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Collection<DayOfWeek>? Days { get; set; }

    /// <summary>
    /// Règles que celle-ci bat quand elles sont à égalité pour une même personne (choix fait dans « À décider ») ;
    /// <c>null</c> : aucune.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Collection<string>? WinsOver { get; set; }

    /// <summary>
    /// Messages auxquels la règle est réservée : internes (tous les destinataires dans l'organisation) ou vers
    /// l'extérieur ; <c>null</c> : tous les messages. Pour ces messages-là, elle passe avant les règles sans réserve.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MessageScope? Messages { get; set; }

    /// <summary>Sorte de messages pour laquelle on regarde cette règle (« pour qui », bilan) : internes si elle leur est réservée.</summary>
    [JsonIgnore]
    public MessageKind OwnKind => Messages == MessageScope.Internal ? MessageKind.Internal : MessageKind.External;

    /// <summary>Vrai si la règle vaut pour cette sorte de messages (sans réserve, ou réservée à celle-ci).</summary>
    public bool AppliesTo(MessageKind kind) => Messages switch
    {
        null => true,
        MessageScope.Internal => kind == MessageKind.Internal,
        MessageScope.External => kind == MessageKind.External,
        _ => false,
    };

    /// <summary>Vrai si la règle a une période (salon, congés, campagne…). Les jours de la semaine n'en font pas partie.</summary>
    public bool IsTemporary => ValidFrom is not null || ValidUntil is not null;

    /// <summary>Vrai si la règle ne s'applique que certains jours de la semaine (de 1 à 6 jours).</summary>
    [JsonIgnore]
    public bool HasDays => Days is { Count: > 0 } days && days.Distinct().Count() < 7;

    /// <summary>
    /// Vrai si la règle est limitée dans le temps (dates ou jours de la semaine) : pendant ses dates (ou ses jours), elle
    /// passe avant une règle permanente.
    /// </summary>
    [JsonIgnore]
    public bool IsTimeLimited => IsTemporary || HasDays;

    /// <summary>Vraie si la règle compte pour l'envoi : active et pas en brouillon.</summary>
    public static bool IsLive(SignatureRule rule) => rule is not null && rule.Enabled && !rule.Draft;

    /// <summary>Vrai si la règle s'applique ce jour-là : dans sa période et, s'il y en a, un de ses jours de la semaine.</summary>
    public bool IsActiveOn(DateOnly date) =>
        (ValidFrom is null || date >= ValidFrom) && (ValidUntil is null || date <= ValidUntil)
        && (Days is not { Count: > 0 } days || days.Contains(date.DayOfWeek));

    /// <summary>Vrai si la règle bat <paramref name="other"/> par un choix fait dans « À décider ».</summary>
    public bool Beats(SignatureRule other) =>
        other is not null && !string.IsNullOrEmpty(other.Id) && WinsOver is { Count: > 0 } beaten && beaten.Contains(other.Id, StringComparer.Ordinal);

    /// <summary>
    /// Jours normalisés : distincts, du lundi au dimanche ; <c>null</c> si aucun ou les sept (tous les jours).
    /// </summary>
    public static Collection<DayOfWeek>? NormalizeDays(IEnumerable<DayOfWeek>? days)
    {
        if (days is null)
        {
            return null;
        }

        List<DayOfWeek> distinct = [.. days.Distinct().OrderBy(IsoDay)];
        return distinct.Count is 0 or 7 ? null : new Collection<DayOfWeek>(distinct);
    }

    /// <summary>Numéro ISO du jour : 1 = lundi … 7 = dimanche.</summary>
    public static int IsoDay(DayOfWeek day) => day == DayOfWeek.Sunday ? 7 : (int)day;
}

/// <summary>Comment une règle de signature atteint une personne, du plus précis au moins précis.</summary>
public enum MatchLevel
{
    /// <summary>La personne est nommée (identifiant ou adresse).</summary>
    Person,

    /// <summary>Un de ses groupes est visé.</summary>
    Group,

    /// <summary>Tout le personnel.</summary>
    Everyone,
}

/// <summary>Règle de signature candidate pour une personne, un jour donné (voir <see cref="RulesEngine.Candidates"/>).</summary>
/// <param name="Rule">Règle.</param>
/// <param name="Level">Cible la plus précise de la règle qui concerne la personne.</param>
/// <param name="TimeLimited">Vrai si la règle est limitée dans le temps (dates ou jours de la semaine).</param>
public sealed record RuleCandidate(SignatureRule Rule, MatchLevel Level, bool TimeLimited)
{
    /// <summary>Groupe par lequel la règle atteint la personne (niveau <see cref="MatchLevel.Group"/>).</summary>
    public string? Group { get; init; }

    /// <summary>Nombre d'autres candidates du même rang qui battent celle-ci (choix faits dans « À décider »).</summary>
    public int BeatenBy { get; init; }

    /// <summary>« Aucune signature » visant la personne ou son groupe : passe toujours en premier.</summary>
    public bool AlwaysWithout => Rule.Action == RuleAction.NoSignature && Level != MatchLevel.Everyone;

    /// <summary>Règle réservée à cette sorte de messages (internes ou vers l'extérieur) : passe avant les règles sans réserve.</summary>
    public bool Scoped => Rule.Messages is not null;

    /// <summary>Rang de la candidate (avant départage) : deux candidates du même rang sont à égalité.</summary>
    public (int Without, int Unscoped, int Permanent, MatchLevel Level) Tier => (AlwaysWithout ? 0 : 1, Scoped ? 0 : 1, TimeLimited ? 0 : 1, Level);
}

/// <summary>
/// Deux règles à égalité pour les mêmes personnes, qui donnent des signatures différentes, sans choix fait dans
/// « À décider ». <paramref name="WinnerRuleId"/> l'emporte en attendant (priorité).
/// </summary>
/// <param name="FirstRuleId">Règle qui l'emporte en attendant.</param>
/// <param name="SecondRuleId">L'autre règle.</param>
/// <param name="WinnerRuleId">Règle appliquée en attendant une décision.</param>
/// <param name="PersonIds">Personnes concernées, triées.</param>
public sealed record RuleConflict(string FirstRuleId, string SecondRuleId, string WinnerRuleId, IReadOnlyList<string> PersonIds)
{
    /// <summary>Sorte de messages pour laquelle l'égalité a été trouvée.</summary>
    public MessageKind Messages { get; init; }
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
