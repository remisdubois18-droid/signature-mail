using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Server.Workspace;

namespace SigMgr.Server;

/// <summary>
/// API de l'écran « Affectations » (chantier UX 2-C) : bilan de chaque affectation à sa date de référence, personnes
/// dont la signature change entre deux versions des affectations (ordre de priorité, désactivation, modification),
/// et qui reçoit quoi à quelques dates (vérifier une campagne : veille, premier jour, lendemain de la fin).
/// Tout est calculé sur les affectations envoyées (brouillon non enregistré), avec le même moteur que la publication ;
/// rien n'est enregistré.
/// </summary>
public static partial class ServerApp
{
    /// <summary>Nombre maximal de dates par vérification (« timeline » et comparaison).</summary>
    public const int MaxCheckedDates = 31;

    public sealed record RulesSummaryRequest(List<SignatureRule>? Rules, string? Date);

    public sealed record RulesCompareRequest(List<SignatureRule>? Before, List<SignatureRule>? After, string? Date, int? Limit);

    public sealed record RulesTimelineRequest(List<SignatureRule>? Rules, int Index, List<string>? Dates, int? Limit);

    private static void MapAffectationsApi(RouteGroupBuilder api)
    {
        // Liste lisible : pour chaque affectation, état (en cours, à venir, terminée…) et bénéficiaires à sa date de
        // référence (aujourd'hui, ou le premier jour d'une campagne à venir, ou le dernier jour d'une campagne terminée).
        api.MapPost("/rules/summary", (RulesSummaryRequest request, WorkspaceStore store) =>
        {
            if (CheckRules(request.Rules) is { } problem)
            {
                return Results.BadRequest(new { Message = problem });
            }

            DateOnly today = ParseDate(request.Date) ?? DateOnly.FromDateTime(DateTime.Now);
            var draft = DraftEvaluation.Of(request.Rules!);
            List<(DirectoryRecord Record, DirectoryPerson Person)> people = Population(store);
            List<DirectoryPerson> enabled = [.. people.Where(p => p.Record.Enabled && !string.IsNullOrWhiteSpace(p.Person.PrimaryAddress)).Select(p => p.Person)];
            var references = draft.Rules.Select(r => ReferenceDate(r, today)).ToList();
            // Signatures et bannières (ajouts) : chacune dans son propre ordre.
            var byDate = references.Distinct().ToDictionary(d => d, d => RulesExplainer.Coverage(draft.Internal, enabled, d)
                .Concat(RulesExplainer.AdditionCoverage(draft.Internal, enabled, d))
                .ToDictionary(c => DraftEvaluation.IndexOf(c.RuleId), c => c));
            Dictionary<string, int> position = draft.Ordered.Select((r, i) => (r.Id, i))
                .Concat(RulesExplainer.AdditionOrder(draft.Internal).Select((r, i) => (r.Id, i)))
                .ToDictionary(p => p.Id, p => p.i + 1, StringComparer.Ordinal);

            return Results.Ok(draft.Rules.Select((rule, index) =>
            {
                RuleCoverage coverage = byDate[references[index]][index];
                int disabled = people.Count(p => !p.Record.Enabled && RulesExplainer.Targets(rule, p.Person));
                return new
                {
                    Index = index,
                    Position = position[draft.Internal[index].Id],
                    State = StateOf(rule, today),
                    ReferenceDate = references[index].ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    coverage.Active,
                    Applied = coverage.Applied.Count,
                    Shadowed = coverage.Shadowed.Count,
                    Excluded = coverage.Excluded.Count,
                    Disabled = disabled,
                    Population = coverage.Applied.Count + coverage.Shadowed.Count + coverage.Excluded.Count + disabled,
                    // Personnes pour qui ce choix est à égalité avec un autre qui donne une autre signature (« À décider »).
                    Tied = coverage.Tied.Count,
                    // Sorte de messages pour laquelle l'affectation est regardée (la sienne).
                    Messages = MessagesName(coverage.Messages),
                };
            }));
        });

        // Qui change de signature entre deux versions des affectations (aujourd'hui et aux dates où une campagne commence
        // ou finit) : affiché avant de valider un nouvel ordre, une désactivation, une suppression ou une modification.
        api.MapPost("/rules/compare", (RulesCompareRequest request, WorkspaceStore store) =>
        {
            if (CheckRules(request.Before) is { } before)
            {
                return Results.BadRequest(new { Message = before });
            }

            if (CheckRules(request.After) is { } after)
            {
                return Results.BadRequest(new { Message = after });
            }

            DateOnly today = ParseDate(request.Date) ?? DateOnly.FromDateTime(DateTime.Now);
            int limit = Math.Clamp(request.Limit ?? 500, 1, 5000);
            var old = DraftEvaluation.Of(request.Before!);
            var now = DraftEvaluation.Of(request.After!);
            List<DateOnly> dates = CheckDates(request.Before!.Concat(request.After!), today);
            // Messages internes comparés aussi dès qu'une affectation leur est réservée (avant ou après).
            List<MessageKind> kinds = request.Before!.Concat(request.After!).Any(r => r is not null && r.Messages is not null)
                ? [MessageKind.External, MessageKind.Internal]
                : [MessageKind.External];
            Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
            var changes = new List<object>();
            int count = 0;
            foreach ((DirectoryRecord record, DirectoryPerson person) in Population(store).Where(p => p.Record.Enabled && !string.IsNullOrWhiteSpace(p.Person.PrimaryAddress))
                .OrderBy(p => p.Record.DisplayName, StringComparer.CurrentCultureIgnoreCase))
            {
                (DateOnly Date, SignatureRule? Before, SignatureRule? After, MessageKind Kind)? first = null;
                int differing = 0;
                foreach (MessageKind kind in kinds)
                {
                    foreach (DateOnly date in dates)
                    {
                        SignatureRule? b = old.Decide(person, date, kind).Rule;
                        SignatureRule? a = now.Decide(person, date, kind).Rule;
                        if (!string.Equals(DecisionKey(b), DecisionKey(a), StringComparison.Ordinal))
                        {
                            differing++;
                            first ??= (date, b, a, kind);
                        }
                    }
                }

                if (first is not { } change)
                {
                    continue;
                }

                count++;
                if (changes.Count < limit)
                {
                    changes.Add(new
                    {
                        record.Id,
                        Name = record.DisplayName,
                        record.Email,
                        Date = change.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        Before = Decision(change.Before, templates),
                        After = Decision(change.After, templates),
                        OtherDates = differing - 1,
                        // Sorte de messages du premier changement trouvé (vers l'extérieur d'abord).
                        Messages = MessagesName(change.Kind),
                    });
                }
            }

            return Results.Ok(new
            {
                Count = count,
                Limit = limit,
                Dates = dates.Select(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                People = changes,
            });
        });

        // Qui reçoit quoi, à quelques dates, parmi les personnes visées par une affectation (exceptions comprises) :
        // vérifier une campagne (veille du début, premier jour, lendemain de la fin).
        api.MapPost("/rules/timeline", (RulesTimelineRequest request, WorkspaceStore store) =>
        {
            if (CheckRules(request.Rules) is { } problem)
            {
                return Results.BadRequest(new { Message = problem });
            }

            if (request.Index < 0 || request.Index >= request.Rules!.Count)
            {
                return Results.BadRequest(new { Message = "Affectation inconnue." });
            }

            List<DateOnly> dates = (request.Dates ?? []).Select(ParseDate).Where(d => d is not null).Select(d => d!.Value).Distinct().Take(MaxCheckedDates).ToList();
            if (dates.Count == 0)
            {
                return Results.BadRequest(new { Message = "Indiquez au moins une date (aaaa-mm-jj)." });
            }

            int limit = Math.Clamp(request.Limit ?? 300, 1, 5000);
            var draft = DraftEvaluation.Of(request.Rules!);
            SignatureRule target = draft.Rules[request.Index];
            Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
            List<(DirectoryRecord Record, DirectoryPerson Person)> population = [.. Population(store)
                .Where(p => !string.IsNullOrWhiteSpace(p.Person.PrimaryAddress) && RulesExplainer.Targets(target, p.Person))
                .OrderBy(p => p.Record.DisplayName, StringComparer.CurrentCultureIgnoreCase)];
            var enabled = population.Where(p => p.Record.Enabled).ToList();
            // Chaque affectation est regardée pour sa sorte de messages (internes si elle leur est réservée).
            var cells = enabled.Select(p => dates.Select(d => draft.Decide(p.Person, d, target.OwnKind)).ToList()).ToList();

            return Results.Ok(new
            {
                Rule = RuleLabel(target),
                Total = enabled.Count,
                Disabled = population.Count - enabled.Count,
                Limit = limit,
                Dates = dates.Select((d, i) => new
                {
                    Date = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Groups = cells.Select(c => c[i]).GroupBy(c => DecisionLabel(c.Rule, templates))
                        .Select(g => new { Signature = g.Key, Count = g.Count(), ByThisRule = g.Any(c => c.Index == request.Index) })
                        .OrderByDescending(g => g.Count),
                }),
                People = enabled.Take(limit).Select((p, row) => new
                {
                    p.Record.Id,
                    Name = p.Record.DisplayName,
                    p.Record.Email,
                    Kind = p.Record.Kind.ToString(),
                    Cells = cells[row].Select(c => new
                    {
                        Signature = DecisionLabel(c.Rule, templates),
                        Rule = c.Rule is null ? null : RuleLabel(c.Rule),
                        RuleIndex = c.Index,
                        ByThisRule = c.Index == request.Index,
                    }),
                }),
            });
        });
    }

    /// <summary>
    /// Date à laquelle on regarde une affectation : aujourd'hui, ou le premier jour d'une campagne à venir, ou le dernier
    /// jour d'une campagne terminée (dates incluses, comme à la publication).
    /// </summary>
    internal static DateOnly ReferenceDate(SignatureRule rule, DateOnly today) =>
        rule.ValidFrom is { } from && from > today ? from
        : rule.ValidUntil is { } until && until < today ? until
        : today;

    internal static string StateOf(SignatureRule rule, DateOnly today) =>
        !rule.Enabled ? "disabled"
        : !rule.IsTemporary ? "permanent"
        : rule.ValidFrom is { } from && from > today ? "upcoming"
        : rule.ValidUntil is { } until && until < today ? "ended"
        : "current";

    /// <summary>
    /// Aujourd'hui et les jours (à venir) où une campagne commence, finit ou vient de finir ; avec des choix limités à
    /// certains jours de la semaine, toute la semaine qui commence aujourd'hui.
    /// </summary>
    private static List<DateOnly> CheckDates(IEnumerable<SignatureRule> rules, DateOnly today)
    {
        var dates = new SortedSet<DateOnly> { today };
        List<SignatureRule> list = [.. rules.Where(r => r is not null)];
        if (list.Any(r => r.Enabled && r.HasDays))
        {
            dates.UnionWith(Enumerable.Range(1, 6).Select(today.AddDays));
        }

        foreach (SignatureRule rule in list.Where(r => r.Enabled && r.IsTemporary))
        {
            foreach (DateOnly? day in new[] { rule.ValidFrom, rule.ValidUntil, rule.ValidUntil?.AddDays(1) })
            {
                if (day is { } d && d > today)
                {
                    dates.Add(d);
                }
            }
        }

        return [.. dates.Take(MaxCheckedDates)];
    }

    private static List<(DirectoryRecord Record, DirectoryPerson Person)> Population(WorkspaceStore store) =>
        [.. store.GetDirectory().Where(p => !string.IsNullOrEmpty(p.Id)).Select(p => (p, p.ToEntry().Person))];

    /// <summary>Ce que reçoit une personne : signature (modèle) ou aucune ; le verrouillage n'est pas un changement de signature.</summary>
    private static string DecisionKey(SignatureRule? rule) =>
        rule is null || rule.Action == RuleAction.NoSignature ? "none" : "t:" + rule.TemplateId;

    private static string DecisionLabel(SignatureRule? rule, Dictionary<string, SignatureTemplate> templates) =>
        rule is null ? "Aucune signature (aucune affectation)" : TemplateLabel(rule.Action, rule.TemplateId, templates);

    private static object Decision(SignatureRule? rule, Dictionary<string, SignatureTemplate> templates) => new
    {
        Rule = rule is null ? null : RuleLabel(rule),
        Signature = DecisionLabel(rule, templates),
        TemplateId = rule is { Action: RuleAction.ApplyTemplate } ? rule.TemplateId : null,
    };

    /// <summary>
    /// Affectations d'un brouillon, avec des identifiants internes uniques (affectations nouvelles sans identifiant) et les
    /// mêmes choix que la publication (« le plus précis l'emporte », choix faits dans « À décider » compris).
    /// </summary>
    private sealed class DraftEvaluation
    {
        private DraftEvaluation(List<SignatureRule> rules)
        {
            Rules = rules;
            Internal = Internalize(rules);
            Ordered = RulesExplainer.EvaluationOrder(Internal);
        }

        public List<SignatureRule> Rules { get; }

        public List<SignatureRule> Internal { get; }

        public IReadOnlyList<SignatureRule> Ordered { get; }

        public static DraftEvaluation Of(List<SignatureRule> rules) => new(rules);

        public static int IndexOf(string internalId) =>
            int.Parse(internalId[(internalId.LastIndexOf('\u0001') + 1)..], CultureInfo.InvariantCulture);

        /// <summary>Affectation qui décide pour la personne à cette date et pour ces messages (index dans le brouillon), ou aucune.</summary>
        public (int Index, SignatureRule? Rule) Decide(DirectoryPerson person, DateOnly on, MessageKind kind = MessageKind.External)
        {
            RuleTraceStep? applied = RulesExplainer.Explain(Ordered, person, on, kind).FirstOrDefault(s => s.Status == RuleTraceStatus.Applied);
            if (applied is null)
            {
                return (-1, null);
            }

            int index = IndexOf(applied.RuleId);
            return (index, Rules[index]);
        }
    }
}
