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
        }).RequireSameAgent<AgentCheckIn>(c => c.AgentId);

        api.MapGet("/agent/packages/{version:long}", (long version, WorkspaceStore store) =>
            store.BuildPackageArchive(version) is { } archive ? Results.File(archive, "application/zip") : Results.NotFound());

        api.MapPost("/agent/report", async (AgentReport report, WorkspaceStore store) =>
            await store.AgentReportAsync(report).ConfigureAwait(false) ? Results.Ok() : Results.NotFound())
            .RequireSameAgent<AgentReport>(r => r.AgentId);

        api.MapGet("/agents", (WorkspaceStore store) => Results.Ok(new
        {
            LatestVersion = store.Info.LastPublishedVersion,
            Agents = store.GetAgents().OrderByDescending(a => a.LastSeenUtc),
            Mappings = store.GetAccountMappings(),
            Settings = store.GetAgentSettings(),
        }));

        api.MapPut("/agents/settings", async (AgentSettings settings, WorkspaceStore store) =>
        {
            await store.SetAgentSettingsAsync(settings).ConfigureAwait(false);
            return Results.Ok(settings);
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
