using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using SigMgr.Server.Security;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>Console partagée (mode serveur) : HTTPS, premier compte, connexion, blocage, anti-CSRF, administrateurs, sauvegardes.</summary>
public sealed class ServerModeTests
{
    private static async Task<JsonNode> Json(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    private static async Task<ServerModeFixture> Start()
    {
        var server = new ServerModeFixture();
        await server.InitializeAsync();
        return server;
    }

    [Fact]
    public async Task Api_fermee_sans_connexion_console_et_certificat_publics()
    {
        await using ServerModeFixture server = await Start();
        using HttpClient client = server.Browser();

        JsonNode session = JsonNode.Parse(await client.GetStringAsync("/api/session"))!;
        Assert.Equal("serveur", session["mode"]!.GetValue<string>());
        Assert.False(session["authenticated"]!.GetValue<bool>());
        Assert.True(session["setupRequired"]!.GetValue<bool>());
        Assert.Null(session["csrf"]);

        foreach (string path in new[] { "/api/status", "/api/directory", "/api/templates", "/api/agents", "/api/admins", "/api/security", "/api/backups" })
        {
            HttpResponseMessage refused = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
            Assert.True((await Json(refused))["login"]!.GetValue<bool>());
        }

        HttpResponseMessage page = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("script-src 'self'", page.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/assets/app.js")).StatusCode);

        byte[] cer = await client.GetByteArrayAsync("/certificat.cer");
        Assert.Equal(server.Server.Certificate.RawData, cer);
    }

    [Fact]
    public async Task Nom_de_serveur_etranger_refuse()
    {
        await using ServerModeFixture server = await Start();
        using HttpClient client = server.Browser();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Host = "pirate.example";
        HttpResponseMessage response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Premier_compte_exige_le_code_d_installation()
    {
        await using ServerModeFixture server = await Start();
        using HttpClient client = server.Browser();
        client.DefaultRequestHeaders.Add(LocalOnlySecurity.CsrfHeader, "1");
        Assert.True(File.Exists(server.Server.Layout.SetupCodeFile));

        HttpResponseMessage wrongCode = await client.PostAsJsonAsync("/api/session/setup", new { code = "AAAA-BBBB-CCCC", login = "admin", password = ServerModeFixture.AdminPassword });
        Assert.Equal(HttpStatusCode.Forbidden, wrongCode.StatusCode);

        HttpResponseMessage weak = await client.PostAsJsonAsync("/api/session/setup", new { code = server.SetupCode(), login = "admin", password = "court" });
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        Assert.Contains("12 caractères", (await Json(weak))["message"]!.GetValue<string>(), StringComparison.Ordinal);

        // Code saisi en minuscules et sans tirets : accepté.
        string relaxed = server.SetupCode().Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
        HttpResponseMessage ok = await client.PostAsJsonAsync("/api/session/setup", new { code = relaxed, login = "admin", displayName = "Alice", password = ServerModeFixture.AdminPassword });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        string cookie = ok.Headers.GetValues("Set-Cookie").Single();
        Assert.StartsWith(SessionManager.CookieName + "=", cookie, StringComparison.Ordinal);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(server.Server.Layout.SetupCodeFile));

        // Le mot de passe n'est conservé que sous forme d'empreinte PBKDF2.
        string stored = await File.ReadAllTextAsync(Path.Combine(server.Server.Layout.DataDirectory, "securite", "administrateurs.json"));
        Assert.DoesNotContain(ServerModeFixture.AdminPassword, stored, StringComparison.Ordinal);
        Assert.Contains("pbkdf2-sha256$600000$", stored, StringComparison.Ordinal);

        using HttpClient other = server.Browser();
        other.DefaultRequestHeaders.Add(LocalOnlySecurity.CsrfHeader, "1");
        HttpResponseMessage second = await other.PostAsJsonAsync("/api/session/setup", new { code = "AAAA-BBBB-CCCC", login = "intrus", password = ServerModeFixture.AdminPassword });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Connexion_blocage_apres_cinq_echecs_puis_deblocage()
    {
        await using ServerModeFixture server = await Start();
        using HttpClient admin = await server.FirstAdmin();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admins", new { login = "bruno", displayName = "Bruno", password = "autre phrase de passe" })).StatusCode);

        using HttpClient client = server.Browser();
        client.DefaultRequestHeaders.Add(LocalOnlySecurity.CsrfHeader, "1");
        HttpResponseMessage unknown = await client.PostAsJsonAsync("/api/session/login", new { login = "personne", password = "x" });
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal("Identifiant ou mot de passe incorrect.", (await Json(unknown))["message"]!.GetValue<string>());

        for (int i = 1; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/session/login", new { login = "bruno", password = "mauvais " + i })).StatusCode);
        }

        Assert.Equal((HttpStatusCode)423, (await client.PostAsJsonAsync("/api/session/login", new { login = "bruno", password = "mauvais 5" })).StatusCode);
        // Bloqué même avec le bon mot de passe.
        Assert.Equal((HttpStatusCode)423, (await client.PostAsJsonAsync("/api/session/login", new { login = "BRUNO", password = "autre phrase de passe" })).StatusCode);

        JsonNode list = await Json(await admin.GetAsync("/api/admins"));
        JsonNode bruno = list.AsArray().Single(a => a!["login"]!.GetValue<string>() == "bruno")!;
        Assert.True(bruno["locked"]!.GetValue<bool>());
        Assert.Null(bruno["passwordHash"]);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/api/admins/" + bruno["id"]!.GetValue<string>() + "/unlock", null)).StatusCode);

        using HttpClient again = await server.Login("bruno", "autre phrase de passe");
        JsonNode session = JsonNode.Parse(await again.GetStringAsync("/api/session"))!;
        Assert.Equal("Bruno", session["user"]!["displayName"]!.GetValue<string>());

        JsonNode journal = await Json(await admin.GetAsync("/api/security/journal"));
        IEnumerable<string> kinds = journal.AsArray().Select(e => e!["kind"]!.GetValue<string>());
        Assert.Contains("compte-bloque", kinds);
        Assert.Contains("connexion-refusee", kinds);
        Assert.Contains("compte-debloque", kinds);
    }

    [Fact]
    public async Task Modification_exige_le_jeton_de_la_session_et_l_origine_de_la_console()
    {
        await using ServerModeFixture server = await Start();
        using HttpClient admin = await server.FirstAdmin();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/api/publish", null)).StatusCode);

        // Jeton générique « 1 » (mode poste) refusé en mode serveur une fois connecté.
        using var generic = new HttpRequestMessage(HttpMethod.Post, "/api/publish");
        generic.Headers.Remove(LocalOnlySecurity.CsrfHeader);
        generic.Headers.TryAddWithoutValidation(LocalOnlySecurity.CsrfHeader, "1");
        string token = admin.DefaultRequestHeaders.GetValues(LocalOnlySecurity.CsrfHeader).Single();
        admin.DefaultRequestHeaders.Remove(LocalOnlySecurity.CsrfHeader);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.SendAsync(generic)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync("/api/publish", null)).StatusCode);

        using var foreign = new HttpRequestMessage(HttpMethod.Post, "/api/publish");
        foreign.Headers.Add(LocalOnlySecurity.CsrfHeader, token);
        foreign.Headers.Add("Origin", "https://pirate.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.SendAsync(foreign)).StatusCode);

        using var sameOrigin = new HttpRequestMessage(HttpMethod.Post, "/api/publish");
        sameOrigin.Headers.Add(LocalOnlySecurity.CsrfHeader, token);
        sameOrigin.Headers.Add("Origin", server.BaseAddress.GetLeftPart(UriPartial.Authority));
        Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(sameOrigin)).StatusCode);
    }

    [Fact]
    public async Task Gestion_des_administrateurs_et_mots_de_passe()
    {
        await using ServerModeFixture server = await Start();
        using HttpClient admin = await server.FirstAdmin();
        string myId = JsonNode.Parse(await admin.GetStringAsync("/api/session"))!["user"]!["id"]!.GetValue<string>();

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/admins", new { login = "x y", password = "phrase de passe correcte" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/admins", new { login = "admin", password = "phrase de passe correcte" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/admins", new { login = "claire", password = "claire-claire-2026" })).StatusCode);
        JsonNode claire = await Json(await admin.PostAsJsonAsync("/api/admins", new { login = "claire", displayName = "Claire", password = "phrase de passe correcte" }));
        string claireId = claire["id"]!.GetValue<string>();

        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync("/api/admins/" + myId)).StatusCode);

        using HttpClient claireSession = await server.Login("claire", "phrase de passe correcte");
        // Réinitialisation par un autre administrateur : les sessions de Claire sont fermées.
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/admins/" + claireId + "/password", new { password = "nouvelle phrase de passe" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await claireSession.GetAsync("/api/status")).StatusCode);

        using HttpClient claireAgain = await server.Login("claire", "nouvelle phrase de passe");
        Assert.Equal(HttpStatusCode.BadRequest, (await claireAgain.PostAsJsonAsync("/api/session/password", new { current = "faux", password = "encore une autre phrase" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await claireAgain.PostAsJsonAsync("/api/session/password", new { current = "nouvelle phrase de passe", password = "encore une autre phrase" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await claireAgain.GetAsync("/api/status")).StatusCode);

        // Claire supprime l'administratrice d'origine ; elle ne peut pas supprimer le dernier compte (le sien).
        Assert.Equal(HttpStatusCode.OK, (await claireAgain.DeleteAsync("/api/admins/" + myId)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/status")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await claireAgain.DeleteAsync("/api/admins/" + claireId)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await claireAgain.PostAsync("/api/session/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await claireAgain.GetAsync("/api/status")).StatusCode);
    }

    [Fact]
    public async Task Sauvegarde_a_la_demande_telechargee_puis_restauree()
    {
        await using ServerModeFixture server = await Start();
        using HttpClient admin = await server.FirstAdmin();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/api/publish", null)).StatusCode);

        JsonNode created = await Json(await admin.PostAsync("/api/backups", null));
        string name = created["name"]!.GetValue<string>();
        Assert.StartsWith("sauvegarde-", name, StringComparison.Ordinal);
        JsonNode list = await Json(await admin.GetAsync("/api/backups"));
        Assert.Contains(list.AsArray(), b => b!["name"]!.GetValue<string>() == name);
        // La sauvegarde automatique du jour est faite au démarrage.
        Assert.Contains(list.AsArray(), b => b!["automatic"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/backups/..%2Fserveur.json")).StatusCode);

        byte[] zip = await admin.GetByteArrayAsync("/api/backups/" + name);
        using (var archive = new ZipArchive(new MemoryStream(zip)))
        {
            Assert.NotNull(archive.GetEntry("workspace.json"));
            Assert.NotNull(archive.GetEntry("securite/administrateurs.json"));
            Assert.NotNull(archive.GetEntry("publications/1/summary.json"));
            Assert.DoesNotContain(archive.Entries, e => e.FullName.EndsWith(".tmp", StringComparison.Ordinal));
        }

        string archivePath = Path.Combine(server.Root, "copie.zip");
        await File.WriteAllBytesAsync(archivePath, zip);
        string target = Path.Combine(server.Root, "restauration", "donnees");
        Directory.CreateDirectory(target);
        await File.WriteAllTextAsync(Path.Combine(target, "ancien.txt"), "ancien");
        string? previous = BackupManager.Restore(archivePath, target);
        Assert.True(File.Exists(Path.Combine(target, "publications", "1", "summary.json")));
        Assert.True(File.Exists(Path.Combine(previous!, "ancien.txt")));
    }

    [Fact]
    public async Task Mode_poste_inchange_session_ouverte_et_ecrans_d_administration_absents()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        JsonNode session = JsonNode.Parse(await client.GetStringAsync("/api/session"))!;
        Assert.Equal("poste", session["mode"]!.GetValue<string>());
        Assert.True(session["authenticated"]!.GetValue<bool>());
        Assert.Equal("1", session["csrf"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/admins")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/security")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/agent/enroll", new { agentId = new string('a', 32), key = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/certificat.cer")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/agent/bootstrap")).StatusCode);
    }
}
