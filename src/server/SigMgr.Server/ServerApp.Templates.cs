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

        api.MapGet("/templates/{id}", (string id, WorkspaceStore store) =>
            store.GetTemplates().TryGetValue(id, out SignatureTemplate? template) ? Results.Ok(template) : Results.NotFound());

        api.MapPost("/templates", async (NewTemplateRequest request, WorkspaceStore store) =>
        {
            Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
            SignatureTemplate template = request.CopyFrom is not null && templates.TryGetValue(request.CopyFrom, out SignatureTemplate? source)
                ? Clone(source)
                : new SignatureTemplate { Blocks = { new TextBlock { Text = "{{displayName}}", Bold = true } } };
            template.Id = "t-" + Guid.NewGuid().ToString("N")[..8];
            template.Name = string.IsNullOrWhiteSpace(request.Name) ? "Nouveau modèle" : request.Name.Trim();
            await store.SaveTemplateAsync(template).ConfigureAwait(false);
            return Results.Ok(template);
        });

        api.MapPut("/templates/{id}", async (string id, SignatureTemplate template, WorkspaceStore store) =>
        {
            if (!store.GetTemplates().ContainsKey(id))
            {
                return Results.NotFound();
            }

            template.Id = id;
            await store.SaveTemplateAsync(template).ConfigureAwait(false);
            return Results.Ok(new { Issues = TemplateValidator.Validate(template) });
        });

        api.MapDelete("/templates/{id}", async (string id, WorkspaceStore store) =>
            await store.DeleteTemplateAsync(id).ConfigureAwait(false)
                ? Results.Ok()
                : Results.Conflict(new { Message = "Ce modèle est utilisé par une règle : modifiez d'abord les règles." }));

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
}
