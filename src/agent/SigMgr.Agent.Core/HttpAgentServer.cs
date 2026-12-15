using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SigMgr.Agent;

/// <summary>Réponse de la console relayée telle quelle à la fenêtre « Mes coordonnées » (voir <see cref="DetailsRelay"/>).</summary>
/// <param name="StatusCode">Code HTTP de la console.</param>
/// <param name="ContentType">Type du contenu (null : aucun).</param>
/// <param name="Body">Contenu de la réponse.</param>
/// <param name="Headers">En-têtes de sécurité repris de la console (liste fermée : <see cref="HttpAgentServer.RelayedHeaders"/>).</param>
public sealed record RelayedResponse(int StatusCode, string? ContentType, byte[] Body, IReadOnlyList<KeyValuePair<string, string>> Headers);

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
public sealed class HttpAgentServer : IAgentServer, IAgentIdentityServer, IDisposable
{
    /// <summary>Identifiant et secret du poste quand l'en-tête Authorization sert à l'authentification Windows.</summary>
    public const string AgentAuthHeader = "X-SigMgr-Agent-Auth";

    public const string CsrfHeader = "X-SigMgr-Csrf";

    /// <summary>Identifiant du poste présenté à la console en mode poste (sans secret) pour « Mes coordonnées ».</summary>
    public const string AgentHeader = "X-SigMgr-Agent";

    /// <summary>Page « Mes coordonnées » servie par la console (fichiers statiques, sans identification).</summary>
    public const string DetailsPagePrefix = "/moi/";

    /// <summary>Coordonnées de la personne (lecture et enregistrement).</summary>
    public const string DetailsApiPath = "/api/agent/coordonnees";

    /// <summary>Aperçu de la signature avec les coordonnées saisies (sans enregistrer).</summary>
    public const string DetailsPreviewPath = "/api/agent/coordonnees/apercu";

    /// <summary>
    /// En-têtes de la console repris par le relais (liste fermée : jamais de cookie ni de HSTS, qui n'ont pas de sens pour
    /// la page locale en http://127.0.0.1).
    /// </summary>
    public static IReadOnlyList<string> RelayedHeaders { get; } = ["Content-Security-Policy", "X-Content-Type-Options", "Referrer-Policy", "Cache-Control"];

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient client;
    private readonly Uri baseAddress;
    private readonly TimeSpan timeout;
    private readonly string? pin;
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
        this.baseAddress = baseAddress;
        this.timeout = timeout;
        pin = AgentCredentials.NormalizePin(certificatePin);
        client = new HttpClient(CreateHandler(), disposeHandler: true) { BaseAddress = baseAddress, Timeout = timeout };
        client.DefaultRequestHeaders.Add(CsrfHeader, "1");
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SignatureManagerAgent/0.1");
        if (stateDirectory is not null)
        {
            AgentCredentials.EnsureAgentId(stateDirectory);
        }
    }

    /// <summary>
    /// Tests seulement : en-têtes ajoutés à la preuve de session Windows (aucun domaine ni Kerberos dans les tests ; la
    /// console de test les lit à la place de Negotiate).
    /// </summary>
    internal IDictionary<string, string> IdentityTestHeaders { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Prouve à la console (console partagée) la session Windows ouverte : authentification Windows (Kerberos) avec le
    /// compte de la session, sans mot de passe ; le poste est identifié par son secret. <c>null</c> si la console est
    /// injoignable ou si la preuve a échoué (message noté une fois).
    /// </summary>
    public AgentIdentityResponse? VerifyWindowsUser()
    {
        if (stateDirectory is null || AgentCredentials.Load(stateDirectory).Secret is not { Length: > 0 } secret)
        {
            return null;
        }

        HttpClientHandler handler = CreateHandler();
        handler.UseDefaultCredentials = true; // compte Windows de la session (Negotiate : Kerberos)
        using var windows = new HttpClient(handler, disposeHandler: true) { BaseAddress = baseAddress, Timeout = timeout };
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/agent/identity") { Content = new ByteArrayContent([]) };
        request.Headers.Add(CsrfHeader, "1");
        request.Headers.UserAgent.ParseAdd("SignatureManagerAgent/0.1");
        request.Headers.Add(AgentAuthHeader, AgentState.Load(stateDirectory).AgentId + "." + secret);
        foreach ((string name, string value) in IdentityTestHeaders)
        {
            request.Headers.Add(name, value);
        }

        try
        {
            using HttpResponseMessage response = windows.Send(request);
            AgentIdentityResponse? body = null;
            try
            {
                body = response.Content.ReadFromJsonAsync<AgentIdentityResponse>(Json).GetAwaiter().GetResult();
            }
            catch (JsonException)
            {
                // Réponse sans corps (401 : Kerberos indisponible).
            }

            if (response.IsSuccessStatusCode && body is not null)
            {
                return body;
            }

            Refused(body?.Message ?? "La console n'a pas pu vérifier la session Windows de ce PC (PC hors du domaine, ou console appelée par son adresse IP) : "
                + "seules les boîtes partagées reçoivent leur signature.");
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or NotSupportedException)
        {
            return null;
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
        // Réinstallation : le secret actuel prouve que c'est bien ce poste (la clé seule ne suffit pas à reprendre un
        // identifiant déjà enrôlé).
        string? previous = string.IsNullOrEmpty(credentials.Secret) ? null : credentials.Secret;
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "/api/agent/enroll")
                {
                    Content = JsonContent.Create(new { AgentId = agentId, Machine = Environment.MachineName, User = Environment.UserName, Key = credentials.EnrollmentKey, PreviousSecret = previous }, options: Json),
                };
                using HttpResponseMessage response = client.Send(request);
                if (response.StatusCode == HttpStatusCode.TooManyRequests && previous is not null)
                {
                    return EnrollmentOutcome.NotNeeded; // poste déjà enregistré : il garde son secret, nouvel essai plus tard
                }

                if (response.StatusCode == HttpStatusCode.Forbidden && previous is not null)
                {
                    // Clé refusée (vague terminée, clé changée) alors que le poste est déjà enregistré : il garde son
                    // enregistrement actuel et oublie la clé (le script d'ouverture de session peut garder une ancienne clé).
                    credentials.EnrollmentKey = null;
                    credentials.Save(stateDirectory);
                    log?.Invoke("Clé d'enrôlement refusée (expirée ou changée) : le poste garde son enregistrement actuel.");
                    return EnrollmentOutcome.NotNeeded;
                }

                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                {
                    return EnrollmentOutcome.KeyRefused;
                }

                if (response.StatusCode == HttpStatusCode.Conflict && attempt == 0)
                {
                    // La console connaît cet identifiant sous un autre secret (secret perdu ou illisible : mot de passe
                    // Windows réinitialisé, profil restauré ; autre console à la même adresse ; console restaurée) : le
                    // poste prend une nouvelle identité et s'enregistre comme nouveau poste. L'ancienne ligne de « Postes »
                    // restera sans nouvelles (alerte habituelle) jusqu'à son retrait.
                    agentId = AgentCredentials.RenewAgentId(stateDirectory);
                    previous = null;
                    log?.Invoke("La console connaissait déjà ce poste sous une autre identité : nouvel enregistrement.");
                    continue;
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
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Threading.Tasks.TaskCanceledException or JsonException)
        {
            return certificateMismatch ? EnrollmentOutcome.CertificateMismatch : EnrollmentOutcome.Unreachable;
        }
    }

    /// <summary>
    /// Relais de la fenêtre « Mes coordonnées » : transmet une requête de la page locale à la console, avec l'identité du
    /// poste (secret du poste en console partagée, en-tête <see cref="AgentHeader"/> en mode poste), et rend la réponse
    /// telle quelle (erreurs comprises : la page affiche le message de la console). Seules la page (<c>/moi/…</c>) et les
    /// adresses des coordonnées sont relayées (<see cref="IsRelayPath"/>).
    /// </summary>
    /// <exception cref="ArgumentException">Adresse non relayée.</exception>
    /// <exception cref="HttpRequestException">Console injoignable (ou certificat inattendu).</exception>
    public async Task<RelayedResponse> RelayAsync(HttpMethod method, string pathAndQuery, byte[]? body, string? contentType, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(method);
        if (!IsRelayPath(pathAndQuery))
        {
            throw new ArgumentException("Adresse non relayée vers la console : " + pathAndQuery, nameof(pathAndQuery));
        }

        using var request = new HttpRequestMessage(method, new Uri(pathAndQuery, UriKind.Relative));
        if (body is not null)
        {
            request.Content = new ByteArrayContent(body);
            if (contentType is not null && MediaTypeHeaderValue.TryParse(contentType, out MediaTypeHeaderValue? type))
            {
                request.Content.Headers.ContentType = type;
            }
        }

        Authorize(request);
        if (stateDirectory is not null)
        {
            request.Headers.Add(AgentHeader, AgentState.Load(stateDirectory).AgentId);
        }

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException) when (certificateMismatch)
        {
            Refused(CertificateMismatchMessage);
            throw;
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                Refused(NotAuthorizedMessage);
            }

            byte[] content = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            var headers = new List<KeyValuePair<string, string>>();
            foreach (string name in RelayedHeaders)
            {
                if (response.Headers.TryGetValues(name, out IEnumerable<string>? values) || response.Content.Headers.TryGetValues(name, out values))
                {
                    headers.Add(new KeyValuePair<string, string>(name, string.Join(", ", values)));
                }
            }

            return new RelayedResponse((int)response.StatusCode, response.Content.Headers.ContentType?.ToString(), content, headers);
        }
    }

    /// <summary>
    /// Adresse que le relais « Mes coordonnées » peut transmettre : la page (<c>/moi/</c> et ses fichiers, caractères simples
    /// seulement, sans <c>..</c>) ou exactement l'une des deux adresses des coordonnées. Jamais d'adresse absolue (autre
    /// serveur) ni d'autre partie de l'API.
    /// </summary>
    public static bool IsRelayPath(string? pathAndQuery)
    {
        if (string.IsNullOrEmpty(pathAndQuery) || pathAndQuery.Length > 512)
        {
            return false;
        }

        if (pathAndQuery is DetailsApiPath or DetailsPreviewPath)
        {
            return true;
        }

        int question = pathAndQuery.IndexOf('?', StringComparison.Ordinal);
        string path = question < 0 ? pathAndQuery : pathAndQuery[..question];
        string query = question < 0 ? string.Empty : pathAndQuery[(question + 1)..];
        return path.StartsWith(DetailsPagePrefix, StringComparison.Ordinal)
            && !path.Contains("..", StringComparison.Ordinal)
            && !path.Contains("//", StringComparison.Ordinal)
            && path.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '.' or '-' or '_')
            && query.All(c => char.IsAsciiLetterOrDigit(c) || c is '=' or '&' or '.' or '-' or '_');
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
            Authorize(request);
            HttpResponseMessage response;
            try
            {
                response = client.Send(request);
            }
            catch (HttpRequestException) when (certificateMismatch)
            {
                Refused(CertificateMismatchMessage);
                throw;
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                response.Dispose();
                Refused(NotAuthorizedMessage);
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

    private const string CertificateMismatchMessage =
        "Le certificat de la console ne correspond pas à l'empreinte donnée à l'installation : la console a changé de certificat, "
        + "ou un autre serveur se fait passer pour elle. Réinstallez l'agent avec la commande affichée dans la console.";

    private const string NotAuthorizedMessage =
        "Ce poste n'est pas (ou plus) autorisé par la console : réinstallez l'agent avec la commande affichée dans la console (clé d'enrôlement).";

    /// <summary>Identifie le poste auprès de la console : enrôlement si nécessaire, puis secret du poste (console partagée).</summary>
    private void Authorize(HttpRequestMessage request)
    {
        if (stateDirectory is null)
        {
            return;
        }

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

    /// <summary>Client vers la console : certificat reconnu par Windows, ou empreinte donnée à l'installation.</summary>
    private HttpClientHandler CreateHandler()
    {
        var handler = new HttpClientHandler();
        if (pin is not null)
        {
            string expected = pin;
            handler.ServerCertificateCustomValidationCallback = (_, certificate, _, errors) =>
            {
                bool accepted = errors == SslPolicyErrors.None
                    || (certificate is not null && string.Equals(Convert.ToHexString(SHA256.HashData(certificate.RawData)), expected, StringComparison.Ordinal));
                certificateMismatch = !accepted;
                return accepted;
            };
        }

        return handler;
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
