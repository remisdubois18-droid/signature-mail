using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Server.DirectoryImport;
using SigMgr.Server.Security;
using SigMgr.Server.Workspace;

namespace SigMgr.Server;

/// <summary>
/// « Mes coordonnées » : la fenêtre que le PC ouvre pour la personne (page /moi/, servie par la console et relayée par le
/// programme du PC). Routes sous /api/agent : en console partagée, le secret du PC est exigé (le relais du PC l'ajoute) ;
/// en mode poste, le PC se présente par l'en-tête X-SigMgr-Agent. Une personne ne voit et ne modifie que les comptes
/// Outlook de son PC.
/// </summary>
public static partial class ServerApp
{
    public const string AgentHeader = "X-SigMgr-Agent";

    [GeneratedRegex("^[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex DetailsAgentPattern();

    /// <summary>PC qui demande : celui du secret présenté (console partagée), sinon l'en-tête (mode poste).</summary>
    private static string? DetailsAgent(HttpContext context)
    {
        if (context.Items[NetworkSecurity.AgentItem] is string authenticated)
        {
            return authenticated;
        }

        if (context.RequestServices.GetService<ServerContext>() is not null)
        {
            return null;
        }

        string header = context.Request.Headers[AgentHeader].ToString();
        return DetailsAgentPattern().IsMatch(header) ? header : null;
    }

    private static IResult NoAgent() => Results.Json(
        new { Message = "Ouvrez « Mes coordonnées » depuis le menu Démarrer de votre PC (ou l'icône de votre signature)." },
        statusCode: StatusCodes.Status403Forbidden);

    private static void MapCoordonneesApi(RouteGroupBuilder api)
    {
        api.MapGet("/agent/coordonnees", (HttpContext context, WorkspaceStore store) =>
        {
            if (DetailsAgent(context) is not { } agentId || store.FindAgent(agentId) is not { } agent)
            {
                return NoAgent();
            }

            (var addresses, List<string> departments) = store.OwnDetailsSuggestions();
            return Results.Ok(new
            {
                Machine = agent.Machine,
                Organisation = store.GetSettings().OrganizationName,
                People = store.PeopleOfAgent(agentId).Select(p => OwnDetailsView(store, p.Account, p.Person)).ToList(),
                Fields = WorkspaceStore.OwnDetailsFields,
                Hideable = WorkspaceStore.HideableFields,
                Suggestions = new
                {
                    Addresses = addresses.Select(a => new { a.Street, a.PostalCode, a.City, a.Count }),
                    Departments = departments,
                },
            });
        });

        api.MapPut("/agent/coordonnees", async (HttpContext context, OwnDetailsRequest request, WorkspaceStore store) =>
        {
            if (DetailsAgent(context) is not { } agentId || store.FindAgent(agentId) is not { } agent)
            {
                return NoAgent();
            }

            // Auteur de la modification (fiche, envoi aux PC) : la personne, depuis son PC.
            DirectoryRecord? before = store.PersonForAccount((request.Account ?? string.Empty).Trim());
            string who = (before?.DisplayName ?? request.Account ?? "?") + " (depuis son PC " + agent.Machine + ")";
            OwnDetailsOperation result;
            using (WorkspaceStore.AuthorScope("pc:" + agentId, who))
            {
                result = await store.SaveOwnDetailsAsync(agentId, request).ConfigureAwait(false);
            }

            return result.Ok
                ? Results.Ok(new { Ok = true, Person = OwnDetailsView(store, request.Account!.Trim(), result.Record) })
                : Results.Json(new { result.Message, result.Field }, statusCode: result.Status);
        });

        // Aperçu sans enregistrer : la signature telle qu'elle serait avec ces informations.
        api.MapPost("/agent/coordonnees/apercu", (HttpContext context, OwnDetailsRequest request, WorkspaceStore store) =>
        {
            if (DetailsAgent(context) is not { } agentId || store.FindAgent(agentId) is not { } agent)
            {
                return NoAgent();
            }

            string account = (request.Account ?? string.Empty).Trim();
            if (!store.TrustedAccounts(agent).Contains(account, StringComparer.OrdinalIgnoreCase))
            {
                return Results.Json(new { Message = "Ce compte Outlook n'est pas celui de ce PC." }, statusCode: StatusCodes.Status403Forbidden);
            }

            try
            {
                DirectoryRecord candidate = store.ApplyOwnDetails(store.PersonForAccount(account), account, request);
                return Results.Ok(store.PreviewFor(candidate));
            }
            catch (ArgumentException ex)
            {
                return Results.Json(new { ex.Message, Field = ex.Data[DirectoryValidation.FieldDataKey] as string }, statusCode: StatusCodes.Status400BadRequest);
            }
        });
    }

    /// <summary>Ce que la fenêtre montre pour un compte : valeurs, d'où elles viennent, et l'aperçu de la signature.</summary>
    private static object OwnDetailsView(WorkspaceStore store, string account, DirectoryRecord? person)
    {
        var managed = new HashSet<string>(person?.ManagedFields ?? [], StringComparer.OrdinalIgnoreCase);
        var origins = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (string field in WorkspaceStore.OwnDetailsFields)
        {
            LocalFieldEdit? local = person?.LocalFields?.FirstOrDefault(l => l.Key.Equals(field, StringComparison.OrdinalIgnoreCase)).Value;
            string from = local is not null ? local.By
                : person is null ? "vide"
                : person.Source == DirectorySource.ActiveDirectory && managed.Contains(field) ? "ad"
                : person.Source == DirectorySource.File ? "fichier"
                : "console";
            origins[field] = new { From = from, local?.SourceValue, At = local?.AtUtc };
        }

        bool canEdit = person is null || person.Kind == PersonKind.User;
        return new
        {
            Account = account,
            Known = person is not null,
            CanEdit = canEdit,
            person?.Enabled,
            Name = person?.DisplayName ?? account,
            Source = person?.Source.ToString(),
            Fields = WorkspaceStore.OwnDetailsFields.ToDictionary(f => f, f => person is not null && person.Fields.TryGetValue(f, out string? v) ? v : string.Empty),
            Hidden = person?.HiddenFields ?? [],
            Email = person?.SignatureEmail ?? person?.Email ?? account,
            AccountEmail = person?.Email ?? account,
            Origins = origins,
            Preview = store.PreviewFor(person ?? store.ApplyOwnDetails(null, account, new OwnDetailsRequest(account, null, null, null))),
        };
    }
}
