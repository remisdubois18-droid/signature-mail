using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SigMgr.Agent;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Server.DirectoryImport;
using SigMgr.Server.Security;
using SigMgr.Server.Simulation;
using SigMgr.Server.Web;
using SigMgr.Server.Workspace;


namespace SigMgr.Server;

/// <summary>API : Règles, « qui reçoit quoi », signature d'une adresse.</summary>
public static partial class ServerApp
{
    private static void MapRulesApi(RouteGroupBuilder api)
    {
        // États par rapport au dernier envoi (brouillon, prête, envoyée, modifiée), auteurs, révision de la liste.
        api.MapGet("/rules", (WorkspaceStore store) =>
        {
            List<SignatureRule> rules = store.GetRules();
            Dictionary<string, ChangeStamp> stamps = store.GetStamps();
            return Results.Ok(new
            {
                Rules = rules.OrderBy(r => r.Layer).ThenBy(r => r.Priority),
                Issues = RulesEngine.Validate(rules, store.GetTemplates().Keys.ToHashSet(StringComparer.Ordinal)),
                States = store.RuleStates(),
                Stamps = rules.Where(r => stamps.ContainsKey("rule:" + r.Id)).ToDictionary(r => r.Id, r => stamps["rule:" + r.Id], StringComparer.Ordinal),
                Revision = store.RulesRevision(),
            });
        });

        // Liste complète : avec « revision » (lue par GET), refusée si un collègue a enregistré entre-temps.
        api.MapPut("/rules", async (List<SignatureRule>? rules, string? revision, WorkspaceStore store) =>
        {
            if (CheckRules(rules) is { } problem)
            {
                return Results.BadRequest(new { Message = problem });
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (SignatureRule rule in rules!)
            {
                // Règle nouvelle ou dupliquée dans la console : nouvel identifiant.
                if (string.IsNullOrWhiteSpace(rule.Id) || !ids.Add(rule.Id))
                {
                    rule.Id = "r-" + Guid.NewGuid().ToString("N")[..8];
                    ids.Add(rule.Id);
                }

                rule.Name = rule.Name.Trim();
            }

            RulesEngine.Normalize(rules);

            if (!await store.SaveRulesAsync(rules, string.IsNullOrWhiteSpace(revision) ? null : revision).ConfigureAwait(false))
            {
                return Results.Conflict(new { Message = "Un collègue a modifié les destinataires entre-temps : la liste a été actualisée, refaites votre modification.", Outdated = true });
            }

            return Results.Ok(new
            {
                Rules = rules.OrderBy(r => r.Layer).ThenBy(r => r.Priority),
                Issues = RulesEngine.Validate(rules, store.GetTemplates().Keys.ToHashSet(StringComparer.Ordinal)),
                States = store.RuleStates(),
                Revision = store.RulesRevision(),
            });
        });

        MapRulesExplanationApi(api);
        MapAffectationsApi(api);

        api.MapGet("/assignments", (string? date, WorkspaceStore store) =>
        {
            if (!TryCompileDraft(store, ParseDate(date), out PublicationResult? result, out IReadOnlyList<PublicationIssue> issues))
            {
                return Results.Ok(new { Ok = false, Issues = issues });
            }

            Dictionary<string, DirectoryRecord> people = store.GetDirectory().ToDictionary(p => p.Id, StringComparer.Ordinal);
            Dictionary<string, SignatureRule> rules = store.GetRules().ToDictionary(r => r.Id, StringComparer.Ordinal);
            Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
            var rows = result!.Assignments.Select(a => new
            {
                a.Address,
                a.PersonId,
                DisplayName = people.TryGetValue(a.PersonId, out DirectoryRecord? p) ? p.DisplayName : a.PersonId,
                a.RuleId,
                RuleName = rules.TryGetValue(a.RuleId, out SignatureRule? r) && r.Name.Length > 0 ? r.Name : a.RuleId,
                a.TemplateId,
                TemplateName = a.TemplateId is not null && templates.TryGetValue(a.TemplateId, out SignatureTemplate? t) ? t.Name : null,
                a.Action,
                a.Lock,
                a.VariantId,
                Personal = result.Decisions.TryGetValue(a.Address, out RuleDecision? d) && d.Action == RuleAction.KeepPersonal,
                Additions = result.Decisions.TryGetValue(a.Address, out RuleDecision? da)
                    ? da.Additions.Select(x => new { x.RuleId, x.TemplateId, Name = TemplateLabel(RuleAction.ApplyTemplate, x.TemplateId, templates) }).ToList()
                    : [],
                // Messages internes : seulement quand ils reçoivent autre chose.
                Internal = result.InternalDecisions.TryGetValue(a.Address, out RuleDecision? di) && !SameReceived(di, result.Decisions.GetValueOrDefault(a.Address))
                    ? new
                    {
                        Signature = TemplateLabel(di.Action, di.TemplateId, templates),
                        TemplateId = di.Action == RuleAction.ApplyTemplate ? di.TemplateId : null,
                        di.RuleId,
                        RuleName = rules.TryGetValue(di.RuleId, out SignatureRule? ri) && ri.Name.Length > 0 ? ri.Name : di.RuleId,
                    }
                    : null,
            });
            return Results.Ok(new { Ok = true, Rows = rows, result.Warnings, result.Conflicts, result.SkippedPersons, result.ScheduledChanges });
        });

        api.MapGet("/signature", (string address, string? date, WorkspaceStore store) =>
        {
            // Une seule adresse : seules les fiches qui la portent sont compilées. Conséquence voulue : une erreur propre à
            // la signature d'une autre personne (image introuvable dans sa variante) n'empêche pas cet aperçu ; elle reste
            // signalée par la revue avant l'envoi aux PC, qui compile toute l'organisation.
            if (!TryCompileDraft(store, ParseDate(date), out PublicationResult? result, out IReadOnlyList<PublicationIssue> issues, onlyAddress: address))
            {
                return Results.Ok(new { Ok = false, Issues = issues });
            }

            PublishedVariant? variant = result!.VariantFor(address);
            return variant is null
                ? Results.Ok(new { Ok = true, Html = (string?)null, Text = (string?)null, Complement = false, RemoveImages = (IReadOnlyList<string>?)null, RemoveAllImages = false })
                : Results.Ok(new { Ok = true, variant.Html, variant.Text, Complement = string.Equals(variant.Placement, PublishedVariant.AppendToPersonal, StringComparison.Ordinal), variant.RemoveImages, RemoveAllImages = variant.RemoveAllImages == true });
        });
    }

    /// <summary>Nombre maximal de règles et d'exceptions acceptées (validation stricte des entrées).</summary>
    public const int MaxRules = 500;

    public const int MaxExclusionsPerRule = 200;

    /// <param name="Limit">Nombre maximal de personnes citées par liste (les compteurs restent complets) ; absent : toutes.</param>
    public sealed record CoverageRequest(List<SignatureRule>? Rules, string? Date, int? Limit = null);

    private static void MapRulesExplanationApi(RouteGroupBuilder api)
    {
        // « Pour qui cette règle s'applique » : calculé sur les règles telles qu'affichées (brouillon non enregistré).
        api.MapPost("/rules/coverage", (CoverageRequest request, WorkspaceStore store) =>
        {
            if (CheckRules(request.Rules) is { } problem)
            {
                return Results.BadRequest(new { Message = problem });
            }

            List<SignatureRule> draft = request.Rules!;
            // Identifiants internes uniques (règles nouvelles sans identifiant), mêmes choix que la publication.
            List<SignatureRule> rules = Internalize(draft);
            DateOnly on = ParseDate(request.Date) ?? DateOnly.FromDateTime(DateTime.Now);
            Dictionary<string, DirectoryRecord> people = PeopleById(store);
            IReadOnlyList<RuleCoverage> coverage = RulesExplainer.Coverage(rules, store.GetDirectory().Select(p => p.ToEntry().Person), on);
            Dictionary<string, int> position = RulesExplainer.EvaluationOrder(rules).Select((r, i) => (r.Id, i)).ToDictionary(p => p.Id, p => p.i + 1, StringComparer.Ordinal);

            Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
            int limit = request.Limit is { } l ? Math.Clamp(l, 0, 100_000) : int.MaxValue;
            object Person(string id) => people.TryGetValue(id, out DirectoryRecord? p)
                ? new { Id = id, Name = p.DisplayName, p.Email, Kind = p.Kind.ToString() }
                : new { Id = id, Name = id, Email = string.Empty, Kind = nameof(PersonKind.User) };
            int Index(string? internalId) => internalId is null ? -1 : int.Parse(internalId[(internalId.LastIndexOf('\u0001') + 1)..], System.Globalization.CultureInfo.InvariantCulture);
            string? NameOf(string? internalId) => internalId is null ? null : RuleLabel(draft[Index(internalId)]);
            string? SignatureOf(string? internalId) => internalId is null ? null : SignatureLabel(draft[Index(internalId)], templates);

            // Personnes visées mais désactivées dans l'annuaire : jamais de signature (écart expliqué dans l'écran).
            List<DirectoryRecord> disabled = [.. store.GetDirectory().Where(p => !p.Enabled && !string.IsNullOrWhiteSpace(p.Email))];
            List<DirectoryPerson> disabledPersons = [.. disabled.Select(p => p.ToEntry().Person)];

            return Results.Ok(coverage.Select(c =>
            {
                SignatureRule rule = draft[Index(c.RuleId)];
                List<string> off = [.. disabled.Where((p, i) => RulesExplainer.Targets(rule, disabledPersons[i])).Select(p => p.Id)];
                return new
                {
                    Index = Index(c.RuleId),
                    Position = position[c.RuleId],
                    c.Active,
                    Applied = c.Applied.Take(limit).Select(Person),
                    Shadowed = c.Shadowed.Take(limit).Select(s => new { Person = Person(s.PersonId), DecidedByIndex = s.DecidedByRuleId is null ? -1 : Index(s.DecidedByRuleId), DecidedBy = NameOf(s.DecidedByRuleId), DecidedBySignature = SignatureOf(s.DecidedByRuleId), s.Reason }),
                    Excluded = c.Excluded.Take(limit).Select(Person),
                    Disabled = off.Take(limit).Select(Person),
                    // Égalités à décider (« À décider ») : l'autre choix qui donne une autre signature aux mêmes personnes.
                    Tied = c.Tied.Take(limit).Select(t => new { Person = Person(t.PersonId), OtherIndex = Index(t.OtherRuleId), Other = NameOf(t.OtherRuleId), OtherSignature = SignatureOf(t.OtherRuleId), t.WinsNow }),
                    AppliedCount = c.Applied.Count,
                    ShadowedCount = c.Shadowed.Count,
                    ExcludedCount = c.Excluded.Count,
                    DisabledCount = off.Count,
                    TiedCount = c.Tied.Count,
                    // Sorte de messages pour laquelle ce choix est regardé (la sienne).
                    Messages = MessagesName(c.Messages),
                };
            }).OrderBy(c => c.Index));
        });

        // « Pourquoi cette personne reçoit cette signature » : règles enregistrées, à la date demandée, pour les messages
        // vers l'extérieur (par défaut) ou internes (« messages=internal »).
        api.MapGet("/rules/explain", (string? address, string? date, string? messages, WorkspaceStore store) =>
        {
            string wanted = (address ?? string.Empty).Trim();
            DirectoryRecord? record = store.GetDirectory().FirstOrDefault(p =>
                string.Equals(p.Email.Trim(), wanted, StringComparison.OrdinalIgnoreCase)
                || p.Aliases.Any(a => string.Equals(a.Trim(), wanted, StringComparison.OrdinalIgnoreCase))
                || string.Equals(p.Id, wanted, StringComparison.Ordinal));
            if (wanted.Length == 0 || record is null)
            {
                return Results.NotFound(new { Message = "Personne introuvable dans la console." });
            }

            if (!TryParseMessages(messages, out MessageKind kind))
            {
                return Results.BadRequest(new { Message = "Type de messages inconnu : « internal » (internes) ou « external » (vers l'extérieur)." });
            }

            DateOnly on = ParseDate(date) ?? DateOnly.FromDateTime(DateTime.Now);
            List<SignatureRule> rules = store.GetRules();
            Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
            DirectoryPerson person = record.ToEntry().Person;
            Dictionary<string, SignatureRule> byId = rules.Where(r => !string.IsNullOrEmpty(r.Id)).GroupBy(r => r.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            string name = record.DisplayName;
            bool byMessages = rules.Any(r => SignatureRule.IsLive(r) && r.Messages is not null);
            ExplainedDecision main = ExplainDecision(rules, record, person, on, kind, templates, prefix: byMessages && kind == MessageKind.Internal);
            RuleCandidate? winner = main.Winner;
            IReadOnlyList<RuleTraceStep> trace = RulesExplainer.Explain(rules, person, on, kind);

            var steps = trace.Select(step =>
            {
                SignatureRule rule = byId.TryGetValue(step.RuleId, out SignatureRule? r) ? r : new SignatureRule { Id = step.RuleId };
                return new
                {
                    step.RuleId,
                    RuleName = RuleLabel(rule),
                    step.Position,
                    step.Status,
                    Signature = SignatureLabel(rule, templates),
                    TemplateId = rule.Action == RuleAction.ApplyTemplate ? rule.TemplateId : null,
                    Text = StepText(step, rule, name, winner?.Rule, on, kind),
                    step.Reason,
                    step.Level,
                    step.Group,
                    step.TimeLimited,
                    step.Undecided,
                    rule.Days,
                    rule.Messages,
                };
            }).ToList();

            RuleTraceStep? applied = trace.FirstOrDefault(s => s.Status == RuleTraceStatus.Applied);
            SignatureRule? decided = winner?.Rule;
            // Bannières ajoutées sous la signature (empilées) : chacune avec son sort pour cette personne.
            IReadOnlyList<RuleTraceStep> additionTrace = RulesExplainer.ExplainAdditions(rules, person, on, record.Enabled ? decided?.Action : null, kind);
            var additions = additionTrace.Where(s => s.Status != RuleTraceStatus.Draft).Select(step =>
            {
                SignatureRule rule = byId[step.RuleId];
                return new
                {
                    step.RuleId,
                    RuleName = RuleLabel(rule),
                    step.Status,
                    TemplateId = rule.TemplateId,
                    Banner = TemplateLabel(RuleAction.ApplyTemplate, rule.TemplateId, templates),
                    Text = AdditionText(step, rule, name, on, kind),
                };
            }).ToList();

            // Messages internes : dits à part seulement s'ils reçoivent autre chose (signature, bannières).
            object? inside = null;
            if (byMessages && kind == MessageKind.External && record.Enabled
                && !SameReceived(RulesEngine.Evaluate(rules, person, on, MessageKind.Internal), RulesEngine.Evaluate(rules, person, on, MessageKind.External)))
            {
                ExplainedDecision other = ExplainDecision(rules, record, person, on, MessageKind.Internal, templates, prefix: true);
                SignatureRule rule = other.Winner!.Rule;
                inside = new
                {
                    RuleId = rule.Id,
                    RuleName = RuleLabel(rule),
                    Signature = SignatureLabel(rule, templates),
                    TemplateId = rule.Action == RuleAction.ApplyTemplate ? rule.TemplateId : null,
                    other.Summary,
                };
            }

            return Results.Ok(new
            {
                Additions = additions,
                Personal = decided?.Action == RuleAction.KeepPersonal,
                Person = new { record.Id, Name = name, record.Email, record.Groups, record.Enabled },
                Date = on,
                RuleId = applied?.RuleId,
                RuleName = decided is null ? null : RuleLabel(decided),
                Position = applied?.Position,
                TemplateId = decided is { Action: RuleAction.ApplyTemplate } ? decided.TemplateId : null,
                Signature = decided is null ? null : SignatureLabel(decided, templates),
                Reason = winner is null ? null : winner.Level switch
                {
                    MatchLevel.Person => "son nom figure dans « " + RuleLabel(winner.Rule) + " »",
                    MatchLevel.Group => name + " fait partie du groupe « " + winner.Group + " »",
                    _ => TargetReason(winner.Rule.Target, name),
                },
                main.Summary,
                Steps = steps,
                // Ce qui fait passer ce choix avant les autres (« personne nommée : passe avant son groupe « Ventes » »…).
                Why = applied?.Reason,
                Days = decided?.Days,
                Undecided = main.Tied.Count > 0,
                Tied = main.Tied.Select(c => new { RuleId = c.Rule.Id, RuleName = RuleLabel(c.Rule), Signature = SignatureLabel(c.Rule, templates), TemplateId = c.Rule.Action == RuleAction.ApplyTemplate ? c.Rule.TemplateId : null }),
                Messages = MessagesName(kind),
                Internal = inside,
            });
        });

        // « À décider » : deux choix à égalité qui donnent chacun une signature différente aux mêmes personnes (par exemple
        // deux groupes), sur les choix enregistrés, aujourd'hui, les six jours suivants et les jours où une campagne
        // commence ou finit (dans l'année).
        api.MapGet("/rules/conflicts", (string? date, WorkspaceStore store) =>
        {
            List<SignatureRule> rules = WorkspaceStore.LiveRules(store.GetRules());
            DateOnly today = ParseDate(date) ?? WorkspaceStore.TodayIn(WorkspaceStore.ResolveTimeZone(store.GetSettings().TimeZone));
            Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
            Dictionary<string, DirectoryRecord> people = PeopleById(store);
            Dictionary<string, DirectoryPerson> persons = people.ToDictionary(p => p.Key, p => p.Value.ToEntry().Person, StringComparer.Ordinal);
            Dictionary<string, SignatureRule> byId = rules.Where(r => !string.IsNullOrEmpty(r.Id)).GroupBy(r => r.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            List<DateOnly> dates = ConflictDates(rules, today);
            List<RuleConflict> conflicts = [.. RulesEngine.Conflicts(rules, persons.Values, dates)];
            // Messages internes : égalités propres à ces messages (règles qui leur sont réservées), signalées à part.
            if (rules.Any(r => SignatureRule.IsLive(r) && r.Messages is not null))
            {
                var known = new HashSet<(string, string)>(conflicts.Select(c => (c.FirstRuleId, c.SecondRuleId)));
                conflicts.AddRange(RulesEngine.Conflicts(rules, persons.Values, dates, MessageKind.Internal).Where(c => !known.Contains((c.FirstRuleId, c.SecondRuleId))));
            }

            object Choice(SignatureRule rule) => new { rule.Id, Name = RuleLabel(rule), Signature = SignatureLabel(rule, templates) };
            return Results.Ok(new
            {
                Date = today,
                Conflicts = conflicts.Where(c => byId.ContainsKey(c.FirstRuleId) && byId.ContainsKey(c.SecondRuleId)).Select(c =>
                {
                    SignatureRule first = byId[c.FirstRuleId];
                    SignatureRule second = byId[c.SecondRuleId];
                    List<DirectoryRecord> concerned = [.. c.PersonIds.Where(people.ContainsKey).Select(id => people[id]).OrderBy(p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase)];
                    var reaches = c.PersonIds.Where(persons.ContainsKey).Select(id => (First: RulesEngine.Reach(first, persons[id]), Second: RulesEngine.Reach(second, persons[id]))).ToList();
                    List<string> firstGroups = [.. reaches.Where(r => r.First?.Level == MatchLevel.Group).Select(r => r.First!.Value.Group!).Distinct(StringComparer.OrdinalIgnoreCase)];
                    List<string> secondGroups = [.. reaches.Where(r => r.Second?.Level == MatchLevel.Group).Select(r => r.Second!.Value.Group!).Distinct(StringComparer.OrdinalIgnoreCase)];
                    bool byGroups = reaches.All(r => r.First?.Level == MatchLevel.Group && r.Second?.Level == MatchLevel.Group);
                    bool byName = reaches.All(r => r.First?.Level == MatchLevel.Person && r.Second?.Level == MatchLevel.Person);
                    return new
                    {
                        First = Choice(first),
                        Second = Choice(second),
                        Winner = c.WinnerRuleId,
                        Count = c.PersonIds.Count,
                        People = concerned.Take(10).Select(p => new { p.Id, Name = p.DisplayName, p.Email }),
                        Groups = firstGroups.Concat(secondGroups).Distinct(StringComparer.OrdinalIgnoreCase),
                        Text = (c.Messages == MessageKind.Internal ? "Pour les messages internes : " : string.Empty)
                            + ConflictText(c.PersonIds.Count, concerned.FirstOrDefault()?.DisplayName, first, second, byGroups ? firstGroups : null, byGroups ? secondGroups : null, byName, templates),
                        // « internal » : égalité trouvée seulement pour les messages internes.
                        Messages = MessagesName(c.Messages),
                    };
                }),
            });
        });

        // Export « qui reçoit quoi » (tableur) avec les mêmes filtres que l'écran.
        api.MapGet("/assignments/export", (string? date, string? q, string? template, string? rule, WorkspaceStore store) =>
        {
            DateOnly on = ParseDate(date) ?? DateOnly.FromDateTime(DateTime.Now);
            if (!TryCompileDraft(store, on, out PublicationResult? result, out IReadOnlyList<PublicationIssue> issues))
            {
                return Results.BadRequest(new { Message = "Export impossible : corrigez d'abord les erreurs signalées.", Issues = issues });
            }

            Dictionary<string, DirectoryRecord> people = PeopleById(store);
            Dictionary<string, SignatureRule> rules = store.GetRules().Where(r => !string.IsNullOrEmpty(r.Id)).GroupBy(r => r.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
            string search = (q ?? string.Empty).Trim();
            var csv = new System.Text.StringBuilder();
            // Colonne « Messages internes » seulement si une signature leur est réservée (export inchangé sinon).
            bool withInternal = result!.InternalDomains is not null;
            List<string> header = ["Nom", "Adresse", "Destinataires (ligne qui décide)", "Signature", "Modifiable par la personne", "Signatures temporaires"];
            if (withInternal)
            {
                header.Add("Messages internes");
            }

            csv.Append(CsvLine(header));
            foreach (PublishedAssignment a in result.Assignments)
            {
                string display = people.TryGetValue(a.PersonId, out DirectoryRecord? p) ? p.DisplayName : a.PersonId;
                if (search.Length > 0 && !display.Contains(search, StringComparison.CurrentCultureIgnoreCase) && !a.Address.Contains(search, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(template) && !(template == "none" ? a.Action == RuleAction.NoSignature : string.Equals(a.TemplateId, template, StringComparison.Ordinal)))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(rule) && !string.Equals(a.RuleId, rule, StringComparison.Ordinal))
                {
                    continue;
                }

                string periods = string.Join(" ; ", (a.Periods ?? []).Select(period =>
                    "à partir du " + period.From.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)
                    + (period.Until is { } until ? " jusqu'au " + until.AddDays(-1).ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) : string.Empty)
                    + (period.Days is { Count: > 0 } days ? ", " + IsoDaysText(days) : string.Empty)
                    + " : " + TemplateLabel(period.Action, period.TemplateId, templates)));
                List<string?> cells =
                [
                    display,
                    a.Address,
                    rules.TryGetValue(a.RuleId, out SignatureRule? r) ? RuleLabel(r) : a.RuleId,
                    TemplateLabel(a.Action, a.TemplateId, templates),
                    a.Action == RuleAction.NoSignature ? string.Empty : a.Lock == LockLevel.Enforced ? "Non" : "Oui",
                    periods,
                ];
                if (withInternal)
                {
                    cells.Add(a.Internal is { } inside
                        ? TemplateLabel(inside.Action, inside.TemplateId, templates) + ((inside.Periods?.Count ?? 0) > 0 ? " (selon les dates ou les jours)" : string.Empty)
                        : "Comme les autres messages");
                }

                csv.Append(CsvLine(cells));
            }

            byte[] bom = System.Text.Encoding.UTF8.GetPreamble();
            byte[] body = System.Text.Encoding.UTF8.GetBytes(csv.ToString());
            return Results.File([.. bom, .. body], "text/csv; charset=utf-8", "signature-de-chacun-" + on.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + ".csv");
        });
    }

    /// <summary>Contrôle de structure des règles reçues ; renvoie le problème en français, ou <c>null</c>.</summary>
    internal static string? CheckRules(List<SignatureRule>? rules)
    {
        if (rules is null)
        {
            return "Liste de règles manquante.";
        }

        if (rules.Count > MaxRules)
        {
            return "Trop de règles (" + MaxRules + " au plus).";
        }

        foreach (SignatureRule rule in rules)
        {
            if (rule is null || rule.Target is null || rule.Exclusions is null)
            {
                return "Règle incomplète : précisez pour qui elle s'applique.";
            }

            if ((rule.Id ?? string.Empty).Length > 64 || (rule.Id ?? string.Empty).Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')))
            {
                return "Identifiant de règle invalide.";
            }

            if ((rule.Name ?? string.Empty).Length > 200)
            {
                return "Nom de règle trop long (200 caractères au plus).";
            }

            rule.Name ??= string.Empty;
            if ((rule.TemplateId ?? string.Empty).Length > 100 || (rule.Target.Value ?? string.Empty).Length > 320)
            {
                return "Valeur trop longue dans la règle « " + rule.Name + " ».";
            }

            if (!Enum.IsDefined(rule.Target.Kind) || !Enum.IsDefined(rule.Action) || !Enum.IsDefined(rule.Lock) || !Enum.IsDefined(rule.Layer))
            {
                return "Valeur inconnue dans la règle « " + rule.Name + " ».";
            }

            if (rule.Exclusions.Count > MaxExclusionsPerRule)
            {
                return "Trop d'exceptions dans la règle « " + rule.Name + " » (" + MaxExclusionsPerRule + " au plus).";
            }

            foreach (RuleTarget exclusion in rule.Exclusions)
            {
                if (exclusion is null || !Enum.IsDefined(exclusion.Kind) || (exclusion.Value ?? string.Empty).Length > 320)
                {
                    return "Exception invalide dans la règle « " + rule.Name + " ».";
                }
            }

            if ((rule.AlsoTargets?.Count ?? 0) > MaxExclusionsPerRule || (rule.AlsoTargets ?? []).Any(t => t is null || !Enum.IsDefined(t.Kind) || (t.Value ?? string.Empty).Length > 320))
            {
                return "Groupes ou personnes visés invalides dans la règle « " + rule.Name + " ».";
            }

            if (rule.Messages is { } scope && !Enum.IsDefined(scope))
            {
                return "Type de messages inconnu dans la règle « " + rule.Name + " ».";
            }

            if ((rule.Days?.Count ?? 0) > 7 || (rule.Days ?? []).Any(d => !Enum.IsDefined(d)))
            {
                return "Jours de la semaine invalides dans la règle « " + rule.Name + " ».";
            }

            if ((rule.WinsOver?.Count ?? 0) > MaxRules || (rule.WinsOver ?? []).Any(id => id is null || id.Length > 64))
            {
                return "Valeur invalide dans la règle « " + rule.Name + " ».";
            }
        }

        return null;
    }

    private static SignatureRule Copy(SignatureRule rule, string id)
    {
        var copy = new SignatureRule
        {
            Id = id, Name = rule.Name, Priority = rule.Priority, Enabled = rule.Enabled, Target = rule.Target, Action = rule.Action,
            TemplateId = rule.TemplateId, Lock = rule.Lock, ValidFrom = rule.ValidFrom, ValidUntil = rule.ValidUntil,
            Layer = rule.Layer, Draft = rule.Draft, AlsoTargets = rule.AlsoTargets,
            Days = rule.Days is null ? null : new System.Collections.ObjectModel.Collection<DayOfWeek>([.. rule.Days]),
            WinsOver = rule.WinsOver is null ? null : new System.Collections.ObjectModel.Collection<string>([.. rule.WinsOver]),
            Messages = rule.Messages,
        };
        foreach (RuleTarget exclusion in rule.Exclusions)
        {
            copy.Exclusions.Add(exclusion);
        }

        return copy;
    }

    /// <summary>
    /// Copies d'un brouillon avec des identifiants internes uniques (« identifiant\u0001rang » : règles nouvelles sans
    /// identifiant) ; les choix faits dans « À décider » (<see cref="SignatureRule.WinsOver"/>) suivent ces identifiants.
    /// </summary>
    internal static List<SignatureRule> Internalize(IReadOnlyList<SignatureRule> draft)
    {
        List<SignatureRule> copies = [.. draft.Select((r, i) => Copy(r, (r.Id ?? string.Empty) + "\u0001" + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture)))];
        ILookup<string, string> internalIds = draft.Select((r, i) => (Id: r.Id ?? string.Empty, Internal: copies[i].Id))
            .Where(x => x.Id.Length > 0)
            .ToLookup(x => x.Id, x => x.Internal, StringComparer.Ordinal);
        foreach (SignatureRule copy in copies.Where(c => c.WinsOver is { Count: > 0 }))
        {
            copy.WinsOver = new System.Collections.ObjectModel.Collection<string>([.. copy.WinsOver!.Where(id => id is not null).SelectMany(id => internalIds[id]).Distinct(StringComparer.Ordinal)]);
        }

        return copies;
    }

    private static Dictionary<string, DirectoryRecord> PeopleById(WorkspaceStore store) =>
        store.GetDirectory().Where(p => !string.IsNullOrEmpty(p.Id)).GroupBy(p => p.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

    private static string RuleLabel(SignatureRule rule) => string.IsNullOrWhiteSpace(rule.Name) ? (string.IsNullOrEmpty(rule.Id) ? "Nouveau choix" : rule.Id) : rule.Name;

    private static string SignatureLabel(SignatureRule rule, Dictionary<string, SignatureTemplate> templates) => TemplateLabel(rule.Action, rule.TemplateId, templates);

    private static string AdditionText(RuleTraceStep step, SignatureRule rule, string name, DateOnly on, MessageKind kind = MessageKind.External)
    {
        string period = (rule.ValidFrom is { } f ? "du " + f.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) : "sans début")
            + (rule.ValidUntil is { } u ? " au " + u.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) : ", sans fin");
        return step.Status switch
        {
            RuleTraceStatus.Disabled => "Arrêtée : n'est plus ajoutée.",
            RuleTraceStatus.OtherMessages => OtherMessagesText(rule, kind) + " : pas ajoutée aux " + RulesExplainer.MessagesText(kind) + ".",
            RuleTraceStatus.OutsidePeriod => OutsideDays(rule, on) ? "Seulement " + RulesExplainer.DaysText(rule.Days!) + " : pas ajoutée ce jour-là."
                : "Programmée " + period + " : pas ajoutée à cette date.",
            RuleTraceStatus.NotTargeted => "Ne concerne pas " + name + " (elle vise " + TargetText(rule.Target) + ").",
            RuleTraceStatus.Excluded => "Concerne " + name + ", mais une exception l'exclut (" + TargetText(step.MatchedExclusion) + ").",
            RuleTraceStatus.NotReached => name + " n'a aucune signature (compte technique) : rien n'est ajouté.",
            RuleTraceStatus.Applied => "Ajoutée sous la signature : " + TargetReason(rule.Target, name) + ".",
            _ => string.Empty,
        };
    }

    private static string TemplateLabel(RuleAction action, string? templateId, Dictionary<string, SignatureTemplate> templates) =>
        action == RuleAction.KeepPersonal ? "Signature personnelle"
        : action == RuleAction.NoSignature ? "Aucune signature"
        : templateId is not null && templates.TryGetValue(templateId, out SignatureTemplate? t) && !string.IsNullOrWhiteSpace(t.Name) ? t.Name
        : templateId ?? "—";

    private static string TargetText(RuleTarget? target) => target?.Kind switch
    {
        TargetKind.All => "tout le monde",
        TargetKind.Group => "le groupe « " + target.Value + " »",
        TargetKind.User => target.Value ?? string.Empty,
        _ => "?",
    };

    private static string TargetReason(RuleTarget target, string name) => target.Kind switch
    {
        TargetKind.All => "elle concerne tout le monde",
        TargetKind.Group => name + " fait partie du groupe « " + target.Value + " »",
        _ => "elle vise directement " + target.Value,
    };

    private static string StepText(RuleTraceStep step, SignatureRule rule, string name, SignatureRule? winner, DateOnly on, MessageKind kind = MessageKind.External)
    {
        string period = (rule.ValidFrom is { } f ? "du " + f.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) : "sans début")
            + (rule.ValidUntil is { } u ? " au " + u.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) : ", sans fin");
        return step.Status switch
        {
            RuleTraceStatus.Disabled => "Arrêtée : ignorée.",
            RuleTraceStatus.OtherMessages => OtherMessagesText(rule, kind) + " : ignorée pour les " + RulesExplainer.MessagesText(kind) + ".",
            RuleTraceStatus.OutsidePeriod => OutsideDays(rule, on) ? "Seulement " + RulesExplainer.DaysText(rule.Days!) + " : ignorée ce jour-là."
                : "Signature temporaire (" + period + ") : ignorée à cette date.",
            RuleTraceStatus.NotTargeted => "Ne concerne pas " + name + " (elle vise " + TargetText(rule.Target) + ").",
            RuleTraceStatus.Excluded => "Concerne " + name + ", mais une exception l'exclut (" + TargetText(step.MatchedExclusion) + ").",
            RuleTraceStatus.Applied => "S'applique (" + (step.Reason ?? TargetReason(rule.Target, name)) + ").",
            RuleTraceStatus.NotReached => "Concernerait aussi " + name + ", mais « " + (winner is null ? "?" : RuleLabel(winner)) + " » l'emporte"
                + (step.Reason is { } why ? " (" + why + ")" : string.Empty) + ".",
            _ => string.Empty,
        };
    }

    /// <summary>« Seulement pour les messages internes » (règle réservée à l'autre sorte de messages).</summary>
    private static string OtherMessagesText(SignatureRule rule, MessageKind kind) =>
        "Seulement pour les " + (rule.Messages is { } scope ? RulesExplainer.MessagesText(scope) : RulesExplainer.MessagesText(kind == MessageKind.Internal ? MessageKind.External : MessageKind.Internal));

    /// <summary>Vrai si la règle est ignorée ce jour-là seulement à cause de ses jours de la semaine (dans ses dates).</summary>
    private static bool OutsideDays(SignatureRule rule, DateOnly on) =>
        rule.HasDays && (rule.ValidFrom is null || on >= rule.ValidFrom) && (rule.ValidUntil is null || on <= rule.ValidUntil) && !rule.IsActiveOn(on);

    /// <summary>
    /// Jours où chercher les égalités à décider : aujourd'hui et les six jours suivants (tous les jours de la semaine),
    /// puis chaque début de tranche dans l'année (avec la semaine qui suit s'il y a des choix limités à certains jours).
    /// </summary>
    internal static List<DateOnly> ConflictDates(IReadOnlyCollection<SignatureRule> rules, DateOnly today)
    {
        bool weekdays = rules.Any(r => SignatureRule.IsLive(r) && r.HasDays);
        var dates = new SortedSet<DateOnly>(Enumerable.Range(0, 7).Select(today.AddDays));
        foreach (DateOnly start in RulesEngine.ChangeDates(rules, today).Where(d => d <= today.AddDays(365)).Take(60))
        {
            foreach (int offset in Enumerable.Range(0, weekdays ? 7 : 1))
            {
                dates.Add(start.AddDays(offset));
            }
        }

        return [.. dates];
    }

    /// <summary>
    /// Phrase simple d'une égalité à décider : « 12 personnes sont à la fois dans « Ventes » et dans « Conservatoire » ».
    /// </summary>
    private static string ConflictText(int count, string? onlyName, SignatureRule first, SignatureRule second, List<string>? firstGroups, List<string>? secondGroups, bool byName, Dictionary<string, SignatureTemplate> templates)
    {
        string Quoted(IEnumerable<string> names) => string.Join(" ou ", names.Select(n => "« " + n + " »"));
        bool one = count == 1 && onlyName is not null;
        if (firstGroups is { Count: > 0 } && secondGroups is { Count: > 0 })
        {
            if (firstGroups.Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(secondGroups.Order(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase))
            {
                return (one ? onlyName + " (groupe " + Quoted(firstGroups) + ") a" : count + " personnes du groupe " + Quoted(firstGroups) + " ont")
                    + " deux signatures prévues : « " + SignatureLabel(first, templates) + " » et « " + SignatureLabel(second, templates) + " ».";
            }

            return (one ? onlyName + " est" : count + " personnes sont") + " à la fois dans " + Quoted(firstGroups) + " et dans " + Quoted(secondGroups) + ".";
        }

        if (byName)
        {
            return (one ? "Le nom de " + onlyName + " figure" : "Les noms de " + count + " personnes figurent")
                + " à la fois dans « " + RuleLabel(first) + " » et dans « " + RuleLabel(second) + " ».";
        }

        return (one ? onlyName + " a" : count + " personnes ont") + " deux signatures prévues : « " + SignatureLabel(first, templates) + " » (« " + RuleLabel(first) + " ») et « "
            + SignatureLabel(second, templates) + " » (« " + RuleLabel(second) + " »).";
    }

    /// <summary>Jours de la semaine ISO (1 = lundi … 7 = dimanche) en français : « le lundi et le mardi ».</summary>
    internal static string IsoDaysText(IEnumerable<int> days) =>
        RulesExplainer.DaysText(days.Where(d => d is >= 1 and <= 7).Select(d => (DayOfWeek)(d % 7)));

    /// <summary>Quand une règle limitée dans le temps s'applique : « le lundi et le mardi », « du 01/12/2026 au 31/12/2026 ».</summary>
    private static string WhenText(SignatureRule rule)
    {
        var parts = new List<string>();
        if (rule.HasDays)
        {
            parts.Add(RulesExplainer.DaysText(rule.Days!));
        }

        if (rule.ValidFrom is { } from && rule.ValidUntil is { } until)
        {
            parts.Add("du " + from.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) + " au " + until.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture));
        }
        else if (rule.ValidFrom is { } start)
        {
            parts.Add("à partir du " + start.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture));
        }
        else if (rule.ValidUntil is { } end)
        {
            parts.Add("jusqu'au " + end.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture));
        }

        return parts.Count == 0 ? string.Empty : " " + string.Join(", ", parts);
    }

    /// <summary>Décision expliquée pour une personne et une sorte de messages : la règle qui l'emporte, les égalités, le résumé.</summary>
    private sealed record ExplainedDecision(RuleCandidate? Winner, IReadOnlyList<RuleCandidate> Tied, string Summary);

    private static ExplainedDecision ExplainDecision(List<SignatureRule> rules, DirectoryRecord record, DirectoryPerson person, DateOnly on, MessageKind kind, Dictionary<string, SignatureTemplate> templates, bool prefix)
    {
        string name = record.DisplayName;
        IReadOnlyList<RuleCandidate> ranked = RulesEngine.Candidates(rules, person, on, kind);
        RuleCandidate? winner = ranked.Count > 0 ? ranked[0] : null;
        // Autres choix à égalité qui donnent une autre signature (« À décider »).
        List<RuleCandidate> tied = winner is null ? [] : [.. RulesEngine.Undecided(ranked).Where(c => !ReferenceEquals(c.Rule, winner.Rule) && !RulesEngine.SameOutcome(c.Rule, winner.Rule))];
        string summary;
        if (!record.Enabled)
        {
            summary = name + " est désactivé(e) : aucune signature n'est envoyée pour cette personne.";
        }
        else if (winner is null)
        {
            summary = "Aucun choix de destinataires ne concerne " + name + " à cette date : ajoutez « Tout le personnel » dans Destinataires et périodes.";
        }
        else
        {
            summary = DecisionSummary(name, winner, ranked.Count > 1 ? ranked[1] : null, tied.FirstOrDefault(), templates, prefix ? kind : null);
            // Bannières ajoutées sous la signature (empilées).
            List<string> applying = [.. RulesExplainer.ExplainAdditions(rules, person, on, winner.Rule.Action, kind)
                .Where(a => a.Status == RuleTraceStatus.Applied)
                .Select(a => rules.First(r => r.Id == a.RuleId))
                .Select(r => TemplateLabel(RuleAction.ApplyTemplate, r.TemplateId, templates))];
            if (applying.Count > 0)
            {
                summary += applying.Count == 1
                    ? " La bannière « " + applying[0] + " » est ajoutée dessous."
                    : " Les bannières « " + string.Join(" », « ", applying) + " » sont ajoutées dessous.";
            }
        }

        return new ExplainedDecision(winner, tied, summary);
    }

    /// <summary>Vrai si deux décisions donnent la même chose à la personne : même action, signature, verrouillage et bannières.</summary>
    internal static bool SameReceived(RuleDecision? a, RuleDecision? b) =>
        a is null || b is null ? a is null && b is null
        : a.Action == b.Action && a.Lock == b.Lock && string.Equals(a.TemplateId, b.TemplateId, StringComparison.Ordinal)
            && a.Additions.Select(x => x.TemplateId).SequenceEqual(b.Additions.Select(x => x.TemplateId), StringComparer.Ordinal);

    /// <summary>« internal » ou « external » (absent : vers l'extérieur) ; faux si la valeur est inconnue.</summary>
    internal static bool TryParseMessages(string? value, out MessageKind kind)
    {
        string text = (value ?? string.Empty).Trim();
        kind = MessageKind.External;
        if (text.Length == 0 || string.Equals(text, "external", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(text, "internal", StringComparison.OrdinalIgnoreCase))
        {
            kind = MessageKind.Internal;
            return true;
        }

        return false;
    }

    /// <summary>Nom d'une sorte de messages dans les réponses de l'API : « internal » ou « external ».</summary>
    internal static string MessagesName(MessageKind kind) => kind == MessageKind.Internal ? "internal" : "external";

    /// <summary>
    /// Résumé en français simple de la signature d'une personne : quoi, quand, pourquoi ce choix passe avant les autres
    /// (« le plus précis l'emporte »), et l'éventuelle égalité à décider.
    /// </summary>
    private static string DecisionSummary(string name, RuleCandidate winner, RuleCandidate? next, RuleCandidate? tied, Dictionary<string, SignatureTemplate> templates, MessageKind? kind = null)
    {
        SignatureRule rule = winner.Rule;
        string when = WhenText(rule);
        string head = rule.Action switch
        {
            RuleAction.NoSignature => name + " ne reçoit aucune signature" + when,
            RuleAction.KeepPersonal => name + " garde sa signature personnelle (celle écrite dans Outlook)" + when,
            _ => name + " reçoit la signature « " + SignatureLabel(rule, templates) + " »" + when,
        };
        string why = winner.Level switch
        {
            MatchLevel.Person => "son nom figure dans « " + RuleLabel(rule) + " »",
            MatchLevel.Group => name + " fait partie du groupe « " + winner.Group + " »",
            _ => "« " + RuleLabel(rule) + " » concerne tout le personnel",
        };

        string beats = string.Empty;
        if (next is not null && tied is null && !RulesEngine.SameOutcome(next.Rule, rule))
        {
            string other = next.Level switch
            {
                MatchLevel.Group => "la signature de son groupe « " + next.Group + " »",
                MatchLevel.Everyone => "la signature de tout le personnel",
                _ => "« " + SignatureLabel(next.Rule, templates) + " »",
            };
            string usual = next.Level == winner.Level ? "sa signature habituelle « " + SignatureLabel(next.Rule, templates) + " »" : other;
            if (winner.AlwaysWithout && !next.AlwaysWithout)
            {
                beats = ", et « aucune signature » passe toujours avant les autres signatures";
            }
            else if (winner.Scoped && !next.Scoped)
            {
                beats = " ; pour les " + RulesExplainer.MessagesText(rule.Messages!.Value) + ", la signature prévue pour eux passe avant " + usual;
            }
            else if (winner.TimeLimited && !next.TimeLimited)
            {
                beats = (rule.IsTemporary ? ", ce qui passe pendant ses dates avant " : ", ce qui passe ces jours-là avant ") + usual;
            }
            else if (winner.Level < next.Level)
            {
                beats = ", ce qui passe avant " + other;
            }
            else if (next.BeatenBy > winner.BeatenBy)
            {
                beats = " ; choix fait dans « À décider » face à « " + SignatureLabel(next.Rule, templates) + " »";
            }
        }

        string summary = (kind is { } k ? "Pour les " + RulesExplainer.MessagesText(k) + ", " : string.Empty) + head + " : " + why + beats + ".";
        if (tied is not null)
        {
            summary += " À décider : « " + SignatureLabel(tied.Rule, templates) + " » est aussi prévue pour " + name + " (« " + RuleLabel(tied.Rule) + " ») ; en attendant, « "
                + SignatureLabel(rule, templates) + " » l'emporte.";
        }

        return summary;
    }

    /// <summary>Ligne CSV (séparateur « ; » pour Excel en français), protégée contre l'injection de formules.</summary>
    internal static string CsvLine(IEnumerable<string?> cells) =>
        string.Join(";", cells.Select(CsvCell)) + "\r\n";

    internal static string CsvCell(string? value)
    {
        string text = (value ?? string.Empty).Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t')
        {
            text = "'" + text;
        }

        return "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
