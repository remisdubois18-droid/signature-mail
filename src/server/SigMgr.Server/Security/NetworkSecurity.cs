using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using SigMgr.Server.Workspace;

namespace SigMgr.Server.Security;

/// <summary>
/// Protections du mode serveur (console jointe par le réseau, en HTTPS) :
/// <list type="bullet">
/// <item>en-tête Host limité aux noms de la machine, à ses adresses et aux noms déclarés (anti « DNS rebinding ») ;</item>
/// <item>mêmes en-têtes de sécurité et même CSP stricte que le mode poste ;</item>
/// <item>toute l'API exige une session d'administrateur (cookie <c>__Host-</c>, <c>HttpOnly</c>, <c>Secure</c>,
/// <c>SameSite=Strict</c>), sauf la connexion, la création du premier compte et les points d'entrée des agents ;</item>
/// <item>les points d'entrée des agents exigent le secret propre au poste (reçu à l'enrôlement) ;</item>
/// <item>toute modification exige l'origine de la console et le jeton anti-CSRF de la session dans l'en-tête <c>X-SigMgr-Csrf</c>.</item>
/// </list>
/// </summary>
public static class NetworkSecurity
{
    public const string SessionItem = "sigmgr.session";
    public const string AgentItem = "sigmgr.agent";
    public const string AgentPrefix = "/api/agent";

    /// <summary>Identifiant et secret du poste (<c>identifiant.secret</c>) quand l'en-tête Authorization sert à Negotiate.</summary>
    public const string AgentAuthHeader = "X-SigMgr-Agent-Auth";

    public static IApplicationBuilder UseNetworkSecurity(this IApplicationBuilder app, ServerContext server, SessionManager sessions, WorkspaceStore store)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(store);
        return app.Use(async (context, next) =>
        {
            HttpRequest request = context.Request;
            if (!server.IsAllowedHost(request.Host.Host))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsync("Nom de serveur non autorisé : « " + request.Host.Host + " ». Utilisez l'adresse indiquée à l'installation ("
                    + server.SuggestedConsoleUrl() + "), ou réinstallez la console en ajoutant ce nom (--nom).").ConfigureAwait(false);
                return;
            }

            IHeaderDictionary headers = context.Response.Headers;
            headers.ContentSecurityPolicy = LocalOnlySecurity.ContentSecurityPolicy;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Cross-Origin-Resource-Policy"] = "same-origin";
            headers.CacheControl = "no-store";

            AdminSession? session = sessions.Find(request.Cookies[SessionManager.CookieName]);
            context.Items[SessionItem] = session;
            PathString path = request.Path;
            bool agentEndpoint = path.StartsWithSegments(AgentPrefix, StringComparison.OrdinalIgnoreCase);
            bool open = path.Equals("/api/session", StringComparison.OrdinalIgnoreCase)
                || path.Equals("/api/session/login", StringComparison.OrdinalIgnoreCase)
                || path.Equals("/api/session/setup", StringComparison.OrdinalIgnoreCase)
                || path.Equals(AgentPrefix + "/enroll", StringComparison.OrdinalIgnoreCase);

            if (agentEndpoint && !open)
            {
                string? agentId = AuthenticatedAgent(request, store);
                if (agentId is null)
                {
                    await Refuse(context, StatusCodes.Status401Unauthorized, "Poste non autorisé : installez l'agent avec la commande affichée dans la console (clé d'enrôlement).", false).ConfigureAwait(false);
                    return;
                }

                context.Items[AgentItem] = agentId;
            }
            else if (path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) && !open && session is null)
            {
                await Refuse(context, StatusCodes.Status401Unauthorized, "Connexion requise.", true).ConfigureAwait(false);
                return;
            }

            if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
            {
                string token = request.Headers[LocalOnlySecurity.CsrfHeader].ToString();
                bool tokenOk = session is not null && !agentEndpoint
                    ? FixedEquals(token, session.Csrf)
                    : token.Length > 0;
                if (!tokenOk || !SameOrigin(request))
                {
                    await Refuse(context, StatusCodes.Status403Forbidden, "Requête refusée (page périmée : rechargez la console).", false).ConfigureAwait(false);
                    return;
                }
            }

            // Auteur des modifications enregistrées pendant cette requête (bilan d'envoi : « préparé par … »).
            using (WorkspaceStore.AuthorScope(session?.AdminId, session?.DisplayName))
            {
                await next(context).ConfigureAwait(false);
            }
        });
    }

    /// <summary>En-tête <c>Authorization: Bearer &lt;identifiant du poste&gt;.&lt;secret&gt;</c> valide : identifiant du poste.</summary>
    internal static string? AuthenticatedAgent(HttpRequest request, WorkspaceStore store)
    {
        string header = request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        string value;
        if (header.StartsWith(prefix, StringComparison.Ordinal) && header.Length <= 300)
        {
            value = header[prefix.Length..].Trim();
        }
        else if (request.Path.Equals(ServerApp.IdentityPath, StringComparison.OrdinalIgnoreCase)
            && request.Headers[AgentAuthHeader].ToString() is { Length: > 0 and <= 300 } alternate)
        {
            // Preuve de la session Windows : l'en-tête Authorization porte l'échange Negotiate.
            value = alternate.Trim();
        }
        else
        {
            return null;
        }

        int dot = value.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0 || dot == value.Length - 1)
        {
            return null;
        }

        string agentId = value[..dot];
        return store.VerifyAgentSecret(agentId, value[(dot + 1)..]) ? agentId : null;
    }

    /// <summary>Origine absente (client non navigateur) ou identique à l'adresse de la console.</summary>
    internal static bool SameOrigin(HttpRequest request)
    {
        string origin = request.Headers.Origin.ToString();
        if (origin.Length == 0)
        {
            return true;
        }

        return Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && string.Equals(uri.Host.Trim('[', ']'), request.Host.Host.Trim('[', ']'), StringComparison.OrdinalIgnoreCase)
            && uri.Port == (request.Host.Port ?? 443);
    }

    private static bool FixedEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    private static Task Refuse(HttpContext context, int status, string message, bool login)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new { message, login });
    }
}
