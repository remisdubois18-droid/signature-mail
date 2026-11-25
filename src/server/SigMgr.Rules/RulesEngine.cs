using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace SigMgr.Rules;

/// <summary>
/// Moteur de règles indépendant de toute messagerie : <c>contexte → décision</c>. Pour la signature, « le plus précis
/// l'emporte » (<see cref="Candidates"/>) ; les ajouts (bannières) s'empilent par priorité.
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

            if (rule.Days is { } days && days.Any(d => !Enum.IsDefined(d)))
            {
                issues.Add(Error(rule.Id, "Jour de la semaine inconnu."));
            }

            if (rule.Messages is { } messages && !Enum.IsDefined(messages))
            {
                issues.Add(Error(rule.Id, "Type de messages inconnu (internes ou vers l'extérieur)."));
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

        // La règle par défaut doit être permanente, valable tous les jours et pour tous les messages : sinon elle ne couvre
        // pas toutes les dates ni tous les envois.
        List<SignatureRule> defaults = rules.Where(r => IsEveryoneOnly(r) && r.Exclusions.Count == 0 && !r.IsTimeLimited && r.Messages is null).ToList();
        if (defaults.Count == 0)
        {
            issues.Add(Error(string.Empty, "Une règle par défaut « Tous les utilisateurs », active, sans exclusion et sans période, valable tous les jours et pour tous les messages, est obligatoire."));
        }
        else
        {
            // « Le plus précis l'emporte » : seule une règle permanente, pour tous les messages, qui vise uniquement tout le
            // personnel, battue à égalité par une règle par défaut, ne peut jamais s'appliquer.
            foreach (SignatureRule shadowed in rules.Where(r => IsEveryoneOnly(r) && !r.IsTimeLimited && r.Messages is null))
            {
                SignatureRule? before = defaults.Where(d => !ReferenceEquals(d, shadowed) && WinsTie(d, shadowed))
                    .OrderBy(d => d.Priority).ThenBy(d => d.Id, StringComparer.Ordinal).FirstOrDefault();
                if (before is not null)
                {
                    issues.Add(new RuleIssue(RuleIssueSeverity.Warning, shadowed.Id,
                        "Ne s'appliquera jamais : « " + (string.IsNullOrWhiteSpace(before.Name) ? before.Id : before.Name) + " » vise aussi tout le personnel, sans exception, et passe avant."));
                }
            }
        }

        return issues;
    }

    /// <summary>Règle de signature envoyée qui ne vise que « tout le personnel » (aucun groupe ni personne en plus).</summary>
    private static bool IsEveryoneOnly(SignatureRule rule) =>
        SignatureRule.IsLive(rule) && rule.Layer == RuleLayer.Signature && rule.Target?.Kind == TargetKind.All
        && (rule.AlsoTargets ?? []).All(t => t is null || t.Kind == TargetKind.All);

    /// <summary>Départage de deux règles du même rang : choix fait dans « À décider », puis priorité, puis identifiant.</summary>
    private static bool WinsTie(SignatureRule winner, SignatureRule loser)
    {
        bool loserBeaten = winner.Beats(loser);
        bool winnerBeaten = loser.Beats(winner);
        if (loserBeaten != winnerBeaten)
        {
            return loserBeaten;
        }

        return winner.Priority != loser.Priority ? winner.Priority < loser.Priority : string.CompareOrdinal(winner.Id, loser.Id) < 0;
    }

    /// <summary>
    /// Normalise les règles avant enregistrement : jours distincts, du lundi au dimanche (aucun ou les sept : tous les
    /// jours) ; « bat » sans elle-même, sans règle inconnue ni doublon (vide : aucune) ; type de messages inconnu : tous.
    /// </summary>
    public static void Normalize(IReadOnlyCollection<SignatureRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var ids = new HashSet<string>(rules.Where(r => r is not null && !string.IsNullOrEmpty(r.Id)).Select(r => r.Id), StringComparer.Ordinal);
        foreach (SignatureRule rule in rules.Where(r => r is not null))
        {
            rule.Days = SignatureRule.NormalizeDays(rule.Days);
            rule.Messages = rule.Messages is { } messages && Enum.IsDefined(messages) ? messages : null;
            List<string> beaten = [.. (rule.WinsOver ?? [])
                .Where(id => !string.IsNullOrEmpty(id) && ids.Contains(id) && !string.Equals(id, rule.Id, StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)];
            rule.WinsOver = beaten.Count == 0 ? null : new Collection<string>(beaten);
        }
    }

    /// <summary>
    /// Décision pour une personne à une date donnée (aujourd'hui par défaut), pour une sorte de messages (vers
    /// l'extérieur par défaut : l'affectation de base). Renvoie <c>null</c> si aucune règle ne correspond (impossible avec
    /// un ensemble valide).
    /// </summary>
    public static RuleDecision? Evaluate(IEnumerable<SignatureRule> rules, DirectoryPerson person, DateOnly? on = null, MessageKind kind = MessageKind.External)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(person);
        return Evaluate(Order(rules, on ?? Today(), kind), person);
    }

    /// <summary>
    /// Règles de signature candidates pour une personne ce jour-là et pour cette sorte de messages (envoyées, actives à
    /// cette date et ce jour de la semaine, valables pour ces messages, une cible concerne la personne, aucune
    /// exclusion), de la gagnante à la dernière : « aucune signature » visant la personne ou son groupe d'abord ; puis
    /// réservée à ces messages avant sans réserve ; puis limitée dans le temps (dates ou jours) avant permanente ; puis
    /// personne nommée, groupe, tout le personnel ; à égalité, la règle battue par d'autres (« À décider ») après, puis
    /// priorité croissante et identifiant.
    /// </summary>
    public static IReadOnlyList<RuleCandidate> Candidates(IEnumerable<SignatureRule> rules, DirectoryPerson person, DateOnly on, MessageKind kind = MessageKind.External)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(person);
        return Rank(rules.Where(r => r is not null && SignatureRule.IsLive(r) && r.Layer == RuleLayer.Signature && r.IsActiveOn(on) && r.AppliesTo(kind)), person);
    }

    /// <summary>
    /// Égalité non décidée : au rang de la gagnante (groupe ou personne nommée), les règles que rien ne bat, quand elles
    /// ne donnent pas toutes la même signature. Vide sinon (égalité au niveau « tout le personnel » : départagée par la
    /// priorité, sans rien à décider).
    /// </summary>
    /// <param name="ranked">Candidates classées (<see cref="Candidates"/>).</param>
    public static IReadOnlyList<RuleCandidate> Undecided(IReadOnlyList<RuleCandidate> ranked)
    {
        ArgumentNullException.ThrowIfNull(ranked);
        if (ranked.Count < 2 || ranked[0].Level == MatchLevel.Everyone)
        {
            return [];
        }

        var tier = ranked[0].Tier;
        List<RuleCandidate> contenders = [.. ranked.TakeWhile(c => c.Tier == tier).Where(c => c.BeatenBy == 0)];
        return contenders.Skip(1).Any(c => !SameOutcome(c.Rule, contenders[0].Rule)) ? contenders : [];
    }

    /// <summary>Vrai si deux règles donnent la même chose (aucune signature, signature personnelle ou même signature).</summary>
    public static bool SameOutcome(SignatureRule first, SignatureRule second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        return first.Action == second.Action
            && (first.Action != RuleAction.ApplyTemplate || string.Equals(first.TemplateId, second.TemplateId, StringComparison.Ordinal));
    }

    /// <summary>
    /// Égalités à décider (« À décider ») : paires de règles à égalité pour les mêmes personnes (même rang, même
    /// précision), qui donnent des signatures différentes, sans choix fait. Personnes désactivées ou sans adresse
    /// ignorées. Trié : les paires qui concernent le plus de personnes d'abord.
    /// </summary>
    public static IReadOnlyList<RuleConflict> Conflicts(IEnumerable<SignatureRule> rules, IEnumerable<DirectoryPerson> persons, IEnumerable<DateOnly> dates, MessageKind kind = MessageKind.External)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(persons);
        ArgumentNullException.ThrowIfNull(dates);
        List<SignatureRule> all = [.. rules.Where(r => r is not null)];
        List<DirectoryPerson> people = [.. persons.Where(p => p is not null && p.Enabled && !string.IsNullOrWhiteSpace(p.PrimaryAddress)).OrderBy(p => p.Id, StringComparer.Ordinal)];
        var pairs = new Dictionary<(string First, string Second), SortedSet<string>>();
        foreach (DateOnly date in dates.Distinct().Order())
        {
            List<SignatureRule> active = [.. Order(all, date, kind).Where(r => r.Layer == RuleLayer.Signature)];
            foreach (DirectoryPerson person in people)
            {
                IReadOnlyList<RuleCandidate> tied = Undecided(Rank(active, person));
                for (int i = 0; i < tied.Count; i++)
                {
                    for (int j = i + 1; j < tied.Count; j++)
                    {
                        if (SameOutcome(tied[i].Rule, tied[j].Rule))
                        {
                            continue;
                        }

                        (string, string) key = (tied[i].Rule.Id, tied[j].Rule.Id);
                        if (!pairs.TryGetValue(key, out SortedSet<string>? ids))
                        {
                            pairs[key] = ids = new SortedSet<string>(StringComparer.Ordinal);
                        }

                        ids.Add(person.Id);
                    }
                }
            }
        }

        return [.. pairs
            .Select(p => new RuleConflict(p.Key.First, p.Key.Second, p.Key.First, [.. p.Value]) { Messages = kind })
            .OrderByDescending(c => c.PersonIds.Count)
            .ThenBy(c => c.FirstRuleId, StringComparer.Ordinal)
            .ThenBy(c => c.SecondRuleId, StringComparer.Ordinal)];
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
    /// Compile les affectations par adresse d'envoi (adresse principale et alias), pour une sorte de messages (vers
    /// l'extérieur par défaut). Les personnes désactivées sont ignorées. Une adresse revendiquée par deux personnes est
    /// exclue et signalée.
    /// </summary>
    public static CompiledAssignments Compile(IReadOnlyCollection<SignatureRule> rules, IEnumerable<DirectoryPerson> persons, IReadOnlySet<string> knownTemplateIds, DateOnly? on = null, MessageKind kind = MessageKind.External)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(persons);
        IReadOnlyList<RuleIssue> issues = Validate(rules, knownTemplateIds);
        RuleIssue[] errors = issues.Where(i => i.Severity == RuleIssueSeverity.Error).ToArray();
        if (errors.Length > 0)
        {
            throw new RuleSetValidationException(errors);
        }

        IReadOnlyList<SignatureRule> ordered = Order(rules, on ?? Today(), kind);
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

    private static List<SignatureRule> Order(IEnumerable<SignatureRule> rules, DateOnly on, MessageKind kind) =>
        rules.Where(r => SignatureRule.IsLive(r) && r.IsActiveOn(on) && r.AppliesTo(kind))
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Id, StringComparer.Ordinal)
            .ToList();

    private static RuleDecision? Evaluate(IReadOnlyList<SignatureRule> ordered, DirectoryPerson person)
    {
        RuleCandidate? winner = Rank(ordered.Where(r => r.Layer == RuleLayer.Signature), person).FirstOrDefault();
        if (winner is null)
        {
            return null;
        }

        SignatureRule rule = winner.Rule;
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

    /// <summary>Classe les règles de signature (déjà filtrées : envoyées, actives ce jour-là) qui concernent la personne.</summary>
    private static List<RuleCandidate> Rank(IEnumerable<SignatureRule> signatureRules, DirectoryPerson person)
    {
        var candidates = new List<RuleCandidate>();
        foreach (SignatureRule rule in signatureRules)
        {
            if (Reach(rule, person) is not { } reach || IsExcluded(rule, person))
            {
                continue;
            }

            candidates.Add(new RuleCandidate(rule, reach.Level, rule.IsTimeLimited) { Group = reach.Group });
        }

        if (candidates.Count < 2)
        {
            return candidates;
        }

        // À égalité de rang : battue par combien d'autres candidates du même rang (choix faits dans « À décider »).
        for (int i = 0; i < candidates.Count; i++)
        {
            RuleCandidate candidate = candidates[i];
            int beatenBy = candidates.Count(o => !ReferenceEquals(o.Rule, candidate.Rule) && o.Tier == candidate.Tier && o.Rule.Beats(candidate.Rule));
            if (beatenBy > 0)
            {
                candidates[i] = candidate with { BeatenBy = beatenBy };
            }
        }

        return [.. candidates
            .OrderBy(c => c.Tier.Without)
            .ThenBy(c => c.Tier.Unscoped)
            .ThenBy(c => c.Tier.Permanent)
            .ThenBy(c => c.Tier.Level)
            .ThenBy(c => c.BeatenBy)
            .ThenBy(c => c.Rule.Priority)
            .ThenBy(c => c.Rule.Id ?? string.Empty, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Cible la plus précise de la règle qui concerne la personne (et le groupe par lequel), exclusions non comprises ;
    /// <c>null</c> si aucune.
    /// </summary>
    public static (MatchLevel Level, string? Group)? Reach(SignatureRule rule, DirectoryPerson person)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(person);
        (MatchLevel Level, string? Group)? best = null;
        foreach (RuleTarget? target in (rule.AlsoTargets ?? []).Prepend(rule.Target))
        {
            if (target is null || !Matches(target, person))
            {
                continue;
            }

            MatchLevel level = target.Kind switch
            {
                TargetKind.User => MatchLevel.Person,
                TargetKind.Group => MatchLevel.Group,
                _ => MatchLevel.Everyone,
            };
            if (best is null || level < best.Value.Level)
            {
                best = (level, level == MatchLevel.Group ? (target.Value ?? string.Empty).Trim() : null);
            }
        }

        return best;
    }

    private static bool IsExcluded(SignatureRule rule, DirectoryPerson person) =>
        rule.Exclusions is { } exclusions && exclusions.Any(e => e is not null && Matches(e, person));

    private static bool Applies(SignatureRule rule, DirectoryPerson person) =>
        MatchesAny(rule, person) && !IsExcluded(rule, person);

    /// <summary>Vrai si une cible de la règle concerne la personne sans qu'une exclusion l'écarte (dates et jours ignorés).</summary>
    public static bool Concerns(SignatureRule rule, DirectoryPerson person)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(person);
        return Applies(rule, person);
    }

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
