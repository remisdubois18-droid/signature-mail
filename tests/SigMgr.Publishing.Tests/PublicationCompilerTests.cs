using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Signature.Core.Fingerprinting;
using SigMgr.Signature.Core.Packaging;
using Xunit;

namespace SigMgr.Publishing.Tests;

public sealed class PublicationCompilerTests : IDisposable
{
    private readonly string workDir = Path.Combine(Path.GetTempPath(), "sigmgr-pub-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(workDir, recursive: true);
        }
        catch (IOException)
        {
            // best effort
        }
    }

    private static SignatureTemplate Template(string id, string title) => new()
    {
        Id = id,
        Name = title,
        Blocks =
        {
            new TextBlock { Text = "{{displayName}}", Bold = true },
            new TextBlock { Text = title },
            new FieldBlock { Label = "Tél. :", Value = "{{telephone}}", Link = FieldLinkKind.Phone },
        },
    };

    private static DirectoryEntry Entry(string id, string address, string name, string? phone, params string[] groups)
    {
        var person = new DirectoryPerson { Id = id, PrimaryAddress = address };
        foreach (string g in groups)
        {
            person.Groups.Add(g);
        }

        var profile = new SignatureProfile().Set(ProfileFields.DisplayName, name).Set(ProfileFields.Telephone, phone);
        return new DirectoryEntry(person, profile);
    }

    private static PublicationInput Input(long version = 1, IReadOnlyList<SignatureRule>? rules = null, IReadOnlyList<DirectoryEntry>? directory = null)
    {
        DirectoryEntry alice = Entry("u-alice", "alice@exemple.fr", "Alice Martin", "+33 1 23 45 67 89", "Communication");
        alice.Person.Aliases.Add("contact@exemple.fr");
        return new PublicationInput
        {
            InstallationId = "inst-1",
            Version = version,
            Templates = new Dictionary<string, SignatureTemplate> { ["standard"] = Template("standard", "Exemple SA"), ["ventes"] = Template("ventes", "Équipe Ventes") },
            Rules = rules ??
            [
                new SignatureRule { Id = "defaut", Priority = 100, Target = RuleTarget.All(), TemplateId = "standard" },
                new SignatureRule { Id = "ventes", Priority = 10, Target = RuleTarget.Group("Ventes"), TemplateId = "ventes" },
                new SignatureRule { Id = "tech", Priority = 1, Target = RuleTarget.Group("Technique"), Action = RuleAction.NoSignature },
            ],
            Directory = directory ??
            [
                alice,
                Entry("u-bruno", "bruno@exemple.fr", "Bruno Leroy", null, "Ventes"),
                Entry("u-svc", "noreply@exemple.fr", "Robot", null, "Technique"),
            ],
        };
    }

    [Fact]
    public void Chaque_adresse_recoit_la_bonne_signature()
    {
        PublicationResult result = PublicationCompiler.Compile(Input());

        Assert.Equal(["alice@exemple.fr", "bruno@exemple.fr", "contact@exemple.fr", "noreply@exemple.fr"], result.Assignments.Select(a => a.Address).ToArray());
        Assert.Contains("Exemple SA", result.VariantFor("alice@exemple.fr")!.Text, StringComparison.Ordinal);
        Assert.Contains("Équipe Ventes", result.VariantFor("bruno@exemple.fr")!.Text, StringComparison.Ordinal);
        Assert.Null(result.VariantFor("noreply@exemple.fr"));
        Assert.Equal(RuleAction.NoSignature, result.Assignments.Single(a => a.Address == "noreply@exemple.fr").Action);
    }

    [Fact]
    public void Alias_et_adresse_principale_partagent_la_meme_variante()
    {
        PublicationResult result = PublicationCompiler.Compile(Input());
        Assert.Equal(result.VariantFor("alice@exemple.fr")!.Id, result.VariantFor("contact@exemple.fr")!.Id);
    }

    [Fact]
    public void Rendus_identiques_dedupliques()
    {
        var directory = new List<DirectoryEntry>();
        for (int i = 0; i < 20; i++)
        {
            directory.Add(Entry("u" + i, "u" + i + "@exemple.fr", "Accueil", null));
        }

        PublicationResult result = PublicationCompiler.Compile(Input(directory: directory));
        Assert.Equal(20, result.Assignments.Count);
        Assert.Single(result.Variants);
    }

    [Fact]
    public void Variante_marquee_et_empreinte_coherente()
    {
        PublicationResult result = PublicationCompiler.Compile(Input(version: 7));
        PublishedVariant variant = result.VariantFor("alice@exemple.fr")!;
        MarkerSearchResult marker = SignatureMarkers.Find(variant.Html);
        Assert.Equal(MarkerSearchStatus.Found, marker.Status);
        Assert.Equal(variant.Id, marker.VariantId);
        Assert.Equal(7, marker.PublicationVersion);
        Assert.Equal(variant.HtmlFingerprint, SignatureFingerprint.FromHtml(marker.InnerHtml!));
    }

    [Fact]
    public void Modele_invalide_bloque_la_publication_avec_message_clair()
    {
        PublicationInput input = Input();
        input.Templates["standard"].Blocks.Add(new ImageBlock { Source = "http://non-securise/logo.png", AltText = "Logo", WidthPx = 10, HeightPx = 10 });
        PublicationException ex = Assert.Throws<PublicationException>(() => PublicationCompiler.Compile(input));
        Assert.Contains(ex.Issues, i => i.Subject.Contains("Exemple SA", StringComparison.Ordinal) && i.Message.Contains("https", StringComparison.Ordinal));
    }

    [Fact]
    public void Regles_invalides_bloquent_la_publication()
    {
        PublicationException ex = Assert.Throws<PublicationException>(() => PublicationCompiler.Compile(Input(rules:
        [
            new SignatureRule { Id = "ventes", Priority = 10, Target = RuleTarget.Group("Ventes"), TemplateId = "ventes" },
        ])));
        Assert.Contains(ex.Issues, i => i.Message.Contains("défaut", StringComparison.Ordinal));
    }

    [Fact]
    public void Paquet_ecrit_signe_et_verifiable()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        PublicationResult result = PublicationCompiler.Compile(Input(version: 3));
        string dir = Path.Combine(workDir, "pkg");
        PublicationCompiler.WritePackage(result, dir, "inst-1", key, "k1", DateTimeOffset.UtcNow);

        var policy = new PackagePolicy("inst-1", [PackageWriter.ExportTrustedKey(key, "k1")]);
        PackageVerificationResult verification = PackageVerifier.Verify(dir, policy, activeVersion: 2);
        Assert.True(verification.IsValid, verification.Detail);
        Assert.Equal(3, verification.Manifest!.Version);
    }

    [Fact]
    public void Contenu_du_paquet_deterministe()
    {
        IReadOnlyDictionary<string, byte[]> a = PublicationCompiler.PackageFiles(PublicationCompiler.Compile(Input()));
        PublicationInput reversed = Input();
        IReadOnlyDictionary<string, byte[]> b = PublicationCompiler.PackageFiles(PublicationCompiler.Compile(new PublicationInput
        {
            InstallationId = reversed.InstallationId,
            Version = reversed.Version,
            Templates = reversed.Templates,
            Rules = reversed.Rules.Reverse().ToList(),
            Directory = reversed.Directory.Reverse().ToList(),
        }));

        Assert.Equal(a.Keys.OrderBy(k => k), b.Keys.OrderBy(k => k));
        foreach (string file in a.Keys)
        {
            Assert.Equal(a[file], b[file]);
        }
    }

    [Fact]
    public void Avertissements_de_rendu_remontes_par_personne()
    {
        DirectoryEntry bad = Entry("u-x", "x@exemple.fr", "X", "pas un numéro");
        PublicationResult result = PublicationCompiler.Compile(Input(directory: [bad]));
        Assert.Contains(result.Warnings, w => w.Subject.Contains("u-x", StringComparison.Ordinal));
    }

    [Fact]
    public void Signature_temporaire_programmee_dans_la_publication()
    {
        var today = new DateOnly(2027, 3, 1);
        TimeZoneInfo paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
        PublicationInput baseInput = Input();
        var rules = new List<SignatureRule>(baseInput.Rules)
        {
            new() { Id = "salon", Priority = 5, Target = RuleTarget.Group("Ventes"), TemplateId = "standard", ValidFrom = today.AddDays(2), ValidUntil = today.AddDays(4) },
        };
        PublicationResult result = PublicationCompiler.Compile(new PublicationInput
        {
            InstallationId = baseInput.InstallationId, Version = 1, Templates = baseInput.Templates, Rules = rules, Directory = baseInput.Directory,
            Today = today, TimeZone = paris,
        });

        PublishedAssignment bruno = result.Assignments.Single(a => a.Address == "bruno@exemple.fr");
        Assert.Equal("ventes", bruno.TemplateId); // base : jour de la publication
        PublishedPeriod period = Assert.Single(bruno.Periods!);
        Assert.Equal(new DateTimeOffset(2027, 3, 3, 0, 0, 0, TimeSpan.FromHours(1)), period.From); // minuit, heure de Paris
        Assert.Equal(new DateTimeOffset(2027, 3, 6, 0, 0, 0, TimeSpan.FromHours(1)), period.Until); // lendemain du dernier jour
        Assert.Equal("standard", period.TemplateId);
        Assert.Contains(result.Variants, v => v.Id == period.VariantId);
        Assert.Null(result.Assignments.Single(a => a.Address == "alice@exemple.fr").Periods);
        Assert.Equal([today.AddDays(2), today.AddDays(5)], result.ScheduledChanges);

        // Le calendrier est dans le paquet ; sans règle temporaire, le format ne change pas.
        string json = System.Text.Encoding.UTF8.GetString(PublicationCompiler.PackageFiles(result)[PublicationCompiler.AssignmentsFile]);
        Assert.Contains("\"periods\"", json, StringComparison.Ordinal);
        string plain = System.Text.Encoding.UTF8.GetString(PublicationCompiler.PackageFiles(PublicationCompiler.Compile(Input()))[PublicationCompiler.AssignmentsFile]);
        Assert.DoesNotContain("periods", plain, StringComparison.Ordinal);
    }

    [Fact]
    public void Regle_temporaire_en_cours_le_jour_de_publication_puis_retour_a_la_normale()
    {
        var today = new DateOnly(2027, 3, 1);
        PublicationInput baseInput = Input();
        var rules = new List<SignatureRule>(baseInput.Rules)
        {
            new() { Id = "conges", Priority = 5, Target = RuleTarget.Group("Ventes"), TemplateId = "standard", ValidFrom = today.AddDays(-2), ValidUntil = today.AddDays(1) },
        };
        PublicationResult result = PublicationCompiler.Compile(new PublicationInput
        {
            InstallationId = "inst-1", Version = 1, Templates = baseInput.Templates, Rules = rules, Directory = baseInput.Directory, Today = today, TimeZone = TimeZoneInfo.Utc,
        });

        PublishedAssignment bruno = result.Assignments.Single(a => a.Address == "bruno@exemple.fr");
        Assert.Equal("standard", bruno.TemplateId);
        PublishedPeriod back = Assert.Single(bruno.Periods!);
        Assert.Equal("ventes", back.TemplateId);
        Assert.Null(back.Until);
        Assert.Equal(new DateTimeOffset(2027, 3, 3, 0, 0, 0, TimeSpan.Zero), back.From);
    }

    [Fact]
    public void Images_de_banniere_et_icones_de_reseaux_embarquees_dans_la_publication()
    {
        const string banner = "0123456789abcdef0123456789abcdef.png";
        const string icon = "fedcba9876543210fedcba9876543210.png";
        PublicationInput input = Input();
        var campaign = new SignatureTemplate
        {
            Id = "campagne",
            Name = "Campagne",
            Blocks =
            {
                new TextBlock { Text = "{{displayName}}" },
                new SocialBlock { Items = { new SocialLink { Label = "LinkedIn", Url = "https://www.linkedin.com/x", IconSource = "asset:" + icon } } },
                new BannerBlock { Source = "asset:" + banner, AltText = "Salon", WidthPx = 400, HeightPx = 80, LinkUrl = "https://www.exemple.fr/salon" },
            },
        };
        var loaded = new List<string>();
        input = new PublicationInput
        {
            InstallationId = input.InstallationId,
            Version = input.Version,
            Templates = new Dictionary<string, SignatureTemplate> { ["standard"] = campaign, ["ventes"] = campaign },
            Rules = input.Rules,
            Directory = input.Directory,
            AssetLoader = name => { loaded.Add(name); return [1, 2, 3]; },
        };

        PublicationResult result = PublicationCompiler.Compile(input);
        Assert.Equal(new[] { banner, icon }.Order(StringComparer.Ordinal), result.Assets.Keys.Order(StringComparer.Ordinal));
        Assert.Contains(result.Variants, v => v.Text.Contains("Salon (https://www.exemple.fr/salon)", StringComparison.Ordinal));
    }
}
