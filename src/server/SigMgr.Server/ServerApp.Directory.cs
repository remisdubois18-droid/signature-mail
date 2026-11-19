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

/// <summary>API : Annuaire : liste, fiche de l'essai Outlook, import CSV.</summary>
public static partial class ServerApp
{
    private static void MapDirectoryApi(RouteGroupBuilder api)
    {
        api.MapGet("/directory", (WorkspaceStore store) => Results.Ok(store.GetDirectory().OrderBy(p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase)));

        // « Essayer dans mon Outlook » : fiche de l'utilisateur (adresse lue dans Outlook par l'agent).
        api.MapPost("/directory/person", async (PersonRequest request, WorkspaceStore store) =>
        {
            try
            {
                return Results.Ok(await store.SavePersonAsync(request).ConfigureAwait(false));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { ex.Message });
            }
        });

        api.MapPost("/directory/import", async (HttpRequest request, WorkspaceStore store) =>
        {
            using var buffer = new MemoryStream();
            await request.Body.CopyToAsync(buffer).ConfigureAwait(false);
            ImportResult result = CsvDirectoryImporter.Import(buffer.ToArray());
            if (result.Records.Count == 0)
            {
                return Results.BadRequest(new { imported = 0, result.Errors, result.IgnoredColumns });
            }

            await store.ReplaceDirectoryAsync(result.Records).ConfigureAwait(false);
            return Results.Ok(new { imported = result.Records.Count, result.Errors, result.IgnoredColumns });
        });
    }
}
