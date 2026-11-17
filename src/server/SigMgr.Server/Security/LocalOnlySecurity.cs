using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace SigMgr.Server.Security;

/// <summary>
/// Protections du mode poste (écoute sur 127.0.0.1 uniquement) :
/// <list type="bullet">
/// <item>en-tête Host limité à la machine locale (anti « DNS rebinding ») ;</item>
/// <item>requêtes de modification exigeant un en-tête personnalisé et une origine locale (anti-CSRF :
/// un site tiers ne peut pas ajouter cet en-tête sans requête préalable CORS, que nous n'autorisons pas) ;</item>
/// <item>en-têtes de sécurité, dont une CSP stricte (aucun script en ligne ; styles en ligne autorisés
/// uniquement dans les attributs, nécessaires à l'aperçu des signatures, affiché dans une iframe sandbox).</item>
/// </list>
/// </summary>
public static class LocalOnlySecurity
{
    public const string CsrfHeader = "X-SigMgr-Csrf";

    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; style-src-attr 'unsafe-inline'; img-src 'self' https: data:; "
        + "connect-src 'self'; frame-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

    public static IApplicationBuilder UseLocalOnlySecurity(this IApplicationBuilder app)
    {
        return app.Use(async (context, next) =>
        {
            if (!IsLocalHost(context.Request.Host.Host))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsync("Hôte non autorisé.").ConfigureAwait(false);
                return;
            }

            IHeaderDictionary headers = context.Response.Headers;
            headers.ContentSecurityPolicy = ContentSecurityPolicy;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers.CacheControl = "no-store";

            if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
            {
                string origin = context.Request.Headers.Origin.ToString();
                bool originOk = origin.Length == 0 || (Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri) && IsLocalHost(uri.Host));
                if (context.Request.Headers[CsrfHeader] != "1" || !originOk)
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsync("Requête refusée.").ConfigureAwait(false);
                    return;
                }
            }

            await next(context).ConfigureAwait(false);
        });
    }

    internal static bool IsLocalHost(string host) =>
        string.Equals(host, "127.0.0.1", StringComparison.Ordinal)
        || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "[::1]", StringComparison.Ordinal)
        || string.Equals(host, "::1", StringComparison.Ordinal);
}
