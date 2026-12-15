using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Negotiate;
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

/// <summary>Commande demandée sur la ligne de commande de SignatureManager.exe.</summary>
public enum ServerCommand
{
    /// <summary>Lancer la console (mode poste par défaut, mode serveur avec --serveur ou --service).</summary>
    Run,
    InstallService,
    UninstallService,
    ImportCertificate,
    Restore,
    Help,

    /// <summary>Console de ce PC installée pour l'utilisateur (menu Démarrer, démarrage sans fenêtre) : <c>--installer-poste</c>.</summary>
    InstallPoste,

    /// <summary>Retrait de la console de ce PC (données conservées) : <c>--desinstaller-poste</c>.</summary>
    UninstallPoste,

    /// <summary>Ouvre la console de ce PC dans le navigateur, en la démarrant si besoin : <c>--ouvrir</c>.</summary>
    OpenPoste,
}

public sealed class ServerOptions
{
    /// <summary>Port d'écoute ; 0 = port libre choisi par le système. Mode poste : 5080 ; mode serveur : 5443 (ou serveur.json).</summary>
    public int Port { get; set; } = 5080;

    /// <summary>Vrai si --port a été donné (en mode serveur, sinon le port de serveur.json s'applique).</summary>
    public bool PortGiven { get; set; }

    public string WorkspaceDirectory { get; set; } = DefaultWorkspace();

    public bool OpenBrowser { get; set; } = true;

    /// <summary>Mode poste sans fenêtre ni navigateur (<c>--arriere-plan</c>, démarrage automatique) ; une seule console à la fois.</summary>
    public bool Background { get; set; }

    public ServerCommand Command { get; set; } = ServerCommand.Run;

    /// <summary>Poste (démonstration locale, sans identifiant) ou serveur (console partagée en HTTPS).</summary>
    public ConsoleMode Mode { get; set; } = ConsoleMode.Poste;

    /// <summary>Lancé par le gestionnaire de services Windows.</summary>
    public bool AsService { get; set; }

    /// <summary>Racine du mode serveur (--donnees) ; par défaut %ProgramData%\SignatureManager.</summary>
    public string? ServerRoot { get; set; }

    /// <summary>Noms supplémentaires de la console (--nom), pour l'installation du service.</summary>
    public List<string> Names { get; } = [];

    public string? CertificateFile { get; set; }

    public string? CertificatePassword { get; set; }

    public bool NewCertificate { get; set; }

    public bool DeleteData { get; set; }

    public string? RestoreArchive { get; set; }

    /// <summary>Mode serveur : contexte prêt (tests) ; sinon préparé par <see cref="ServerApp.PrepareServer"/>.</summary>
    public ServerContext? Server { get; set; }

    /// <summary>Mode serveur : adresse d'écoute (tests : 127.0.0.1) ; par défaut, toutes les adresses de la machine.</summary>
    public IPAddress? BindAddress { get; set; }

    /// <summary>
    /// Mode serveur : schéma d'authentification Windows des postes (<see cref="ServerApp.WindowsScheme"/>). Par défaut :
    /// Negotiate (Kerberos). Les tests le remplacent (pas de domaine ici).
    /// </summary>
    public Action<Microsoft.AspNetCore.Authentication.AuthenticationBuilder>? WindowsAuthentication { get; set; }

    public static string DefaultWorkspace() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SignatureManager", "poste");
}

/// <summary>Construction de l'application web : API JSON + console embarquée, écoute locale uniquement.</summary>
public static partial class ServerApp
{
    public const long MaxUploadBytes = 5 * 1024 * 1024;

    /// <summary>Schéma de l'authentification Windows des postes (Negotiate : Kerberos).</summary>
    public const string WindowsScheme = "Negotiate";

    /// <summary>Preuve de la session Windows d'un poste (comptes vérifiés).</summary>
    public const string IdentityPath = "/api/agent/identity";

    public static WebApplication Build(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Un seul schéma d'authentification enregistré ne doit pas devenir le schéma par défaut de toutes les requêtes.
        AppContext.SetSwitch("Microsoft.AspNetCore.Authentication.SuppressAutoDefaultScheme", true);
        bool serverMode = options.Mode == ConsoleMode.Serveur;
        ServerContext? server = serverMode ? options.Server ?? PrepareServer(options, Console.WriteLine) : null;
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        if (server is not null)
        {
            builder.WebHost.UseKestrelHttpsConfiguration();
        }

        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            if (server is null)
            {
                kestrel.Listen(IPAddress.Loopback, options.Port);
            }
            else if (options.BindAddress is { } address)
            {
                kestrel.Listen(address, options.Port, listen => listen.UseHttps(server.Certificate));
            }
            else
            {
                kestrel.ListenAnyIP(options.Port, listen => listen.UseHttps(server.Certificate));
            }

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
        var store = new WorkspaceStore(server is null ? options.WorkspaceDirectory : server.Layout.DataDirectory, machineScopeKeys: server is not null);
        builder.Services.AddSingleton(store);
        var sessions = new SessionManager();
        builder.Services.AddSingleton(sessions);
        builder.Services.AddSingleton(new AttemptLimiter());
        builder.Services.AddSingleton(new ConsoleModeInfo(options.Mode, server));
        if (server is not null)
        {
            // Authentification Windows des postes (comptes vérifiés) : seulement sur /api/agent/identity, jamais un schéma
            // par défaut (les administrateurs gardent leur session, les postes leur secret).
            AuthenticationBuilder authentication = builder.Services.AddAuthentication();
            if (options.WindowsAuthentication is { } configure)
            {
                configure(authentication);
            }
            else
            {
                authentication.AddNegotiate(WindowsScheme, negotiate =>
                {
                    // NTLM (relayable) refusé dès l'authentification ; aucune identité gardée sur la connexion.
                    negotiate.PersistNtlmCredentials = false;
                    negotiate.PersistKerberosCredentials = false;
                    negotiate.Events = new NegotiateEvents
                    {
                        OnAuthenticated = context =>
                        {
                            if (string.Equals(context.Principal?.Identity?.AuthenticationType, "NTLM", StringComparison.OrdinalIgnoreCase))
                            {
                                context.Fail("NTLM refusé : joindre la console par son nom DNS (Kerberos).");
                            }

                            return Task.CompletedTask;
                        },
                    };
                });
            }

            builder.Services.AddSingleton(server);
            builder.Services.AddSingleton(new BackupManager(server.Layout.BackupDirectory, store, server.Settings.BackupsKept));
            builder.Services.AddHostedService<DailyBackupService>();
            server.SetupCode(store);
        }

        WebApplication app = builder.Build();
        if (server is null)
        {
            app.UseLocalOnlySecurity();
        }
        else
        {
            app.UseNetworkSecurity(server, sessions, store);
            // Negotiate seulement sur la preuve de session (déjà réservée aux postes enrôlés) : ailleurs, aucun échange
            // Kerberos/NTLM n'est traité (pas d'oracle de mots de passe du domaine pour un client anonyme).
            app.UseWhen(
                context => context.Request.Path.Equals(IdentityPath, StringComparison.OrdinalIgnoreCase),
                branch => branch.UseAuthentication());
        }

        app.MapEmbeddedConsole();
        MapApi(app);
        if (server is not null)
        {
            MapCertificateDownload(app);
        }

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
                // Refonte : nombre de changements prêts à envoyer (affectations, signatures, personnes, réglages) et brouillons.
                PendingCount = PendingCount(store, unpublished),
                Drafts = store.GetDrafts().Count,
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
        MapTravauxApi(api);
        MapCoordonneesApi(api);
        MapPublicationsApi(api);
        MapReviewApi(api);
        MapAgentsApi(api);
        MapGatewayApi(api);
        MapSettingsApi(api);
        MapAuthApi(api);
    }

    /// <summary>Date « aaaa-mm-jj » facultative (aperçu à une date) ; invalide ou absente : aujourd'hui.</summary>
    private static DateOnly? ParseDate(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateOnly date) ? date : null;

    /// <summary>Changements prêts à envoyer, comptés un par un (0 si rien, au moins 1 si une partie a changé).</summary>
    private static int PendingCount(WorkspaceStore store, IReadOnlyList<string>? unpublished)
    {
        if (unpublished is null || unpublished.Count == 0 || store.Info.LastPublishedVersion == 0)
        {
            return 0;
        }

        PublicationChanges? changes = store.GetPendingChanges();
        int count = changes is null || !changes.HasBaseline ? 0
            : changes.Rules.Added + changes.Rules.Removed + changes.Rules.Modified
                + changes.Templates.Added + changes.Templates.Removed + changes.Templates.Modified
                + changes.Persons.Added + changes.Persons.Removed + changes.Persons.Modified;
        if (unpublished.Contains("settings"))
        {
            count++;
        }

        return Math.Max(count, 1);
    }

    private static bool TryCompileDraft(WorkspaceStore store, DateOnly? on, out PublicationResult? result, out IReadOnlyList<PublicationIssue> issues, IReadOnlyCollection<string>? ready = null, string? onlyAddress = null)
    {
        try
        {
            result = PublicationCompiler.Compile(store.BuildInput(store.Info.LastPublishedVersion + 1, on, ready, onlyAddress));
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

    /// <summary>Création d'un modèle : copie (CopyFrom), brouillon de l'éditeur (Template) ou point de départ (Starter).</summary>
    public sealed record NewTemplateRequest(string? Name, string? CopyFrom, SignatureTemplate? Template = null, string? Starter = null);

    public sealed record AccountMappingRequest(string? Account, string? Address);

    /// <summary>Aperçu : personne de l'annuaire (PersonId) ou profil d'essai (TestProfile : nom-long, sans-telephone, boite-partagee).</summary>
    public sealed record PreviewRequest(SignatureTemplate? Template, string? PersonId, string? TestProfile = null);
}
