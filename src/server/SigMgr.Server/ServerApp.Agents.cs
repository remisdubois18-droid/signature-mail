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

/// <summary>API : Agents de poste (Outlook classique) et écran « Postes ».</summary>
public static partial class ServerApp
{
    private static void MapAgentsApi(RouteGroupBuilder api)
    {
        // Agents de poste (Outlook classique, CR-001) : premier contact, présentation, paquet signé, compte rendu.
        api.MapGet("/agent/bootstrap", (WorkspaceStore store) => Results.Ok(store.AgentBootstrap()));

        api.MapPost("/agent/checkin", async (AgentCheckIn checkIn, WorkspaceStore store) =>
        {
            try
            {
                return Results.Ok(await store.AgentCheckInAsync(checkIn).ConfigureAwait(false));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { ex.Message });
            }
        });

        api.MapGet("/agent/packages/{version:long}", (long version, WorkspaceStore store) =>
            store.BuildPackageArchive(version) is { } archive ? Results.File(archive, "application/zip") : Results.NotFound());

        api.MapPost("/agent/report", async (AgentReport report, WorkspaceStore store) =>
            await store.AgentReportAsync(report).ConfigureAwait(false) ? Results.Ok() : Results.NotFound());

        // Écran « Postes » : liste du parc (sans historique), alertes calculées, réglages.
        api.MapGet("/agents", (WorkspaceStore store) =>
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            List<AgentRecord> agents = store.GetAgentViews(now);
            return Results.Ok(new
            {
                LatestVersion = store.Info.LastPublishedVersion,
                LatestPublishedAtUtc = store.LatestPublicationUtc(),
                ServerTimeUtc = now,
                Agents = agents.OrderByDescending(a => a.LastSeenUtc),
                Mappings = store.GetAccountMappings(),
                Settings = store.GetAgentSettings(),
                Summary = new
                {
                    Total = agents.Count,
                    Ok = agents.Count(a => a.Health == "ok"),
                    WithAlerts = agents.Count(a => a.Health != "ok"),
                    Errors = agents.Count(a => a.Health == AgentAlertKind.SeverityError),
                    Strict = agents.Count(a => a.StrictExpected == true),
                    SendCheckActive = agents.Count(a => a.SendCheck?.State == AgentSendCheckState.Active),
                    ByKind = agents.SelectMany(a => a.Alerts ?? []).GroupBy(a => a.Kind).ToDictionary(g => g.Key, g => g.Count()),
                },
            });
        });

        // Fiche d'un poste : avec ses derniers comptes rendus.
        api.MapGet("/agents/{id}", (string id, WorkspaceStore store) =>
            WorkspaceStore.IsAgentId(id) && store.GetAgentView(id, DateTimeOffset.UtcNow) is { } agent ? Results.Ok(agent) : Results.NotFound());

        // Retirer un poste de la liste (PC remplacé, agent désinstallé) ; il revient s'il contacte de nouveau la console.
        api.MapDelete("/agents/{id}", async (string id, WorkspaceStore store) =>
            WorkspaceStore.IsAgentId(id) && await store.RemoveAgentAsync(id).ConfigureAwait(false) ? Results.Ok() : Results.NotFound());

        // Réglages : seuls les champs fournis changent (mode strict par défaut, par groupe, délai d'alerte).
        api.MapPut("/agents/settings", async (AgentSettingsRequest settings, WorkspaceStore store) =>
        {
            try
            {
                return Results.Ok(await store.UpdateAgentSettingsAsync(settings).ConfigureAwait(false));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { ex.Message });
            }
        });

        api.MapPut("/agents/mappings", async (AccountMappingRequest request, WorkspaceStore store) =>
        {
            try
            {
                await store.SetAccountMappingAsync(request.Account ?? string.Empty, request.Address).ConfigureAwait(false);
                return Results.Ok();
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { ex.Message });
            }
        });
    }
}
