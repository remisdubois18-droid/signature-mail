using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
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

        api.MapPost("/agent/checkin", async (AgentCheckIn checkIn, ConsoleModeInfo mode, WorkspaceStore store) =>
        {
            try
            {
                // Console partagée : empreinte du périmètre du poste ; si elle change (compte ajouté, fiche modifiée), le
                // poste reprend le paquet de la même publication.
                return Results.Ok(await store.AgentCheckInAsync(checkIn, withScope: mode.IsServer).ConfigureAwait(false));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { ex.Message });
            }
        }).RequireSameAgent<AgentCheckIn>(c => c.AgentId);

        // Console partagée : chaque poste ne reçoit que le paquet de ses comptes (et des boîtes partagées), signé pour lui.
        // Mode poste (console sur ce PC) : la publication complète, comme avant.
        api.MapGet("/agent/packages/{version:long}", async (long version, HttpContext context, ConsoleModeInfo mode, WorkspaceStore store) =>
        {
            if (!mode.IsServer)
            {
                return store.BuildPackageArchive(version) is { } full ? Results.File(full, "application/zip") : Results.NotFound();
            }

            if (context.Items[NetworkSecurity.AgentItem] is not string agentId)
            {
                return Results.Unauthorized();
            }

            return await store.BuildAgentPackageArchiveAsync(version, agentId).ConfigureAwait(false) is { } archive ? Results.File(archive, "application/zip") : Results.NotFound();
        });

        // Comptes vérifiés : le poste prouve la session Windows ouverte (Kerberos). Le poste est identifié par son secret
        // (en-tête X-SigMgr-Agent-Auth, l'en-tête Authorization portant l'échange Negotiate).
        api.MapPost(IdentityPath["/api".Length..], async (HttpContext context, ConsoleModeInfo mode, WorkspaceStore store) =>
        {
            if (!mode.IsServer)
            {
                return Results.NotFound();
            }

            if (context.Items[NetworkSecurity.AgentItem] is not string agentId)
            {
                return Results.Unauthorized();
            }

            AuthenticateResult windows = await context.AuthenticateAsync(WindowsScheme).ConfigureAwait(false);
            if (!windows.Succeeded || windows.Principal?.Identity is not { IsAuthenticated: true, Name: { Length: > 0 } name } identity)
            {
                return Results.Challenge(authenticationSchemes: [WindowsScheme]);
            }

            // NTLM (console appelée par son adresse IP, PC hors du domaine) : une authentification relayable, refusée.
            if (string.Equals(identity.AuthenticationType, "NTLM", StringComparison.OrdinalIgnoreCase))
            {
                return Results.Json(new AgentIdentityResponse(false, null,
                    "Authentification Windows NTLM refusée : le PC doit joindre la console par son nom DNS (Kerberos)."), statusCode: StatusCodes.Status403Forbidden);
            }

            string? sid = windows.Principal.FindFirst(ClaimTypes.PrimarySid)?.Value;
            AgentIdentityOutcome outcome = await store.RecordAgentWindowsUserAsync(agentId, name, sid).ConfigureAwait(false);
            if (!outcome.Known)
            {
                return Results.Unauthorized();
            }

            return Results.Ok(new AgentIdentityResponse(outcome.Person is not null, outcome.Person?.Email,
                outcome.Person is null ? "Session Windows « " + name + " » sans fiche Active Directory reconnue." : null));
        });

        api.MapPost("/agent/report", async (AgentReport report, WorkspaceStore store) =>
            await store.AgentReportAsync(report).ConfigureAwait(false) ? Results.Ok() : Results.NotFound())
            .RequireSameAgent<AgentReport>(r => r.AgentId);

        // Écran « Postes » : liste du parc (sans historique), alertes calculées, réglages.
        api.MapGet("/agents", (WorkspaceStore store) =>
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            List<AgentRecord> agents = store.GetAgentViews(now);
            long latest = store.Info.LastPublishedVersion;
            return Results.Ok(new
            {
                LatestVersion = latest,
                LatestPublishedAtUtc = store.LatestPublicationUtc(),
                ServerTimeUtc = now,
                Agents = agents.OrderByDescending(a => a.LastSeenUtc),
                Mappings = store.GetAccountMappings(),
                Settings = store.GetAgentSettings(),

                // Comptes des postes vérifiés par Windows (réglage « Automatique » résolu), ou déclarés.
                WindowsAccountCheck = store.WindowsAccountCheck(),
                Summary = new
                {
                    Total = agents.Count,
                    // Postes qui déclarent avoir appliqué la dernière version (jamais « à jour » tant que rien n'est publié).
                    UpToDate = latest > 0 ? agents.Count(a => a.AppliedVersion >= latest) : 0,
                    NothingApplied = agents.Count(a => a.AppliedVersion <= 0),
                    ByVersion = agents.GroupBy(a => a.AppliedVersion).OrderByDescending(g => g.Key).ToDictionary(g => g.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), g => g.Count()),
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

        // Retirer un poste de la liste (PC remplacé, agent désinstallé). Mode poste : il revient s'il contacte de nouveau la
        // console. Console partagée : son autorisation est aussi retirée (réinstallation avec la clé d'enrôlement).
        api.MapDelete("/agents/{id}", async (string id, WorkspaceStore store) =>
        {
            if (!WorkspaceStore.IsAgentId(id))
            {
                return Results.NotFound();
            }

            bool listed = await store.RemoveAgentAsync(id).ConfigureAwait(false);
            bool revoked = await store.RevokeAgentAsync(id).ConfigureAwait(false);
            return listed || revoked ? Results.Ok(new { Revoked = revoked }) : Results.NotFound();
        });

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
