using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using SigMgr.Agent;
using SigMgr.Gateway;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// Complément ajouté sous la signature que la personne a écrite elle-même dans Outlook (demande du 2026-11-20) : le haut
/// de sa signature n'est jamais modifié, l'ancien logo qu'elle avait recopié est retiré quand le poste le reconnaît, et la
/// bannière de la campagne s'ajoute dessous.
/// </summary>
public sealed class ComplementSignatureTests
{
    private const string Account = "jordan.markut@montlucon.example";
    private const string Personal = "Jordan MARKUT";

    private sealed class FakeOutlook : IOutlookHost
    {
        public Dictionary<string, string> Settings { get; } = new(StringComparer.Ordinal);

        public string? OfficeVersion { get; set; } = "16.0";

        public string SignaturesDirectory { get; } = Path.Combine(Path.GetTempPath(), "sigmgr-outlook-" + Guid.NewGuid().ToString("N"), "Signatures");

        public IReadOnlyList<string> AccountAddresses() => [Account];

        public string? GetMailSetting(string name) => Settings.GetValueOrDefault(name);

        public void SetMailSetting(string name, string value) => Settings[name] = value;

        public void DeleteMailSetting(string name) => Settings.Remove(name);

        public string Composite() => File.ReadAllText(Path.Combine(SignaturesDirectory, SignatureInstaller.BaseName + ".htm"));
    }

    // ---------- images de test (PNG écrits à la main, comme le ferait Outlook en réenregistrant) ----------

    private static uint Crc(byte[] data)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            c ^= b;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }
        }

        return c ^ 0xFFFFFFFF;
    }

    private static void Chunk(MemoryStream png, string type, byte[] data)
    {
        byte[] length = BitConverter.GetBytes(data.Length);
        Array.Reverse(length);
        png.Write(length);
        byte[] body = [.. Encoding.ASCII.GetBytes(type), .. data];
        png.Write(body);
        byte[] crc = BitConverter.GetBytes(Crc(body));
        Array.Reverse(crc);
        png.Write(crc);
    }

    /// <summary>« Logo » : un soleil (disque) jaune à gauche, un bandeau bleu à droite, sur fond blanc ; échelle et variantes d'encodage.</summary>
    private static byte[] Logo(int scale = 1, bool alpha = false, string? comment = null, bool christmas = false)
    {
        int width = 120 * scale;
        int height = 50 * scale;
        int channels = alpha ? 4 : 3;
        using var raw = new MemoryStream();
        for (int y = 0; y < height; y++)
        {
            raw.WriteByte(0);
            for (int x = 0; x < width; x++)
            {
                double fx = x / (double)scale;
                double fy = y / (double)scale;
                bool sun = Math.Pow(fx - 25, 2) + Math.Pow(fy - 25, 2) < 400;
                bool band = fx > 60 && fy > 15 && fy < 35;
                (byte r, byte g, byte b) = christmas
                    ? (fy < 25 ? ((byte)20, (byte)20, (byte)30) : ((byte)240, (byte)240, (byte)250))
                    : sun ? ((byte)245, (byte)190, (byte)30) : band ? ((byte)20, (byte)90, (byte)170) : ((byte)255, (byte)255, (byte)255);
                raw.WriteByte(r);
                raw.WriteByte(g);
                raw.WriteByte(b);
                if (alpha)
                {
                    raw.WriteByte(255);
                }
            }
        }

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        byte[] header = new byte[13];
        BitConverter.GetBytes(width).Reverse().ToArray().CopyTo(header, 0);
        BitConverter.GetBytes(height).Reverse().ToArray().CopyTo(header, 4);
        header[8] = 8;
        header[9] = (byte)(alpha ? 6 : 2);
        Chunk(png, "IHDR", header);
        if (comment is not null)
        {
            Chunk(png, "tEXt", Encoding.Latin1.GetBytes("Software\0" + comment));
        }

        using (var compressed = new MemoryStream())
        {
            using (var z = new ZLibStream(compressed, alpha ? CompressionLevel.Fastest : CompressionLevel.SmallestSize, leaveOpen: true))
            {
                raw.Position = 0;
                raw.CopyTo(z);
            }

            Chunk(png, "IDAT", compressed.ToArray());
        }

        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    [Fact]
    public void Empreinte_reconnait_une_image_reenregistree_ou_agrandie_mais_pas_une_autre()
    {
        byte[] original = Logo();
        Assert.True(ImageFingerprint.SameImage(original, original));
        Assert.True(ImageFingerprint.SameImage(Logo(alpha: true, comment: "Microsoft Office"), original));
        Assert.True(ImageFingerprint.SameImage(Logo(scale: 2), original));
        Assert.False(ImageFingerprint.SameImage(Logo(christmas: true), original));
        Assert.False(ImageFingerprint.SameImage([1, 2, 3, 4], original));
        Assert.NotNull(ImageFingerprint.Hash(original));
        Assert.Null(ImageFingerprint.Hash(Encoding.ASCII.GetBytes("pas une image")));
    }

    /// <summary>Signature écrite par la personne dans Outlook (même structure qu'Outlook : windows-1252, VML + image de repli).</summary>
    private static void WritePersonal(FakeOutlook outlook, string title)
    {
        Directory.CreateDirectory(Path.Combine(outlook.SignaturesDirectory, Personal + "_files"));
        File.WriteAllBytes(Path.Combine(outlook.SignaturesDirectory, Personal + "_files", "image001.png"), Logo(alpha: true, comment: "Microsoft Office"));
        File.WriteAllBytes(Path.Combine(outlook.SignaturesDirectory, Personal + "_files", "image002.png"), Logo(scale: 2));
        File.WriteAllText(Path.Combine(outlook.SignaturesDirectory, Personal + "_files", "filelist.xml"), "<xml></xml>");
        string html = "<html xmlns:v=\"urn:schemas-microsoft-com:vml\">\r\n<head>\r\n<meta http-equiv=Content-Type content=\"text/html; charset=windows-1252\">\r\n"
            + "<link rel=File-List href=\"Jordan%20MARKUT_files/filelist.xml\">\r\n</head>\r\n<body lang=FR>\r\n"
            + "<p class=MsoNormal><b>Jordan MARKUT</b><br>" + title + "<br>Direction des Systèmes d'Information</p>\r\n"
            + "<p class=MsoNormal>Ville de Montluçon<br>Cité administrative - Esplanade Georges Pompidou</p>\r\n"
            + "<p class=MsoNormal><a href=\"https://www.montlucon.example\"><!--[if gte vml 1]><v:shape id=\"Image_x0020_1\" style='width:120pt;height:50pt'>"
            + "<v:imagedata src=\"Jordan%20MARKUT_files/image001.png\" o:title=\"\"/></v:shape><![endif]--><![if !vml]><img border=0 width=160 height=67 "
            + "src=\"Jordan%20MARKUT_files/image002.png\" v:shapes=\"Image_x0020_1\"><![endif]></a></p>\r\n</body>\r\n</html>\r\n";
        File.WriteAllBytes(Path.Combine(outlook.SignaturesDirectory, Personal + ".htm"), Encoding.Latin1.GetBytes(html));
        File.WriteAllBytes(Path.Combine(outlook.SignaturesDirectory, Personal + ".txt"),
            [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("Jordan MARKUT\r\n" + title + "\r\nVille de Montluçon\r\n")]);
    }

    private static async Task<string> Upload(HttpClient client, byte[] png)
    {
        using var content = new ByteArrayContent(png);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        string body = await (await client.PostAsync("/api/assets", content)).Content.ReadAsStringAsync();
        JsonNode node = JsonNode.Parse(body)!;
        string source = (node["source"] ?? node["name"])!.GetValue<string>();
        return source.StartsWith("asset:", StringComparison.Ordinal) ? source["asset:".Length..] : source;
    }

    [Fact]
    public async Task Complement_sous_la_signature_personnelle_ancien_logo_retire_haut_intact()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        var outlook = new FakeOutlook();
        WritePersonal(outlook, "Technicien Système et Réseau");
        outlook.Settings[AgentRunner.NewSignatureSetting] = Personal;
        byte[] personalBefore = File.ReadAllBytes(Path.Combine(outlook.SignaturesDirectory, Personal + ".htm"));

        Assert.True((await client.PostAsync("/api/directory/person", new StringContent("{\"email\":\"" + Account + "\",\"displayName\":\"Jordan Markut\"}", Encoding.UTF8, "application/json"))).IsSuccessStatusCode);

        // Console : complément « Noël » (bannière) qui retire l'ancien logo (fichier d'origine déposé dans la console).
        string oldLogo = await Upload(client, Logo());
        string christmas = await Upload(client, Logo(christmas: true));
        JsonNode created = JsonNode.Parse(await (await client.PostAsync("/api/templates", new StringContent("{\"name\":\"Noël\"}", Encoding.UTF8, "application/json"))).Content.ReadAsStringAsync())!;
        string id = created["id"]!.GetValue<string>();
        var template = new JsonObject
        {
            ["id"] = id, ["name"] = "Noël", ["placement"] = "AppendToPersonal", ["removeImages"] = new JsonArray(oldLogo),
            ["blocks"] = new JsonArray(new JsonObject
            {
                ["type"] = "banner", ["source"] = "asset:" + christmas, ["altText"] = "Un Noël à Montluçon — du 4 au 27 décembre",
                ["linkUrl"] = "https://www.montlucon.example/noel", ["widthPx"] = 500, ["heightPx"] = 200,
            }),
        };
        HttpResponseMessage saved = await client.PutAsync("/api/templates/" + id, new StringContent(template.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
        Assert.Equal("AppendToPersonal", JsonNode.Parse(await client.GetStringAsync("/api/templates/" + id))!["placement"]!.GetValue<string>());

        JsonArray rules = JsonNode.Parse(await client.GetStringAsync("/api/rules"))!["rules"]!.AsArray();
        rules.Single(r => r!["target"]!["kind"]!.GetValue<string>() == "All")!["templateId"] = id;
        Assert.True((await client.PutAsync("/api/rules", new StringContent(rules.ToJsonString(), Encoding.UTF8, "application/json"))).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);

        // Poste : la signature composée garde le haut, sans l'ancien logo, avec la bannière dessous.
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        var log = new List<string>();
        var runner = new AgentRunner(outlook, http, Path.Combine(Path.GetTempPath(), "sigmgr-agent-" + Guid.NewGuid().ToString("N")), log.Add);
        CycleReport report = runner.RunCycle();
        AgentAccountStatus status = Assert.Single(report.Accounts);
        Assert.Equal(AgentAccountState.Installed, status.Status);
        Assert.Contains("complément ajouté sous la signature « Jordan MARKUT »", status.Detail, StringComparison.Ordinal);
        Assert.Contains("ancienne(s) image(s) retirée(s)", status.Detail, StringComparison.Ordinal);

        string composite = outlook.Composite();
        Assert.Contains("<b>Jordan MARKUT</b><br>Technicien Système et Réseau", composite, StringComparison.Ordinal);
        Assert.Contains("Ville de Montluçon", composite, StringComparison.Ordinal);
        Assert.Contains("charset=utf-8", composite, StringComparison.Ordinal);
        Assert.DoesNotContain("windows-1252", composite, StringComparison.Ordinal);
        Assert.DoesNotContain("image001.png", composite, StringComparison.Ordinal);
        Assert.DoesNotContain("image002.png", composite, StringComparison.Ordinal);
        Assert.DoesNotContain("v:imagedata", composite, StringComparison.Ordinal);
        Assert.Contains("Signature%20Manager_files/" + christmas, composite, StringComparison.Ordinal);
        Assert.True(composite.IndexOf("Ville de Montluçon", StringComparison.Ordinal) < composite.IndexOf(christmas, StringComparison.Ordinal), "La bannière doit être sous la signature personnelle.");
        string folder = Path.Combine(outlook.SignaturesDirectory, SignatureInstaller.ImagesFolder(SignatureInstaller.BaseName));
        Assert.True(File.Exists(Path.Combine(folder, christmas)));
        string text = File.ReadAllText(Path.Combine(outlook.SignaturesDirectory, SignatureInstaller.BaseName + ".txt"));
        Assert.StartsWith("Jordan MARKUT", text, StringComparison.Ordinal);
        Assert.Contains("Un Noël à Montluçon", text, StringComparison.Ordinal);

        // La signature de la personne n'est jamais modifiée ; la signature composée devient celle par défaut.
        Assert.Equal(personalBefore, File.ReadAllBytes(Path.Combine(outlook.SignaturesDirectory, Personal + ".htm")));
        Assert.Equal(SignatureInstaller.BaseName, outlook.Settings[AgentRunner.NewSignatureSetting]);

        // Elle change son intitulé dans Outlook : la signature composée suit au passage suivant.
        WritePersonal(outlook, "Responsable réseau");
        runner.RunCycle();
        Assert.Contains("Responsable réseau", outlook.Composite(), StringComparison.Ordinal);
        Assert.Contains(christmas, outlook.Composite(), StringComparison.Ordinal);

        // Mode strict : sa signature personnelle reste dans Outlook (elle doit pouvoir la modifier), les autres sont masquées.
        File.WriteAllText(Path.Combine(outlook.SignaturesDirectory, "Ancienne.htm"), "<html><body>Ancienne</body></html>");
        Assert.True((await client.PutAsync("/api/agents/settings", new StringContent("{\"hideOtherSignatures\":true}", Encoding.UTF8, "application/json"))).IsSuccessStatusCode);
        runner.RunCycle();
        Assert.True(File.Exists(Path.Combine(outlook.SignaturesDirectory, Personal + ".htm")));
        Assert.False(File.Exists(Path.Combine(outlook.SignaturesDirectory, "Ancienne.htm")));

        // Contrôle à l'envoi : bannière effacée dans un message → remise dessous, la signature personnelle reste.
        string message = "<html><body><p>Bonjour,</p><p><b>Jordan MARKUT</b><br>Responsable réseau</p></body></html>";
        OutgoingCheck? check = runner.CheckOutgoing(Account, message, html: true);
        Assert.NotNull(check);
        Assert.Equal(ApplyOutcome.Inserted, check!.Outcome);
        Assert.Contains("Responsable réseau", check.NewBody, StringComparison.Ordinal);
        Assert.Contains(christmas, check.NewBody, StringComparison.Ordinal);
        Assert.True(check.NewBody!.IndexOf("Responsable réseau", StringComparison.Ordinal) < check.NewBody.IndexOf(christmas, StringComparison.Ordinal));
    }

    /// <summary>Autre image de la signature personnelle (photo, logo du service) : bandes verticales, sans rapport avec le logo.</summary>
    private static byte[] Stripes()
    {
        using var raw = new MemoryStream();
        for (int y = 0; y < 40; y++)
        {
            raw.WriteByte(0);
            for (int x = 0; x < 90; x++)
            {
                bool dark = (x / 10) % 2 == 0;
                raw.Write(dark ? [(byte)120, (byte)30, (byte)90] : [(byte)230, (byte)220, (byte)200]);
            }
        }

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        byte[] header = new byte[13];
        BitConverter.GetBytes(90).Reverse().ToArray().CopyTo(header, 0);
        BitConverter.GetBytes(40).Reverse().ToArray().CopyTo(header, 4);
        header[8] = 8;
        header[9] = 2;
        Chunk(png, "IHDR", header);
        using (var compressed = new MemoryStream())
        {
            using (var z = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                raw.Position = 0;
                raw.CopyTo(z);
            }

            Chunk(png, "IDAT", compressed.ToArray());
        }

        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    [Fact]
    public async Task Assistant_image_ancien_logo_remplace_texte_et_autres_images_conserves()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        var outlook = new FakeOutlook();
        WritePersonal(outlook, "Technicien Système et Réseau");
        // Une autre image dans la signature personnelle (logo du service) : elle doit rester.
        File.WriteAllBytes(Path.Combine(outlook.SignaturesDirectory, Personal + "_files", "image003.png"), Stripes());
        string personal = Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(outlook.SignaturesDirectory, Personal + ".htm")));
        personal = personal.Replace("</body>", "<p class=MsoNormal><img width=90 height=40 src=\"Jordan%20MARKUT_files/image003.png\"></p>\r\n</body>", StringComparison.Ordinal);
        File.WriteAllBytes(Path.Combine(outlook.SignaturesDirectory, Personal + ".htm"), Encoding.Latin1.GetBytes(personal));
        outlook.Settings[AgentRunner.NewSignatureSetting] = Personal;
        Assert.True((await client.PostAsync("/api/directory/person", new StringContent("{\"email\":\"" + Account + "\",\"displayName\":\"Jordan Markut\"}", Encoding.UTF8, "application/json"))).IsSuccessStatusCode);

        // Chacun garde sa propre signature ; l'assistant « Retirer ou remplacer une image » enregistre le retrait de
        // l'ancien logo et la nouvelle image en une fois, puis l'envoi part.
        JsonNode defaut = JsonNode.Parse(await client.GetStringAsync("/api/rules"))!["rules"]!.AsArray().Single(r => r!["id"]!.GetValue<string>() == "defaut")!.DeepClone();
        defaut["action"] = "KeepPersonal";
        defaut["templateId"] = null;
        Assert.True((await client.PutAsync("/api/rules/defaut", new StringContent(defaut.ToJsonString(), Encoding.UTF8, "application/json"))).IsSuccessStatusCode);
        string oldLogo = await Upload(client, Logo());
        string newLogo = await Upload(client, Logo(christmas: true));
        var request = new JsonObject
        {
            ["rule"] = new JsonObject { ["name"] = "Nouveau logo", ["target"] = new JsonObject { ["kind"] = "All" } },
            ["template"] = new JsonObject
            {
                ["name"] = "Nouveau logo", ["removeImages"] = new JsonArray(oldLogo),
                ["blocks"] = new JsonArray(new JsonObject { ["type"] = "image", ["source"] = "asset:" + newLogo, ["altText"] = "Ville de Montluçon", ["widthPx"] = 120, ["heightPx"] = 50 }),
            },
        };
        HttpResponseMessage saved = await client.PostAsync("/api/ajouts", new StringContent(request.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);

        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        var runner = new AgentRunner(outlook, http, Path.Combine(Path.GetTempPath(), "sigmgr-agent-" + Guid.NewGuid().ToString("N")), _ => { });
        CycleReport report = runner.RunCycle();
        Assert.Equal(AgentAccountState.Installed, Assert.Single(report.Accounts).Status);
        string composite = outlook.Composite();
        Assert.Contains("<b>Jordan MARKUT</b><br>Technicien Système et Réseau", composite, StringComparison.Ordinal);
        Assert.DoesNotContain("image001.png", composite, StringComparison.Ordinal);
        Assert.DoesNotContain("image002.png", composite, StringComparison.Ordinal);
        Assert.Contains(PersonalSignature.CopyPrefix + "image003.png", composite, StringComparison.Ordinal);
        Assert.Contains(newLogo, composite, StringComparison.Ordinal);
        Assert.True(composite.IndexOf(PersonalSignature.CopyPrefix + "image003.png", StringComparison.Ordinal) < composite.IndexOf(newLogo, StringComparison.Ordinal), "La nouvelle image doit être sous la signature personnelle.");
    }

    [Fact]
    public async Task Toutes_les_images_retirees_logos_differents_texte_conserve_nouvelles_images_dessous()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        var outlook = new FakeOutlook();
        WritePersonal(outlook, "Technicien Système et Réseau");
        // Signature faite à une autre époque : un autre logo (inconnu de la console) et une icône en ligne, en plus de
        // l'ancien logo (VML + image de repli).
        File.WriteAllBytes(Path.Combine(outlook.SignaturesDirectory, Personal + "_files", "image003.png"), Stripes());
        string personal = Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(outlook.SignaturesDirectory, Personal + ".htm")));
        personal = personal.Replace("</body>", "<p class=MsoNormal><img width=90 height=40 src=\"Jordan%20MARKUT_files/image003.png\"> "
            + "<a href=\"https://reseau.example/ville\"><img src=\"https://reseau.example/icone.png\" width=16 height=16></a> Suivez-nous</p>\r\n</body>", StringComparison.Ordinal);
        File.WriteAllBytes(Path.Combine(outlook.SignaturesDirectory, Personal + ".htm"), Encoding.Latin1.GetBytes(personal));
        outlook.Settings[AgentRunner.NewSignatureSetting] = Personal;
        Assert.True((await client.PostAsync("/api/directory/person", new StringContent("{\"email\":\"" + Account + "\",\"displayName\":\"Jordan Markut\"}", Encoding.UTF8, "application/json"))).IsSuccessStatusCode);

        JsonNode defaut = JsonNode.Parse(await client.GetStringAsync("/api/rules"))!["rules"]!.AsArray().Single(r => r!["id"]!.GetValue<string>() == "defaut")!.DeepClone();
        defaut["action"] = "KeepPersonal";
        defaut["templateId"] = null;
        Assert.True((await client.PutAsync("/api/rules/defaut", new StringContent(defaut.ToJsonString(), Encoding.UTF8, "application/json"))).IsSuccessStatusCode);

        // Toutes les images retirées, deux nouvelles images ajoutées dessous en une fois.
        string logo = await Upload(client, Logo(christmas: true));
        string label = await Upload(client, Logo(scale: 3));
        var request = new JsonObject
        {
            ["rule"] = new JsonObject { ["name"] = "Nouvelle identité", ["target"] = new JsonObject { ["kind"] = "All" } },
            ["template"] = new JsonObject
            {
                ["name"] = "Nouvelle identité", ["removeAllImages"] = true,
                ["blocks"] = new JsonArray(
                    new JsonObject { ["type"] = "image", ["source"] = "asset:" + logo, ["altText"] = "Ville de Montluçon", ["widthPx"] = 120, ["heightPx"] = 50 },
                    new JsonObject { ["type"] = "image", ["source"] = "asset:" + label, ["altText"] = "Label", ["widthPx"] = 90, ["heightPx"] = 40 }),
            },
        };
        HttpResponseMessage saved = await client.PostAsync("/api/ajouts", new StringContent(request.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
        Assert.True(JsonNode.Parse(await saved.Content.ReadAsStringAsync())!["template"]!["removeAllImages"]!.GetValue<bool>());
        JsonNode travaux = JsonNode.Parse(await client.GetStringAsync("/api/travaux"))!;
        Assert.Contains("\"kind\":\"image\"", travaux.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);

        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        var runner = new AgentRunner(outlook, http, Path.Combine(Path.GetTempPath(), "sigmgr-agent-" + Guid.NewGuid().ToString("N")), _ => { });
        AgentAccountStatus status = Assert.Single(runner.RunCycle().Accounts);
        Assert.Equal(AgentAccountState.Installed, status.Status);
        Assert.Contains("3 ancienne(s) image(s) retirée(s)", status.Detail, StringComparison.Ordinal);
        string composite = outlook.Composite();
        // Texte et mise en forme conservés, lien texte conservé ; aucune ancienne image, même en ligne.
        Assert.Contains("<b>Jordan MARKUT</b><br>Technicien Système et Réseau", composite, StringComparison.Ordinal);
        Assert.Contains("Ville de Montluçon<br>Cité administrative", composite, StringComparison.Ordinal);
        Assert.Contains("Suivez-nous", composite, StringComparison.Ordinal);
        foreach (string gone in new[] { "image001.png", "image002.png", "image003.png", "icone.png", "v:imagedata" })
        {
            Assert.DoesNotContain(gone, composite, StringComparison.Ordinal);
        }

        int text = composite.IndexOf("Suivez-nous", StringComparison.Ordinal);
        Assert.True(text < composite.IndexOf(logo, StringComparison.Ordinal) && composite.IndexOf(logo, StringComparison.Ordinal) < composite.IndexOf(label, StringComparison.Ordinal),
            "Les nouvelles images doivent être sous la signature personnelle, dans l'ordre choisi.");
        Assert.StartsWith("Jordan MARKUT", File.ReadAllText(Path.Combine(outlook.SignaturesDirectory, SignatureInstaller.BaseName + ".txt")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sans_signature_personnelle_le_complement_est_installe_seul()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        JsonNode classic = JsonNode.Parse(await client.GetStringAsync("/api/templates/classique"))!;
        classic["placement"] = "AppendToPersonal";
        Assert.True((await client.PutAsync("/api/templates/classique", new StringContent(classic.ToJsonString(), Encoding.UTF8, "application/json"))).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);

        var outlook = new FakeOutlook();
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        var runner = new AgentRunner(outlook, http, Path.Combine(Path.GetTempPath(), "sigmgr-agent-" + Guid.NewGuid().ToString("N")), _ => { });
        // Compte hors annuaire de démonstration : associé à Alice pour recevoir une signature.
        Assert.True((await client.PutAsync("/api/agents/mappings", new StringContent("{\"account\":\"" + Account + "\",\"address\":\"alice.martin@exemple.fr\"}", Encoding.UTF8, "application/json"))).IsSuccessStatusCode);
        runner.RunCycle();
        AgentAccountStatus status = Assert.Single(runner.RunCycle().Accounts);
        Assert.Contains("complément installé seul", status.Detail, StringComparison.Ordinal);
        Assert.Contains("Alice Martin", outlook.Composite(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Images_a_retirer_reservees_au_complement()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        string logo = await Upload(client, Logo());
        JsonNode classic = JsonNode.Parse(await client.GetStringAsync("/api/templates/classique"))!;
        classic["removeImages"] = new JsonArray(logo);
        HttpResponseMessage refused = await client.PutAsync("/api/templates/classique", new StringContent(classic.ToJsonString(), Encoding.UTF8, "application/json"));
        string body = await refused.Content.ReadAsStringAsync();
        Assert.True(refused.StatusCode == HttpStatusCode.BadRequest || body.Contains("Seule une bannière", StringComparison.Ordinal), body);

        // « Toutes les images » : de même, réservé à un ajout sous la signature de chacun.
        JsonNode all = JsonNode.Parse(await client.GetStringAsync("/api/templates/classique"))!;
        all["removeAllImages"] = true;
        HttpResponseMessage refusedAll = await client.PutAsync("/api/templates/classique", new StringContent(all.ToJsonString(), Encoding.UTF8, "application/json"));
        string bodyAll = await refusedAll.Content.ReadAsStringAsync();
        Assert.True(refusedAll.StatusCode == HttpStatusCode.BadRequest || bodyAll.Contains("Seule une bannière", StringComparison.Ordinal), bodyAll);
    }
}
