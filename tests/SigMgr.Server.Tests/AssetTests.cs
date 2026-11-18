using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using SigMgr.Gateway;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>Images choisies sur le PC : envoi, contrôle du format, publication dans le paquet signé, passerelle.</summary>
public sealed class AssetTests
{
    /// <summary>En-tête PNG (signature + IHDR) : la console ne lit que le type et les dimensions.</summary>
    internal static byte[] Png(int width, int height)
    {
        byte[] data = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
            (byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width,
            (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height, 8, 6, 0, 0, 0, 1, 2, 3, 4];
        return data;
    }

    internal static async Task<JsonNode> Upload(HttpClient client, byte[] content)
    {
        HttpResponseMessage response = await client.PostAsync("/api/assets", new ByteArrayContent(content));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    }

    /// <summary>Ajoute un bloc image (image du PC) en tête du modèle « classique » (règle « Tous les utilisateurs »).</summary>
    internal static async Task AddImageToDefaultTemplate(HttpClient client, string source)
    {
        JsonNode template = JsonNode.Parse(await client.GetStringAsync("/api/templates/classique"))!;
        template["blocks"]!.AsArray().Insert(0, new JsonObject
        {
            ["type"] = "image",
            ["source"] = source,
            ["altText"] = "Logo Exemple",
            ["widthPx"] = 150,
            ["heightPx"] = 50,
        });
        HttpResponseMessage saved = await client.PutAsync("/api/templates/classique", new StringContent(template.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
    }

    [Fact]
    public async Task Envoi_controle_le_contenu_et_lit_les_dimensions()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();

        byte[] png = Png(300, 100);
        JsonNode stored = await Upload(client, png);
        string name = stored["name"]!.GetValue<string>();
        Assert.Matches("^[0-9a-f]{32}\\.png$", name);
        Assert.Equal("asset:" + name, stored["source"]!.GetValue<string>());
        Assert.Equal(300, stored["width"]!.GetValue<int>());
        Assert.Equal(100, stored["height"]!.GetValue<int>());
        Assert.Equal(name, (await Upload(client, png))["name"]!.GetValue<string>()); // même contenu, même nom

        // JPEG : dimensions dans le marqueur SOF0 (après un segment APP0).
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0,
            0xFF, 0xC0, 0x00, 0x11, 0x08, 0x00, 0x40, 0x00, 0xC8, 0x03, 1, 0x22, 0, 2, 0x11, 1, 3, 0x11, 1, 0xFF, 0xD9];
        JsonNode jpg = await Upload(client, jpeg);
        Assert.EndsWith(".jpg", jpg["name"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(200, jpg["width"]!.GetValue<int>());
        Assert.Equal(64, jpg["height"]!.GetValue<int>());

        HttpResponseMessage get = await client.GetAsync("/api/assets/" + name);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal("image/png", get.Content.Headers.ContentType!.MediaType);
        Assert.Equal(png, await get.Content.ReadAsByteArrayAsync());
        Assert.Equal("nosniff", get.Headers.GetValues("X-Content-Type-Options").Single());

        // Refus : faux fichier image (extension ignorée, contenu vérifié), trop gros, nom invalide, sans en-tête anti-CSRF.
        HttpResponseMessage fake = await client.PostAsync("/api/assets", new ByteArrayContent(Encoding.UTF8.GetBytes("<svg onload=alert(1)>")));
        Assert.Equal(HttpStatusCode.BadRequest, fake.StatusCode);
        Assert.Contains("PNG, JPG ou GIF", await fake.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        byte[] big = [.. Png(10, 10), .. new byte[1024 * 1024]];
        HttpResponseMessage tooBig = await client.PostAsync("/api/assets", new ByteArrayContent(big));
        Assert.Equal(HttpStatusCode.BadRequest, tooBig.StatusCode);
        Assert.Contains("1 Mo", await tooBig.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/assets/..%2Fworkspace.json")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/assets/" + new string('0', 32) + ".png")).StatusCode);
        using HttpClient foreign = server.Client(withCsrfHeader: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await foreign.PostAsync("/api/assets", new ByteArrayContent(png))).StatusCode);
    }

    [Fact]
    public async Task Image_publiee_dans_le_paquet_signe_et_resolue_par_la_passerelle()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        byte[] png = Png(150, 50);
        string name = (await Upload(client, png))["name"]!.GetValue<string>();
        await AddImageToDefaultTemplate(client, "asset:" + name);

        // Aperçu : la référence reste « asset: » (la console l'affiche via /api/assets).
        JsonNode template = JsonNode.Parse(await client.GetStringAsync("/api/templates/classique"))!;
        JsonNode preview = JsonNode.Parse(await (await client.PostAsJsonAsync("/api/preview", new { template, personId = (string?)null })).Content.ReadAsStringAsync())!;
        Assert.True(preview["ok"]!.GetValue<bool>());
        Assert.Contains("src=\"asset:" + name + "\"", preview["html"]!.GetValue<string>(), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);
        string package = Path.Combine(server.Workspace, "publications", "1", "package");
        Assert.Equal(png, File.ReadAllBytes(Path.Combine(package, "assets", name)));
        Assert.Contains("assets/" + name, File.ReadAllText(Path.Combine(package, "manifest.json")), StringComparison.Ordinal);

        // Passerelle sans adresse d'hébergement : l'image est retirée ; avec : elle pointe vers l'hébergement.
        byte[] assignments = File.ReadAllBytes(Path.Combine(package, "data", "assignments.json"));
        byte[] variants = File.ReadAllBytes(Path.Combine(package, "data", "variants.json"));
        DateTimeOffset now = DateTimeOffset.UtcNow;
        static string HtmlFor(GatewayPolicy policy, DateTimeOffset at) => policy.Variant(policy.Find("alice.martin@exemple.fr", at)!.VariantId!).Html;
        string stripped = HtmlFor(GatewayPolicy.FromFiles(assignments, variants), now);
        Assert.DoesNotContain("asset:", stripped, StringComparison.Ordinal);
        Assert.DoesNotContain("<img", stripped, StringComparison.Ordinal);
        Assert.Contains("Alice Martin", stripped, StringComparison.Ordinal);
        string hosted = HtmlFor(GatewayPolicy.FromFiles(assignments, variants, "https://www.exemple.fr/signatures"), now);
        Assert.Contains("src=\"https://www.exemple.fr/signatures/" + name + "\"", hosted, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => GatewayPolicy.FromFiles(assignments, variants, "http://www.exemple.fr/"));
        Assert.Throws<ArgumentException>(() => GatewayPolicy.FromFiles(assignments, variants, "https://x.fr/\"onerror=\""));

        // « Tester la passerelle » : l'image est servie par la console.
        HttpResponseMessage simulated = await client.PostAsJsonAsync("/api/gateway/simulate", new { from = "alice.martin@exemple.fr", scenario = "new", format = "html", message = "Bonjour" });
        string after = JsonNode.Parse(await simulated.Content.ReadAsStringAsync())!["simulation"]!["after"]!["html"]!.GetValue<string>();
        Assert.Contains("src=\"/api/assets/" + name + "\"", after, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Image_supprimee_de_la_console_bloque_la_publication()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        string name = (await Upload(client, Png(20, 20)))["name"]!.GetValue<string>();
        await AddImageToDefaultTemplate(client, "asset:" + name);
        File.Delete(Path.Combine(server.Workspace, "assets", name));

        HttpResponseMessage publish = await client.PostAsync("/api/publish", null);
        Assert.NotEqual(HttpStatusCode.OK, publish.StatusCode);
        Assert.Contains("Image introuvable", await publish.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
