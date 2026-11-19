using System;
using System.Collections.Generic;
using System.Linq;

namespace SigMgr.Rules;

/// <summary>Sort d'une règle lors de l'évaluation pour une personne (explication « pourquoi cette signature »).</summary>
public enum RuleTraceStatus
{
    /// <summary>Règle désactivée : ignorée.</summary>
    Disabled,

    /// <summary>Règle temporaire hors de sa période à cette date : ignorée.</summary>
    OutsidePeriod,

    /// <summary>La cible de la règle ne concerne pas cette personne.</summary>
    NotTargeted,

    /// <summary>La cible concerne la personne, mais une exception l'exclut.</summary>
    Excluded,

    /// <summary>Première règle qui concerne la personne : c'est elle qui décide.</summary>
    Applied,

    /// <summary>Règle évaluée après celle qui a décidé : sans effet pour cette personne.</summary>
    NotReached,
}

/// <summary>Une étape de l'explication : la règle, son rang dans l'ordre d'évaluation et son sort.</summary>
/// <param name="RuleId">Règle.</param>
/// <param name="Position">Rang (1 = évaluée en premier) parmi toutes les règles, actives ou non.</param>
/// <param name="Status">Sort de la règle pour cette personne.</param>
/// <param name="Targets">Vrai si la cible de la règle concerne la personne (même si la règle n'a pas décidé).</param>
/// <param name="MatchedExclusion">Exception qui exclut la personne (statut <see cref="RuleTraceStatus.Excluded"/>).</param>
public sealed record RuleTraceStep(string RuleId, int Position, RuleTraceStatus Status, bool Targets, RuleTarget? MatchedExclusion);

/// <summary>Personne concernée par une règle mais servie par une autre (plus prioritaire, ou règle inactive).</summary>
/// <param name="PersonId">Personne.</param>
/// <param name="DecidedByRuleId">Règle qui décide réellement pour elle (<c>null</c> si aucune).</param>
public sealed record ShadowedPerson(string PersonId, string? DecidedByRuleId);

/// <summary>« Pour qui cette règle s'applique » à une date donnée.</summary>
/// <param name="RuleId">Règle.</param>
/// <param name="Active">Faux si la règle est désactivée ou hors de sa période à cette date.</param>
/// <param name="Applied">Personnes qui reçoivent effectivement la décision de cette règle.</param>
/// <param name="Shadowed">Personnes visées (et non exclues) mais servies par une autre règle.</param>
/// <param name="Excluded">Personnes visées mais exclues par une exception de la règle.</param>
public sealed record RuleCoverage(string RuleId, bool Active, IReadOnlyList<string> Applied, IReadOnlyList<ShadowedPerson> Shadowed, IReadOnlyList<string> Excluded);

/// <summary>
/// Explications du moteur de règles, pour l'interface : même ordre et mêmes correspondances que
/// <see cref="RulesEngine"/>, mais tolérant aux règles incomplètes (brouillon non enregistré).
/// </summary>
public static class RulesExplainer
{
    /// <summary>Ordre d'évaluation de toutes les règles (actives ou non) : priorité croissante puis identifiant.</summary>
    public static IReadOnlyList<SignatureRule> EvaluationOrder(IEnumerable<SignatureRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules.Where(r => r is not null)
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Id ?? string.Empty, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Parcours des règles pour une personne, dans l'ordre d'évaluation, avec le sort de chacune.</summary>
    public static IReadOnlyList<RuleTraceStep> Explain(IEnumerable<SignatureRule> rules, DirectoryPerson person, DateOnly on)
    {
        ArgumentNullException.ThrowIfNull(person);
        var steps = new List<RuleTraceStep>();
        bool decided = false;
        int position = 0;
        foreach (SignatureRule rule in EvaluationOrder(rules))
        {
            position++;
            bool targets = Targets(rule, person);
            RuleTarget? exclusion = targets ? MatchingExclusion(rule, person) : null;
            RuleTraceStatus status;
            if (!rule.Enabled)
            {
                status = RuleTraceStatus.Disabled;
            }
            else if (!rule.IsActiveOn(on))
            {
                status = RuleTraceStatus.OutsidePeriod;
            }
            else if (decided)
            {
                status = RuleTraceStatus.NotReached;
            }
            else if (!targets)
            {
                status = RuleTraceStatus.NotTargeted;
            }
            else if (exclusion is not null)
            {
                status = RuleTraceStatus.Excluded;
            }
            else
            {
                status = RuleTraceStatus.Applied;
                decided = true;
            }

            steps.Add(new RuleTraceStep(rule.Id ?? string.Empty, position, status, targets, exclusion));
        }

        return steps;
    }

    /// <summary>
    /// Pour chaque règle : qui la reçoit, qui est visé mais servi par une autre règle, qui est exclu. Les personnes
    /// désactivées ou sans adresse sont ignorées, comme à la publication.
    /// </summary>
    public static IReadOnlyList<RuleCoverage> Coverage(IEnumerable<SignatureRule> rules, IEnumerable<DirectoryPerson> persons, DateOnly on)
    {
        ArgumentNullException.ThrowIfNull(persons);
        IReadOnlyList<SignatureRule> ordered = EvaluationOrder(rules);
        var applied = ordered.Select(_ => new List<string>()).ToArray();
        var shadowed = ordered.Select(_ => new List<ShadowedPerson>()).ToArray();
        var excluded = ordered.Select(_ => new List<string>()).ToArray();

        foreach (DirectoryPerson person in persons.Where(p => p is not null && p.Enabled && !string.IsNullOrWhiteSpace(p.PrimaryAddress)).OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            IReadOnlyList<RuleTraceStep> trace = Explain(ordered, person, on);
            string? decider = trace.FirstOrDefault(s => s.Status == RuleTraceStatus.Applied)?.RuleId;
            for (int i = 0; i < trace.Count; i++)
            {
                RuleTraceStep step = trace[i];
                if (step.Status == RuleTraceStatus.Applied)
                {
                    applied[i].Add(person.Id);
                }
                else if (step.Targets && step.MatchedExclusion is not null)
                {
                    excluded[i].Add(person.Id);
                }
                else if (step.Targets && step.Status is RuleTraceStatus.NotReached or RuleTraceStatus.Disabled or RuleTraceStatus.OutsidePeriod)
                {
                    shadowed[i].Add(new ShadowedPerson(person.Id, decider));
                }
            }
        }

        return ordered.Select((rule, i) => new RuleCoverage(rule.Id ?? string.Empty, rule.Enabled && rule.IsActiveOn(on), applied[i], shadowed[i], excluded[i])).ToList();
    }

    /// <summary>Vrai si la cible de la règle concerne la personne (exceptions non comprises).</summary>
    public static bool Targets(SignatureRule rule, DirectoryPerson person)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Target is not null && RulesEngine.Matches(rule.Target, person);
    }

    /// <summary>Première exception de la règle qui concerne la personne, ou <c>null</c>.</summary>
    public static RuleTarget? MatchingExclusion(SignatureRule rule, DirectoryPerson person)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Exclusions.FirstOrDefault(e => e is not null && RulesEngine.Matches(e, person));
    }
}
