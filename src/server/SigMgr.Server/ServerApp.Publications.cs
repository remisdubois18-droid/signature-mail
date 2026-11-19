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
    private static void MapPublicationsApi(RouteGroupBuilder api)
    {
        api.MapPost("/publish", async (WorkspaceStore store) =>
        {
            try
            {
                return Results.Ok(await store.PublishAsync().ConfigureAwait(false));
            }
            catch (PublicationException ex)
            {
                return Results.BadRequest(new { ex.Message, ex.Issues });
            }
        });

        api.MapGet("/publications", (WorkspaceStore store) => Results.Ok(store.GetPublications()));

        api.MapGet("/publications/{version:long}/kit", (long version, WorkspaceStore store) =>
            store.BuildGatewayKit(version) is { } kit
                ? Results.File(kit, "application/zip", "sigmgr-kit-passerelle-v" + version.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".zip")
                : Results.NotFound());
    }
}
