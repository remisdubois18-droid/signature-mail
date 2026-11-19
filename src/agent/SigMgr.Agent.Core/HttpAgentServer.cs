using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace SigMgr.Agent;

/// <summary>Résultat d'un enrôlement auprès d'une console partagée.</summary>
public enum EnrollmentOutcome
{
    /// <summary>Rien à faire (mode poste, ou poste déjà enrôlé).</summary>
    NotNeeded,
    Enrolled,

    /// <summary>La console a refusé la clé d'enrôlement.</summary>
    KeyRefused,

    /// <summary>Le certificat présenté ne correspond pas à l'empreinte donnée à l'installation.</summary>
    CertificateMismatch,

    /// <summary>Console injoignable pour l'instant : nouvel essai au prochain cycle.</summary>
    Unreachable,
}

/// <summary>
/// Console jointe en HTTP(S). En mode poste : http://127.0.0.1:5080 sur le même PC, sans identifiant.
/// Avec une console partagée (mode serveur) : HTTPS ; certificat accepté s'il est reconnu par Windows, ou s'il correspond à
/// l'empreinte SHA-256 donnée à l'installation (certificat auto-signé) ; enrôlement au premier contact avec la clé
/// d'enrôlement, puis secret propre au poste présenté à chaque échange (<c>Authorization: Bearer identifiant.secret</c>).
/// </summary>
public sealed class HttpAgentServer : IAgentServer, IDisposable
{
    public const string CsrfHeader = "X-SigMgr-Csrf";
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient client;
    private readonly string? stateDirectory;
    private readonly Action<string>? log;
    private bool refusedLogged;
    private bool certificateMismatch;

    public HttpAgentServer(Uri baseAddress, TimeSpan timeout)
        : this(baseAddress, timeout, null, null, null)
    {
    }

    /// <param name="stateDirectory">Dossier de l'agent (identifiants du poste) ; <c>null</c> : aucun identifiant (mode poste).</param>
    /// <param name="certificatePin">Empreinte SHA-256 du certificat de la console (auto-signé), ou <c>null</c>.</param>
    /// <param name="log">Messages destinés à l'utilisateur (poste refusé, certificat inattendu).</param>
    public HttpAgentServer(Uri baseAddress, TimeSpan timeout, string? stateDirectory, string? certificatePin, Action<string>? log)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        this.stateDirectory = stateDirectory;
        this.log = log;
        string? pin = AgentCredentials.NormalizePin(certificatePin);
        var handler = new HttpClientHandler();
        if (pin is not null)
        {
            handler.ServerCertificateCustomValidationCallback = (_, certificate, _, errors) =>
            {
                bool accepted = errors == SslPolicyErrors.None
                    || (certificate is not null && string.Equals(Convert.ToHexString(SHA256.HashData(certificate.RawData)), pin, StringComparison.Ordinal));
                certificateMismatch = !accepted;
                return accepted;
            };
        }

        client = new HttpClient(handler, disposeHandler: true) { BaseAddress = baseAddress, Timeout = timeout };
        client.DefaultRequestHeaders.Add(CsrfHeader, "1");
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SignatureManagerAgent/0.1");
        if (stateDirectory is not null)
        {
            AgentCredentials.EnsureAgentId(stateDirectory);
        }
    }

    public AgentBootstrap Bootstrap() => Get<AgentBootstrap>("/api/agent/bootstrap");

    public AgentConfiguration CheckIn(AgentCheckIn checkIn) => Post<AgentConfiguration>("/api/agent/checkin", checkIn);

    public byte[] DownloadPackage(long version)
    {
        using HttpResponseMessage response = Send(new HttpRequestMessage(HttpMethod.Get, "/api/agent/packages/" + version.ToString(CultureInfo.InvariantCulture)));
        return response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
    }

    public void Report(AgentReport report)
    {
        using HttpResponseMessage response = Send(new HttpRequestMessage(HttpMethod.Post, "/api/agent/report") { Content = JsonContent.Create(report, options: Json) });
    }

    /// <summary>
    /// Enrôle le poste si une clé d'enrôlement est en attente (installation avec <c>--cle</c>) : la console renvoie le secret
    /// du poste, conservé chiffré ; la clé est alors oubliée.
    /// </summary>
    public EnrollmentOutcome Enroll()
    {
        if (stateDirectory is null)
        {
            return EnrollmentOutcome.NotNeeded;
        }

        AgentCredentials credentials = AgentCredentials.Load(stateDirectory);
        if (string.IsNullOrEmpty(credentials.EnrollmentKey))
        {
            return EnrollmentOutcome.NotNeeded;
        }

        string agentId = AgentCredentials.EnsureAgentId(stateDirectory);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/agent/enroll")
            {
                Content = JsonContent.Create(new { AgentId = agentId, Machine = Environment.MachineName, User = Environment.UserName, Key = credentials.EnrollmentKey }, options: Json),
            };
            using HttpResponseMessage response = client.Send(request);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                return EnrollmentOutcome.KeyRefused;
            }

            response.EnsureSuccessStatusCode();
            EnrollResponse? body = response.Content.ReadFromJsonAsync<EnrollResponse>(Json).GetAwaiter().GetResult();
            if (body is null || string.IsNullOrEmpty(body.Secret) || body.AgentId != agentId)
            {
                return EnrollmentOutcome.Unreachable;
            }

            credentials.Secret = body.Secret;
            credentials.EnrollmentKey = null;
            credentials.Save(stateDirectory);
            log?.Invoke("Poste enregistré auprès de la console.");
            return EnrollmentOutcome.Enrolled;
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Threading.Tasks.TaskCanceledException or JsonException)
        {
            return certificateMismatch ? EnrollmentOutcome.CertificateMismatch : EnrollmentOutcome.Unreachable;
        }
    }

    public void Dispose() => client.Dispose();

    private T Get<T>(string path)
    {
        using HttpResponseMessage response = Send(new HttpRequestMessage(HttpMethod.Get, path));
        return response.Content.ReadFromJsonAsync<T>(Json).GetAwaiter().GetResult() ?? throw new JsonException("réponse vide : " + path);
    }

    private T Post<T>(string path, object body)
    {
        using HttpResponseMessage response = Send(new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body, options: Json) });
        return response.Content.ReadFromJsonAsync<T>(Json).GetAwaiter().GetResult() ?? throw new JsonException("réponse vide : " + path);
    }

    /// <summary>Envoie une requête avec le secret du poste (après enrôlement si nécessaire) ; erreur HTTP : exception.</summary>
    private HttpResponseMessage Send(HttpRequestMessage request)
    {
        using (request)
        {
            if (stateDirectory is not null)
            {
                if (Enroll() == EnrollmentOutcome.KeyRefused)
                {
                    Refused("La console refuse la clé d'enrôlement de ce poste : réinstallez l'agent avec la commande affichée dans la console.");
                }

                AgentCredentials credentials = AgentCredentials.Load(stateDirectory);
                if (!string.IsNullOrEmpty(credentials.Secret))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AgentState.Load(stateDirectory).AgentId + "." + credentials.Secret);
                }
            }

            HttpResponseMessage response;
            try
            {
                response = client.Send(request);
            }
            catch (HttpRequestException) when (certificateMismatch)
            {
                Refused("Le certificat de la console ne correspond pas à l'empreinte donnée à l'installation : la console a changé de certificat, "
                    + "ou un autre serveur se fait passer pour elle. Réinstallez l'agent avec la commande affichée dans la console.");
                throw;
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                response.Dispose();
                Refused("Ce poste n'est pas (ou plus) autorisé par la console : réinstallez l'agent avec la commande affichée dans la console (clé d'enrôlement).");
                throw new HttpRequestException("Poste non autorisé par la console.", null, HttpStatusCode.Unauthorized);
            }

            refusedLogged = false;
            try
            {
                response.EnsureSuccessStatusCode();
            }
            catch
            {
                response.Dispose();
                throw;
            }

            return response;
        }
    }

    private void Refused(string message)
    {
        if (!refusedLogged)
        {
            refusedLogged = true;
            log?.Invoke(message);
        }
    }

    private sealed record EnrollResponse(string AgentId, string Secret);
}
