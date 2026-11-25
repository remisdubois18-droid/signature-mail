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

/// <summary>Signature d'une adresse dans la revue d'impact (avant ou après).</summary>
public sealed record ReviewSignature(string? TemplateId, string? TemplateName, string? RuleId, string? RuleName, bool None, bool Scheduled)
{
    /// <summary>Bannières ajoutées sous la signature (noms), dans l'ordre d'empilement.</summary>
    public IReadOnlyList<string> Additions { get; init; } = [];

    /// <summary>Vrai si la signature du dessus est celle que la personne écrit dans Outlook (complément).</summary>
    public bool Personal { get; init; }

    /// <summary>Signature des messages internes (nom), quand elle diffère de celle des autres messages ; <c>null</c> sinon.</summary>
    public string? InternalName { get; init; }
}

/// <summary>Adresse dont la signature change avec la prochaine publication, et pourquoi.</summary>
public sealed record ReviewAddress(string Address, string Name, string? PersonId, ReviewSignature? Before, ReviewSignature? After, string Change, string Detail);

/// <summary>Impact par adresse : compteurs complets, listes nominatives (limitées à <see cref="Limit"/> par catégorie).</summary>
public sealed record ReviewAddresses(
    int Total, int WithSignature, int Unchanged, int ChangedCount, int GainingCount, int LosingCount,
    IReadOnlyList<ReviewAddress> Changed, IReadOnlyList<ReviewAddress> Gaining, IReadOnlyList<ReviewAddress> Losing, int Limit);

/// <summary>Revue d'impact de la prochaine publication (calculée sur ce qui est enregistré).</summary>
public sealed record PublicationReview(
    string Token, long LastPublishedVersion, DateTimeOffset? LastPublishedAtUtc, long NextVersion, bool HasUnpublishedChanges,
    IReadOnlyList<string>? UnpublishedParts, bool CanPublish, IReadOnlyList<PublicationIssue> Issues, PublicationChanges? Changes, ReviewAddresses? Addresses)
{
    /// <summary>Brouillons comptés comme prêts dans ce bilan (ceux que l'envoi marquera prêts).</summary>
    public IReadOnlyList<string> Ready { get; init; } = [];

    /// <summary>Brouillons gardés pour plus tard : listés, jamais envoyés.</summary>
    public IReadOnlyList<ReviewDraft> Drafts { get; init; } = [];

    /// <summary>Auteurs des modifications listées : « rule:id », « template:id », « person:id », « settings ».</summary>
    public IReadOnlyDictionary<string, ChangeStamp> Stamps { get; init; } = new Dictionary<string, ChangeStamp>();

    /// <summary>Compte qui consulte le bilan (console partagée) ; <c>null</c> en mode poste.</summary>
    public string? CurrentUserId { get; init; }
}

/// <summary>Brouillon gardé pour plus tard, cité dans le bilan d'envoi (il ne part pas).</summary>
public sealed record ReviewDraft(string Id, string Name, string Layer, string? By, DateTimeOffset? AtUtc);

/// <summary>Personne arrivée dans l'annuaire depuis la version rétablie : ce qu'elle recevra après le retour arrière.</summary>
public sealed record RestoreNewcomer(string Address, string Name, string? PersonId, ReviewSignature Signature);

/// <summary>Ce que republierait un retour arrière, avec l'annuaire actuel.</summary>
public sealed record RestorePreview(
    string Token, long RestoredVersion, DateTimeOffset? RestoredPublishedAtUtc, long LastPublishedVersion, long NextVersion,
    bool CanPublish, IReadOnlyList<PublicationIssue> Issues, ReviewAddresses? Addresses, IReadOnlyList<RestoreNewcomer> Newcomers, int NewcomersCount,
    IReadOnlyList<string> PendingReplaced, IReadOnlyList<string> PendingPublished, IReadOnlyList<string> TemplatesKept);

/// <summary>Exemple avant / après pour une adresse.</summary>
/// <param name="Same">Vrai si la prochaine publication ne change rien pour cette adresse (même signature, même calendrier).</param>
public sealed record ReviewExample(string Address, string Name, ReviewExampleSide? Before, ReviewExampleSide? After, bool Same);

public sealed record ReviewExampleSide(string? TemplateName, string? RuleName, string Html)
{
    /// <summary>Complément ajouté sous la signature que la personne écrit dans Outlook.</summary>
    public bool Complement { get; init; }
}

/// <summary>API : revue d'impact avant publication (adresses qui changent, perdent ou reçoivent une signature).</summary>
public static partial class ServerApp
{
    /// <summary>Nombre maximal d'adresses citées par catégorie dans la revue (les compteurs restent complets).</summary>
    public const int MaxReviewListed = 2000;

    private static void MapReviewApi(RouteGroupBuilder api)
    {
        // « pret » : brouillons à compter comme prêts (bilan d'un assistant avant « Confirmer l'envoi aux PC »).
        api.MapGet("/publications/review", (string? pret, HttpContext context, WorkspaceStore store) =>
            Results.Ok(BuildReview(store, ReadyList(pret)) with { CurrentUserId = CurrentSession(context)?.AdminId }));
        MapRestorePreviewApi(api);

        api.MapGet("/publications/review/example", (string address, WorkspaceStore store) =>
        {
            long last = store.Info.LastPublishedVersion;
            TryCompileDraft(store, null, out PublicationResult? draft, out _);
            PublishedAssignment? before = last > 0
                ? store.PublishedAssignments(last)?.FirstOrDefault(a => string.Equals(a.Address, address, StringComparison.OrdinalIgnoreCase))
                : null;
            PublishedVariant? beforeVariant = before?.VariantId is { } id ? store.PublishedVariants(last)?.FirstOrDefault(v => v.Id == id) : null;
            PublishedAssignment? after = draft?.Assignments.FirstOrDefault(a => string.Equals(a.Address, address, StringComparison.OrdinalIgnoreCase));
            PublishedVariant? afterVariant = draft?.VariantFor(address);
            // Adresse ni publiée ni prévue (compte hors annuaire) : rien à comparer, réponse vide (pas une erreur).
            Names names = Names.For(store, last);
            return Results.Ok(new ReviewExample(
                address,
                names.Person(after?.PersonId ?? before?.PersonId, address),
                beforeVariant is null ? null : new ReviewExampleSide(names.Template(before!.TemplateId), names.Rule(before.RuleId), beforeVariant.Html) { Complement = string.Equals(beforeVariant.Placement, PublishedVariant.AppendToPersonal, StringComparison.Ordinal) },
                afterVariant is null ? null : new ReviewExampleSide(names.Template(after!.TemplateId), names.Rule(after.RuleId), afterVariant.Html) { Complement = string.Equals(afterVariant.Placement, PublishedVariant.AppendToPersonal, StringComparison.Ordinal) },
                before is not null && after is not null ? PublicationComparer.SameSignature(before, after) : before is null && after is null));
        });
    }

    private static void MapRestorePreviewApi(RouteGroupBuilder api)
    {
        // Retour arrière : ce qui serait réappliqué AVEC L'ANNUAIRE ACTUEL (nouvelles personnes comprises) et ce que
        // deviennent les modifications non publiées. Rien n'est enregistré.
        api.MapGet("/publications/{version:long}/restore/preview", (long version, WorkspaceStore store) =>
        {
            string token = store.ReviewToken();
            long last = store.Info.LastPublishedVersion;
            PublicationResult? result;
            IReadOnlyList<PublicationIssue> issues;
            try
            {
                result = store.CompileRestore(version);
                issues = result.Warnings;
            }
            catch (PublicationRestoreException ex)
            {
                return Results.Conflict(new { ex.Message });
            }
            catch (PublicationException ex)
            {
                result = null;
                issues = ex.Issues;
            }

            Names names = Names.For(store, last);
            names.Add(store.PublishedSourcesOf(version));
            names.Add(new PublishedSources(store.GetTemplates(), store.GetRules(), store.GetDirectory()));
            names.AddVariants(result?.Variants ?? []);
            ReviewAddresses? addresses = result is null ? null : CompareAddresses(store.PublishedAssignments(last) ?? [], result.Assignments, names);

            // Personnes présentes aujourd'hui mais absentes de l'annuaire de la version rétablie.
            PublishedSources old = store.PublishedSourcesOf(version);
            var known = new HashSet<string>(old.Directory.Select(p => p.Id), StringComparer.OrdinalIgnoreCase);
            var newcomers = new List<RestoreNewcomer>();
            int newcomersCount = 0;
            if (result is not null)
            {
                foreach (DirectoryRecord person in store.GetDirectory().Where(p => p.Enabled && !known.Contains(p.Id)).OrderBy(p => p.DisplayName, StringComparer.CurrentCulture))
                {
                    PublishedAssignment? assignment = result.Assignments.FirstOrDefault(a => string.Equals(a.PersonId, person.Id, StringComparison.OrdinalIgnoreCase));
                    newcomersCount++;
                    if (newcomers.Count < MaxReviewListed)
                    {
                        newcomers.Add(new RestoreNewcomer(person.Email, person.DisplayName, person.Id, names.Signature(assignment)));
                    }
                }
            }

            IReadOnlyList<string> parts = store.UnpublishedParts() ?? [];
            var summaries = store.GetPublications();
            var restoredTemplateIds = new HashSet<string>(old.Templates.Keys, StringComparer.Ordinal);
            return Results.Ok(new RestorePreview(
                token, version, summaries.FirstOrDefault(p => p.Version == version)?.PublishedAtUtc, last, last + 1,
                result is not null, issues, addresses, newcomers, newcomersCount,
                [.. parts.Where(p => p is "templates" or "rules")],
                [.. parts.Where(p => p is "directory" or "settings")],
                [.. store.GetTemplates().Values.Where(t => !restoredTemplateIds.Contains(t.Id)).Select(t => string.IsNullOrWhiteSpace(t.Name) ? t.Id : t.Name)]));
        });
    }

    /// <summary>Revue d'impact : compile la configuration enregistrée et la compare à la dernière publication.</summary>
    internal static PublicationReview BuildReview(WorkspaceStore store, IReadOnlyCollection<string>? ready = null)
    {
        // Seuls les brouillons existants comptent ; un identifiant inconnu ou déjà prêt est ignoré.
        var drafts = store.GetDrafts();
        List<string> readyIds = ready is null ? [] : [.. ready.Where(id => drafts.Any(d => d.Id == id)).Distinct(StringComparer.Ordinal)];
        string token = store.ReviewToken(readyIds);
        long last = store.Info.LastPublishedVersion;
        bool ok = TryCompileDraft(store, null, out PublicationResult? draft, out IReadOnlyList<PublicationIssue> issues, readyIds);
        ReviewAddresses? addresses = null;
        if (ok)
        {
            IReadOnlyList<PublishedAssignment> previous = last > 0 ? store.PublishedAssignments(last) ?? [] : [];
            Names names = Names.For(store, last);
            names.AddVariants(draft!.Variants);
            addresses = CompareAddresses(previous, draft.Assignments, names);
        }

        PublicationChanges? changes = last > 0 ? store.GetPendingChanges(readyIds) : null;
        Dictionary<string, ChangeStamp> stamps = store.GetStamps();
        var cited = new HashSet<string>(StringComparer.Ordinal) { "settings" };
        if (changes is not null)
        {
            cited.UnionWith(changes.Rules.Items.Select(i => "rule:" + i.Id));
            cited.UnionWith(changes.Templates.Items.Select(i => "template:" + i.Id));
            cited.UnionWith(changes.Persons.Items.Select(i => "person:" + i.Id));
        }

        cited.UnionWith(readyIds.Select(id => "rule:" + id));
        bool pending = readyIds.Count > 0 || store.HasUnpublishedChanges();
        return new PublicationReview(token, last, store.LastPublishedAtUtc(), last + 1, pending, store.UnpublishedParts(),
            ok, issues, changes, addresses)
        {
            Ready = readyIds,
            Drafts = [.. drafts.Where(d => !readyIds.Contains(d.Id)).Select(d =>
            {
                ChangeStamp? stamp = stamps.GetValueOrDefault("rule:" + d.Id);
                return new ReviewDraft(d.Id, RuleLabel(d), d.Layer == RuleLayer.Addition ? "ajout" : "signature", stamp?.By, stamp?.AtUtc);
            })],
            Stamps = stamps.Where(s => cited.Contains(s.Key)).ToDictionary(s => s.Key, s => s.Value, StringComparer.Ordinal),
        };
    }

    private static List<string>? ReadyList(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(IsSafeId).Take(MaxRules)];

    internal static ReviewAddresses CompareAddresses(IReadOnlyList<PublishedAssignment> previous, IReadOnlyList<PublishedAssignment> current, Names names)
    {
        var before = Index(previous);
        var after = Index(current);
        var changed = new List<ReviewAddress>();
        var gaining = new List<ReviewAddress>();
        var losing = new List<ReviewAddress>();
        int unchanged = 0;
        foreach (string address in before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(a => a, StringComparer.Ordinal))
        {
            before.TryGetValue(address, out PublishedAssignment? old);
            after.TryGetValue(address, out PublishedAssignment? now);
            bool hadSignature = old is not null && Signs(old);
            bool hasSignature = now is not null && Signs(now);
            string name = names.Person(now?.PersonId ?? old?.PersonId, address);
            string? personId = now?.PersonId ?? old?.PersonId;
            if (hadSignature && !hasSignature)
            {
                string detail = now is null
                    ? "Adresse absente de la nouvelle publication (personne désactivée ou retirée de l'annuaire)."
                    : "L'affectation « " + names.Rule(now.RuleId) + " » ne donne aucune signature.";
                losing.Add(new ReviewAddress(address, name, personId, names.Signature(old), now is null ? null : names.Signature(now), "losing", detail));
            }
            else if (!hadSignature && hasSignature)
            {
                gaining.Add(new ReviewAddress(address, name, personId, old is null ? null : names.Signature(old), names.Signature(now), "gaining",
                    "Reçoit la signature « " + names.Template(now!.TemplateId) + " » (affectation « " + names.Rule(now.RuleId) + " »)."));
            }
            else if (hadSignature && hasSignature && !PublicationComparer.SameSignature(old!, now!))
            {
                (string kind, string detail) = Describe(old!, now!, names);
                changed.Add(new ReviewAddress(address, name, personId, names.Signature(old), names.Signature(now), kind, detail));
            }
            else if (hadSignature || hasSignature || (old is not null && now is not null))
            {
                unchanged++;
            }
        }

        int withSignature = after.Values.Count(Signs);
        return new ReviewAddresses(after.Count, withSignature, unchanged, changed.Count, gaining.Count, losing.Count,
            changed.Take(MaxReviewListed).ToList(), gaining.Take(MaxReviewListed).ToList(), losing.Take(MaxReviewListed).ToList(), MaxReviewListed);
    }

    private static bool Signs(PublishedAssignment assignment) =>
        assignment.Action == RuleAction.ApplyTemplate || (assignment.Periods ?? []).Any(p => p.Action == RuleAction.ApplyTemplate)
        || assignment.Internal is { } inside && (inside.Action == RuleAction.ApplyTemplate || (inside.Periods ?? []).Any(p => p.Action == RuleAction.ApplyTemplate));

    private static (string Kind, string Detail) Describe(PublishedAssignment old, PublishedAssignment now, Names names)
    {
        ReviewSignature before = names.Signature(old);
        ReviewSignature after = names.Signature(now);
        if (before.Personal == after.Personal && string.Equals(before.TemplateName, after.TemplateName, StringComparison.Ordinal) || (before.Personal && after.Personal))
        {
            List<string> added = [.. after.Additions.Except(before.Additions, StringComparer.Ordinal)];
            List<string> removed = [.. before.Additions.Except(after.Additions, StringComparer.Ordinal)];
            if (added.Count + removed.Count > 0)
            {
                string under = after.Personal ? "sous sa signature personnelle" : "sous « " + after.TemplateName + " »";
                string text = string.Join(" ", new[]
                {
                    added.Count > 0 ? (added.Count == 1 ? "Bannière « " + added[0] + " » ajoutée " : "Bannières « " + string.Join(" », « ", added) + " » ajoutées ") + under + "." : null,
                    removed.Count > 0 ? (removed.Count == 1 ? "Bannière « " + removed[0] + " » retirée." : "Bannières « " + string.Join(" », « ", removed) + " » retirées.") : null,
                }.Where(t => t is not null));
                return ("addition", text);
            }
        }

        if (!string.Equals(old.TemplateId, now.TemplateId, StringComparison.Ordinal) || old.Action != now.Action)
        {
            return ("template", "Passe de « " + names.Template(old.TemplateId) + " » à « " + names.Template(now.TemplateId) + " » (affectation « " + names.Rule(now.RuleId) + " »).");
        }

        if (!string.Equals(old.VariantId, now.VariantId, StringComparison.Ordinal))
        {
            return ("content", "Signature « " + names.Template(now.TemplateId) + " » mise à jour (contenu du modèle ou informations de la personne).");
        }

        bool samePeriods = (old.Periods ?? []).Count == (now.Periods ?? []).Count
            && (old.Periods ?? []).Zip(now.Periods ?? []).All(p => p.First.From == p.Second.From && p.First.Until == p.Second.Until
                && (p.First.Days ?? []).SequenceEqual(p.Second.Days ?? [])
                && string.Equals(p.First.VariantId, p.Second.VariantId, StringComparison.Ordinal) && p.First.Action == p.Second.Action);
        if (!samePeriods)
        {
            // Bannière programmée : « Bannière « Noël » ajoutée du 01/12/2026 au 31/12/2026 ».
            var banners = new List<string>();
            foreach (PublishedPeriod period in now.Periods ?? [])
            {
                foreach (string banner in names.AdditionsOf(period.VariantId).Except(after.Additions, StringComparer.Ordinal).Where(b => !banners.Any(x => x.Contains("« " + b + " »", StringComparison.Ordinal))))
                {
                    string from = period.From.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
                    string text = period.Until is { } until
                        ? "du " + from + " au " + until.AddDays(-1).ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) + " inclus"
                        : "à partir du " + from;
                    banners.Add("Bannière « " + banner + " » ajoutée " + text + (period.Days is { Count: > 0 } days ? ", " + IsoDaysText(days) : string.Empty) + ".");
                }
            }

            // Signatures certains jours de la semaine : « « Pôle Culture » le lundi et le mardi ».
            List<string> weekly = [.. (now.Periods ?? []).Where(p => p.Days is { Count: > 0 })
                .Select(p => "« " + names.Template(p.TemplateId) + " » " + IsoDaysText(p.Days!))
                .Distinct(StringComparer.Ordinal)];
            if (banners.Count == 0 && weekly.Count > 0)
            {
                return ("schedule", "Signature selon le jour de la semaine : " + string.Join(", ", weekly) + ".");
            }

            return ("schedule", banners.Count > 0 ? string.Join(" ", banners) : "Signature temporaire programmée ou modifiée (campagne, période).");
        }

        // Messages internes (tous les destinataires dans l'organisation) : seule leur signature change.
        if (!PublicationComparer.SameInternalMessages(old, now))
        {
            string was = names.InternalLabel(old);
            string will = names.InternalLabel(now);
            return ("internal", string.Equals(was, will, StringComparison.Ordinal)
                ? "Messages internes : signature « " + will + " » mise à jour (contenu, calendrier ou verrouillage)."
                : "Messages internes : passe de « " + was + " » à « " + will + " ».");
        }

        return ("lock", "Verrouillage modifié (imposée / modifiable).");
    }

    private static Dictionary<string, PublishedAssignment> Index(IEnumerable<PublishedAssignment> list)
    {
        var index = new Dictionary<string, PublishedAssignment>(StringComparer.OrdinalIgnoreCase);
        foreach (PublishedAssignment a in list.Where(a => !string.IsNullOrWhiteSpace(a.Address)))
        {
            index[a.Address.Trim().ToLowerInvariant()] = a;
        }

        return index;
    }

    /// <summary>Noms lisibles : configuration actuelle d'abord, puis sources de la dernière publication (éléments supprimés).</summary>
    internal sealed class Names
    {
        private readonly Dictionary<string, string> persons = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> templates = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> rules = new(StringComparer.Ordinal);
        private readonly Dictionary<string, PublishedVariant> variants = new(StringComparer.Ordinal);

        public static Names For(WorkspaceStore store, long publishedVersion)
        {
            var names = new Names();
            if (publishedVersion > 0)
            {
                names.Add(store.PublishedSourcesOf(publishedVersion));
                names.AddVariants(store.PublishedVariants(publishedVersion) ?? []);
            }

            names.Add(new PublishedSources(store.GetTemplates(), store.GetRules(), store.GetDirectory()));
            return names;
        }

        public void Add(PublishedSources sources)
        {
            foreach (DirectoryRecord person in sources.Directory)
            {
                persons[person.Id] = person.DisplayName;
            }

            foreach (SignatureTemplate template in sources.Templates.Values)
            {
                templates[template.Id] = string.IsNullOrWhiteSpace(template.Name) ? template.Id : template.Name;
            }

            foreach (SignatureRule rule in sources.Rules)
            {
                rules[rule.Id] = string.IsNullOrWhiteSpace(rule.Name) ? rule.Id : rule.Name;
            }
        }

        /// <summary>Variantes connues (publiées et prévues) : bannières empilées et signature personnelle.</summary>
        public void AddVariants(IEnumerable<PublishedVariant> list)
        {
            foreach (PublishedVariant variant in list)
            {
                variants[variant.Id] = variant;
            }
        }

        /// <summary>Noms des bannières empilées dans une variante (vide si aucune ou inconnue).</summary>
        public IReadOnlyList<string> AdditionsOf(string? variantId) =>
            variantId is not null && variants.TryGetValue(variantId, out PublishedVariant? v) ? [.. (v.Additions ?? []).Select(Template)] : [];

        public string Person(string? id, string address) => id is not null && persons.TryGetValue(id, out string? name) ? name : address;

        public string Template(string? id) => id is null ? "aucune" : templates.GetValueOrDefault(id, id);

        public string Rule(string? id) => id is null ? "?" : rules.GetValueOrDefault(id, id);

        public ReviewSignature Signature(PublishedAssignment? a)
        {
            if (a is null)
            {
                return new ReviewSignature(null, null, null, null, true, false);
            }

            PublishedVariant? variant = a.VariantId is { } v ? variants.GetValueOrDefault(v) : null;
            IReadOnlyList<string> additions = variant?.Additions ?? [];
            bool personal = variant is not null && string.Equals(variant.Placement, PublishedVariant.AppendToPersonal, StringComparison.Ordinal)
                && (additions.Count > 0 && string.Equals(variant.TemplateId, additions[0], StringComparison.Ordinal));
            string? baseId = personal ? null : a.TemplateId;
            return new ReviewSignature(baseId, baseId is null ? (personal ? "Signature personnelle" : null) : Template(baseId), a.RuleId, Rule(a.RuleId),
                a.Action == RuleAction.NoSignature, (a.Periods ?? []).Count > 0)
            {
                Additions = [.. additions.Select(Template)],
                Personal = personal,
                InternalName = a.Internal is null ? null : InternalLabel(a),
            };
        }

        /// <summary>Nom de la signature des messages internes d'une adresse (la base si elle n'en a pas de propre).</summary>
        public string InternalLabel(PublishedAssignment a)
        {
            PublishedInternalAssignment inside = PublicationComparer.InternalOf(a);
            if (inside.Action == RuleAction.NoSignature || inside.VariantId is null)
            {
                return "aucune signature";
            }

            PublishedVariant? variant = variants.GetValueOrDefault(inside.VariantId);
            return variant?.Name ?? Template(inside.TemplateId);
        }
    }
}
