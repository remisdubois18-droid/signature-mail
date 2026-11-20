using System;
using System.Collections.Generic;
using System.Linq;

namespace SigMgr.Rules;

/// <summary>
/// Moteur de règles indépendant de toute messagerie : <c>contexte → décision</c>.
/// Déterministe : le résultat ne dépend ni de l'ordre de saisie des règles ni de l'ordre des personnes.
/// </summary>
public static class RulesEngine
{
    public static IReadOnlyList<RuleIssue> Validate(IReadOnlyCollection<SignatureRule> rules, IReadOnlySet<string> knownTemplateIds)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(knownTemplateIds);
        var issues = new List<RuleIssue>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var priorities = new Dictionary<(RuleLayer, int), string>();

        foreach (SignatureRule rule in rules)
        {
            if (string.IsNullOrWhiteSpace(rule.Id) || !ids.Add(rule.Id))
            {
                issues.Add(Error(rule.Id, "Identifiant de règle manquant ou en double."));
            }

            // Brouillon gardé pour plus tard : ni évalué ni envoyé ; il est vérifié quand il est marqué prêt.
            if (rule.Draft)
            {
                continue;
            }

            if (rule.Target is null)
            {
                issues.Add(Error(rule.Id, "Cible manquante."));
                continue;
            }

            if (rule.Target.Kind != TargetKind.All && string.IsNullOrWhiteSpace(rule.Target.Value))
            {
                issues.Add(Error(rule.Id, "Précisez le groupe ou l'utilisateur ciblé."));
            }

            foreach (RuleTarget exclusion in rule.Exclusions)
            {
                if (exclusion is null || exclusion.Kind == TargetKind.All || string.IsNullOrWhiteSpace(exclusion.Value))
                {
                    issues.Add(Error(rule.Id, "Une exclusion doit viser un groupe ou un utilisateur précis."));
                }
            }

            foreach (RuleTarget other in rule.AlsoTargets ?? [])
            {
                if (other is null || other.Kind == TargetKind.All || string.IsNullOrWhiteSpace(other.Value))
                {
                    issues.Add(Error(rule.Id, "Chaque groupe ou personne visé doit être précisé."));
                }
            }

            if (rule.Layer == RuleLayer.Addition && rule.Action != RuleAction.ApplyTemplate)
            {
                issues.Add(Error(rule.Id, "Un ajout doit indiquer la bannière ou l'image à ajouter."));
            }

            if (rule.Action == RuleAction.ApplyTemplate)
            {
                if (string.IsNullOrWhiteSpace(rule.TemplateId))
                {
                    issues.Add(Error(rule.Id, "Choisissez la signature à appliquer."));
                }
                else if (!knownTemplateIds.Contains(rule.TemplateId))
                {
                    issues.Add(Error(rule.Id, "Signature inconnue : " + rule.TemplateId));
                }
            }

            if (!rule.Enabled)
            {
                continue;
            }

            if (rule.ValidFrom is not null && rule.ValidUntil is not null && rule.ValidUntil < rule.ValidFrom)
            {
                issues.Add(Error(rule.Id, "La date de fin de la période précède la date de début."));
            }

            if (rule.Priority <= 0)
            {
                issues.Add(Error(rule.Id, "La priorité doit être un entier positif (1 = évaluée en premier)."));
            }
            else if (priorities.TryGetValue((rule.Layer, rule.Priority), out string? other))
            {
                issues.Add(Error(rule.Id, "Priorité " + rule.Priority + " déjà utilisée par la règle " + other + "."));
            }
            else
            {
                priorities[(rule.Layer, rule.Priority)] = rule.Id;
            }
        }

        // La règle par défaut doit être permanente : une règle temporaire ne couvre pas toutes les dates.
        List<SignatureRule> defaults = rules.Where(r => SignatureRule.IsLive(r) && r.Layer == RuleLayer.Signature && r.Target?.Kind == TargetKind.All && r.Exclusions.Count == 0 && !r.IsTemporary).ToList();
        if (defaults.Count == 0)
        {
            issues.Add(Error(string.Empty, "Une règle par défaut « Tous les utilisateurs », active, sans exclusion et sans période, est obligatoire."));
        }
        else
        {
            int lowestDefault = defaults.Min(r => r.Priority);
            foreach (SignatureRule shadowed in rules.Where(r => SignatureRule.IsLive(r) && r.Layer == RuleLayer.Signature && r.Priority > lowestDefault))
            {
                issues.Add(new RuleIssue(RuleIssueSeverity.Warning, shadowed.Id, "Cette règle ne s'appliquera jamais : la règle par défaut est évaluée avant elle."));
            }
        }

        return issues;
    }

    /// <summary>
    /// Décision pour une personne à une date donnée (aujourd'hui par défaut). Renvoie <c>null</c> si aucune règle ne
    /// correspond (impossible avec un ensemble valide).
    /// </summary>
    public static RuleDecision? Evaluate(IEnumerable<SignatureRule> rules, DirectoryPerson person, DateOnly? on = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(person);
        return Evaluate(Order(rules, on ?? Today()), person);
    }

    /// <summary>Dates (après <paramref name="from"/>) où l'affectation peut changer : début et lendemain de fin des règles temporaires.</summary>
    public static IReadOnlyList<DateOnly> ChangeDates(IEnumerable<SignatureRule> rules, DateOnly from)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var dates = new SortedSet<DateOnly>();
        foreach (SignatureRule rule in rules.Where(r => SignatureRule.IsLive(r) && r.IsTemporary))
        {
            if (rule.ValidFrom is { } start && start > from)
            {
                dates.Add(start);
            }

            if (rule.ValidUntil is { } end && end < DateOnly.MaxValue && end.AddDays(1) > from)
            {
                dates.Add(end.AddDays(1));
            }
        }

        return [.. dates];
    }

    /// <summary>
    /// Compile les affectations par adresse d'envoi (adresse principale et alias). Les personnes désactivées
    /// sont ignorées. Une adresse revendiquée par deux personnes est exclue et signalée.
    /// </summary>
    public static CompiledAssignments Compile(IReadOnlyCollection<SignatureRule> rules, IEnumerable<DirectoryPerson> persons, IReadOnlySet<string> knownTemplateIds, DateOnly? on = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(persons);
        IReadOnlyList<RuleIssue> issues = Validate(rules, knownTemplateIds);
        RuleIssue[] errors = issues.Where(i => i.Severity == RuleIssueSeverity.Error).ToArray();
        if (errors.Length > 0)
        {
            throw new RuleSetValidationException(errors);
        }

        IReadOnlyList<SignatureRule> ordered = Order(rules, on ?? Today());
        var byAddress = new Dictionary<string, AddressAssignment>(StringComparer.OrdinalIgnoreCase);
        var conflicts = new List<AddressConflict>();
        var conflicted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int skipped = 0;

        foreach (DirectoryPerson person in persons.OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            if (!person.Enabled || string.IsNullOrWhiteSpace(person.PrimaryAddress))
            {
                skipped++;
                continue;
            }

            RuleDecision decision = Evaluate(ordered, person)
                ?? throw new InvalidOperationException("Aucune règle applicable malgré une règle par défaut valide.");

            foreach ((string address, bool primary) in Addresses(person))
            {
                if (conflicted.Contains(address))
                {
                    continue;
                }

                if (byAddress.TryGetValue(address, out AddressAssignment? existing))
                {
                    if (!string.Equals(existing.PersonId, person.Id, StringComparison.Ordinal))
                    {
                        conflicts.Add(new AddressConflict(address.ToLowerInvariant(), existing.PersonId, person.Id));
                        byAddress.Remove(address);
                        conflicted.Add(address);
                    }

                    continue;
                }

                byAddress[address] = new AddressAssignment(address.ToLowerInvariant(), person.Id, primary, decision);
            }
        }

        List<AddressAssignment> assignments = byAddress.Values.OrderBy(a => a.Address, StringComparer.Ordinal).ToList();
        return new CompiledAssignments(assignments, conflicts, skipped, issues.Where(i => i.Severity == RuleIssueSeverity.Warning).ToList());
    }

    private static DateOnly Today() => DateOnly.FromDateTime(DateTime.Now);

    private static List<SignatureRule> Order(IEnumerable<SignatureRule> rules, DateOnly on) =>
        rules.Where(r => SignatureRule.IsLive(r) && r.IsActiveOn(on))
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Id, StringComparer.Ordinal)
            .ToList();

    private static RuleDecision? Evaluate(IReadOnlyList<SignatureRule> ordered, DirectoryPerson person)
    {
        foreach (SignatureRule rule in ordered.Where(r => r.Layer == RuleLayer.Signature))
        {
            if (!Applies(rule, person))
            {
                continue;
            }

            // Ajouts (bannières, images retirées) : tous ceux qui concernent la personne, empilés par priorité ;
            // aucun pour « aucune signature » (comptes techniques).
            IReadOnlyList<RuleAddition> additions = rule.Action == RuleAction.NoSignature
                ? []
                : ordered.Where(a => a.Layer == RuleLayer.Addition && a.Action == RuleAction.ApplyTemplate && !string.IsNullOrEmpty(a.TemplateId) && Applies(a, person))
                    .Select(a => new RuleAddition(a.Id, a.TemplateId!))
                    .ToList();
            return new RuleDecision(
                rule.Id,
                rule.Action,
                rule.Action == RuleAction.ApplyTemplate ? rule.TemplateId : null,
                rule.Lock)
            {
                Additions = additions,
            };
        }

        return null;
    }

    private static bool Applies(SignatureRule rule, DirectoryPerson person) =>
        MatchesAny(rule, person) && !rule.Exclusions.Any(e => Matches(e, person));

    /// <summary>Vrai si la cible principale ou l'une des cibles supplémentaires concerne la personne.</summary>
    internal static bool MatchesAny(SignatureRule rule, DirectoryPerson person) =>
        (rule.Target is not null && Matches(rule.Target, person)) || (rule.AlsoTargets ?? []).Any(t => t is not null && Matches(t, person));

    internal static bool Matches(RuleTarget target, DirectoryPerson person)
    {
        string value = (target.Value ?? string.Empty).Trim();
        return target.Kind switch
        {
            TargetKind.All => true,
            TargetKind.Group => person.Groups.Any(g => string.Equals(g, value, StringComparison.OrdinalIgnoreCase)),
            TargetKind.User => string.Equals(person.Id, value, StringComparison.OrdinalIgnoreCase)
                || Addresses(person).Any(a => string.Equals(a.Address, value, StringComparison.OrdinalIgnoreCase)),
            _ => false,
        };
    }

    private static IEnumerable<(string Address, bool Primary)> Addresses(DirectoryPerson person)
    {
        yield return (person.PrimaryAddress.Trim(), true);
        foreach (string alias in person.Aliases)
        {
            if (!string.IsNullOrWhiteSpace(alias) && !string.Equals(alias.Trim(), person.PrimaryAddress.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                yield return (alias.Trim(), false);
            }
        }
    }

    private static RuleIssue Error(string ruleId, string message) => new(RuleIssueSeverity.Error, ruleId ?? string.Empty, message);
}

/// <summary>Résultat de compilation, trié par adresse (sortie déterministe).</summary>
public sealed class CompiledAssignments
{
    internal CompiledAssignments(IReadOnlyList<AddressAssignment> assignments, IReadOnlyList<AddressConflict> conflicts, int skippedPersons, IReadOnlyList<RuleIssue> warnings)
    {
        Assignments = assignments;
        Conflicts = conflicts;
        SkippedPersons = skippedPersons;
        Warnings = warnings;
    }

    public IReadOnlyList<AddressAssignment> Assignments { get; }

    public IReadOnlyList<AddressConflict> Conflicts { get; }

    /// <summary>Personnes ignorées (désactivées ou sans adresse).</summary>
    public int SkippedPersons { get; }

    public IReadOnlyList<RuleIssue> Warnings { get; }
}
