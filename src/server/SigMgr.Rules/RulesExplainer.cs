using System;
using System.Collections.Generic;
using System.Linq;

namespace SigMgr.Rules;

/// <summary>Sort d'une règle lors de l'évaluation pour une personne (explication « pourquoi cette signature »).</summary>
public enum RuleTraceStatus
{
    /// <summary>Règle désactivée : ignorée.</summary>
    Disabled,

    /// <summary>Règle hors de sa période, ou pas ce jour de la semaine, à cette date : ignorée.</summary>
    OutsidePeriod,

    /// <summary>La cible de la règle ne concerne pas cette personne.</summary>
    NotTargeted,

    /// <summary>La cible concerne la personne, mais une exception l'exclut.</summary>
    Excluded,

    /// <summary>La règle qui l'emporte pour cette personne : c'est elle qui décide.</summary>
    Applied,

    /// <summary>La règle concerne la personne, mais une autre l'emporte (plus précise, limitée dans le temps…).</summary>
    NotReached,

    /// <summary>Brouillon gardé pour plus tard : ignoré tant qu'il n'est pas marqué prêt.</summary>
    Draft,

    /// <summary>Règle réservée à l'autre sorte de messages (internes ou vers l'extérieur) : ignorée pour ceux-ci.</summary>
    OtherMessages,
}

/// <summary>Une étape de l'explication : la règle, son rang dans l'ordre général et son sort.</summary>
/// <param name="RuleId">Règle.</param>
/// <param name="Position">Rang (1 = la première) dans l'ordre général des règles (<see cref="RulesExplainer.EvaluationOrder"/>).</param>
/// <param name="Status">Sort de la règle pour cette personne.</param>
/// <param name="Targets">Vrai si la cible de la règle concerne la personne (même si la règle n'a pas décidé).</param>
/// <param name="MatchedExclusion">Exception qui exclut la personne (statut <see cref="RuleTraceStatus.Excluded"/>).</param>
public sealed record RuleTraceStep(string RuleId, int Position, RuleTraceStatus Status, bool Targets, RuleTarget? MatchedExclusion)
{
    /// <summary>Cible la plus précise qui concerne la personne (personne nommée, groupe, tout le personnel) ; <c>null</c> sinon.</summary>
    public MatchLevel? Level { get; init; }

    /// <summary>Groupe par lequel la règle concerne la personne (niveau groupe).</summary>
    public string? Group { get; init; }

    /// <summary>Vrai si la règle est limitée dans le temps (dates ou jours de la semaine).</summary>
    public bool TimeLimited { get; init; }

    /// <summary>Vrai si la règle est à égalité avec une autre, sans choix fait (« À décider »).</summary>
    public bool Undecided { get; init; }

    /// <summary>
    /// Pourquoi, en français simple : pour la règle qui décide, ce qui la fait passer avant ; pour une règle qui concerne
    /// la personne sans décider, ce qui fait passer l'autre avant ; pour une règle ignorée, pourquoi. <c>null</c> sinon.
    /// </summary>
    public string? Reason { get; init; }
}

/// <summary>Personne concernée par une règle mais servie par une autre (plus précise, limitée dans le temps, ou règle inactive).</summary>
/// <param name="PersonId">Personne.</param>
/// <param name="DecidedByRuleId">Règle qui décide réellement pour elle (<c>null</c> si aucune).</param>
public sealed record ShadowedPerson(string PersonId, string? DecidedByRuleId)
{
    /// <summary>Pourquoi l'autre règle l'emporte (ou pourquoi celle-ci est ignorée), en français simple.</summary>
    public string? Reason { get; init; }
}

/// <summary>Personne pour qui une règle est à égalité avec une autre, sans choix fait (« À décider »).</summary>
/// <param name="PersonId">Personne.</param>
/// <param name="OtherRuleId">Règle à égalité qui donne une autre signature.</param>
/// <param name="WinsNow">Vrai si la règle l'emporte en attendant une décision.</param>
public sealed record TiedPerson(string PersonId, string OtherRuleId, bool WinsNow);

/// <summary>« Pour qui cette règle s'applique » à une date donnée.</summary>
/// <param name="RuleId">Règle.</param>
/// <param name="Active">Faux si la règle est désactivée ou hors de sa période (ou de ses jours) à cette date.</param>
/// <param name="Applied">Personnes qui reçoivent effectivement la décision de cette règle.</param>
/// <param name="Shadowed">Personnes visées (et non exclues) mais servies par une autre règle.</param>
/// <param name="Excluded">Personnes visées mais exclues par une exception de la règle.</param>
public sealed record RuleCoverage(string RuleId, bool Active, IReadOnlyList<string> Applied, IReadOnlyList<ShadowedPerson> Shadowed, IReadOnlyList<string> Excluded)
{
    /// <summary>Sorte de messages pour laquelle la règle est regardée (la sienne : internes si elle leur est réservée).</summary>
    public MessageKind Messages { get; init; }

    /// <summary>Personnes pour qui la règle est à égalité avec une autre qui donne une autre signature (« À décider »).</summary>
    public IReadOnlyList<TiedPerson> Tied { get; init; } = [];
}

/// <summary>
/// Explications du moteur de règles, pour l'interface : mêmes choix que <see cref="RulesEngine"/> (« le plus précis
/// l'emporte »), mais tolérant aux règles incomplètes (brouillon non enregistré).
/// </summary>
public static class RulesExplainer
{
    private static readonly string[] DayNames = ["dimanche", "lundi", "mardi", "mercredi", "jeudi", "vendredi", "samedi"];

    /// <summary>
    /// Ordre général des règles de signature (actives ou non, brouillons compris), indépendant de la personne :
    /// « aucune signature » pour un groupe ou une personne ; puis réservées à certains messages (internes ou vers
    /// l'extérieur) avant celles pour tous les messages ; puis limitées dans le temps (dates ou jours) avant permanentes ;
    /// puis personnes nommées, groupes, tout le personnel ; puis choix faits dans « À décider », priorité croissante et
    /// identifiant. Les ajouts (bannières) ont leur propre ordre : <see cref="AdditionOrder"/>.
    /// </summary>
    public static IReadOnlyList<SignatureRule> EvaluationOrder(IEnumerable<SignatureRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var list = rules.Where(r => r is not null && r.Layer == RuleLayer.Signature).Select(r => (Rule: r, Tier: StaticTier(r))).ToList();
        return list
            .Select(x => (x.Rule, x.Tier, BeatenBy: list.Count(o => !ReferenceEquals(o.Rule, x.Rule) && o.Tier == x.Tier && o.Rule.Beats(x.Rule))))
            .OrderBy(x => x.Tier.Without)
            .ThenBy(x => x.Tier.Unscoped)
            .ThenBy(x => x.Tier.Permanent)
            .ThenBy(x => x.Tier.Level)
            .ThenBy(x => x.BeatenBy)
            .ThenBy(x => x.Rule.Priority)
            .ThenBy(x => x.Rule.Id ?? string.Empty, StringComparer.Ordinal)
            .Select(x => x.Rule)
            .ToList();
    }

    /// <summary>Ajouts (bannières, images retirées), dans leur ordre d'empilement.</summary>
    public static IReadOnlyList<SignatureRule> AdditionOrder(IEnumerable<SignatureRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules.Where(r => r is not null && r.Layer == RuleLayer.Addition)
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Id ?? string.Empty, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Ajouts pour une personne : chacun s'applique s'il est actif à cette date, vaut pour cette sorte de messages, vise
    /// la personne sans l'exclure, et si la signature décidée n'est pas « aucune signature » (<paramref name="baseAction"/>).
    /// </summary>
    public static IReadOnlyList<RuleTraceStep> ExplainAdditions(IEnumerable<SignatureRule> rules, DirectoryPerson person, DateOnly on, RuleAction? baseAction, MessageKind kind = MessageKind.External)
    {
        ArgumentNullException.ThrowIfNull(person);
        var steps = new List<RuleTraceStep>();
        int position = 0;
        foreach (SignatureRule rule in AdditionOrder(rules))
        {
            position++;
            bool targets = Targets(rule, person);
            RuleTarget? exclusion = targets ? MatchingExclusion(rule, person) : null;
            RuleTraceStatus status = rule.Draft ? RuleTraceStatus.Draft
                : !rule.Enabled ? RuleTraceStatus.Disabled
                : !rule.AppliesTo(kind) ? RuleTraceStatus.OtherMessages
                : !rule.IsActiveOn(on) ? RuleTraceStatus.OutsidePeriod
                : !targets ? RuleTraceStatus.NotTargeted
                : exclusion is not null ? RuleTraceStatus.Excluded
                : baseAction is null or RuleAction.NoSignature ? RuleTraceStatus.NotReached
                : RuleTraceStatus.Applied;
            steps.Add(new RuleTraceStep(rule.Id ?? string.Empty, position, status, targets, exclusion)
            {
                TimeLimited = rule.IsTimeLimited,
                Reason = status is RuleTraceStatus.Draft or RuleTraceStatus.Disabled or RuleTraceStatus.OtherMessages or RuleTraceStatus.OutsidePeriod ? InactiveText(rule, on, kind) : null,
            });
        }

        return steps;
    }

    /// <summary>
    /// Pour chaque ajout : qui le reçoit, qui est visé mais n'a aucune signature (« aucune signature »), qui est exclu.
    /// Chaque ajout est regardé pour sa sorte de messages (<see cref="SignatureRule.OwnKind"/>).
    /// </summary>
    public static IReadOnlyList<RuleCoverage> AdditionCoverage(IEnumerable<SignatureRule> rules, IEnumerable<DirectoryPerson> persons, DateOnly on)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(persons);
        List<SignatureRule> all = rules.Where(r => r is not null).ToList();
        IReadOnlyList<SignatureRule> ordered = AdditionOrder(all);
        var applied = ordered.Select(_ => new List<string>()).ToArray();
        var shadowed = ordered.Select(_ => new List<ShadowedPerson>()).ToArray();
        var excluded = ordered.Select(_ => new List<string>()).ToArray();
        foreach (DirectoryPerson person in persons.Where(p => p is not null && p.Enabled && !string.IsNullOrWhiteSpace(p.PrimaryAddress)).OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            var traces = new Dictionary<MessageKind, (RuleCandidate? Decided, IReadOnlyList<RuleTraceStep> Steps)>();
            (RuleCandidate? Decided, IReadOnlyList<RuleTraceStep> Steps) TraceFor(MessageKind kind)
            {
                if (!traces.TryGetValue(kind, out var found))
                {
                    IReadOnlyList<RuleCandidate> ranked = RulesEngine.Candidates(all, person, on, kind);
                    RuleCandidate? first = ranked.Count > 0 ? ranked[0] : null;
                    traces[kind] = found = (first, ExplainAdditions(ordered, person, on, first?.Rule.Action, kind));
                }

                return found;
            }

            for (int i = 0; i < ordered.Count; i++)
            {
                (RuleCandidate? decided, IReadOnlyList<RuleTraceStep> trace) = TraceFor(ordered[i].OwnKind);
                RuleTraceStep step = trace[i];
                if (step.Status == RuleTraceStatus.Applied)
                {
                    applied[i].Add(person.Id);
                }
                else if (step.Targets && step.MatchedExclusion is not null)
                {
                    excluded[i].Add(person.Id);
                }
                else if (step.Targets && step.Status == RuleTraceStatus.NotReached)
                {
                    shadowed[i].Add(new ShadowedPerson(person.Id, decided?.Rule.Id) { Reason = "sans signature : rien n'est ajouté" });
                }
            }
        }

        return ordered.Select((rule, i) => new RuleCoverage(rule.Id ?? string.Empty, SignatureRule.IsLive(rule) && rule.IsActiveOn(on), applied[i], shadowed[i], excluded[i])
        {
            Messages = rule.OwnKind,
        }).ToList();
    }

    /// <summary>
    /// Parcours des règles pour une personne, dans l'ordre général, avec le sort de chacune et pourquoi, pour une sorte
    /// de messages (vers l'extérieur par défaut).
    /// </summary>
    public static IReadOnlyList<RuleTraceStep> Explain(IEnumerable<SignatureRule> rules, DirectoryPerson person, DateOnly on, MessageKind kind = MessageKind.External)
    {
        ArgumentNullException.ThrowIfNull(person);
        return Trace(EvaluationOrder(rules), person, on, kind).Steps;
    }

    /// <summary>
    /// Pour chaque règle : qui la reçoit, qui est visé mais servi par une autre règle, qui est exclu, et pour qui elle
    /// est à égalité avec une autre (« À décider »). Chaque règle est regardée pour sa sorte de messages (internes si elle
    /// leur est réservée, sinon vers l'extérieur). Les personnes désactivées ou sans adresse sont ignorées, comme à la
    /// publication.
    /// </summary>
    public static IReadOnlyList<RuleCoverage> Coverage(IEnumerable<SignatureRule> rules, IEnumerable<DirectoryPerson> persons, DateOnly on)
    {
        ArgumentNullException.ThrowIfNull(persons);
        IReadOnlyList<SignatureRule> ordered = EvaluationOrder(rules);
        var applied = ordered.Select(_ => new List<string>()).ToArray();
        var shadowed = ordered.Select(_ => new List<ShadowedPerson>()).ToArray();
        var excluded = ordered.Select(_ => new List<string>()).ToArray();
        var tied = ordered.Select(_ => new List<TiedPerson>()).ToArray();

        foreach (DirectoryPerson person in persons.Where(p => p is not null && p.Enabled && !string.IsNullOrWhiteSpace(p.PrimaryAddress)).OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            var traces = new Dictionary<MessageKind, (IReadOnlyList<RuleTraceStep> Steps, IReadOnlyList<RuleCandidate> Ranked, IReadOnlyList<RuleCandidate> Undecided)>();
            for (int i = 0; i < ordered.Count; i++)
            {
                MessageKind kind = ordered[i].OwnKind;
                if (!traces.TryGetValue(kind, out var found))
                {
                    traces[kind] = found = Trace(ordered, person, on, kind);
                }

                (IReadOnlyList<RuleTraceStep> trace, IReadOnlyList<RuleCandidate> ranked, IReadOnlyList<RuleCandidate> undecided) = found;
                RuleCandidate? winner = ranked.Count > 0 ? ranked[0] : null;
                RuleTraceStep step = trace[i];
                if (step.Status == RuleTraceStatus.Applied)
                {
                    applied[i].Add(person.Id);
                }
                else if (step.Targets && step.MatchedExclusion is not null)
                {
                    excluded[i].Add(person.Id);
                }
                else if (step.Targets && step.Status is RuleTraceStatus.NotReached or RuleTraceStatus.Disabled or RuleTraceStatus.OutsidePeriod or RuleTraceStatus.Draft)
                {
                    shadowed[i].Add(new ShadowedPerson(person.Id, winner?.Rule.Id) { Reason = step.Reason });
                }

                if (step.Undecided)
                {
                    SignatureRule rule = ordered[i];
                    RuleCandidate? other = undecided.FirstOrDefault(c => !ReferenceEquals(c.Rule, rule) && !RulesEngine.SameOutcome(c.Rule, rule));
                    if (other is not null)
                    {
                        tied[i].Add(new TiedPerson(person.Id, other.Rule.Id ?? string.Empty, ReferenceEquals(winner?.Rule, rule)));
                    }
                }
            }
        }

        return ordered.Select((rule, i) => new RuleCoverage(rule.Id ?? string.Empty, SignatureRule.IsLive(rule) && rule.IsActiveOn(on), applied[i], shadowed[i], excluded[i])
        {
            Tied = tied[i],
            Messages = rule.OwnKind,
        }).ToList();
    }

    /// <summary>Vrai si la cible de la règle concerne la personne (exceptions non comprises).</summary>
    public static bool Targets(SignatureRule rule, DirectoryPerson person)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return RulesEngine.MatchesAny(rule, person);
    }

    /// <summary>Première exception de la règle qui concerne la personne, ou <c>null</c>.</summary>
    public static RuleTarget? MatchingExclusion(SignatureRule rule, DirectoryPerson person)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return (rule.Exclusions ?? []).FirstOrDefault(e => e is not null && RulesEngine.Matches(e, person));
    }

    /// <summary>Jours de la semaine en français : « le lundi et le mardi », « le lundi, le mardi et le jeudi ».</summary>
    public static string DaysText(IEnumerable<DayOfWeek> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        List<string> names = [.. days.Where(d => Enum.IsDefined(d)).Distinct().OrderBy(SignatureRule.IsoDay).Select(d => "le " + DayNames[(int)d])];
        return names.Count switch
        {
            0 => "tous les jours",
            1 => names[0],
            _ => string.Join(", ", names.Take(names.Count - 1)) + " et " + names[^1],
        };
    }

    /// <summary>Comment la règle atteint la personne : « personne nommée », « son groupe « X » », « tout le personnel ».</summary>
    public static string ReachText(RuleCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return candidate.Level switch
        {
            MatchLevel.Person => "personne nommée",
            MatchLevel.Group => "son groupe « " + candidate.Group + " »",
            _ => "tout le personnel",
        };
    }

    /// <summary>
    /// Pourquoi <paramref name="winner"/> passe avant <paramref name="loser"/> pour une personne, en français simple
    /// (« personne nommée : passe avant son groupe « Ventes » », « pendant ses dates, passe avant une signature
    /// permanente », « choix fait dans « À décider » »…).
    /// </summary>
    public static string WhyWins(RuleCandidate winner, RuleCandidate loser)
    {
        ArgumentNullException.ThrowIfNull(winner);
        ArgumentNullException.ThrowIfNull(loser);
        if (winner.AlwaysWithout && !loser.AlwaysWithout)
        {
            return "« sans signature » passe toujours avant";
        }

        if (winner.Scoped && !loser.Scoped)
        {
            return MessagesText(winner.Rule.Messages!.Value) + " : la signature prévue pour eux passe avant le reste";
        }

        if (winner.TimeLimited && !loser.TimeLimited)
        {
            return winner.Rule.IsTemporary
                ? (winner.Rule.HasDays ? DaysText(winner.Rule.Days!) + ", " : string.Empty) + "pendant ses dates, passe avant une signature permanente"
                : DaysText(winner.Rule.Days!) + ", passe avant la signature habituelle";
        }

        if (winner.Level < loser.Level)
        {
            string other = loser.Level == MatchLevel.Group ? "son groupe « " + loser.Group + " »" : "tout le personnel";
            return winner.Level == MatchLevel.Person ? "personne nommée : passe avant " + other : ReachText(winner) + " passe avant " + other;
        }

        if (loser.BeatenBy > winner.BeatenBy)
        {
            return "choix fait dans « À décider »";
        }

        if (RulesEngine.SameOutcome(winner.Rule, loser.Rule))
        {
            return winner.Rule.Action == RuleAction.NoSignature ? "même résultat : aucune signature" : "même signature";
        }

        return winner.Level == MatchLevel.Everyone
            ? "toutes deux pour tout le personnel"
            : "à égalité : à choisir dans « À décider »";
    }

    /// <summary>Messages auxquels une règle est réservée, en français : « messages internes », « messages vers l'extérieur ».</summary>
    public static string MessagesText(MessageScope scope) => scope == MessageScope.Internal ? "messages internes" : "messages vers l'extérieur";

    /// <summary>Sorte de messages en français : « messages internes », « messages vers l'extérieur ».</summary>
    public static string MessagesText(MessageKind kind) => kind == MessageKind.Internal ? "messages internes" : "messages vers l'extérieur";

    /// <summary>
    /// Pourquoi une règle est ignorée ce jour-là, pour cette sorte de messages : brouillon, arrêtée, réservée à l'autre
    /// sorte de messages, hors de ses dates, pas ce jour de la semaine.
    /// </summary>
    public static string? InactiveText(SignatureRule rule, DateOnly on, MessageKind kind = MessageKind.External)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (rule.Draft)
        {
            return "brouillon : pas encore envoyé";
        }

        if (!rule.Enabled)
        {
            return "arrêté";
        }

        if (!rule.AppliesTo(kind) && rule.Messages is { } scope)
        {
            return "seulement pour les " + MessagesText(scope);
        }

        if ((rule.ValidFrom is { } from && on < from) || (rule.ValidUntil is { } until && on > until))
        {
            return "hors de ses dates";
        }

        return rule.IsActiveOn(on) ? null : "pas ce jour-là (seulement " + DaysText(rule.Days ?? []) + ")";
    }

    private static (int Without, int Unscoped, int Permanent, MatchLevel Level) StaticTier(SignatureRule rule)
    {
        MatchLevel level = MatchLevel.Everyone;
        foreach (RuleTarget? target in (rule.AlsoTargets ?? []).Prepend(rule.Target))
        {
            MatchLevel current = target?.Kind switch
            {
                TargetKind.User => MatchLevel.Person,
                TargetKind.Group => MatchLevel.Group,
                _ => MatchLevel.Everyone,
            };
            level = current < level ? current : level;
        }

        return (rule.Action == RuleAction.NoSignature && level != MatchLevel.Everyone ? 0 : 1, rule.Messages is null ? 1 : 0, rule.IsTimeLimited ? 0 : 1, level);
    }

    private static (IReadOnlyList<RuleTraceStep> Steps, IReadOnlyList<RuleCandidate> Ranked, IReadOnlyList<RuleCandidate> Undecided) Trace(
        IReadOnlyList<SignatureRule> ordered, DirectoryPerson person, DateOnly on, MessageKind kind)
    {
        IReadOnlyList<RuleCandidate> ranked = RulesEngine.Candidates(ordered, person, on, kind);
        IReadOnlyList<RuleCandidate> undecided = RulesEngine.Undecided(ranked);
        RuleCandidate? winner = ranked.Count > 0 ? ranked[0] : null;
        var steps = new List<RuleTraceStep>(ordered.Count);
        int position = 0;
        foreach (SignatureRule rule in ordered)
        {
            position++;
            bool targets = Targets(rule, person);
            RuleTarget? exclusion = targets ? MatchingExclusion(rule, person) : null;
            RuleCandidate? candidate = ranked.FirstOrDefault(c => ReferenceEquals(c.Rule, rule));
            RuleTraceStatus status = rule.Draft ? RuleTraceStatus.Draft
                : !rule.Enabled ? RuleTraceStatus.Disabled
                : !rule.AppliesTo(kind) ? RuleTraceStatus.OtherMessages
                : !rule.IsActiveOn(on) ? RuleTraceStatus.OutsidePeriod
                : !targets ? RuleTraceStatus.NotTargeted
                : exclusion is not null ? RuleTraceStatus.Excluded
                : ReferenceEquals(winner?.Rule, rule) ? RuleTraceStatus.Applied
                : RuleTraceStatus.NotReached;
            (MatchLevel Level, string? Group)? reach = candidate is not null ? (candidate.Level, candidate.Group) : targets ? RulesEngine.Reach(rule, person) : null;
            string? reason = status switch
            {
                RuleTraceStatus.Applied => ranked.Count > 1 ? WhyWins(winner!, ranked[1]) : ReachText(winner!),
                RuleTraceStatus.NotReached when candidate is not null && winner is not null => WhyWins(winner, candidate),
                RuleTraceStatus.Draft or RuleTraceStatus.Disabled or RuleTraceStatus.OtherMessages or RuleTraceStatus.OutsidePeriod => InactiveText(rule, on, kind),
                _ => null,
            };
            steps.Add(new RuleTraceStep(rule.Id ?? string.Empty, position, status, targets, exclusion)
            {
                Level = reach?.Level,
                Group = reach?.Group,
                TimeLimited = rule.IsTimeLimited,
                Undecided = candidate is not null && undecided.Any(c => ReferenceEquals(c.Rule, rule)),
                Reason = reason,
            });
        }

        return (steps, ranked, undecided);
    }
}
