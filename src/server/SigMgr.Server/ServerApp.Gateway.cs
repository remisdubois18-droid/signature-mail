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

/// <summary>API : « Tester la passerelle » (simulation locale).</summary>
public static partial class ServerApp
{
    private static void MapGatewayApi(RouteGroupBuilder api)
    {
        // « Tester la passerelle » : moteur réel de la passerelle sur la configuration actuelle (non publiée).
        api.MapPost("/gateway/simulate", (SimulationRequest request, WorkspaceStore store) =>
        {
            DateOnly? on = ParseDate(request.Date);
            if (!TryCompileDraft(store, on, out PublicationResult? result, out IReadOnlyList<PublicationIssue> issues))
            {
                return Results.Ok(new { Ok = false, Issues = issues });
            }

            try
            {
                SimulationResult simulation = GatewaySimulator.Run(result!, store.GetDirectory(), store.GetRules(), store.GetTemplates(), request);
                return Results.Ok(new { Ok = true, Simulation = simulation });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { ex.Message });
            }
        });
    }
}
