using System;
using System.Collections.Generic;
using SigMgr.Gateway;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Signature.Core.Assets;
using Xunit;

namespace SigMgr.Gateway.Tests;

/// <summary>Images choisies sur le PC (<c>asset:</c>) : la passerelle les héberge à une adresse configurée ou les retire.</summary>
public sealed class AssetTests
{
    private const string Logo = "0123456789abcdef0123456789abcdef.png";

    private static IReadOnlyDictionary<string, byte[]> Package()
    {
        var template = new SignatureTemplate
        {
            Id = "std",
            Name = "Standard",
            Blocks =
            {
                new ImageBlock { Source = SignatureAssets.Scheme + Logo, AltText = "Logo Exemple", WidthPx = 120, HeightPx = 40, LinkUrl = "https://www.exemple.fr" },
                new TextBlock { Text = "{{displayName}} — Exemple SA" },
            },
        };
        var person = new DirectoryPerson { Id = "u-bruno", PrimaryAddress = "bruno@exemple.fr" };
        PublicationResult result = PublicationCompiler.Compile(new PublicationInput
        {
            InstallationId = "inst",
            Version = 1,
            Templates = new Dictionary<string, SignatureTemplate> { ["std"] = template },
            Rules = [new SignatureRule { Id = "defaut", Priority = 100, Target = RuleTarget.All(), TemplateId = "std" }],
            Directory = [new DirectoryEntry(person, new SignatureProfile().Set(ProfileFields.DisplayName, "Bruno Leroy"))],
            AssetLoader = name => name == Logo ? [0x89, 0x50, 0x4E, 0x47] : null,
        });
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], result.Assets[Logo]);
        return PublicationCompiler.PackageFiles(result);
    }

    private static (string Html, ApplyOutcome Outcome) Apply(GatewayPolicy policy, string html)
    {
        var mail = new RawMail("From: Bruno Leroy <bruno@exemple.fr>\r\nTo: x@externe.example\r\nSubject: s\r\nMIME-Version: 1.0\r\n"
            + "Content-Type: text/html; charset=utf-8\r\n\r\n" + html + "\r\n");
        ApplyResult result = new SignatureApplier(policy, new ProcessedStamp(TestPolicy.Secret)).Apply(mail.Headers, mail.Body, mail.Envelope);
        return (mail.After(result).Parse().HtmlBody ?? string.Empty, result.Outcome);
    }

    [Fact]
    public void Sans_adresse_d_hebergement_image_retiree_signature_inseree()
    {
        IReadOnlyDictionary<string, byte[]> files = Package();
        Assert.True(files.ContainsKey(PublicationCompiler.AssetsDirectory + Logo));
        GatewayPolicy policy = GatewayPolicy.FromFiles(files[PublicationCompiler.AssignmentsFile], files[PublicationCompiler.VariantsFile]);

        (string html, ApplyOutcome outcome) = Apply(policy, "<html><body><p>Bonjour</p></body></html>");
        Assert.Equal(ApplyOutcome.Inserted, outcome);
        Assert.Contains("Bruno Leroy", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("asset:", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Avec_adresse_d_hebergement_image_pointee_et_signature_reconnue_ensuite()
    {
        IReadOnlyDictionary<string, byte[]> files = Package();
        GatewayPolicy policy = GatewayPolicy.FromFiles(files[PublicationCompiler.AssignmentsFile], files[PublicationCompiler.VariantsFile], "https://www.exemple.fr/signatures/");

        (string html, ApplyOutcome outcome) = Apply(policy, "<html><body><p>Bonjour</p></body></html>");
        Assert.Equal(ApplyOutcome.Inserted, outcome);
        Assert.Contains("src=\"https://www.exemple.fr/signatures/" + Logo + "\"", html, StringComparison.Ordinal);

        // Message déjà signé (transfert, nouvelle passe) : signature reconnue, pas de doublon.
        Assert.Equal(ApplyOutcome.AlreadyValid, Apply(policy, html).Outcome);
    }

    [Theory]
    [InlineData("https://www.exemple.fr/signatures/", true)]
    [InlineData("https://cdn.exemple.fr", true)]
    [InlineData("/api/assets/", true)]
    [InlineData("http://www.exemple.fr/", false)]
    [InlineData("//evil.example/", false)]
    [InlineData("https://www.exemple.fr/?a=1", false)]
    [InlineData("https://www.exemple.fr/\" onerror=\"x", false)]
    [InlineData("javascript:alert(1)", false)]
    public void Adresse_d_hebergement_controlee(string value, bool valid)
    {
        Assert.Equal(valid, GatewayPolicy.IsValidAssetBaseUrl(value));
    }

    [Fact]
    public void Retrait_limite_aux_images_du_pc()
    {
        string html = "<a href=\"https://x.fr\"><img src=\"asset:" + Logo + "\" alt=\"Logo\"></a><img src=\"https://cdn.exemple.fr/b.png\" alt=\"b\">";
        Assert.Equal("<a href=\"https://x.fr\"></a><img src=\"https://cdn.exemple.fr/b.png\" alt=\"b\">", SignatureAssets.RemoveImages(html));
    }
}
