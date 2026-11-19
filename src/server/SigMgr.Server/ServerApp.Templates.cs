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
    private static void MapTemplatesApi(RouteGroupBuilder api)
    {
        api.MapGet("/templates", (WorkspaceStore store) => Results.Ok(store.GetTemplates().Values
            .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(t => new { t.Id, t.Name, Blocks = t.Blocks.Count, Errors = TemplateValidator.Validate(t).Count(i => i.Severity == IssueSeverity.Error) })));

        // Liste détaillée de l'écran « Modèles » : usage (règles, personnes concernées aujourd'hui) et miniature.
        api.MapGet("/templates/overview", (WorkspaceStore store) =>
        {
            Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
            List<SignatureRule> rules = store.GetRules();
            List<DirectoryRecord> directory = store.GetDirectory();
            var people = directory.Where(p => p.Enabled && !string.IsNullOrWhiteSpace(p.Email)).Select(p => (Record: p, Entry: p.ToEntry())).ToList();
            var decisions = people.Select(p => (p.Record, p.Entry, Decision: RulesEngine.Evaluate(rules, p.Entry.Person))).ToList();

            return Results.Ok(templates.Values
                .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(t =>
                {
                    var users = decisions
                        .Where(d => d.Decision is { Action: RuleAction.ApplyTemplate } decision && string.Equals(decision.TemplateId, t.Id, StringComparison.Ordinal))
                        .ToList();
                    IReadOnlyList<RenderIssue> issues = TemplateValidator.Validate(t);
                    int errors = issues.Count(i => i.Severity == IssueSeverity.Error);
                    string? thumbnail = null;
                    if (errors == 0)
                    {
                        // Personne d'exemple : une personne qui reçoit ce modèle, sinon la première de l'annuaire.
                        SignatureProfile sample = users.Count > 0 ? users[0].Entry.Profile
                            : people.FirstOrDefault(p => p.Record.Kind == PersonKind.User).Entry?.Profile ?? new SignatureProfile();
                        thumbnail = SignatureRenderer.Render(t, sample, new RenderOptions { IncludeTextSeparator = false }).Html;
                    }

                    return new
                    {
                        t.Id,
                        t.Name,
                        Blocks = TemplateValidator.CountBlocks(t),
                        t.IsExpert,
                        Errors = errors,
                        Rules = rules.Where(r => string.Equals(r.TemplateId, t.Id, StringComparison.Ordinal))
                            .OrderBy(r => r.Priority)
                            .Select(r => new { r.Id, Name = r.Name.Length > 0 ? r.Name : r.Id, r.Enabled, r.IsTemporary }),
                        Persons = users.Count,
                        Thumbnail = thumbnail,
                    };
                }));
        });

        api.MapPut("/templates/{id}/name", async (string id, RenameTemplateRequest request, WorkspaceStore store) =>
        {
            if (!TryTemplateName(request.Name, out string name, out string error))
            {
                return Results.BadRequest(new { Message = error });
            }

            return await store.RenameTemplateAsync(id, name).ConfigureAwait(false) ? Results.Ok(new { Name = name }) : Results.NotFound();
        });

        api.MapGet("/templates/{id}", (string id, WorkspaceStore store) =>
            store.GetTemplates().TryGetValue(id, out SignatureTemplate? template) ? Results.Ok(template) : Results.NotFound());

        api.MapPost("/templates", async (NewTemplateRequest request, WorkspaceStore store) =>
        {
            Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
            SignatureTemplate template = request.CopyFrom is not null && templates.TryGetValue(request.CopyFrom, out SignatureTemplate? source)
                ? Clone(source)
                : new SignatureTemplate { Blocks = { new TextBlock { Text = "{{displayName}}", Bold = true } } };
            if (request.CopyFrom is not null && !templates.ContainsKey(request.CopyFrom))
            {
                return Results.NotFound(new { Message = "Modèle à dupliquer introuvable." });
            }

            if (!TryTemplateName(string.IsNullOrWhiteSpace(request.Name) ? "Nouveau modèle" : request.Name, out string name, out string error))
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
            if (TemplateValidator.CountBlocks(template) > TemplateValidator.MaxBlocks * 2 || (template.CustomHtml?.Length ?? 0) > ExpertHtml.MaxLength * 2
                || (template.CustomText?.Length ?? 0) > ExpertHtml.MaxLength)
            {
                return Results.BadRequest(new { Message = "Modèle trop volumineux : retirez des blocs ou raccourcissez le HTML." });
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
                Message = (users.Length == 1 ? "Ce modèle est utilisé par la règle " : "Ce modèle est utilisé par les règles ")
                    + string.Join(", ", users) + " : choisissez un autre modèle dans ces règles avant de le supprimer.",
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
            DirectoryRecord? person = directory.FirstOrDefault(p => p.Id == request.PersonId) ?? directory.FirstOrDefault(p => p.Kind == PersonKind.User);
            SignatureProfile profile = person?.ToEntry().Profile ?? new SignatureProfile();
            RenderedSignature rendered = SignatureRenderer.Render(request.Template, profile);
            return Results.Ok(new { Ok = true, rendered.Html, rendered.Text, Issues = issues, rendered.Warnings, PersonId = person?.Id });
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
            error = "Donnez un nom au modèle.";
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
}
