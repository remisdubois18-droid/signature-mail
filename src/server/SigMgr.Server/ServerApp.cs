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

public sealed class ServerOptions
{
    /// <summary>Port d'écoute local ; 0 = port libre choisi par le système.</summary>
    public int Port { get; set; } = 5080;

    public string WorkspaceDirectory { get; set; } = DefaultWorkspace();

    public bool OpenBrowser { get; set; } = true;

    public static string DefaultWorkspace() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SignatureManager", "poste");
}

/// <summary>Construction de l'application web : API JSON + console embarquée, écoute locale uniquement.</summary>
public static partial class ServerApp
{
    public const long MaxUploadBytes = 5 * 1024 * 1024;

    public static WebApplication Build(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Listen(IPAddress.Loopback, options.Port);
            kestrel.Limits.MaxRequestBodySize = MaxUploadBytes;
            kestrel.AddServerHeader = false;
        });
        builder.Services.Configure<JsonOptions>(json =>
        {
            json.SerializerOptions.PropertyNamingPolicy = WorkspaceStore.Json.PropertyNamingPolicy;
            json.SerializerOptions.AllowOutOfOrderMetadataProperties = true;
            foreach (var converter in WorkspaceStore.Json.Converters)
            {
                json.SerializerOptions.Converters.Add(converter);
            }
        });
        builder.Services.AddSingleton(new WorkspaceStore(options.WorkspaceDirectory));

        WebApplication app = builder.Build();
        app.UseLocalOnlySecurity();
        app.MapEmbeddedConsole();
        MapApi(app);
        return app;
    }

    private static void MapApi(WebApplication app)
    {
        RouteGroupBuilder api = app.MapGroup("/api");

        api.MapGet("/status", (WorkspaceStore store) =>
        {
            WorkspaceInfo info = store.Info;
            OrganizationSettings settings = store.GetSettings();
            IReadOnlyList<string>? unpublished = store.UnpublishedParts();
            return Results.Ok(new
            {
                info.InstallationId,
                info.KeyId,
                info.LastPublishedVersion,
                Persons = store.GetDirectory().Count,
                Templates = store.GetTemplates().Count,
                Rules = store.GetRules().Count,
                Workspace = store.Root,

                // Chantier F : état de publication et paramètres utiles à la coque de la console.
                // HasUnpublishedChanges : null si inconnu (publication antérieure à cette fonction).
                LastPublishedAtUtc = store.LastPublishedAtUtc(),
                HasUnpublishedChanges = unpublished is null ? (bool?)null : unpublished.Count > 0,
                UnpublishedParts = unpublished,
                StillDemo = store.PartsStillDemo(),
                settings.OrganizationName,
                settings.ConfirmBeforePublish,
                settings.RemindUnpublished,
            });
        });

        api.MapGet("/fields", () => Results.Ok(ProfileFields.All));

        // Une API par domaine (fichiers ServerApp.<Domaine>.cs) : les chantiers travaillent en parallèle sans se gêner.
        MapDirectoryApi(api);
        MapTemplatesApi(api);
        MapRulesApi(api);
        MapPublicationsApi(api);
        MapAgentsApi(api);
        MapGatewayApi(api);
        MapSettingsApi(api);
    }

    /// <summary>Date « aaaa-mm-jj » facultative (aperçu à une date) ; invalide ou absente : aujourd'hui.</summary>
    private static DateOnly? ParseDate(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateOnly date) ? date : null;

    private static bool TryCompileDraft(WorkspaceStore store, DateOnly? on, out PublicationResult? result, out IReadOnlyList<PublicationIssue> issues)
    {
        try
        {
            result = PublicationCompiler.Compile(store.BuildInput(store.Info.LastPublishedVersion + 1, on));
            issues = result.Warnings;
            return true;
        }
        catch (PublicationException ex)
        {
            result = null;
            issues = ex.Issues;
            return false;
        }
    }

    private static SignatureTemplate Clone(SignatureTemplate source) =>
        System.Text.Json.JsonSerializer.Deserialize<SignatureTemplate>(System.Text.Json.JsonSerializer.Serialize(source, WorkspaceStore.Json), WorkspaceStore.Json)!;

    public sealed record NewTemplateRequest(string? Name, string? CopyFrom);

    public sealed record AccountMappingRequest(string? Account, string? Address);

    public sealed record PreviewRequest(SignatureTemplate? Template, string? PersonId);
}
