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

/// <summary>API : Modèles, images envoyées depuis le PC, mode expert, aperçu.</summary>
public static partial class ServerApp
{
    /// <summary>
    /// Miniature d'un complément : la place de la signature que la personne écrit dans Outlook est montrée au-dessus du
    /// complément (illustration seulement, jamais publiée ; nom échappé).
    /// </summary>
    private static string WithPersonalPlaceholder(SignatureTemplate template, SignatureProfile sample, string html)
    {
        if (template.Placement != TemplatePlacement.AppendToPersonal)
        {
            return html;
        }

        string name = System.Net.WebUtility.HtmlEncode(sample.Values.TryGetValue("displayName", out string? n) && !string.IsNullOrWhiteSpace(n) ? n : "la personne");
        return "<div style=\"border:1px dashed #9aa4b2;border-radius:6px;padding:6px 8px;margin:0 0 6px;color:#6b7686;font-family:Arial,sans-serif;font-size:12px;background:#f7f8fa\">"
            + "<strong>Signature écrite par " + name + " dans Outlook</strong><br>reprise telle quelle</div>" + html;
    }

    private static void MapTemplatesApi(RouteGroupBuilder api)
    {
        api.MapGet("/templates", (WorkspaceStore store) => Results.Ok(store.GetTemplates().Values
            .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(t => new
            {
                t.Id, t.Name, Blocks = t.Blocks.Count, Errors = TemplateValidator.Validate(t).Count(i => i.Severity == IssueSeverity.Error),
                // Refonte : bannière (ajout sous la signature) ou signature de l'organisation, images retirées, images utilisées.
                t.Placement, t.RemoveImages, t.RemoveAllImages,
                Assets = AssetReference.Find(System.Text.Json.JsonSerializer.Serialize(t.Blocks, WorkspaceStore.Json)).Distinct(StringComparer.Ordinal).ToList(),
            })));

        // Catalogue de l'écran « Signatures et bannières » : utilisation réelle (aujourd'hui et à venir), état d'envoi,
        // règles qui l'utilisent et miniature (personne qui le reçoit, informations par défaut comprises).
        // Addition : HTML de la bannière seule (ajout sous la signature de chacun), pour la montrer sous un exemple de
        // signature personnelle ; RemoveImages : images retirées de la signature personnelle (chantier R1, lecture seule).
        api.MapGet("/templates/overview", (WorkspaceStore store) =>
        {
            TemplateUsageIndex index = TemplateUsageIndex.Build(store);
            return Results.Ok(index.Templates.Values
                .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(t =>
                {
                    IReadOnlyList<RenderIssue> issues = TemplateValidator.Validate(t);
                    int errors = issues.Count(i => i.Severity == IssueSeverity.Error);
                    TemplateUsage usage = index.Usage(t.Id);
                    string? html = errors == 0
                        ? SignatureRenderer.Render(t, index.SampleProfile(t.Id), new RenderOptions { IncludeTextSeparator = false }).Html
                        : null;
                    string? thumbnail = html is null ? null : WithPersonalPlaceholder(t, index.SampleProfile(t.Id), html);
                    return new
                    {
                        t.Id,
                        t.Name,
                        Blocks = TemplateValidator.CountBlocks(t),
                        t.IsExpert,
                        t.Placement,
                        Errors = errors,
                        usage.Rules,
                        usage.Persons,
                        usage.Upcoming,
                        usage.State,
                        usage.PublishedVersion,
                        Thumbnail = thumbnail,
                        Addition = t.Placement == TemplatePlacement.AppendToPersonal ? html : null,
                        t.RemoveImages,
                        t.RemoveAllImages,
                    };
                }));
        });

        // Utilisation d'un modèle pour l'éditeur : qui serait touché par la prochaine publication de ses modifications.
        api.MapGet("/templates/{id}/usage", (string id, WorkspaceStore store) =>
        {
            TemplateUsageIndex index = TemplateUsageIndex.Build(store);
            return index.Templates.ContainsKey(id) ? Results.Ok(index.Usage(id)) : Results.NotFound();
        });

        // Points de départ de « Créer un modèle » : contenu prêt à personnaliser et miniature. Aucun modèle n'est créé
        // (seules les deux images d'exemple sont mises à disposition, toujours sous le même nom).
        api.MapGet("/templates/starters", async (WorkspaceStore store) =>
        {
            (string logo, string banner) = await SampleImagesAsync(store).ConfigureAwait(false);
            TemplateUsageIndex index = TemplateUsageIndex.Build(store);
            SignatureProfile sample = index.SampleProfile(null);
            return Results.Ok(DemoData.Starters.Select(starter =>
            {
                SignatureTemplate template = DemoData.Starter(starter.Id, logo, banner)!;
                template.Name = starter.Name;
                return new
                {
                    starter.Id,
                    starter.Name,
                    starter.Description,
                    Template = template,
                    Thumbnail = WithPersonalPlaceholder(template, sample, SignatureRenderer.Render(template, sample, new RenderOptions { IncludeTextSeparator = false }).Html),
                };
            }));
        });

        api.MapPut("/templates/{id}/name", async (string id, RenameTemplateRequest request, WorkspaceStore store) =>
        {
            if (!TryTemplateName(request.Name, out string name, out string error))
            {
                return Results.BadRequest(new { Message = error });
            }

            string? previous = store.GetTemplates().TryGetValue(id, out SignatureTemplate? before) ? before.Name : null;
            if (!await store.RenameTemplateAsync(id, name).ConfigureAwait(false))
            {
                return Results.NotFound();
            }

            // Une bannière et sa règle d'ajout portent le même nom : renommer l'une renomme l'autre.
            await store.MutateAsync((rules, _) =>
            {
                bool changed = false;
                foreach (SignatureRule rule in rules.Where(r => r.Layer == RuleLayer.Addition && r.TemplateId == id && (string.IsNullOrWhiteSpace(r.Name) || r.Name == previous)))
                {
                    rule.Name = name;
                    changed = true;
                }

                return (0, changed, false);
            }).ConfigureAwait(false);
            return Results.Ok(new { Name = name });
        });

        api.MapGet("/templates/{id}", (string id, WorkspaceStore store) =>
            store.GetTemplates().TryGetValue(id, out SignatureTemplate? template) ? Results.Ok(template) : Results.NotFound());

        // Création : copie d'un modèle (CopyFrom), contenu préparé dans l'éditeur (Template : brouillon enregistré pour la
        // première fois) ou point de départ (Starter). Rien n'est créé avant cet appel.
        api.MapPost("/templates", async (NewTemplateRequest request, WorkspaceStore store) =>
        {
            Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
            if (request.CopyFrom is not null && !templates.ContainsKey(request.CopyFrom))
            {
                return Results.NotFound(new { Message = "Signature à dupliquer introuvable." });
            }

            SignatureTemplate template;
            if (request.CopyFrom is not null)
            {
                template = Clone(templates[request.CopyFrom]);
            }
            else if (request.Template is not null)
            {
                if (TooLarge(request.Template))
                {
                    return Results.BadRequest(new { Message = "Signature trop volumineuse : retirez des éléments ou raccourcissez le HTML." });
                }

                template = request.Template;
            }
            else if (request.Starter is not null)
            {
                (string logo, string banner) = await SampleImagesAsync(store).ConfigureAwait(false);
                if (DemoData.Starter(request.Starter, logo, banner) is not { } starter)
                {
                    return Results.NotFound(new { Message = "Point de départ inconnu." });
                }

                template = starter;
            }
            else
            {
                template = new SignatureTemplate { Blocks = { new TextBlock { Text = "{{displayName}}", Bold = true } } };
            }

            if (!TryTemplateName(string.IsNullOrWhiteSpace(request.Name) ? "Nouvelle signature" : request.Name, out string name, out string error))
            {
                return Results.BadRequest(new { Message = error });
            }

            template.Id = "t-" + Guid.NewGuid().ToString("N")[..8];
            template.Name = UniqueTemplateName(name, templates.Values);
            await store.SaveTemplateAsync(template).ConfigureAwait(false);
            return Results.Ok(template);
        });

        api.MapPut("/templates/{id}", async (string id, SignatureTemplate template, WorkspaceStore store) =>
        {
            if (!store.GetTemplates().ContainsKey(id))
            {
                return Results.NotFound();
            }

            if (!TryTemplateName(template.Name, out string name, out string error))
            {
                return Results.BadRequest(new { Message = error });
            }

            // Limites dures (taille) : un modèle hors limites n'est pas enregistré du tout ;
            // les autres erreurs sont enregistrées (brouillon) et bloquent seulement la publication.
            if (TooLarge(template))
            {
                return Results.BadRequest(new { Message = "Signature trop volumineuse : retirez des éléments ou raccourcissez le HTML." });
            }

            template.Id = id;
            template.Name = name;
            await store.SaveTemplateAsync(template).ConfigureAwait(false);
            return Results.Ok(new { Issues = TemplateValidator.Validate(template) });
        });

        api.MapDelete("/templates/{id}", async (string id, WorkspaceStore store) =>
        {
            if (!store.GetTemplates().ContainsKey(id))
            {
                return Results.NotFound();
            }

            if (await store.DeleteTemplateAsync(id).ConfigureAwait(false))
            {
                return Results.Ok();
            }

            string[] users = store.GetRules().Where(r => string.Equals(r.TemplateId, id, StringComparison.Ordinal))
                .Select(r => "« " + (r.Name.Length > 0 ? r.Name : r.Id) + " »").ToArray();
            return Results.Conflict(new
            {
                Message = (users.Length == 1 ? "Elle est utilisée par les destinataires " : "Elle est utilisée par les destinataires ")
                    + string.Join(", ", users) + " : choisissez une autre signature pour eux (Destinataires et périodes) avant de la supprimer.",
                Rules = users,
            });
        });

        // Images envoyées depuis le PC (PNG, JPG, GIF ; 1 Mo au plus).
        api.MapPost("/assets", async (HttpRequest request, WorkspaceStore store) =>
        {
            if (request.ContentLength > WorkspaceStore.MaxAssetBytes)
            {
                return Results.BadRequest(new { Message = "Image trop volumineuse (1 Mo au plus) : réduisez-la avant de l'envoyer." });
            }

            // Lecture bornée : un envoi plus gros que la limite est refusé sans être chargé en entier.
            using var buffer = new MemoryStream();
            byte[] chunk = new byte[81920];
            int read;
            while ((read = await request.Body.ReadAsync(chunk).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > WorkspaceStore.MaxAssetBytes)
                {
                    return Results.BadRequest(new { Message = "Image trop volumineuse (1 Mo au plus) : réduisez-la avant de l'envoyer." });
                }

                buffer.Write(chunk, 0, read);
            }

            try
            {
                return Results.Ok(await store.SaveAssetAsync(buffer.ToArray()).ConfigureAwait(false));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { ex.Message });
            }
        });

        api.MapGet("/assets/{name}", (string name, WorkspaceStore store) =>
            store.GetAsset(name) is { } content ? Results.File(content, WorkspaceStore.AssetContentType(name)) : Results.NotFound());

        // Mode expert : point de départ = HTML des blocs actuels, champs laissés sous la forme {{champ}}.
        api.MapPost("/templates/expert-start", (SignatureTemplate template) =>
        {
            template.CustomHtml = null;
            template.CustomText = null;
            var placeholders = new SignatureProfile();
            foreach (string field in ProfileFields.All)
            {
                placeholders.Set(field, "{{" + field + "}}");
            }

            try
            {
                RenderedSignature rendered = SignatureRenderer.Render(template, placeholders, new RenderOptions { IncludeTextSeparator = false });
                return Results.Ok(new { rendered.Html, rendered.Text });
            }
            catch (TemplateValidationException)
            {
                return Results.BadRequest(new { Message = "Corrigez d'abord les erreurs des blocs, ou partez d'un HTML vide." });
            }
        });

        // Aperçu d'un modèle (même non enregistré) pour une personne de l'annuaire ou un profil d'essai, avec les
        // informations par défaut de l'organisation (comme à la publication) et les lignes masquées pour cette personne.
        api.MapPost("/preview", (PreviewRequest request, WorkspaceStore store) =>
        {
            if (request.Template is null)
            {
                return Results.BadRequest();
            }

            IReadOnlyList<RenderIssue> issues = TemplateValidator.Validate(request.Template);
            if (issues.Any(i => i.Severity == IssueSeverity.Error))
            {
                return Results.Ok(new { Ok = false, Issues = issues });
            }

            List<DirectoryRecord> directory = store.GetDirectory();
            DirectoryRecord? person;
            string personLabel;
            bool test = !string.IsNullOrWhiteSpace(request.TestProfile);
            if (test)
            {
                person = TestProfiles.Build(request.TestProfile!, directory);
                if (person is null)
                {
                    return Results.BadRequest(new { Message = "Profil d'essai inconnu." });
                }

                personLabel = TestProfiles.Label(request.TestProfile!);
            }
            else
            {
                person = directory.FirstOrDefault(p => p.Id == request.PersonId) ?? directory.FirstOrDefault(p => p.Kind == PersonKind.User && p.Enabled);
                personLabel = person?.DisplayName ?? "personne d'exemple";
            }

            SignatureProfile profile = person is null ? new SignatureProfile() : WorkspaceStore.WithDefaults(person, store.GetSettings()).ToEntry().Profile;
            RenderedSignature rendered = SignatureRenderer.Render(request.Template, profile);
            return Results.Ok(new
            {
                Ok = true,
                rendered.Html,
                rendered.Text,
                Issues = issues,
                rendered.Warnings,
                PersonId = test ? null : person?.Id,
                PersonLabel = personLabel,
                Hidden = HiddenLines.For(request.Template, profile),
            });
        });
    }

    public const int MaxTemplateNameLength = 80;

    /// <summary>Nom de modèle : obligatoire, 80 caractères au plus, sans caractère de contrôle.</summary>
    private static bool TryTemplateName(string? raw, out string name, out string error)
    {
        name = (raw ?? string.Empty).Trim();
        error = string.Empty;
        if (name.Length == 0)
        {
            error = "Donnez un nom à la signature.";
        }
        else if (name.Length > MaxTemplateNameLength)
        {
            error = $"Nom trop long ({MaxTemplateNameLength} caractères au plus).";
        }
        else if (name.Any(char.IsControl))
        {
            error = "Le nom contient des caractères non autorisés.";
        }

        return error.Length == 0;
    }

    /// <summary>« Copie de X », puis « Copie de X (2) »… si le nom est déjà pris.</summary>
    private static string UniqueTemplateName(string name, IEnumerable<SignatureTemplate> existing)
    {
        var taken = existing.Select(t => t.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        if (!taken.Contains(name))
        {
            return name;
        }

        for (int i = 2; ; i++)
        {
            string suffix = " (" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
            string candidate = (name.Length + suffix.Length > MaxTemplateNameLength ? name[..(MaxTemplateNameLength - suffix.Length)] : name) + suffix;
            if (!taken.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    public sealed record RenameTemplateRequest(string? Name);

    /// <summary>Limites dures de taille : un modèle au-delà n'est pas enregistré du tout.</summary>
    private static bool TooLarge(SignatureTemplate template) =>
        TemplateValidator.CountBlocks(template) > TemplateValidator.MaxBlocks * 2 || (template.CustomHtml?.Length ?? 0) > ExpertHtml.MaxLength * 2
        || (template.CustomText?.Length ?? 0) > ExpertHtml.MaxLength;

    /// <summary>Images d'exemple des points de départ (logo, bannière) : enregistrées une fois, toujours sous le même nom.</summary>
    private static async Task<(string Logo, string Banner)> SampleImagesAsync(WorkspaceStore store)
    {
        StoredAsset logo = await store.SaveAssetAsync(DemoData.SampleLogo()).ConfigureAwait(false);
        StoredAsset banner = await store.SaveAssetAsync(DemoData.SampleBanner()).ConfigureAwait(false);
        return (logo.Source, banner.Source);
    }
}

/// <summary>Affectation qui utilise un modèle, telle que l'affiche le catalogue (« Groupe X… du 1er au 15 mars »).</summary>
public sealed record TemplateRuleUsage(
    string Id, string Name, bool Enabled, int Priority, string TargetKind, string? TargetValue, string Target,
    bool IsTemporary, DateOnly? ValidFrom, DateOnly? ValidUntil, int Persons);

/// <summary>Nombre de bénéficiaires à partir d'une date (changement prévu par une affectation temporaire).</summary>
public sealed record TemplateUpcoming(DateOnly Date, int Persons);

/// <summary>
/// Utilisation réelle d'un modèle : bénéficiaires aujourd'hui (personnes actives), changements à venir (affectations
/// temporaires), affectations qui le citent (avec leurs bénéficiaires aujourd'hui) et état par rapport à la dernière
/// publication : « published » (identique), « modified » (modifié depuis), « new » (jamais publié) ; null si inconnu.
/// SamplePersonId : une personne qui le reçoit (aperçu par défaut de l'éditeur), null si personne.
/// </summary>
public sealed record TemplateUsage(
    string Id, DateOnly Today, int Persons, IReadOnlyList<TemplateUpcoming> Upcoming, IReadOnlyList<TemplateRuleUsage> Rules,
    string? State, long PublishedVersion, string? SamplePersonId);

/// <summary>Utilisation de tous les modèles calculée en une passe (annuaire de plusieurs milliers de personnes).</summary>
internal sealed class TemplateUsageIndex
{
    private const int MaxChangeDates = 12;
    private const int MaxUpcoming = 3;

    private readonly List<(DateOnly Date, Dictionary<string, int> Counts)> upcoming = [];
    private readonly Dictionary<string, int> today = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> perRule = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SignatureProfile> samples = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> sampleIds = new(StringComparer.Ordinal);
    private Dictionary<string, SignatureTemplate>? published;
    private SignatureProfile firstUser = new();
    private List<SignatureRule> rules = [];
    private Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
    private DateOnly day;
    private long publishedVersion;

    public Dictionary<string, SignatureTemplate> Templates { get; private set; } = new(StringComparer.Ordinal);

    public static TemplateUsageIndex Build(WorkspaceStore store)
    {
        long last = store.Info.LastPublishedVersion;
        Dictionary<string, SignatureTemplate>? published = last > 0 ? store.PublishedSourcesOf(last).Templates : null;
        PublicationInput input = store.BuildInput(last + 1);
        var index = new TemplateUsageIndex
        {
            publishedVersion = last,
            published = published is { Count: 0 } ? null : published,
            Templates = new Dictionary<string, SignatureTemplate>(input.Templates, StringComparer.Ordinal),
            rules = [.. input.Rules],
            day = input.Today ?? DateOnly.FromDateTime(DateTime.Today),
        };
        var people = input.Directory.Where(e => e.Person.Enabled).ToList();
        index.firstUser = people.FirstOrDefault(e => e.Person.Kind == PersonKind.User)?.Profile ?? new SignatureProfile();
        index.names = store.GetDirectory().GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().DisplayName, StringComparer.OrdinalIgnoreCase);
        foreach (DirectoryEntry entry in people)
        {
            RuleDecision? decision = RulesEngine.Evaluate(index.rules, entry.Person, index.day);
            if (decision is { Action: RuleAction.ApplyTemplate, TemplateId: { } id })
            {
                index.today[id] = index.today.GetValueOrDefault(id) + 1;
                index.perRule[decision.RuleId] = index.perRule.GetValueOrDefault(decision.RuleId) + 1;
                index.samples.TryAdd(id, entry.Profile);
                index.sampleIds.TryAdd(id, entry.Person.Id);
            }

            // Bannières ajoutées sous la signature : comptées pour leur modèle et leur règle d'ajout.
            foreach (RuleAddition addition in decision?.Additions ?? [])
            {
                index.today[addition.TemplateId] = index.today.GetValueOrDefault(addition.TemplateId) + 1;
                index.perRule[addition.RuleId] = index.perRule.GetValueOrDefault(addition.RuleId) + 1;
                index.samples.TryAdd(addition.TemplateId, entry.Profile);
                index.sampleIds.TryAdd(addition.TemplateId, entry.Person.Id);
            }
        }

        foreach (DateOnly date in RulesEngine.ChangeDates(index.rules, index.day).Where(d => d <= index.day.AddDays(366)).Take(MaxChangeDates))
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (DirectoryEntry entry in people)
            {
                RuleDecision? later = RulesEngine.Evaluate(index.rules, entry.Person, date);
                IEnumerable<string> used = later is null ? []
                    : (later is { Action: RuleAction.ApplyTemplate, TemplateId: { } baseId } ? new[] { baseId } : []).Concat(later.Additions.Select(a => a.TemplateId));
                foreach (string id in used)
                {
                    counts[id] = counts.GetValueOrDefault(id) + 1;
                    index.samples.TryAdd(id, entry.Profile);
                    index.sampleIds.TryAdd(id, entry.Person.Id);
                }
            }

            index.upcoming.Add((date, counts));
        }

        return index;
    }

    /// <summary>Profil de la miniature : une personne qui reçoit le modèle (aujourd'hui ou plus tard), sinon la première de l'annuaire.</summary>
    public SignatureProfile SampleProfile(string? templateId) =>
        templateId is not null && samples.TryGetValue(templateId, out SignatureProfile? profile) ? profile : firstUser;

    public TemplateUsage Usage(string templateId)
    {
        int now = today.GetValueOrDefault(templateId);
        var next = new List<TemplateUpcoming>();
        int previous = now;
        foreach ((DateOnly date, Dictionary<string, int> counts) in upcoming)
        {
            int count = counts.GetValueOrDefault(templateId);
            if (count != previous)
            {
                next.Add(new TemplateUpcoming(date, count));
                previous = count;
            }

            if (next.Count == MaxUpcoming)
            {
                break;
            }
        }

        var used = rules.Where(r => string.Equals(r.TemplateId, templateId, StringComparison.Ordinal) && r.Action == RuleAction.ApplyTemplate)
            .OrderBy(r => r.Priority)
            .Select(r => new TemplateRuleUsage(
                r.Id, r.Name.Length > 0 ? r.Name : r.Id, r.Enabled, r.Priority, r.Target.Kind.ToString(), r.Target.Value, TargetText(r.Target),
                r.IsTemporary, r.ValidFrom, r.ValidUntil, perRule.GetValueOrDefault(r.Id)))
            .ToList();
        return new TemplateUsage(templateId, day, now, next, used, State(templateId), publishedVersion, sampleIds.GetValueOrDefault(templateId));
    }

    private string TargetText(RuleTarget target) => target.Kind switch
    {
        TargetKind.All => "Tous les utilisateurs",
        TargetKind.Group => "Groupe « " + target.Value + " »",
        _ => target.Value is not null && names.TryGetValue(target.Value, out string? name) ? name : target.Value ?? "?",
    };

    private string? State(string templateId)
    {
        if (publishedVersion == 0)
        {
            return "new";
        }

        if (published is null)
        {
            return null;
        }

        if (!published.TryGetValue(templateId, out SignatureTemplate? old))
        {
            return "new";
        }

        return string.Equals(
            System.Text.Json.JsonSerializer.Serialize(old, WorkspaceStore.Json),
            System.Text.Json.JsonSerializer.Serialize(Templates[templateId], WorkspaceStore.Json),
            StringComparison.Ordinal) ? "published" : "modified";
    }
}

/// <summary>Profils d'essai de l'aperçu : cas limites qu'un modèle doit supporter.</summary>
internal static class TestProfiles
{
    public const string LongName = "nom-long";
    public const string NoPhone = "sans-telephone";
    public const string SharedMailbox = "boite-partagee";

    public static string Label(string id) => id switch
    {
        LongName => "profil d'essai « nom long »",
        NoPhone => "profil d'essai « téléphone absent »",
        SharedMailbox => "profil d'essai « boîte partagée »",
        _ => id,
    };

    /// <summary>Fiche fictive (jamais enregistrée), qui reprend la société et l'adresse de la première personne de l'annuaire.</summary>
    public static DirectoryRecord? Build(string id, IReadOnlyList<DirectoryRecord> directory)
    {
        DirectoryRecord? model = directory.FirstOrDefault(p => p.Kind == PersonKind.User && p.Enabled);
        var record = new DirectoryRecord { Id = "essai:" + id, Email = "prenom.nom@exemple.fr", Kind = PersonKind.User };
        foreach (string field in new[] { ProfileFields.Company, ProfileFields.Street, ProfileFields.PostalCode, ProfileFields.City, ProfileFields.Country, ProfileFields.Website, ProfileFields.Office })
        {
            if (model is not null && model.Fields.TryGetValue(field, out string? value) && value.Length > 0)
            {
                record.Fields[field] = value;
            }
        }

        switch (id)
        {
            case LongName:
                record.Email = "marie-christine.de-la-rochefoucauld-montmorency@exemple.fr";
                record.Fields[ProfileFields.DisplayName] = "Marie-Christine de La Rochefoucauld-Montmorency";
                record.Fields[ProfileFields.GivenName] = "Marie-Christine";
                record.Fields[ProfileFields.Surname] = "de La Rochefoucauld-Montmorency";
                record.Fields[ProfileFields.JobTitle] = "Responsable du développement des partenariats institutionnels et des relations internationales";
                record.Fields[ProfileFields.Department] = "Direction de la communication, des partenariats et du mécénat";
                record.Fields[ProfileFields.Telephone] = "+33 1 23 45 67 89";
                record.Fields[ProfileFields.Mobile] = "+33 6 12 34 56 78";
                return record;
            case NoPhone:
                record.Email = "jean.martin@exemple.fr";
                record.Fields[ProfileFields.DisplayName] = "Jean Martin";
                record.Fields[ProfileFields.GivenName] = "Jean";
                record.Fields[ProfileFields.Surname] = "Martin";
                record.Fields[ProfileFields.JobTitle] = "Chargé de mission";
                record.Fields[ProfileFields.Department] = "Administration";
                return record;
            case SharedMailbox:
                record.Kind = PersonKind.SharedMailbox;
                record.Email = "accueil@exemple.fr";
                record.Fields[ProfileFields.DisplayName] = "Accueil";
                record.Fields[ProfileFields.Department] = "Accueil du public";
                record.Fields[ProfileFields.Telephone] = "+33 1 23 45 67 00";
                return record;
            default:
                return null;
        }
    }
}

/// <summary>Ligne absente de la signature d'une personne, et pourquoi (« Ligne masquée car le mobile est vide. »).</summary>
public sealed record HiddenLine(string Location, string Reason);

/// <summary>
/// Lignes absentes du rendu pour un profil : bloc dont la condition d'affichage n'est pas remplie, ou texte / ligne
/// d'information dont toutes les informations sont vides (même logique que le moteur de rendu).
/// </summary>
internal static class HiddenLines
{
    private static readonly Dictionary<string, string> FieldNames = new(StringComparer.OrdinalIgnoreCase)
    {
        [ProfileFields.DisplayName] = "le nom affiché", [ProfileFields.GivenName] = "le prénom", [ProfileFields.Surname] = "le nom",
        [ProfileFields.JobTitle] = "la fonction", [ProfileFields.Department] = "le service", [ProfileFields.Company] = "la société",
        [ProfileFields.Email] = "l'adresse e-mail", [ProfileFields.Telephone] = "le téléphone", [ProfileFields.InternalPhone] = "le téléphone interne", [ProfileFields.Mobile] = "le mobile",
        [ProfileFields.Office] = "le bureau", [ProfileFields.Street] = "l'adresse", [ProfileFields.PostalCode] = "le code postal",
        [ProfileFields.City] = "la ville", [ProfileFields.Country] = "le pays", [ProfileFields.Website] = "le site web",
    };

    public static IReadOnlyList<HiddenLine> For(SignatureTemplate template, SignatureProfile profile)
    {
        var hidden = new List<HiddenLine>();
        if (!template.IsExpert)
        {
            Walk(template.Blocks, profile, string.Empty, hidden);
        }

        return hidden;
    }

    private static void Walk(System.Collections.ObjectModel.Collection<TemplateBlock> blocks, SignatureProfile profile, string prefix, List<HiddenLine> hidden)
    {
        for (int i = 0; i < blocks.Count; i++)
        {
            TemplateBlock block = blocks[i];
            string location = prefix + "Bloc " + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (block.Conditions.FirstOrDefault(c => !Holds(c, profile)) is { } failed)
            {
                hidden.Add(new HiddenLine(location, "Bloc masqué : la condition « " + Name(failed.Field) + " " + Operator(failed) + " » n'est pas remplie."));
                continue;
            }

            string? text = block switch
            {
                TextBlock t => t.Text,
                FieldBlock f => f.Value,
                _ => null,
            };
            if (text is not null && TokenText.Interpolate(text, profile).AllTokensEmpty)
            {
                string[] fields = [.. TokenText.ReferencedFields(text).Distinct(StringComparer.OrdinalIgnoreCase).Select(Name)];
                hidden.Add(new HiddenLine(location, "Ligne masquée car " + Join(fields) + (fields.Length > 1 ? " sont vides." : " est vide.")));
            }

            if (block is ColumnsBlock columns)
            {
                for (int c = 0; c < columns.Columns.Count; c++)
                {
                    Walk(columns.Columns[c].Blocks, profile, location + " › colonne " + (c + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + " › ", hidden);
                }
            }
        }
    }

    private static bool Holds(BlockCondition condition, SignatureProfile profile)
    {
        string value = profile.Get(condition.Field);
        return condition.Operator switch
        {
            ConditionOperator.NotEmpty => value.Length > 0,
            ConditionOperator.Empty => value.Length == 0,
            ConditionOperator.EqualsValue => string.Equals(value, (condition.Value ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase),
            ConditionOperator.NotEqualsValue => !string.Equals(value, (condition.Value ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    private static string Operator(BlockCondition condition) => condition.Operator switch
    {
        ConditionOperator.NotEmpty => "est rempli",
        ConditionOperator.Empty => "est vide",
        ConditionOperator.EqualsValue => "vaut « " + condition.Value + " »",
        _ => "ne vaut pas « " + condition.Value + " »",
    };

    private static string Name(string field) => FieldNames.TryGetValue(field, out string? name) ? name : "le champ « " + field + " »";

    private static string Join(string[] parts) =>
        parts.Length <= 1 ? string.Join(string.Empty, parts) : string.Join(", ", parts[..^1]) + " et " + parts[^1];
}
