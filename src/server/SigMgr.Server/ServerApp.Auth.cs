using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using SigMgr.Server.Security;
using SigMgr.Server.Workspace;

namespace SigMgr.Server;

/// <summary>Mode de la console, connu de toutes les routes.</summary>
public sealed record ConsoleModeInfo(ConsoleMode Mode, ServerContext? Server)
{
    public bool IsServer => Mode == ConsoleMode.Serveur && Server is not null;
}

/// <summary>
/// API : console partagée (mode serveur) — session et connexion, premier compte, administrateurs, enrôlement des postes,
/// certificat, sauvegardes, journal de sécurité. En mode poste, seule <c>/api/session</c> répond (sans identifiant).
/// </summary>
public static partial class ServerApp
{
    // Au plus 4 calculs de mot de passe en même temps (600 000 itérations chacun) : le reste de la console reste fluide.
    private static readonly SemaphoreSlim PasswordWork = new(4, 4);

    /// <summary>Prépare le mode serveur : dossier, réglages (serveur.json), certificat (créé au besoin).</summary>
    public static ServerContext PrepareServer(ServerOptions options, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(log);
        var layout = new ServerLayout(options.ServerRoot ?? ServerLayout.DefaultRoot());
        Directory.CreateDirectory(layout.Root);
        if (!OperatingSystem.IsWindows())
        {
            // Hors Windows (essais) : dossier réservé au compte qui fait tourner la console. Sous Windows : droits posés à l'installation du service.
            File.SetUnixFileMode(layout.Root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        ServerSettings settings = layout.LoadSettings();
        if (options.PortGiven)
        {
            settings.Port = options.Port;
        }

        foreach (string name in options.Names.Where(ServerLayout.IsValidHostName))
        {
            if (!settings.Names.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                settings.Names.Add(name);
            }
        }

        options.Port = settings.Port;
        options.WorkspaceDirectory = layout.DataDirectory;
        return new ServerContext(layout, settings, ConsoleCertificate.LoadOrCreate(layout, settings, log));
    }

    private static BackupManager Backups(HttpContext context) => context.RequestServices.GetRequiredService<BackupManager>();

    private static AdminSession? CurrentSession(HttpContext context) => context.Items[NetworkSecurity.SessionItem] as AdminSession;

    private static IResult NotInServerMode() => Results.NotFound(new { message = "Réservé à la console partagée (mode serveur)." });

    private static IResult Problem(int status, string message) => Results.Json(new { message }, statusCode: status);

    private static object PublicAdmin(AdminAccount a, DateTimeOffset now) => new
    {
        a.Id,
        a.Login,
        a.DisplayName,
        a.CreatedAtUtc,
        a.LastLoginUtc,
        a.PasswordChangedAtUtc,
        Locked = a.LockedUntilUtc is { } until && until > now,
        a.LockedUntilUtc,
    };

    private static void OpenSession(HttpContext context, SessionManager sessions, AdminAccount admin)
    {
        (string token, _) = sessions.Create(admin.Id, admin.Login, admin.DisplayName);
        context.Response.Cookies.Append(SessionManager.CookieName, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            IsEssential = true,
        });
    }

    private static string Address(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "?";

    private static void MapAuthApi(RouteGroupBuilder api)
    {
        api.MapGet("/session", (HttpContext context, ConsoleModeInfo mode, WorkspaceStore store) =>
        {
            if (!mode.IsServer)
            {
                return Results.Ok(new { Mode = "poste", Authenticated = true, Csrf = "1", SetupRequired = false });
            }

            AdminSession? session = CurrentSession(context);
            return Results.Ok(new
            {
                Mode = "serveur",
                Authenticated = session is not null,
                Csrf = session?.Csrf,
                SetupRequired = !store.HasAdmins,
                User = session is null ? null : new { Id = session.AdminId, session.Login, session.DisplayName },
                mode.Server!.Thumbprint,
            });
        });

        api.MapPost("/session/setup", async (SetupRequest request, HttpContext context, ConsoleModeInfo mode, WorkspaceStore store, SessionManager sessions, AttemptLimiter limiter) =>
        {
            if (!mode.IsServer)
            {
                return NotInServerMode();
            }

            IPAddress? ip = context.Connection.RemoteIpAddress;
            if (limiter.IsBlocked(ip))
            {
                return Problem(StatusCodes.Status429TooManyRequests, "Trop d'essais : patientez 15 minutes.");
            }

            string? expected = mode.Server!.SetupCode(store);
            if (expected is null)
            {
                return Problem(StatusCodes.Status409Conflict, "Le premier compte administrateur existe déjà : connectez-vous.");
            }

            if (!System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                    System.Text.Encoding.UTF8.GetBytes(WorkspaceStore.NormalizeCode(request.Code ?? string.Empty)),
                    System.Text.Encoding.UTF8.GetBytes(WorkspaceStore.NormalizeCode(expected))))
            {
                limiter.Failure(ip);
                store.Audit("premier-compte-refuse", request.Login ?? string.Empty, "code d'installation incorrect", Address(context));
                return Problem(StatusCodes.Status403Forbidden, "Code d'installation incorrect. Il est affiché à l'installation de la console et écrit dans le fichier "
                    + mode.Server.Layout.SetupCodeFile + " (sur le serveur).");
            }

            try
            {
                AdminAccount admin = await store.CreateAdminAsync(request.Login, request.DisplayName, request.Password, onlyIfFirst: true).ConfigureAwait(false);
                mode.Server.DeleteSetupCode();
                limiter.Success(ip);
                store.Audit("premier-compte", admin.Login, "premier administrateur créé", Address(context));
                OpenSession(context, sessions, admin);
                return Results.Ok(new { admin.Login, admin.DisplayName });
            }
            catch (ArgumentException ex)
            {
                return Problem(StatusCodes.Status400BadRequest, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return Problem(StatusCodes.Status409Conflict, ex.Message);
            }
        });

        api.MapPost("/session/login", async (LoginRequest request, HttpContext context, ConsoleModeInfo mode, WorkspaceStore store, SessionManager sessions, AttemptLimiter limiter) =>
        {
            if (!mode.IsServer)
            {
                return NotInServerMode();
            }

            IPAddress? ip = context.Connection.RemoteIpAddress;
            if (limiter.IsBlocked(ip))
            {
                return Problem(StatusCodes.Status429TooManyRequests, "Trop d'essais depuis ce poste : patientez 15 minutes.");
            }

            if (!await PasswordWork.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false))
            {
                return Problem(StatusCodes.Status503ServiceUnavailable, "Console occupée : réessayez dans un instant.");
            }

            (LoginResult result, AdminAccount? admin) outcome;
            try
            {
                outcome = await store.LoginAsync(request.Login, request.Password, DateTimeOffset.UtcNow).ConfigureAwait(false);
            }
            finally
            {
                PasswordWork.Release();
            }

            string login = (request.Login ?? string.Empty).Trim();
            switch (outcome.result)
            {
                case LoginResult.Success:
                    limiter.Success(ip);
                    store.Audit("connexion", outcome.admin!.Login, "connexion réussie", Address(context));
                    OpenSession(context, sessions, outcome.admin);
                    return Results.Ok(new { outcome.admin.Login, outcome.admin.DisplayName });
                case LoginResult.Locked:
                    limiter.Failure(ip);
                    store.Audit("compte-bloque", outcome.admin!.Login, "connexion refusée : compte bloqué", Address(context));
                    return Problem(StatusCodes.Status423Locked, "Compte bloqué pendant 15 minutes après " + WorkspaceStore.MaxFailedLogins
                        + " essais incorrects. Un autre administrateur peut le débloquer tout de suite.");
                default:
                    limiter.Failure(ip);
                    store.Audit("connexion-refusee", login, "identifiant ou mot de passe incorrect", Address(context));
                    return Problem(StatusCodes.Status401Unauthorized, "Identifiant ou mot de passe incorrect.");
            }
        });

        api.MapPost("/session/logout", (HttpContext context, ConsoleModeInfo mode, WorkspaceStore store, SessionManager sessions) =>
        {
            if (!mode.IsServer)
            {
                return NotInServerMode();
            }

            if (CurrentSession(context) is { } session)
            {
                store.Audit("deconnexion", session.Login, "déconnexion", Address(context));
            }

            sessions.Remove(context.Request.Cookies[SessionManager.CookieName]);
            context.Response.Cookies.Delete(SessionManager.CookieName, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/" });
            return Results.Ok();
        });

        api.MapPost("/session/password", async (PasswordChangeRequest request, HttpContext context, ConsoleModeInfo mode, WorkspaceStore store, SessionManager sessions) =>
        {
            if (!mode.IsServer || CurrentSession(context) is not { } session)
            {
                return NotInServerMode();
            }

            try
            {
                if (!await store.SetAdminPasswordAsync(session.AdminId, request.Current ?? string.Empty, request.Password).ConfigureAwait(false))
                {
                    return Problem(StatusCodes.Status400BadRequest, "Mot de passe actuel incorrect.");
                }
            }
            catch (ArgumentException ex)
            {
                return Problem(StatusCodes.Status400BadRequest, ex.Message);
            }

            sessions.RemoveAdmin(session.AdminId, keep: session);
            store.Audit("mot-de-passe", session.Login, "mot de passe changé par l'administrateur", Address(context));
            return Results.Ok();
        });

        MapAdminsApi(api);
        MapSecurityApi(api);
        MapEnrollmentApi(api);
    }

    private static void MapAdminsApi(RouteGroupBuilder api)
    {
        api.MapGet("/admins", (ConsoleModeInfo mode, WorkspaceStore store) =>
            mode.IsServer ? Results.Ok(store.GetAdmins().OrderBy(a => a.Login, StringComparer.OrdinalIgnoreCase).Select(a => PublicAdmin(a, DateTimeOffset.UtcNow))) : NotInServerMode());

        api.MapPost("/admins", async (NewAdminRequest request, HttpContext context, ConsoleModeInfo mode, WorkspaceStore store) =>
        {
            if (!mode.IsServer || CurrentSession(context) is not { } session)
            {
                return NotInServerMode();
            }

            try
            {
                AdminAccount admin = await store.CreateAdminAsync(request.Login, request.DisplayName, request.Password, onlyIfFirst: false).ConfigureAwait(false);
                store.Audit("administrateur-ajoute", session.Login, "compte « " + admin.Login + " » créé", Address(context));
                return Results.Ok(PublicAdmin(admin, DateTimeOffset.UtcNow));
            }
            catch (ArgumentException ex)
            {
                return Problem(StatusCodes.Status400BadRequest, ex.Message);
            }
        });

        api.MapDelete("/admins/{id}", async (string id, HttpContext context, ConsoleModeInfo mode, WorkspaceStore store, SessionManager sessions) =>
        {
            if (!mode.IsServer || CurrentSession(context) is not { } session)
            {
                return NotInServerMode();
            }

            if (id == session.AdminId)
            {
                return Problem(StatusCodes.Status409Conflict, "Vous ne pouvez pas supprimer votre propre compte.");
            }

            string? login = store.GetAdmins().FirstOrDefault(a => a.Id == id)?.Login;
            if (!await store.DeleteAdminAsync(id).ConfigureAwait(false))
            {
                return Problem(StatusCodes.Status409Conflict, "Suppression impossible (compte introuvable, ou dernier administrateur).");
            }

            sessions.RemoveAdmin(id);
            store.Audit("administrateur-supprime", session.Login, "compte « " + login + " » supprimé", Address(context));
            return Results.Ok();
        });

        api.MapPost("/admins/{id}/password", async (string id, NewPasswordRequest request, HttpContext context, ConsoleModeInfo mode, WorkspaceStore store, SessionManager sessions) =>
        {
            if (!mode.IsServer || CurrentSession(context) is not { } session)
            {
                return NotInServerMode();
            }

            try
            {
                if (!await store.SetAdminPasswordAsync(id, currentPassword: null, request.Password).ConfigureAwait(false))
                {
                    return Results.NotFound(new { message = "Compte introuvable." });
                }
            }
            catch (ArgumentException ex)
            {
                return Problem(StatusCodes.Status400BadRequest, ex.Message);
            }

            sessions.RemoveAdmin(id, keep: session);
            string? login = store.GetAdmins().FirstOrDefault(a => a.Id == id)?.Login;
            store.Audit("mot-de-passe-reinitialise", session.Login, "nouveau mot de passe pour « " + login + " »", Address(context));
            return Results.Ok();
        });

        api.MapPost("/admins/{id}/unlock", async (string id, HttpContext context, ConsoleModeInfo mode, WorkspaceStore store) =>
        {
            if (!mode.IsServer || CurrentSession(context) is not { } session)
            {
                return NotInServerMode();
            }

            if (!await store.UnlockAdminAsync(id).ConfigureAwait(false))
            {
                return Results.NotFound(new { message = "Compte introuvable." });
            }

            store.Audit("compte-debloque", session.Login, "compte « " + store.GetAdmins().FirstOrDefault(a => a.Id == id)?.Login + " » débloqué", Address(context));
            return Results.Ok();
        });
    }

    private static void MapSecurityApi(RouteGroupBuilder api)
    {
        api.MapGet("/security", (HttpContext context, ConsoleModeInfo mode, WorkspaceStore store) =>
        {
            if (!mode.IsServer)
            {
                return NotInServerMode();
            }

            BackupManager backups = Backups(context);

            ServerContext server = mode.Server!;
            WorkspaceStore.EnrollmentKeyInfo enrollment = store.CurrentEnrollmentKey();
            return Results.Ok(new
            {
                ConsoleUrl = server.SuggestedConsoleUrl(),
                server.Thumbprint,
                Certificate = new
                {
                    Subject = server.Certificate.Subject,
                    NotAfter = new DateTimeOffset(server.Certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero),
                    SelfSigned = ConsoleCertificate.IsSelfSigned(server.Certificate),
                },
                EnrollmentKey = enrollment.Key,
                EnrollmentKeyExpiresUtc = enrollment.ExpiresAtUtc,
                EnrollmentKeyExpired = enrollment.IsExpired(DateTimeOffset.UtcNow),
                EnrolledAgents = store.GetAgentCredentials().Count,
                Names = server.AllowedHosts.OrderBy(n => n, StringComparer.OrdinalIgnoreCase),
                server.Settings.Port,
                server.Layout.Root,
                Backups = new { backups.Directory, Kept = server.Settings.BackupsKept, LastAutomatic = backups.LastAutomatic(), List = backups.List() },
            });
        });

        api.MapPost("/security/enrollment-key", (EnrollmentKeyRequest? request, HttpContext context, ConsoleModeInfo mode, WorkspaceStore store) =>
        {
            if (!mode.IsServer || CurrentSession(context) is not { } session)
            {
                return NotInServerMode();
            }

            int days = request?.Days ?? WorkspaceStore.DefaultEnrollmentKeyDays;
            if (days is < 1 or > WorkspaceStore.MaxEnrollmentKeyDays)
            {
                return Problem(StatusCodes.Status400BadRequest, "Durée de validité : de 1 à " + WorkspaceStore.MaxEnrollmentKeyDays.ToString(CultureInfo.InvariantCulture) + " jours.");
            }

            WorkspaceStore.EnrollmentKeyInfo key = store.RegenerateEnrollmentKey(days);
            store.Audit("cle-enrolement", session.Login, "nouvelle clé d'enrôlement des postes, valable " + days.ToString(CultureInfo.InvariantCulture) + " jour(s)", Address(context));
            return Results.Ok(new { EnrollmentKey = key.Key, EnrollmentKeyExpiresUtc = key.ExpiresAtUtc });
        });

        api.MapGet("/security/journal", (ConsoleModeInfo mode, WorkspaceStore store) =>
            mode.IsServer ? Results.Ok(store.GetSecurityEvents(200)) : NotInServerMode());

        api.MapGet("/backups", (HttpContext context, ConsoleModeInfo mode) => mode.IsServer ? Results.Ok(Backups(context).List()) : NotInServerMode());

        api.MapPost("/backups", async (HttpContext context, ConsoleModeInfo mode, WorkspaceStore store) =>
        {
            if (!mode.IsServer || CurrentSession(context) is not { } session)
            {
                return NotInServerMode();
            }

            BackupInfo created = await Backups(context).CreateAsync(automatic: false).ConfigureAwait(false);
            store.Audit("sauvegarde", session.Login, created.Name, Address(context));
            return Results.Ok(created);
        });

        api.MapGet("/backups/{name}", (string name, HttpContext context, ConsoleModeInfo mode, WorkspaceStore store) =>
        {
            if (!mode.IsServer || CurrentSession(context) is not { } session || Backups(context).Find(name) is not { } path)
            {
                return Results.NotFound();
            }

            store.Audit("sauvegarde-telechargee", session.Login, name, Address(context));
            return Results.File(path, "application/zip", name);
        });
    }

    private static void MapEnrollmentApi(RouteGroupBuilder api)
    {
        api.MapPost("/agent/enroll", async (EnrollRequest request, HttpContext context, ConsoleModeInfo mode, WorkspaceStore store, AttemptLimiter limiter) =>
        {
            if (!mode.IsServer)
            {
                return NotInServerMode();
            }

            IPAddress? ip = context.Connection.RemoteIpAddress;
            if (limiter.IsBlocked(ip))
            {
                return Problem(StatusCodes.Status429TooManyRequests, "Trop d'essais : patientez 15 minutes.");
            }

            // Poste déjà enregistré qui se réinstalle (script d'ouverture de session) et présente son secret actuel : la clé
            // n'est pas nécessaire (elle peut avoir expiré ou changé) ; rien n'est écrit, aucun essai n'est compté.
            if (request.AgentId is { } existingId && WorkspaceStore.IsAgentId(existingId) && request.PreviousSecret is { Length: > 0 } previousSecret
                && store.VerifyAgentSecret(existingId, previousSecret))
            {
                return Results.Ok(new { request.AgentId, Secret = previousSecret });
            }

            if (!store.CheckEnrollmentKey(request.Key, out bool expired))
            {
                if (expired)
                {
                    // Bonne clé mais vague terminée : pas un essai de devinette (pas de blocage de l'adresse).
                    store.Audit("enrolement-refuse", request.Machine ?? string.Empty, "clé d'enrôlement expirée", Address(context));
                    return Problem(StatusCodes.Status403Forbidden, "Clé d'enrôlement expirée : demandez une nouvelle commande au service informatique.");
                }

                limiter.Failure(ip);
                store.Audit("enrolement-refuse", request.Machine ?? string.Empty, "clé d'enrôlement incorrecte", Address(context));
                return Problem(StatusCodes.Status403Forbidden, "Clé d'enrôlement incorrecte : copiez la commande affichée dans la console.");
            }

            try
            {
                string secret = await store.EnrollAgentAsync(request.AgentId, request.Machine, request.User, request.PreviousSecret).ConfigureAwait(false);
                store.Audit("poste-enrole", (request.Machine ?? "?") + " / " + (request.User ?? "?"), "poste enrôlé", Address(context));
                return Results.Ok(new { request.AgentId, Secret = secret });
            }
            catch (AgentAlreadyEnrolledException ex)
            {
                // Clé correcte mais identifiant déjà enrôlé sans son secret : prise de place refusée, notée au journal.
                string target = request.AgentId is { Length: >= 8 } id ? id[..8] : "?";
                store.Audit("enrolement-refuse", (request.Machine ?? "?") + " / " + (request.User ?? "?"), "poste " + target + "… déjà enrôlé, secret actuel absent ou incorrect", Address(context));
                return Problem(StatusCodes.Status409Conflict, ex.Message);
            }
            catch (ArgumentException ex)
            {
                return Problem(StatusCodes.Status400BadRequest, ex.Message);
            }
        });
    }

    /// <summary>Certificat de la console (public), pour l'installer comme certificat de confiance sur les postes (stratégie de groupe).</summary>
    private static void MapCertificateDownload(WebApplication app)
    {
        app.MapGet("/certificat.cer", (ServerContext server) =>
            Results.File(server.Certificate.RawData, "application/pkix-cert", "console-signature-manager.cer"));
    }

    /// <summary>
    /// Mode serveur : l'identifiant de poste du corps de la requête doit être celui du secret présenté
    /// (un poste ne peut pas se faire passer pour un autre). Sans effet en mode poste.
    /// </summary>
    internal static RouteHandlerBuilder RequireSameAgent<T>(this RouteHandlerBuilder builder, Func<T, string?> agentId)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(agentId);
        return builder.AddEndpointFilter(async (context, next) =>
        {
            if (context.HttpContext.Items[NetworkSecurity.AgentItem] is string authenticated)
            {
                T? body = context.Arguments.OfType<T>().FirstOrDefault();
                if (body is null || !string.Equals(agentId(body), authenticated, StringComparison.Ordinal))
                {
                    return Problem(StatusCodes.Status403Forbidden, "Ce poste n'est pas celui qui a été enrôlé.");
                }
            }

            return await next(context).ConfigureAwait(false);
        });
    }

    public sealed record SetupRequest(string? Code, string? Login, string? DisplayName, string? Password);

    public sealed record LoginRequest(string? Login, string? Password);

    public sealed record PasswordChangeRequest(string? Current, string? Password);

    public sealed record NewAdminRequest(string? Login, string? DisplayName, string? Password);

    public sealed record NewPasswordRequest(string? Password);

    /// <summary>Nouvelle clé d'enrôlement : durée de validité en jours (défaut : 14).</summary>
    public sealed record EnrollmentKeyRequest(int? Days);

    /// <summary>Demande d'enrôlement ; <c>PreviousSecret</c> : secret actuel du poste lors d'une réinstallation.</summary>
    public sealed record EnrollRequest(string? AgentId, string? Machine, string? User, string? Key, string? PreviousSecret = null);
}
