using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using SigMgr.Server;
using SigMgr.Server.Security;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>Démarre le vrai serveur (Kestrel, port libre) sur un espace de travail temporaire.</summary>
public sealed class ServerFixture : IAsyncLifetime
{
    public string Workspace { get; } = Path.Combine(Path.GetTempPath(), "sigmgr-server-" + Guid.NewGuid().ToString("N"));

    public WebApplication App { get; private set; } = null!;

    public Uri BaseAddress { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        App = ServerApp.Build(new ServerOptions { Port = 0, WorkspaceDirectory = Workspace, OpenBrowser = false });
        await App.StartAsync();
        BaseAddress = new Uri(App.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
    }

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        try
        {
            Directory.Delete(Workspace, recursive: true);
        }
        catch (IOException)
        {
            // best effort
        }
    }

    /// <summary>Client « console » : envoie l'en-tête anti-CSRF comme le fait l'interface.</summary>
    public HttpClient Client(bool withCsrfHeader = true)
    {
        var client = new HttpClient { BaseAddress = BaseAddress };
        if (withCsrfHeader)
        {
            client.DefaultRequestHeaders.Add(LocalOnlySecurity.CsrfHeader, "1");
        }

        return client;
    }
}
