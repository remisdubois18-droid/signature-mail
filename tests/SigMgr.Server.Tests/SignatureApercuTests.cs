using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using SigMgr.Publishing;
using SigMgr.Server.Workspace;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// « La signature d'une adresse » (/api/signature) ne compile que les fiches qui portent l'adresse : le résultat doit rester
/// celui de la compilation complète (adresse principale, alias, majuscules, adresse inconnue).
/// </summary>
public sealed class SignatureApercuTests
{
    private static async Task<JsonNode> Json(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, response.StatusCode + " : " + body);
        return JsonNode.Parse(body)!;
    }

    [Fact]
    public async Task Signature_d_une_adresse_identique_a_la_compilation_complete()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        await Json(await client.PostAsJsonAsync("/api/directory/people", new
        {
            email = "marie.durand@exemple.fr",
            kind = "User",
            enabled = true,
            aliases = new[] { "m.durand@exemple.fr" },
            groups = new[] { "Finance" },
            fields = new { givenName = "Marie", surname = "Durand", jobTitle = "Comptable" },
        }));

        WorkspaceStore store = server.App.Services.GetRequiredService<WorkspaceStore>();
        PublicationResult full = PublicationCompiler.Compile(store.BuildInput(store.Info.LastPublishedVersion + 1));
        string[] addresses = [.. full.Assignments.Select(a => a.Address), "M.DURAND@exemple.fr", "inconnu@ailleurs.example"];
        Assert.Contains("m.durand@exemple.fr", full.Assignments.Select(a => a.Address));

        foreach (string address in addresses)
        {
            JsonNode signature = await Json(await client.GetAsync("/api/signature?address=" + Uri.EscapeDataString(address)));
            Assert.True(signature["ok"]!.GetValue<bool>(), address);
            PublishedVariant? expected = full.VariantFor(address);
            Assert.Equal(expected?.Html, signature["html"]?.GetValue<string>());
            Assert.Equal(expected?.Text, signature["text"]?.GetValue<string>());
            Assert.Equal(expected is not null && expected.Placement == PublishedVariant.AppendToPersonal, signature["complement"]!.GetValue<bool>());
            Assert.Equal(expected?.RemoveAllImages == true, signature["removeAllImages"]!.GetValue<bool>());
            Assert.Equal(expected?.RemoveImages?.Count ?? 0, signature["removeImages"]?.AsArray().Count ?? 0);
        }
    }
}
