using System.Collections.Generic;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace SigMgr.Server.Tests;

/// <summary>
/// Authentification Windows simulée (tests) : l'en-tête <see cref="Header"/> vaut « nom|SID|type » (type : Kerberos ou
/// NTLM). Sans en-tête : défi 401, comme Negotiate.
/// </summary>
internal sealed class TestWindowsAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string Header = "X-Test-Windows-User";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string value = Request.Headers[Header].ToString();
        if (value.Length == 0)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        string[] parts = value.Split('|');
        var claims = new List<Claim> { new(ClaimTypes.Name, parts[0]) };
        if (parts.Length > 1 && parts[1].Length > 0)
        {
            claims.Add(new Claim(ClaimTypes.PrimarySid, parts[1]));
        }

        var identity = new ClaimsIdentity(claims, parts.Length > 2 ? parts[2] : "Kerberos");
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}
