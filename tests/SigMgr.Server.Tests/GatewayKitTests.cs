using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using SigMgr.Signature.Core.Packaging;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>Kit passerelle : ce que l'administrateur copie sur le serveur de la passerelle après une publication.</summary>
public sealed class GatewayKitTests
{
    [Fact]
    public async Task Kit_telecharge_puis_importe_comme_le_ferait_la_passerelle()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/publications/1/kit")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);

        HttpResponseMessage response = await client.GetAsync("/api/publications/1/kit");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/zip", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("sigmgr-kit-passerelle-v1.zip", response.Content.Headers.ContentDisposition!.FileNameStar ?? response.Content.Headers.ContentDisposition.FileName);

        string root = Path.Combine(Path.GetTempPath(), "sigmgr-kit-" + Guid.NewGuid().ToString("N"));
        try
        {
            string extracted = Path.Combine(root, "kit");
            using (var zip = new ZipArchive(await response.Content.ReadAsStreamAsync()))
            {
                Assert.Contains(zip.Entries, e => e.FullName == "publication-key.public.json");
                Assert.Contains(zip.Entries, e => e.FullName == "LISEZMOI.txt");
                Assert.Contains(zip.Entries, e => e.FullName.StartsWith("paquet/", StringComparison.Ordinal));
                zip.ExtractToDirectory(extracted);
            }

            string readme = File.ReadAllText(Path.Combine(extracted, "LISEZMOI.txt"));
            using var store = new SigMgr.Server.Workspace.WorkspaceStore(server.Workspace);
            Assert.Contains(store.Info.InstallationId, readme, StringComparison.Ordinal);
            Assert.Contains("sigmgr import /import/1", readme, StringComparison.Ordinal);

            // Même lecture de clé et même import que la commande « import » de la passerelle.
            using JsonDocument key = JsonDocument.Parse(File.ReadAllText(Path.Combine(extracted, "publication-key.public.json")));
            var trusted = new TrustedKey(key.RootElement.GetProperty("keyId").GetString()!,
                Convert.FromBase64String(key.RootElement.GetProperty("x").GetString()!), Convert.FromBase64String(key.RootElement.GetProperty("y").GetString()!));
            var gatewayStore = new PackageStore(Path.Combine(root, "passerelle"));
            string staging = gatewayStore.CreateStagingDirectory();
            string package = Path.Combine(extracted, "paquet");
            foreach (string file in Directory.GetFiles(package, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(staging, Path.GetRelativePath(package, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }

            PackageVerificationResult result = gatewayStore.Activate(staging, new PackagePolicy(store.Info.InstallationId, [trusted]));
            Assert.True(result.IsValid, result.Detail);
            Assert.Equal(1, result.Manifest!.Version);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
