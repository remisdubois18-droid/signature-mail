using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Server.Workspace;

namespace SigMgr.Server;

/// <summary>Bannière (ou image retirée) à vérifier ou enregistrer : la règle d'ajout et son modèle, non enregistrés.</summary>
/// <param name="PersonId">Personne pour l'exemple ; absente : la première qui recevra l'ajout.</param>
public sealed record CampaignRequest(SignatureRule? Rule, SignatureTemplate? Template, string? PersonId = null);

/// <summary>Personne citée dans un bilan.</summary>
public sealed record CampaignPerson(string Id, string Name, string Email);

/// <summary>Signature au-dessus de l'ajout : « organisation » (modèle complet) ou « personnelle » (écrite dans Outlook).</summary>
public sealed record CampaignBase(string Kind, string? TemplateId, string Name, int Count);

/// <summary>Exemple pour une personne : ce qu'il y a au-dessus, l'ajout, et les autres ajouts déjà en place.</summary>
public sealed record CampaignExample(string PersonId, string Name, string BaseKind, string? BaseName, string? BaseHtml, string AdditionHtml, IReadOnlyList<string> OtherAdditions);

/// <summary>Bilan d'une bannière, calculé sur les données réelles (annuaire, affectations, postes).</summary>
/// <param name="Reference">Jour du calcul : le premier jour de la période, ou aujourd'hui.</param>
/// <param name="Audience">Personnes qui recevront l'ajout ce jour-là.</param>
/// <param name="WithoutSignature">Personnes visées sans aucune signature (comptes techniques) : rien n'est ajouté.</param>
/// <param name="Disabled">Fiches désactivées visées : ignorées.</param>
/// <param name="Stacked">Personnes qui ont déjà un autre ajout : les deux s'afficheront l'un sous l'autre.</param>
/// <param name="Postes">Postes Outlook connus qui ont signalé au moins une adresse concernée.</param>
public sealed record CampaignBilan(
    DateOnly Reference,
    int Audience,
    IReadOnlyList<CampaignPerson> Recipients,
    int Excluded,
    IReadOnlyList<CampaignPerson> ExcludedPeople,
    int WithoutSignature,
    IReadOnlyList<CampaignPerson> WithoutSignaturePeople,
    int Disabled,
    IReadOnlyList<CampaignBase> Bases,
    int Stacked,
    IReadOnlyList<string> StackedWith,
    int Postes,
    CampaignExample? Example,
    IReadOnlyList<RenderIssue> TemplateIssues);

/// <summary>Action sur une règle depuis sa fiche ou l'accueil.</summary>
/// <param name="Action">arreter, reprendre, dates, dupliquer, supprimer, pret, brouillon, prioriser.</param>
/// <param name="Over">« prioriser » : la règle à égalité que celle-ci doit battre (choix fait dans « À décider »).</param>
public sealed record RuleActionRequest(string? Action, DateOnly? ValidFrom = null, DateOnly? ValidUntil = null, bool ClearFrom = false, bool ClearUntil = false, string? Over = null);

/// <summary>
/// API des travaux en cours : bannières (ajouts sous la signature) enregistrées en une fois avec leur modèle, bilan
/// chiffré avant envoi, actions sur une règle sans renvoyer toute la liste (pas d'écrasement entre collègues), liste
/// « En cours » de l'accueil.
/// </summary>
public static partial class ServerApp
{
    /// <summary>Nombre maximal de personnes citées par liste dans un bilan (les compteurs restent complets).</summary>
    public const int MaxBilanListed = 200;

    private static void MapTravauxApi(RouteGroupBuilder api)
    {
        api.MapPost("/ajouts/bilan", (CampaignRequest request, WorkspaceStore store) =>
        {
            if (CheckCampaign(request, requireTemplate: false) is { } problem)
            {
                return Results.BadRequest(new { Message = problem });
            }

            return Results.Ok(BuildBilan(store, request));
        });

        api.MapGet("/ajouts/{id}", (string id, WorkspaceStore store) =>
        {
            SignatureRule? rule = store.GetRules().FirstOrDefault(r => r.Id == id);
            if (rule is null)
            {
                return Results.NotFound(new { Message = "Cette bannière n'existe plus (supprimée par un collègue ?)." });
            }

            SignatureTemplate? template = rule.TemplateId is { } t && store.GetTemplates().TryGetValue(t, out SignatureTemplate? found) ? found : null;
            Dictionary<string, ChangeStamp> stamps = store.GetStamps();
            return Results.Ok(new
            {
                Rule = rule,
                Template = template,
                State = store.RuleStates().GetValueOrDefault(id, "new"),
                Stamp = stamps.GetValueOrDefault("rule:" + id),
                SharedWith = store.GetRules().Where(r => r.Id != id && r.TemplateId == rule.TemplateId && r.Action == RuleAction.ApplyTemplate).Select(r => RuleLabel(r)).ToList(),
            });
        });

        // Enregistre la bannière et sa règle en une seule opération (brouillon ou prête) : jamais l'une sans l'autre.
        api.MapPost("/ajouts", async (CampaignRequest request, WorkspaceStore store) =>
        {
            if (CheckCampaign(request, requireTemplate: true) is { } problem)
            {
                return Results.BadRequest(new { Message = problem });
            }

            SignatureTemplate template = request.Template!;
            template.Placement = TemplatePlacement.AppendToPersonal;
            template.Name = (template.Name ?? string.Empty).Trim();
            List<RenderIssue> errors = [.. TemplateValidator.Validate(template).Where(i => i.Severity == IssueSeverity.Error)];
            if (errors.Count > 0)
            {
                return Results.BadRequest(new { Message = "La bannière contient des erreurs : " + string.Join(" ; ", errors.Select(e => e.Message)), Issues = errors });
            }

            SignatureRule rule = request.Rule!;
            (SignatureRule saved, SignatureTemplate savedTemplate) = await store.MutateAsync((rules, templates) =>
            {
                if (string.IsNullOrWhiteSpace(template.Id) || !IsSafeId(template.Id))
                {
                    template.Id = "t-" + Guid.NewGuid().ToString("N")[..8];
                }

                SignatureRule? existing = rules.FirstOrDefault(r => r.Id == rule.Id);
                if (existing is null || string.IsNullOrWhiteSpace(rule.Id))
                {
                    rule.Id = "r-" + Guid.NewGuid().ToString("N")[..8];
                    // Nouvel ajout : sous ceux déjà en place (empilement dans l'ordre de création).
                    rule.Priority = rules.Where(r => r.Layer == RuleLayer.Addition).Select(r => r.Priority).DefaultIfEmpty(0).Max() + 1;
                    existing = null;
                }
                else
                {
                    rule.Priority = existing.Priority;
                    rules.Remove(existing);
                }

                rule.Layer = RuleLayer.Addition;
                rule.Action = RuleAction.ApplyTemplate;
                rule.TemplateId = template.Id;
                rule.Name = string.IsNullOrWhiteSpace(rule.Name) ? template.Name : rule.Name.Trim();
                if (string.IsNullOrWhiteSpace(template.Name))
                {
                    template.Name = rule.Name;
                }

                rules.Add(rule);
                RulesEngine.Normalize(rules);
                templates[template.Id] = template;
                return ((rule, template), true, true);
            }).ConfigureAwait(false);
            return Results.Ok(new { Rule = saved, Template = savedTemplate, State = store.RuleStates().GetValueOrDefault(saved.Id, "new") });
        });

        // Une règle enregistrée seule (création ou modification) : la liste n'est jamais réécrite depuis le navigateur.
        api.MapPut("/rules/{id}", async (string id, SignatureRule rule, WorkspaceStore store) =>
        {
            if (CheckRules([rule]) is { } problem)
            {
                return Results.BadRequest(new { Message = problem });
            }

            SignatureRule saved = await store.MutateAsync((rules, _) =>
            {
                SignatureRule? existing = rules.FirstOrDefault(r => r.Id == id);
                rule.Id = existing is null && (string.IsNullOrWhiteSpace(id) || id == "nouvelle") ? "r-" + Guid.NewGuid().ToString("N")[..8] : id;
                rule.Name = rule.Name.Trim();
                if (existing is not null)
                {
                    rules.Remove(existing);
                }

                if (rule.Priority <= 0)
                {
                    // Nouvelle ligne sans place choisie : une signature se range juste avant « tout le personnel » (départage
                    // d'une égalité avec un autre « tout le personnel ») ; une bannière s'empile sous les autres.
                    SignatureRule? fallback = rule.Layer == RuleLayer.Signature
                        ? rules.Where(r => SignatureRule.IsLive(r) && r.Layer == RuleLayer.Signature && r.Target?.Kind == TargetKind.All && r.Exclusions.Count == 0 && !r.IsTimeLimited && (r.AlsoTargets?.Count ?? 0) == 0)
                            .OrderBy(r => r.Priority).FirstOrDefault()
                        : null;
                    if (fallback is not null && !(rule.Target?.Kind == TargetKind.All && rule.Exclusions.Count == 0 && !rule.IsTimeLimited))
                    {
                        rule.Priority = fallback.Priority;
                        foreach (SignatureRule other in rules.Where(r => r.Layer == RuleLayer.Signature && r.Priority >= fallback.Priority))
                        {
                            other.Priority++;
                        }
                    }
                    else
                    {
                        rule.Priority = rules.Where(r => r.Layer == rule.Layer).Select(r => r.Priority).DefaultIfEmpty(0).Max() + 1;
                    }
                }
                else if (!rule.Draft && rules.Any(r => !r.Draft && r.Layer == rule.Layer && r.Priority == rule.Priority))
                {
                    foreach (SignatureRule other in rules.Where(r => r.Layer == rule.Layer && r.Priority >= rule.Priority))
                    {
                        other.Priority++;
                    }
                }

                rules.Add(rule);
                RulesEngine.Normalize(rules);
                return (rule, true, false);
            }).ConfigureAwait(false);
            return Results.Ok(new { Rule = saved, State = store.RuleStates().GetValueOrDefault(saved.Id, "new"), Revision = store.RulesRevision() });
        });

        api.MapPost("/rules/{id}/action", async (string id, RuleActionRequest request, WorkspaceStore store) =>
        {
            string action = (request.Action ?? string.Empty).Trim().ToLowerInvariant();
            Dictionary<string, string> states = store.RuleStates();
            int failure = StatusCodes.Status409Conflict;
            (SignatureRule? result, string? error) = await store.MutateAsync<(SignatureRule?, string?)>((rules, templates) =>
            {
                SignatureRule? rule = rules.FirstOrDefault(r => r.Id == id);
                if (rule is null)
                {
                    failure = action == "prioriser" ? StatusCodes.Status404NotFound : StatusCodes.Status409Conflict;
                    return ((null, "Ce choix de destinataires n'existe plus (supprimé par un collègue ?)."), false, false);
                }

                switch (action)
                {
                    case "arreter":
                        rule.Enabled = false;
                        return ((rule, null), true, false);
                    case "reprendre":
                        rule.Enabled = true;
                        return ((rule, null), true, false);
                    case "pret":
                        WorkspaceStore.MarkReady(rules, [id]);
                        return ((rule, null), true, false);
                    case "brouillon":
                        if (states.GetValueOrDefault(id) is "sent" or "changed")
                        {
                            return ((null, "Déjà envoyée aux PC : arrêtez-la plutôt que de la remettre en brouillon."), false, false);
                        }

                        rule.Draft = true;
                        return ((rule, null), true, false);
                    case "dates":
                    {
                        DateOnly? from = request.ClearFrom ? null : request.ValidFrom ?? rule.ValidFrom;
                        DateOnly? until = request.ClearUntil ? null : request.ValidUntil ?? rule.ValidUntil;
                        if (from is not null && until is not null && until < from)
                        {
                            return ((null, "La date de fin précède la date de début."), false, false);
                        }

                        rule.ValidFrom = from;
                        rule.ValidUntil = until;
                        return ((rule, null), true, false);
                    }

                    case "dupliquer":
                    {
                        SignatureRule copy = System.Text.Json.JsonSerializer.Deserialize<SignatureRule>(System.Text.Json.JsonSerializer.Serialize(rule, WorkspaceStore.Json), WorkspaceStore.Json)!;
                        copy.Id = "r-" + Guid.NewGuid().ToString("N")[..8];
                        copy.Name = "Copie de " + RuleLabel(rule);
                        copy.Draft = true;
                        copy.Enabled = true;
                        copy.Priority = rules.Where(r => r.Layer == rule.Layer).Select(r => r.Priority).DefaultIfEmpty(0).Max() + 1;
                        bool templatesChanged = false;
                        // Une bannière dupliquée a sa propre image : modifier la copie ne change pas l'original.
                        if (rule.Layer == RuleLayer.Addition && rule.TemplateId is { } t && templates.TryGetValue(t, out SignatureTemplate? banner))
                        {
                            SignatureTemplate own = Clone(banner);
                            own.Id = "t-" + Guid.NewGuid().ToString("N")[..8];
                            own.Name = "Copie de " + (string.IsNullOrWhiteSpace(banner.Name) ? banner.Id : banner.Name);
                            templates[own.Id] = own;
                            copy.TemplateId = own.Id;
                            templatesChanged = true;
                        }

                        rules.Add(copy);
                        return ((copy, null), true, templatesChanged);
                    }

                    case "supprimer":
                        rules.Remove(rule);
                        // Les choix faits dans « À décider » contre elle n'ont plus d'objet.
                        RulesEngine.Normalize(rules);
                        return ((rule, null), true, false);
                    case "prioriser":
                    {
                        // « À décider » : cette signature passe avant l'autre pour les personnes concernées par les deux.
                        string over = (request.Over ?? string.Empty).Trim();
                        SignatureRule? other = over.Length == 0 ? null : rules.FirstOrDefault(r => r.Id == over);
                        string? problem = over.Length == 0 ? "Choisissez la signature qui doit passer après."
                            : string.Equals(over, id, StringComparison.Ordinal) ? "Choisissez deux choix de destinataires différents."
                            : other is null ? "L'autre choix de destinataires n'existe plus (supprimé par un collègue ?)."
                            : rule.Layer != RuleLayer.Signature || other.Layer != RuleLayer.Signature ? "Seules deux signatures peuvent être départagées (pas une bannière)."
                            : null;
                        if (problem is not null)
                        {
                            failure = other is null && over.Length > 0 && !string.Equals(over, id, StringComparison.Ordinal) ? StatusCodes.Status404NotFound : StatusCodes.Status400BadRequest;
                            return ((null, problem), false, false);
                        }

                        rule.WinsOver = [.. (rule.WinsOver ?? []).Append(over)];
                        other!.WinsOver?.Remove(id);
                        RulesEngine.Normalize(rules);
                        return ((rule, null), true, false);
                    }

                    default:
                        return ((null, "Action inconnue."), false, false);
                }
            }).ConfigureAwait(false);
            if (error is not null)
            {
                return Results.Json(new { Message = error }, statusCode: failure);
            }

            return Results.Ok(new { Rule = result, State = store.RuleStates().GetValueOrDefault(result!.Id, action == "supprimer" ? "deleted" : "new"), Revision = store.RulesRevision() });
        });

        // Supprime une bannière : sa règle d'ajout et, s'il ne sert à rien d'autre, son image (modèle) — en une opération.
        api.MapDelete("/ajouts/{id}", async (string id, WorkspaceStore store) =>
        {
            string? error = await store.MutateAsync<string?>((rules, templates) =>
            {
                SignatureRule? rule = rules.FirstOrDefault(r => r.Id == id && r.Layer == RuleLayer.Addition);
                if (rule is null)
                {
                    return ("Cette bannière n'existe plus (supprimée par un collègue ?).", false, false);
                }

                rules.Remove(rule);
                bool templatesChanged = rule.TemplateId is { } t && !rules.Any(r => r.TemplateId == t) && templates.Remove(t);
                return (null, true, templatesChanged);
            }).ConfigureAwait(false);
            return error is null ? Results.Ok(new { Deleted = id }) : Results.NotFound(new { Message = error });
        });

        api.MapGet("/travaux", (WorkspaceStore store) => Results.Ok(BuildTravaux(store)));
    }

    private static string? CheckCampaign(CampaignRequest? request, bool requireTemplate)
    {
        if (request?.Rule is null)
        {
            return "Bannière incomplète.";
        }

        if (CheckRules([request.Rule]) is { } problem)
        {
            return problem;
        }

        if (requireTemplate && request.Template is null)
        {
            return "Choisissez d'abord l'image.";
        }

        if (request.Template is { } t && ((t.Id ?? string.Empty).Length > 64 || (t.Name ?? string.Empty).Length > 200))
        {
            return "Nom de bannière trop long.";
        }

        return null;
    }

    private static bool IsSafeId(string id) => id.Length <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    /// <summary>Bilan d'une bannière : qui la recevra, sous quelle signature, avec quels autres ajouts, sur combien de postes.</summary>
    internal static CampaignBilan BuildBilan(WorkspaceStore store, CampaignRequest request)
    {
        SignatureRule rule = Copy(request.Rule!, string.IsNullOrWhiteSpace(request.Rule!.Id) ? "\u0001bilan" : request.Rule.Id);
        rule.Layer = RuleLayer.Addition;
        rule.Action = RuleAction.ApplyTemplate;
        rule.Draft = false;
        rule.Enabled = true;
        Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
        if (request.Template is { } inline)
        {
            SignatureTemplate copy = Clone(inline);
            copy.Placement = TemplatePlacement.AppendToPersonal;
            copy.Id = string.IsNullOrWhiteSpace(copy.Id) ? "\u0001banniere" : copy.Id;
            templates[copy.Id] = copy;
            rule.TemplateId = copy.Id;
        }

        List<SignatureRule> rules = store.GetRules().Where(r => r.Id != rule.Id).ToList();
        if (rule.Priority <= 0 || !store.GetRules().Any(r => r.Id == rule.Id))
        {
            rule.Priority = rules.Where(r => r.Layer == RuleLayer.Addition).Select(r => r.Priority).DefaultIfEmpty(0).Max() + 1;
        }

        rules.Add(rule);

        OrganizationSettings settings = store.GetSettings();
        DateOnly today = WorkspaceStore.TodayIn(WorkspaceStore.ResolveTimeZone(settings.TimeZone));
        DateOnly reference = rule.ValidFrom is { } from && from > today ? from : today;
        List<DirectoryRecord> directory = store.GetDirectory();
        directory = [.. directory.Where(p => !string.IsNullOrEmpty(p.Id)).GroupBy(p => p.Id, StringComparer.Ordinal).Select(g => g.First())];
        var entries = directory.ToDictionary(p => p.Id, p => WorkspaceStore.WithDefaults(p, settings).ToEntry(), StringComparer.Ordinal);
        var people = directory.ToDictionary(p => p.Id, StringComparer.Ordinal);
        RuleCoverage coverage = RulesExplainer.AdditionCoverage(rules, entries.Values.Select(e => e.Person), reference).First(c => c.RuleId == rule.Id);

        CampaignPerson Person(string id) => people.TryGetValue(id, out DirectoryRecord? p) ? new CampaignPerson(p.Id, p.DisplayName, p.Email) : new CampaignPerson(id, id, id);
        List<CampaignPerson> Sorted(IEnumerable<string> ids) => [.. ids.Select(Person).OrderBy(p => p.Name, StringComparer.CurrentCulture)];

        var bases = new Dictionary<string, (string Kind, string? TemplateId, string Name, int Count)>(StringComparer.Ordinal);
        var stackedWith = new SortedSet<string>(StringComparer.CurrentCulture);
        int stacked = 0;
        var decisions = new Dictionary<string, RuleDecision>(StringComparer.Ordinal);
        foreach (string id in coverage.Applied)
        {
            RuleDecision? decision = RulesEngine.Evaluate(rules, entries[id].Person, reference, rule.OwnKind);
            if (decision is null)
            {
                continue;
            }

            decisions[id] = decision;
            bool organisation = decision.Action == RuleAction.ApplyTemplate && decision.TemplateId is { } t && templates.TryGetValue(t, out SignatureTemplate? bt) && bt.Placement == TemplatePlacement.Replace;
            string key = organisation ? "o:" + decision.TemplateId : "personnelle";
            string name = organisation ? TemplateLabel(RuleAction.ApplyTemplate, decision.TemplateId, templates) : "Signature personnelle";
            bases[key] = bases.TryGetValue(key, out var b) ? (b.Kind, b.TemplateId, b.Name, b.Count + 1) : (organisation ? "organisation" : "personnelle", organisation ? decision.TemplateId : null, name, 1);
            List<RuleAddition> others = [.. decision.Additions.Where(a => a.RuleId != rule.Id)];
            if (others.Count > 0)
            {
                stacked++;
                foreach (RuleAddition other in others)
                {
                    stackedWith.Add(TemplateLabel(RuleAction.ApplyTemplate, other.TemplateId, templates));
                }
            }
        }

        // Postes connus : au moins un compte Outlook signalé correspond à une adresse d'un bénéficiaire.
        var addresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string id in coverage.Applied)
        {
            DirectoryRecord p = people[id];
            addresses.Add(p.Email);
            addresses.UnionWith(p.Aliases);
        }

        int postes = store.GetAgents().Count(a => a.Accounts.Any(addresses.Contains));
        int disabled = directory.Count(p => !p.Enabled && RulesExplainer.Targets(rule, entries[p.Id].Person) && RulesExplainer.MatchingExclusion(rule, entries[p.Id].Person) is null);

        IReadOnlyList<RenderIssue> templateIssues = rule.TemplateId is { } tid && templates.TryGetValue(tid, out SignatureTemplate? banner) ? TemplateValidator.Validate(banner) : [];
        CampaignExample? example = null;
        string? exampleId = request.PersonId is { } wanted && decisions.ContainsKey(wanted) ? wanted
            : coverage.Applied.OrderBy(i => people[i].DisplayName, StringComparer.CurrentCulture).FirstOrDefault();
        if (exampleId is not null && decisions.TryGetValue(exampleId, out RuleDecision? chosen) && templateIssues.All(i => i.Severity != IssueSeverity.Error))
        {
            try
            {
                SignatureProfile profile = entries[exampleId].Profile;
                bool organisation = chosen.Action == RuleAction.ApplyTemplate && chosen.TemplateId is { } bt && templates.TryGetValue(bt, out SignatureTemplate? baseTemplate) && baseTemplate.Placement == TemplatePlacement.Replace;
                string? baseHtml = chosen.Action == RuleAction.ApplyTemplate && chosen.TemplateId is { } baseId && templates.TryGetValue(baseId, out SignatureTemplate? bTemplate)
                    ? SignatureRenderer.Render(bTemplate, profile).Html
                    : null;
                string additionHtml = SignatureRenderer.Render(templates[rule.TemplateId!], profile).Html;
                example = new CampaignExample(
                    exampleId,
                    people[exampleId].DisplayName,
                    organisation ? "organisation" : "personnelle",
                    organisation ? TemplateLabel(RuleAction.ApplyTemplate, chosen.TemplateId, templates) : null,
                    baseHtml,
                    additionHtml,
                    [.. chosen.Additions.Where(a => a.RuleId != rule.Id).Select(a => SignatureRenderer.Render(templates[a.TemplateId], profile).Html)]);
            }
            catch (TemplateValidationException)
            {
                example = null;
            }
        }

        return new CampaignBilan(
            reference,
            coverage.Applied.Count,
            Sorted(coverage.Applied).Take(MaxBilanListed).ToList(),
            coverage.Excluded.Count,
            Sorted(coverage.Excluded).Take(MaxBilanListed).ToList(),
            coverage.Shadowed.Count,
            Sorted(coverage.Shadowed.Select(s => s.PersonId)).Take(MaxBilanListed).ToList(),
            disabled,
            [.. bases.Values.OrderByDescending(b => b.Count).Select(b => new CampaignBase(b.Kind, b.TemplateId, b.Name, b.Count))],
            stacked,
            [.. stackedWith],
            postes,
            example,
            templateIssues);
    }

    /// <summary>
    /// « En cours » : brouillons à reprendre, campagnes prêtes, programmées ou actives (bannières et signatures
    /// temporaires), et ce qui attend d'être envoyé.
    /// </summary>
    internal static object BuildTravaux(WorkspaceStore store)
    {
        List<SignatureRule> rules = store.GetRules();
        Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
        Dictionary<string, string> states = store.RuleStates();
        Dictionary<string, ChangeStamp> stamps = store.GetStamps();
        OrganizationSettings settings = store.GetSettings();
        DateOnly today = WorkspaceStore.TodayIn(WorkspaceStore.ResolveTimeZone(settings.TimeZone));
        List<DirectoryPerson> persons = [.. store.GetDirectory().Select(p => p.ToEntry().Person)];

        // Bénéficiaires au premier jour utile (début de la période ou aujourd'hui) : règles prêtes ou brouillons « comme s'ils étaient prêts ».
        int Audience(SignatureRule rule)
        {
            DateOnly on = rule.ValidFrom is { } f && f > today ? f : today;
            List<SignatureRule> set = [.. rules.Select(r => r.Id == rule.Id ? Live(r) : r)];
            IReadOnlyList<RuleCoverage> coverage = rule.Layer == RuleLayer.Addition ? RulesExplainer.AdditionCoverage(set, persons, on) : RulesExplainer.Coverage(set, persons, on);
            return coverage.FirstOrDefault(c => c.RuleId == rule.Id)?.Applied.Count ?? 0;
        }

        object Line(SignatureRule rule, string state) => new
        {
            Rule = rule,
            State = state,
            Kind = rule.Layer == RuleLayer.Addition
                ? (rule.TemplateId is { } t && templates.TryGetValue(t, out SignatureTemplate? b) && (b.RemoveImages.Count > 0 || b.RemoveAllImages) ? "image" : "banniere")
                : "signature",
            TemplateName = rule.Action == RuleAction.ApplyTemplate ? TemplateLabel(RuleAction.ApplyTemplate, rule.TemplateId, templates) : null,
            Audience = Audience(rule),
            Stamp = stamps.GetValueOrDefault("rule:" + rule.Id),
        };

        var drafts = rules.Where(r => r.Draft).OrderByDescending(r => stamps.GetValueOrDefault("rule:" + r.Id)?.AtUtc).Select(r => Line(r, "brouillon")).ToList();
        var campaigns = rules
            .Where(r => !r.Draft && r.Enabled && (r.Layer == RuleLayer.Addition || r.IsTemporary) && !(r.ValidUntil is { } end && end < today))
            .OrderBy(r => r.ValidFrom ?? DateOnly.MinValue)
            .Select(r =>
            {
                string sent = states.GetValueOrDefault(r.Id, "new");
                string state = sent is "new" or "changed" ? "prete" : r.ValidFrom is { } f && f > today ? "programmee" : "active";
                return Line(r, state);
            })
            .ToList();
        IReadOnlyList<string>? parts = store.UnpublishedParts();
        return new
        {
            Today = today,
            Drafts = drafts,
            Campaigns = campaigns,
            HasUnpublishedChanges = store.Info.LastPublishedVersion == 0 || store.HasUnpublishedChanges(),
            UnpublishedParts = parts,
        };
    }

    private static SignatureRule Live(SignatureRule rule)
    {
        SignatureRule copy = Copy(rule, rule.Id);
        copy.Draft = false;
        copy.Enabled = true;
        return copy;
    }
}
