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

/// <summary>API : Publication signée, historique, kit passerelle.</summary>
public static partial class ServerApp
{
    /// <param name="Ready">Brouillons que cet envoi marque prêts (« Confirmer l'envoi aux PC » d'un assistant).</param>
    public sealed record PublishRequest(string? ReviewToken, List<string>? Ready = null);

    private static void MapPublicationsApi(RouteGroupBuilder api)
    {
        // Corps facultatif { reviewToken } : jeton de la revue d'impact vérifiée ; refus (409) si la configuration a changé depuis.
        api.MapPost("/publish", async (PublishRequest? request, WorkspaceStore store) =>
        {
            try
            {
                List<string>? ready = request?.Ready is { Count: > 0 } r ? [.. r.Where(id => !string.IsNullOrWhiteSpace(id)).Take(MaxRules)] : null;
                return Results.Ok(await store.PublishAsync(string.IsNullOrWhiteSpace(request?.ReviewToken) ? null : request.ReviewToken, ready).ConfigureAwait(false));
            }
            catch (PublicationOutdatedException ex)
            {
                return Results.Conflict(new { ex.Message, Outdated = true });
            }
            catch (PublicationException ex)
            {
                return Results.BadRequest(new { ex.Message, ex.Issues });
            }
        });

        // Historique détaillé : mêmes champs que le résumé, plus l'origine (retour arrière) et ce qui a changé.
        api.MapGet("/publications", (WorkspaceStore store) => Results.Ok(store.GetPublicationHistory()));

        // Modifications enregistrées mais pas encore publiées, et adresses dont la signature changera.
        api.MapGet("/publications/pending", (WorkspaceStore store) =>
        {
            long last = store.Info.LastPublishedVersion;
            PublicationChanges? changes = store.GetPendingChanges();
            AssignmentDiff? addresses = null;
            bool ok = TryCompileDraft(store, null, out PublicationResult? draft, out IReadOnlyList<PublicationIssue> issues);
            if (ok && last > 0 && store.PublishedAssignments(last) is { } published)
            {
                addresses = PublicationComparer.Compare(published, draft!.Assignments, WorkspaceStore.MaxListedChanges);
            }

            return Results.Ok(new
            {
                LastPublishedVersion = last,
                HasUnpublishedChanges = store.HasUnpublishedChanges(),
                Changes = changes,
                Addresses = addresses,
                CanPublish = ok,
                Issues = issues,
            });
        });

        // Retour arrière : republie les modèles et règles d'une ancienne version comme NOUVELLE version.
        api.MapPost("/publications/{version:long}/restore", async (long version, PublishRequest? request, WorkspaceStore store) =>
        {
            try
            {
                return Results.Ok(await store.RestorePublicationAsync(version, string.IsNullOrWhiteSpace(request?.ReviewToken) ? null : request.ReviewToken).ConfigureAwait(false));
            }
            catch (PublicationOutdatedException ex)
            {
                return Results.Conflict(new { ex.Message, Outdated = true });
            }
            catch (PublicationRestoreException ex)
            {
                return Results.Conflict(new { ex.Message });
            }
            catch (PublicationException ex)
            {
                return Results.BadRequest(new { ex.Message, ex.Issues });
            }
        });

        api.MapGet("/publications/{version:long}/kit", (long version, WorkspaceStore store) =>
            store.BuildGatewayKit(version) is { } kit
                ? Results.File(kit, "application/zip", "sigmgr-kit-passerelle-v" + version.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".zip")
                : Results.NotFound());
    }
}
