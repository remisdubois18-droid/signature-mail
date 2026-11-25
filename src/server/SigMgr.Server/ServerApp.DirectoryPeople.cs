using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Server.DirectoryImport;
using SigMgr.Server.Workspace;

namespace SigMgr.Server;

/// <summary>Signature prévue aujourd'hui pour une personne (colonne de la liste de l'annuaire).</summary>
public sealed record PlannedSignature(string PersonId, string? TemplateId, string? TemplateName, string? RuleId, string? RuleName, bool None, string? Reason)
{
    /// <summary>Bannières ajoutées dessous (noms), dans l'ordre d'empilement.</summary>
    public IReadOnlyList<string> Additions { get; init; } = [];

    /// <summary>Vrai si la personne garde la signature écrite dans Outlook.</summary>
    public bool Personal { get; init; }
}

/// <summary>Affectation qui décide (ou qui aurait pu décider) pour une personne.</summary>
public sealed record ExplainedRule(string Id, string Name, int Position, string TargetKind, string? TargetValue, string Action, string? TemplateId, string? TemplateName, DateOnly? ValidFrom, DateOnly? ValidUntil)
{
    /// <summary>Jours de la semaine (« Monday »…) ; absent : tous les jours.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<DayOfWeek>? Days { get; init; }

    /// <summary>Messages auxquels l'affectation est réservée (« Internal », « External ») ; absent : tous les messages.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MessageScope? Messages { get; init; }
}

/// <summary>Signature des messages internes d'une personne, quand elle diffère de celle des autres messages.</summary>
public sealed record InternalSignature(string Signature, string? TemplateId, string RuleId, string RuleName);

/// <summary>Pourquoi une personne reçoit cette signature : affectation retenue, prioritaires écartées, moins prioritaires sans effet.</summary>
public sealed record SignatureExplanation(
    string Status, string PersonName, string? GivenName, ExplainedRule? Rule, string? Group,
    IReadOnlyList<ExplainedRule> Overridden, IReadOnlyList<ExplainedRule> ExcludedBy, IReadOnlyList<ExplainedRule> NotInPeriod)
{
    /// <summary>Bannières ajoutées sous la signature à cette date (règle et nom de la bannière).</summary>
    public IReadOnlyList<ExplainedRule> Additions { get; init; } = [];

    /// <summary>Bannières qui la concernent mais pas à cette date (programmées ou terminées).</summary>
    public IReadOnlyList<ExplainedRule> AdditionsNotInPeriod { get; init; } = [];

    /// <summary>Bannières qui la viseraient mais dont une exception l'exclut.</summary>
    public IReadOnlyList<ExplainedRule> AdditionsExcludedBy { get; init; } = [];

    /// <summary>Messages internes (tous les destinataires dans l'organisation) : seulement s'ils reçoivent autre chose.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public InternalSignature? Internal { get; init; }
}

/// <summary>Une adresse de la personne : prévu aujourd'hui, dernière version publiée, et ce qui changera à la prochaine publication.</summary>
public sealed record PersonAddressState(string Address, bool Primary, ReviewSignature? Planned, ReviewSignature? Published, string Publication, string PublicationDetail);

/// <summary>Fiche de consultation d'une personne (support) : identité, aperçu, explication, état de publication.</summary>
public sealed record PersonDetails(
    DirectoryRecord Person, DateOnly Today, bool CanCompile, IReadOnlyList<PublicationIssue> Issues, string? PreviewHtml, string? PreviewText,
    SignatureExplanation Explanation, IReadOnlyList<PersonAddressState> Addresses, long LastPublishedVersion, DateTimeOffset? LastPublishedAtUtc,
    IReadOnlyDictionary<string, string> ManagedAttributes)
{
    /// <summary>Vrai si la signature prévue est un complément ajouté sous la signature que la personne écrit dans Outlook.</summary>
    public bool PreviewIsComplement { get; init; }
}

/// <summary>Une page de changements d'un aperçu d'import ou de synchronisation (consultation complète avant validation).</summary>
public sealed record ChangesPage(string Kind, int Total, int Offset, IReadOnlyList<PersonChange> Changes);

/// <summary>API : fiche de consultation d'une personne, signature prévue de chaque personne, changements d'un aperçu en entier.</summary>
public static partial class ServerApp
{
    private static void MapDirectoryPeopleApi(RouteGroupBuilder api)
    {
        // Colonne « Signature prévue » : calcul des affectations seul (sans rendu des signatures), rapide pour 3 000 personnes.
        api.MapGet("/directory/signatures", (string? date, WorkspaceStore store) =>
        {
            DateOnly on = ParseDate(date) ?? store.BuildInput(store.Info.LastPublishedVersion + 1).Today ?? DateOnly.FromDateTime(DateTime.Now);
            return Results.Ok(PlannedSignatures(store, on));
        });

        api.MapGet("/directory/people/{id}/details", (string id, WorkspaceStore store) =>
            store.GetDirectory().FirstOrDefault(p => p.Id.Equals(id, StringComparison.Ordinal)) is { } record
                ? Results.Ok(PersonDetailsFor(store, record))
                : Results.NotFound(new { Message = "Personne introuvable dans l'annuaire (elle a peut-être été supprimée)." }));

        // Tous les changements d'une catégorie d'un aperçu (au-delà des premiers affichés), par pages.
        api.MapGet("/directory/changes/{token}", (string token, string? kind, int? offset, WorkspaceStore store) =>
        {
            DirectoryChangeSet? changes = store.StagedChanges(token);
            if (changes is null)
            {
                return Results.Json(new { Message = "Aperçu périmé : relancez l'aperçu." }, statusCode: StatusCodes.Status410Gone);
            }

            if (!Enum.TryParse(kind, ignoreCase: false, out DirectoryChangeKind wanted) || !Enum.IsDefined(wanted))
            {
                return Results.BadRequest(new { Message = "Catégorie inconnue (Added, Updated, Disabled ou Removed)." });
            }

            List<PersonChange> all = [.. changes.Changes.Where(c => c.Kind == wanted)];
            int start = Math.Clamp(offset ?? 0, 0, all.Count);
            return Results.Ok(new ChangesPage(wanted.ToString(), all.Count, start, all.Skip(start).Take(MaxChangesShown).ToList()));
        });
    }

    internal static List<PlannedSignature> PlannedSignatures(WorkspaceStore store, DateOnly on)
    {
        List<SignatureRule> rules = store.GetRules();
        Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
        Dictionary<string, SignatureRule> byId = rules.Where(r => r.Id.Length > 0).GroupBy(r => r.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var list = new List<PlannedSignature>();
        foreach (DirectoryRecord record in store.GetDirectory())
        {
            if (!record.Enabled)
            {
                list.Add(new PlannedSignature(record.Id, null, null, null, null, true, "désactivée"));
                continue;
            }

            RuleTraceStep? applied = RulesExplainer.Explain(rules, record.ToEntry().Person, on).FirstOrDefault(s => s.Status == RuleTraceStatus.Applied);
            if (applied is null || !byId.TryGetValue(applied.RuleId, out SignatureRule? rule))
            {
                list.Add(new PlannedSignature(record.Id, null, null, null, null, true, "aucune affectation"));
                continue;
            }

            bool personal = rule.Action == RuleAction.KeepPersonal;
            bool none = rule.Action == RuleAction.NoSignature || (!personal && rule.TemplateId is null);
            string? templateName = personal ? "Signature personnelle" : rule.TemplateId is not null && templates.TryGetValue(rule.TemplateId, out SignatureTemplate? t) ? Label(t) : rule.TemplateId;
            List<string> additions = none ? [] : [.. RulesExplainer.ExplainAdditions(rules, record.ToEntry().Person, on, rule.Action)
                .Where(a => a.Status == RuleTraceStatus.Applied && byId.ContainsKey(a.RuleId))
                .Select(a => byId[a.RuleId].TemplateId is { } bid && templates.TryGetValue(bid, out SignatureTemplate? b) ? Label(b) : RuleName(byId[a.RuleId]))];
            list.Add(new PlannedSignature(record.Id, none || personal ? null : rule.TemplateId, none ? null : templateName, rule.Id, RuleName(rule), none, none ? "affectation « " + RuleName(rule) + " »" : null)
            {
                Additions = additions,
                Personal = personal,
            });
        }

        return list;
    }

    internal static PersonDetails PersonDetailsFor(WorkspaceStore store, DirectoryRecord record)
    {
        long last = store.Info.LastPublishedVersion;
        PublicationInput full = store.BuildInput(last + 1);
        DateOnly today = full.Today ?? DateOnly.FromDateTime(DateTime.Now);
        Names names = Names.For(store, last);

        // Aperçu et affectations de cette seule personne : compilation limitée à sa fiche (rapide même pour un grand annuaire).
        PublicationResult? draft = null;
        IReadOnlyList<PublicationIssue> issues = [];
        try
        {
            draft = PublicationCompiler.Compile(new PublicationInput
            {
                InstallationId = full.InstallationId,
                Version = full.Version,
                Templates = full.Templates,
                Rules = full.Rules,
                Directory = full.Directory.Where(e => e.Person.Id.Equals(record.Id, StringComparison.Ordinal)).ToList(),
                Today = full.Today,
                TimeZone = full.TimeZone,
                InternalDomains = full.InternalDomains,
                AssetLoader = full.AssetLoader,
            });
        }
        catch (PublicationException ex)
        {
            issues = ex.Issues;
        }

        // Bannières empilées et signature personnelle nommées dans « prévu » comme dans « envoyé ».
        names.AddVariants(draft?.Variants ?? []);
        var addresses = new List<string> { record.Email };
        addresses.AddRange(record.Aliases.Where(a => !a.Equals(record.Email, StringComparison.OrdinalIgnoreCase)));
        IReadOnlyList<PublishedAssignment> published = last > 0 ? store.PublishedAssignments(last) ?? [] : [];
        var states = new List<PersonAddressState>();
        foreach (string address in addresses)
        {
            PublishedAssignment? planned = draft?.Assignments.FirstOrDefault(a => a.Address.Equals(address, StringComparison.OrdinalIgnoreCase));
            PublishedAssignment? before = published.FirstOrDefault(a => a.Address.Equals(address, StringComparison.OrdinalIgnoreCase));
            (string state, string detail) = PublicationState(last, planned, before, draft is not null, names);
            states.Add(new PersonAddressState(address, address.Equals(record.Email, StringComparison.OrdinalIgnoreCase),
                planned is null ? null : names.Signature(planned), before is null ? null : names.Signature(before), state, detail));
        }

        PublishedVariant? variant = draft?.VariantFor(record.Email);
        return new PersonDetails(record, today, draft is not null, draft?.Warnings ?? issues, variant?.Html, variant?.Text,
            Explain(store, record, today), states, last, store.LastPublishedAtUtc(), ManagedAttributes(store, record))
        {
            PreviewIsComplement = string.Equals(variant?.Placement, PublishedVariant.AppendToPersonal, StringComparison.Ordinal),
        };
    }

    /// <summary>Où corriger un champ synchronisé : attribut de l'annuaire d'origine, par champ de la console.</summary>
    private static Dictionary<string, string> ManagedAttributes(WorkspaceStore store, DirectoryRecord record)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (record.Source != DirectorySource.ActiveDirectory)
        {
            return map;
        }

        DirectoryImport.ActiveDirectory.AdSettings settings = store.GetAdSettings();
        foreach ((string field, string attribute) in settings.Mapping ?? new Dictionary<string, string>())
        {
            if (!string.IsNullOrWhiteSpace(attribute))
            {
                map[field] = attribute;
            }
        }

        map[DirectoryValidation.EmailKey] = string.IsNullOrWhiteSpace(settings.MailAttribute) ? "mail" : settings.MailAttribute;
        if (!string.IsNullOrWhiteSpace(settings.AliasAttribute))
        {
            map[DirectoryValidation.AliasesKey] = settings.AliasAttribute;
        }

        map[DirectoryValidation.GroupsKey] = "memberOf (groupes)";
        map[DirectoryValidation.EnabledKey] = "compte activé / désactivé";
        return map;
    }

    private static (string State, string Detail) PublicationState(long last, PublishedAssignment? planned, PublishedAssignment? before, bool compiled, Names names)
    {
        if (!compiled)
        {
            return ("unknown", "Calcul impossible tant que la configuration contient des erreurs.");
        }

        if (last == 0)
        {
            return ("never", "Rien n'a encore été publié : aucun poste n'a reçu de signature.");
        }

        if (before is null && planned is null)
        {
            return ("same", "Absente de la version publiée et de la prochaine.");
        }

        if (before is null)
        {
            return ("pending", "Absente de la version " + last + " : elle sera ajoutée à la prochaine publication.");
        }

        if (planned is null)
        {
            return ("pending", "Présente dans la version " + last + " mais plus dans la configuration : retirée à la prochaine publication.");
        }

        if (PublicationComparer.SameSignature(before, planned))
        {
            return ("same", "Identique à la version " + last + " : rien ne changera pour cette adresse à la prochaine publication.");
        }

        string detail = !string.Equals(before.TemplateId, planned.TemplateId, StringComparison.Ordinal) || before.Action != planned.Action
            ? "La version " + last + " donne « " + names.Template(before.TemplateId) + " » ; la prochaine publication donnera « " + names.Template(planned.TemplateId) + " »."
            : !string.Equals(before.VariantId, planned.VariantId, StringComparison.Ordinal)
                ? "Modifications non publiées : sa signature changera à la prochaine publication (modèle ou informations modifiés)."
                : "Modifications non publiées : campagne ou verrouillage modifiés, appliqués à la prochaine publication.";
        return ("pending", detail);
    }

    private static SignatureExplanation Explain(WorkspaceStore store, DirectoryRecord record, DateOnly on)
    {
        List<SignatureRule> rules = store.GetRules();
        Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
        record.Fields.TryGetValue(ProfileFields.GivenName, out string? given);
        if (!record.Enabled)
        {
            return new SignatureExplanation("disabled", record.DisplayName, given, null, null, [], [], []);
        }

        Dictionary<string, SignatureRule> byId = rules.Where(r => r.Id.Length > 0).GroupBy(r => r.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        IReadOnlyList<RuleTraceStep> trace = RulesExplainer.Explain(rules, record.ToEntry().Person, on);
        ExplainedRule Describe(RuleTraceStep step)
        {
            SignatureRule rule = byId.TryGetValue(step.RuleId, out SignatureRule? r) ? r : new SignatureRule { Id = step.RuleId };
            string? templateName = rule.TemplateId is not null && templates.TryGetValue(rule.TemplateId, out SignatureTemplate? t) ? Label(t) : rule.TemplateId;
            return new ExplainedRule(rule.Id, RuleName(rule), step.Position, rule.Target.Kind.ToString(), rule.Target.Value, rule.Action.ToString(),
                rule.Action == RuleAction.ApplyTemplate ? rule.TemplateId : null, rule.Action == RuleAction.ApplyTemplate ? templateName : null, rule.ValidFrom, rule.ValidUntil)
            {
                Days = rule.HasDays ? [.. rule.Days!] : null,
                Messages = rule.Messages,
            };
        }

        RuleTraceStep? applied = trace.FirstOrDefault(s => s.Status == RuleTraceStatus.Applied);
        ExplainedRule? decided = applied is null ? null : Describe(applied);
        string? group = applied is not null && byId.TryGetValue(applied.RuleId, out SignatureRule? won) && won.Target.Kind == TargetKind.Group ? won.Target.Value : null;
        IReadOnlyList<RuleTraceStep> additions = RulesExplainer.ExplainAdditions(rules, record.ToEntry().Person, on,
            applied is not null && byId.TryGetValue(applied.RuleId, out SignatureRule? baseRule) ? baseRule.Action : null);
        return new SignatureExplanation(
            decided is null ? "none" : decided.Action == nameof(RuleAction.NoSignature) ? "nosignature" : decided.Action == nameof(RuleAction.KeepPersonal) ? "personal" : "applied",
            record.DisplayName, given, decided, group,
            [.. trace.Where(s => s.Status == RuleTraceStatus.NotReached && s.Targets).Select(Describe)],
            [.. trace.Where(s => s.Status == RuleTraceStatus.Excluded).Select(Describe)],
            [.. trace.Where(s => s.Status == RuleTraceStatus.OutsidePeriod && s.Targets).Select(Describe)])
        {
            Additions = [.. additions.Where(s => s.Status == RuleTraceStatus.Applied).Select(Describe)],
            AdditionsNotInPeriod = [.. additions.Where(s => s.Status == RuleTraceStatus.OutsidePeriod && s.Targets && s.MatchedExclusion is null).Select(Describe)],
            AdditionsExcludedBy = [.. additions.Where(s => s.Status == RuleTraceStatus.Excluded).Select(Describe)],
            Internal = InternalSignatureOf(rules, record.ToEntry().Person, on, templates),
        };
    }

    /// <summary>Signature des messages internes d'une personne, ou <c>null</c> si elle reçoit la même chose que pour les autres messages.</summary>
    private static InternalSignature? InternalSignatureOf(List<SignatureRule> rules, DirectoryPerson person, DateOnly on, Dictionary<string, SignatureTemplate> templates)
    {
        if (!rules.Any(r => SignatureRule.IsLive(r) && r.Messages is not null))
        {
            return null;
        }

        RuleDecision? inside = RulesEngine.Evaluate(rules, person, on, MessageKind.Internal);
        if (inside is null || SameReceived(inside, RulesEngine.Evaluate(rules, person, on, MessageKind.External)))
        {
            return null;
        }

        SignatureRule? rule = rules.FirstOrDefault(r => r.Id == inside.RuleId);
        return new InternalSignature(TemplateLabel(inside.Action, inside.TemplateId, templates), inside.Action == RuleAction.ApplyTemplate ? inside.TemplateId : null,
            inside.RuleId, rule is null ? inside.RuleId : RuleName(rule));
    }

    private static string Label(SignatureTemplate template) => string.IsNullOrWhiteSpace(template.Name) ? template.Id : template.Name;

    private static string RuleName(SignatureRule rule) => string.IsNullOrWhiteSpace(rule.Name) ? rule.Id : rule.Name;
}
