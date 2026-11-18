using System;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace SigMgr.Agent;

/// <summary>Console jointe en HTTP (en mode poste : http://127.0.0.1:5080, sur le même PC).</summary>
public sealed class HttpAgentServer : IAgentServer, IDisposable
{
    public const string CsrfHeader = "X-SigMgr-Csrf";
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient client;

    public HttpAgentServer(Uri baseAddress, TimeSpan timeout)
    {
        client = new HttpClient { BaseAddress = baseAddress, Timeout = timeout };
        client.DefaultRequestHeaders.Add(CsrfHeader, "1");
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SignatureManagerAgent/0.1");
    }

    public AgentBootstrap Bootstrap() => Get<AgentBootstrap>("/api/agent/bootstrap");

    public AgentConfiguration CheckIn(AgentCheckIn checkIn) => Post<AgentConfiguration>("/api/agent/checkin", checkIn);

    public byte[] DownloadPackage(long version)
    {
        using HttpResponseMessage response = client.GetAsync("/api/agent/packages/" + version.ToString(CultureInfo.InvariantCulture)).GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();
        return response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
    }

    public void Report(AgentReport report)
    {
        using HttpResponseMessage response = client.PostAsJsonAsync("/api/agent/report", report, Json).GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();
    }

    public void Dispose() => client.Dispose();

    private T Get<T>(string path)
    {
        using HttpResponseMessage response = client.GetAsync(path).GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();
        return response.Content.ReadFromJsonAsync<T>(Json).GetAwaiter().GetResult() ?? throw new JsonException("réponse vide : " + path);
    }

    private T Post<T>(string path, object body)
    {
        using HttpResponseMessage response = client.PostAsJsonAsync(path, body, Json).GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();
        return response.Content.ReadFromJsonAsync<T>(Json).GetAwaiter().GetResult() ?? throw new JsonException("réponse vide : " + path);
    }
}
