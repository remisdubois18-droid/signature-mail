using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using SigMgr.Server.DirectoryImport;
using SigMgr.Server.DirectoryImport.ActiveDirectory;
using SigMgr.Server.Workspace;

namespace SigMgr.Server;

/// <summary>
/// API : Annuaire — liste, fiche de l'essai Outlook, saisie (ajout / modification / suppression), import Excel / CSV avec
/// aperçu des changements, export, synchronisation Active Directory (réglages, test, aperçu, validation, historique).
/// </summary>
public static partial class ServerApp
{
    /// <summary>Nombre de changements détaillés renvoyés à la console (les compteurs restent exacts).</summary>
    public const int MaxChangesShown = 1000;

    private static void MapDirectoryApi(RouteGroupBuilder api)
    {
        api.MapGet("/directory", (WorkspaceStore store) => Results.Ok(store.GetDirectory().OrderBy(p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase)));

        // Fiche de consultation, signature prévue de chaque personne, changements d'un aperçu en entier (ServerApp.DirectoryPeople.cs).
        MapDirectoryPeopleApi(api);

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

        // --- saisie dans la console ---
        api.MapPost("/directory/people", async (PersonEditRequest request, WorkspaceStore store) =>
            await PersonResult(() => store.CreatePersonAsync(request)).ConfigureAwait(false));

        api.MapPut("/directory/people/{id}", async (string id, PersonEditRequest request, WorkspaceStore store) =>
            await PersonResult(() => store.UpdatePersonAsync(id, request)).ConfigureAwait(false));

        api.MapDelete("/directory/people/{id}", async (string id, WorkspaceStore store) =>
            await PersonResult(() => store.DeletePersonAsync(id)).ConfigureAwait(false));

        api.MapGet("/directory/export", (WorkspaceStore store) =>
            Results.File(DirectoryCsv.Export(store.GetDirectory()), "text/csv; charset=utf-8", "annuaire.csv"));

        // --- import de fichier ---

        // Ancien point d'entrée (sans aperçu) : remplace les fiches saisies ou importées ; celles de l'AD sont conservées.
        api.MapPost("/directory/import", async (HttpRequest request, WorkspaceStore store) =>
        {
            ImportResult result = CsvDirectoryImporter.Import(await ReadBody(request).ConfigureAwait(false));
            if (result.Records.Count == 0)
            {
                return Results.BadRequest(new { imported = 0, result.Errors, result.IgnoredColumns });
            }

            string hash = store.DirectoryHash();
            DirectoryChangeSet changes = DirectoryMerge.FromFile(store.GetDirectory(), result, replace: true);
            if (!await store.ApplyIfUnchangedAsync(changes, hash).ConfigureAwait(false))
            {
                return Results.Conflict(new { message = "L'annuaire a été modifié pendant l'import : recommencez." });
            }

            return Results.Ok(new { imported = result.Records.Count, result.Errors, result.IgnoredColumns, changes.Warnings });
        });

        // Aperçu : rien n'est modifié tant que l'administrateur n'a pas validé (POST /directory/changes/apply).
        api.MapPost("/directory/import/preview", async (HttpRequest request, string? mode, WorkspaceStore store) =>
        {
            bool replace = string.Equals(mode, "replace", StringComparison.Ordinal);
            ImportResult result = CsvDirectoryImporter.Import(await ReadBody(request).ConfigureAwait(false));
            if (result.Records.Count == 0)
            {
                return Results.BadRequest(new { imported = 0, result.Errors, result.IgnoredColumns });
            }

            string hash = store.DirectoryHash();
            DirectoryChangeSet changes = DirectoryMerge.FromFile(store.GetDirectory(), result, replace);
            string? token = changes.Changes.Count > 0 ? store.StageChanges(changes, "fichier", hash) : null;
            return Results.Ok(PreviewBody(token, changes));
        });

        api.MapPost("/directory/changes/apply", async (ApplyChangesRequest request, WorkspaceStore store) =>
            await PersonResult(() => store.ApplyChangesAsync(request.Token, request.Confirm)).ConfigureAwait(false));

        // --- Active Directory ---
        api.MapGet("/directory/ad", (WorkspaceStore store) => Results.Ok(AdState(store)));

        api.MapPut("/directory/ad", async (AdSettingsRequest request, WorkspaceStore store) =>
        {
            AdSettings settings = request.Settings ?? new AdSettings();
            List<string> problems = AdSettingsValidator.Validate(settings);
            if (problems.Count > 0)
            {
                return Results.BadRequest(new { message = problems[0], problems });
            }

            if (request.Password is { Length: > 256 })
            {
                return Results.BadRequest(new { message = "Mot de passe trop long." });
            }

            await store.SaveAdSettingsAsync(settings, request.Password, request.ClearPassword).ConfigureAwait(false);
            return Results.Ok(AdState(store));
        });

        api.MapPost("/directory/ad/test", async (AdSettingsRequest request, WorkspaceStore store, CancellationToken cancellationToken) =>
        {
            AdSettings settings = request.Settings ?? store.GetAdSettings();
            List<string> problems = AdSettingsValidator.Validate(settings);
            if (problems.Count > 0)
            {
                return Results.BadRequest(new { message = problems[0], problems });
            }

            if (request.Password is { Length: > 256 })
            {
                return Results.BadRequest(new { message = "Mot de passe trop long." });
            }

            // Mot de passe enregistré réutilisé seulement pour le même serveur et le même compte.
            string? password = request.Password;
            if (string.IsNullOrEmpty(password) && settings.Auth == LdapAuth.Account && store.GetAdSettings().SameEndpoint(settings))
            {
                password = store.LoadAdPassword();
            }

            return Results.Ok(await AdSyncService.TestAsync(store, settings, password, cancellationToken).ConfigureAwait(false));
        });

        api.MapPost("/directory/ad/preview", async (WorkspaceStore store, CancellationToken cancellationToken) =>
        {
            if (!await store.AdSyncGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            {
                return Results.Conflict(new { message = "Une synchronisation est déjà en cours : réessayez dans un instant." });
            }

            try
            {
                AdPreview preview = await AdSyncService.PreviewAsync(store, "manuelle", cancellationToken).ConfigureAwait(false);
                if (preview.Report.Outcome is "erreur" or "aucun changement" && store.GetAdSettings().Enabled)
                {
                    store.AddAdReport(preview.Report);
                }

                if (preview.Changes is null)
                {
                    return Results.BadRequest(new { message = preview.Report.Message, report = preview.Report });
                }

                return Results.Ok(new { preview = PreviewBody(preview.Token, preview.Changes), report = preview.Report });
            }
            finally
            {
                store.AdSyncGate.Release();
            }
        });

        AdSyncService.StartScheduler(((IEndpointRouteBuilder)api).ServiceProvider, ((IEndpointRouteBuilder)api).ServiceProvider.GetRequiredService<WorkspaceStore>());
    }

    private static object AdState(WorkspaceStore store) => new
    {
        Settings = store.GetAdSettings(),
        store.AdPasswordSet,
        History = store.GetAdHistory(),
        WindowsAuthAvailable = OperatingSystem.IsWindows(),
        Defaults = new
        {
            ActiveDirectory = new { Mapping = AdSettings.DefaultMapping(LdapFlavor.ActiveDirectory), MailAttribute = "mail", AliasAttribute = "proxyAddresses", IdAttribute = "objectGUID" },
            OpenLdap = new { Mapping = AdSettings.DefaultMapping(LdapFlavor.OpenLdap), MailAttribute = "mail", AliasAttribute = string.Empty, IdAttribute = "entryUUID" },
        },
        Intervals = AdSettings.AllowedIntervals,
    };

    private static object PreviewBody(string? token, DirectoryChangeSet changes) => new
    {
        token,
        changes.Origin,
        changes.Added,
        changes.Updated,
        changes.Disabled,
        changes.Removed,
        changes.Unchanged,
        changes.RequiresConfirmation,
        changes.ConfirmationMessage,
        Total = changes.Changes.Count,
        // Jusqu'à MaxChangesShown changements PAR CATÉGORIE : les désactivations restent visibles même derrière beaucoup d'ajouts.
        Changes = changes.Changes.GroupBy(c => c.Kind).SelectMany(g => g.Take(MaxChangesShown)),
        Shown = MaxChangesShown,
        Warnings = changes.Warnings.Take(MaxChangesShown),
        changes.Errors,
        changes.IgnoredColumns,
    };

    private static async Task<IResult> PersonResult(Func<Task<PersonOperation>> operation)
    {
        try
        {
            PersonOperation result = await operation().ConfigureAwait(false);
            return result.Ok
                ? (result.Record is null ? Results.Ok(new { ok = true }) : Results.Ok(result.Record))
                : Results.Json(new { message = result.Message, field = result.Field }, statusCode: result.Status);
        }
        catch (ArgumentException ex)
        {
            // Champ concerné (affiché à côté du champ dans la console) quand la validation le connaît.
            return Results.BadRequest(new { ex.Message, Field = ex.Data[DirectoryValidation.FieldDataKey] as string });
        }
    }

    private static async Task<byte[]> ReadBody(HttpRequest request)
    {
        using var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer).ConfigureAwait(false);
        return buffer.ToArray();
    }

    public sealed record ApplyChangesRequest(string? Token, bool Confirm);

    /// <summary>Réglages + mot de passe facultatif (jamais renvoyé ; vide = inchangé).</summary>
    public sealed record AdSettingsRequest(AdSettings? Settings, string? Password, bool ClearPassword);
}
