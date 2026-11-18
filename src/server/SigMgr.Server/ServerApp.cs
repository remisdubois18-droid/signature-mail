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
public static class ServerApp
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
            return Results.Ok(new
            {
                info.InstallationId,
                info.KeyId,
                info.LastPublishedVersion,
                Persons = store.GetDirectory().Count,
                Templates = store.GetTemplates().Count,
                Rules = store.GetRules().Count,
                Workspace = store.Root,
            });
        });

        api.MapGet("/fields", () => Results.Ok(ProfileFields.All));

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

        api.MapGet("/templates", (WorkspaceStore store) => Results.Ok(store.GetTemplates().Values
            .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(t => new { t.Id, t.Name, Blocks = t.Blocks.Count, Errors = TemplateValidator.Validate(t).Count(i => i.Severity == IssueSeverity.Error) })));

        api.MapGet("/templates/{id}", (string id, WorkspaceStore store) =>
            store.GetTemplates().TryGetValue(id, out SignatureTemplate? template) ? Results.Ok(template) : Results.NotFound());

        api.MapPost("/templates", async (NewTemplateRequest request, WorkspaceStore store) =>
        {
            Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
            SignatureTemplate template = request.CopyFrom is not null && templates.TryGetValue(request.CopyFrom, out SignatureTemplate? source)
                ? Clone(source)
                : new SignatureTemplate { Blocks = { new TextBlock { Text = "{{displayName}}", Bold = true } } };
            template.Id = "t-" + Guid.NewGuid().ToString("N")[..8];
            template.Name = string.IsNullOrWhiteSpace(request.Name) ? "Nouveau modèle" : request.Name.Trim();
            await store.SaveTemplateAsync(template).ConfigureAwait(false);
            return Results.Ok(template);
        });

        api.MapPut("/templates/{id}", async (string id, SignatureTemplate template, WorkspaceStore store) =>
        {
            if (!store.GetTemplates().ContainsKey(id))
            {
                return Results.NotFound();
            }

            template.Id = id;
            await store.SaveTemplateAsync(template).ConfigureAwait(false);
            return Results.Ok(new { Issues = TemplateValidator.Validate(template) });
        });

        api.MapDelete("/templates/{id}", async (string id, WorkspaceStore store) =>
            await store.DeleteTemplateAsync(id).ConfigureAwait(false)
                ? Results.Ok()
                : Results.Conflict(new { Message = "Ce modèle est utilisé par une règle : modifiez d'abord les règles." }));

        // Images envoyées depuis le PC (PNG, JPG, GIF ; 1 Mo au plus).
        api.MapPost("/assets", async (HttpRequest request, WorkspaceStore store) =>
        {
            if (request.ContentLength > WorkspaceStore.MaxAssetBytes)
            {
                return Results.BadRequest(new { Message = "Image trop volumineuse (1 Mo au plus) : réduisez-la avant de l'envoyer." });
            }

            // Lecture bornée : un envoi plus gros que la limite est refusé sans être chargé en entier.
            using var buffer = new MemoryStream();
            byte[] chunk = new byte[81920];
            int read;
            while ((read = await request.Body.ReadAsync(chunk).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > WorkspaceStore.MaxAssetBytes)
                {
                    return Results.BadRequest(new { Message = "Image trop volumineuse (1 Mo au plus) : réduisez-la avant de l'envoyer." });
                }

                buffer.Write(chunk, 0, read);
            }

            try
            {
                return Results.Ok(await store.SaveAssetAsync(buffer.ToArray()).ConfigureAwait(false));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { ex.Message });
            }
        });

        api.MapGet("/assets/{name}", (string name, WorkspaceStore store) =>
            store.GetAsset(name) is { } content ? Results.File(content, WorkspaceStore.AssetContentType(name)) : Results.NotFound());

        // Mode expert : point de départ = HTML des blocs actuels, champs laissés sous la forme {{champ}}.
        api.MapPost("/templates/expert-start", (SignatureTemplate template) =>
        {
            template.CustomHtml = null;
            template.CustomText = null;
            var placeholders = new SignatureProfile();
            foreach (string field in ProfileFields.All)
            {
                placeholders.Set(field, "{{" + field + "}}");
            }

            try
            {
                RenderedSignature rendered = SignatureRenderer.Render(template, placeholders, new RenderOptions { IncludeTextSeparator = false });
                return Results.Ok(new { rendered.Html, rendered.Text });
            }
            catch (TemplateValidationException)
            {
                return Results.BadRequest(new { Message = "Corrigez d'abord les erreurs des blocs, ou partez d'un HTML vide." });
            }
        });

        api.MapPost("/preview", (PreviewRequest request, WorkspaceStore store) =>
        {
            if (request.Template is null)
            {
                return Results.BadRequest();
            }

            IReadOnlyList<RenderIssue> issues = TemplateValidator.Validate(request.Template);
            if (issues.Any(i => i.Severity == IssueSeverity.Error))
            {
                return Results.Ok(new { Ok = false, Issues = issues });
            }

            List<DirectoryRecord> directory = store.GetDirectory();
            DirectoryRecord? person = directory.FirstOrDefault(p => p.Id == request.PersonId) ?? directory.FirstOrDefault(p => p.Kind == PersonKind.User);
            SignatureProfile profile = person?.ToEntry().Profile ?? new SignatureProfile();
            RenderedSignature rendered = SignatureRenderer.Render(request.Template, profile);
            return Results.Ok(new { Ok = true, rendered.Html, rendered.Text, Issues = issues, rendered.Warnings, PersonId = person?.Id });
        });

        api.MapGet("/rules", (WorkspaceStore store) =>
        {
            List<SignatureRule> rules = store.GetRules();
            return Results.Ok(new { Rules = rules.OrderBy(r => r.Priority), Issues = RulesEngine.Validate(rules, store.GetTemplates().Keys.ToHashSet(StringComparer.Ordinal)) });
        });

        api.MapPut("/rules", async (List<SignatureRule> rules, WorkspaceStore store) =>
        {
            foreach (SignatureRule rule in rules.Where(r => string.IsNullOrWhiteSpace(r.Id)))
            {
                rule.Id = "r-" + Guid.NewGuid().ToString("N")[..8];
            }

            await store.SaveRulesAsync(rules).ConfigureAwait(false);
            return Results.Ok(new { Rules = rules.OrderBy(r => r.Priority), Issues = RulesEngine.Validate(rules, store.GetTemplates().Keys.ToHashSet(StringComparer.Ordinal)) });
        });

        api.MapGet("/assignments", (string? date, WorkspaceStore store) =>
        {
            if (!TryCompileDraft(store, ParseDate(date), out PublicationResult? result, out IReadOnlyList<PublicationIssue> issues))
            {
                return Results.Ok(new { Ok = false, Issues = issues });
            }

            Dictionary<string, DirectoryRecord> people = store.GetDirectory().ToDictionary(p => p.Id, StringComparer.Ordinal);
            Dictionary<string, SignatureRule> rules = store.GetRules().ToDictionary(r => r.Id, StringComparer.Ordinal);
            Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
            var rows = result!.Assignments.Select(a => new
            {
                a.Address,
                a.PersonId,
                DisplayName = people.TryGetValue(a.PersonId, out DirectoryRecord? p) ? p.DisplayName : a.PersonId,
                a.RuleId,
                RuleName = rules.TryGetValue(a.RuleId, out SignatureRule? r) && r.Name.Length > 0 ? r.Name : a.RuleId,
                a.TemplateId,
                TemplateName = a.TemplateId is not null && templates.TryGetValue(a.TemplateId, out SignatureTemplate? t) ? t.Name : null,
                a.Action,
                a.Lock,
                a.VariantId,
            });
            return Results.Ok(new { Ok = true, Rows = rows, result.Warnings, result.Conflicts, result.SkippedPersons, result.ScheduledChanges });
        });

        api.MapGet("/signature", (string address, string? date, WorkspaceStore store) =>
        {
            if (!TryCompileDraft(store, ParseDate(date), out PublicationResult? result, out IReadOnlyList<PublicationIssue> issues))
            {
                return Results.Ok(new { Ok = false, Issues = issues });
            }

            PublishedVariant? variant = result!.VariantFor(address);
            return variant is null ? Results.Ok(new { Ok = true, Html = (string?)null, Text = (string?)null }) : Results.Ok(new { Ok = true, variant.Html, variant.Text });
        });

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
