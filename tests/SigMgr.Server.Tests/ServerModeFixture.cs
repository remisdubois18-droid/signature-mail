using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using SigMgr.Server.Security;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>Console en mode serveur (HTTPS, certificat auto-signé créé au démarrage, comptes) sur 127.0.0.1, port libre.</summary>
public sealed class ServerModeFixture : IAsyncLifetime
{
    public const string AdminPassword = "une phrase de passe solide";

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "sigmgr-serveur-" + Guid.NewGuid().ToString("N"));

    public WebApplication App { get; private set; } = null!;

    public Uri BaseAddress { get; private set; } = null!;

    public ServerContext Server { get; private set; } = null!;

    /// <summary>Empreinte du certificat, sans séparateurs (comparaison).</summary>
    public string Pin => Server.Thumbprint.Replace(":", string.Empty, StringComparison.Ordinal);

    /// <summary>
    /// Vrai : authentification Windows réelle (Negotiate). Faux (par défaut) : <see cref="TestWindowsAuthentication"/>, qui
    /// lit l'en-tête <see cref="TestWindowsAuthentication.Header"/> (pas de domaine ni de Kerberos ici).
    /// </summary>
    public bool RealWindowsAuthentication { get; init; }

    public async ValueTask InitializeAsync()
    {
        var options = new ServerOptions { Mode = ConsoleMode.Serveur, ServerRoot = Root, Port = 0, PortGiven = true, BindAddress = IPAddress.Loopback, OpenBrowser = false };
        if (!RealWindowsAuthentication)
        {
            options.WindowsAuthentication = builder =>
                builder.AddScheme<AuthenticationSchemeOptions, TestWindowsAuthentication>(ServerApp.WindowsScheme, _ => { });
        }

        Server = ServerApp.PrepareServer(options, _ => { });
        options.Server = Server;
        App = ServerApp.Build(options);
        await App.StartAsync();
        Uri listening = new(App.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        BaseAddress = new Uri("https://127.0.0.1:" + listening.Port);
    }

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        Server.Certificate.Dispose();
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // best effort
        }
    }

    public string SetupCode() => File.ReadAllLines(Server.Layout.SetupCodeFile).Last(l => l.Trim().Length > 0).Trim();

    /// <summary>Navigateur simulé : cookies conservés, certificat de la console accepté par son empreinte (comme l'agent).</summary>
    public HttpClient Browser(CookieContainer? cookies = null)
    {
        var handler = new HttpClientHandler
        {
            CookieContainer = cookies ?? new CookieContainer(),
            ServerCertificateCustomValidationCallback = (_, certificate, _, _) =>
                certificate is not null && Convert.ToHexString(SHA256.HashData(certificate.RawData)) == Pin,
        };
        return new HttpClient(handler) { BaseAddress = BaseAddress };
    }

    /// <summary>Crée le premier administrateur (avec le code) et renvoie un client connecté, avec son jeton anti-CSRF.</summary>
    public async Task<HttpClient> FirstAdmin(string login = "admin")
    {
        HttpClient client = Browser();
        client.DefaultRequestHeaders.Add(LocalOnlySecurity.CsrfHeader, "1");
        HttpResponseMessage setup = await client.PostAsJsonAsync("/api/session/setup", new { code = SetupCode(), login, displayName = "Administratrice", password = AdminPassword });
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        await UseSessionCsrf(client);
        return client;
    }

    public async Task<HttpClient> Login(string login, string password)
    {
        HttpClient client = Browser();
        client.DefaultRequestHeaders.Add(LocalOnlySecurity.CsrfHeader, "1");
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/session/login", new { login, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await UseSessionCsrf(client);
        return client;
    }

    public static async Task UseSessionCsrf(HttpClient client)
    {
        JsonNode session = JsonNode.Parse(await client.GetStringAsync("/api/session"))!;
        client.DefaultRequestHeaders.Remove(LocalOnlySecurity.CsrfHeader);
        client.DefaultRequestHeaders.Add(LocalOnlySecurity.CsrfHeader, session["csrf"]!.GetValue<string>());
    }
}
