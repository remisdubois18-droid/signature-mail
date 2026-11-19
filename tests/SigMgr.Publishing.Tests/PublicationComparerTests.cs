using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Signature.Core.Packaging;
using Xunit;

namespace SigMgr.Publishing.Tests;

public sealed class PublicationComparerTests : IDisposable
{
    private static readonly DateOnly Today = new(2027, 3, 1);
    private readonly string workDir = Path.Combine(Path.GetTempPath(), "sigmgr-cmp-" + Guid.NewGuid().ToString("N"));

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
        Blocks = { new TextBlock { Text = "{{displayName}}" }, new TextBlock { Text = title }, new FieldBlock { Label = "Tél. :", Value = "{{telephone}}" } },
    };

    private static DirectoryEntry Entry(string id, string address, string name, string? phone, params string[] groups)
    {
        var person = new DirectoryPerson { Id = id, PrimaryAddress = address };
        foreach (string g in groups)
        {
            person.Groups.Add(g);
        }

        return new DirectoryEntry(person, new SignatureProfile().Set(ProfileFields.DisplayName, name).Set(ProfileFields.Telephone, phone));
    }

    private static PublicationResult Compile(long version, string brunoPhone = "01", bool withChloe = false, IReadOnlyList<SignatureRule>? rules = null)
    {
        var directory = new List<DirectoryEntry>
        {
            Entry("u-alice", "alice@exemple.fr", "Alice", "02", "Communication"),
            Entry("u-bruno", "bruno@exemple.fr", "Bruno", brunoPhone, "Ventes"),
        };
        if (withChloe)
        {
            directory.Add(Entry("u-chloe", "chloe@exemple.fr", "Chloé", null, "Ventes"));
        }

        return PublicationCompiler.Compile(new PublicationInput
        {
            InstallationId = "inst-1",
            Version = version,
            Today = Today,
            TimeZone = TimeZoneInfo.Utc,
            Templates = new Dictionary<string, SignatureTemplate> { ["standard"] = Template("standard", "Exemple SA"), ["ventes"] = Template("ventes", "Ventes") },
            Rules = rules ??
            [
                new SignatureRule { Id = "defaut", Priority = 100, Target = RuleTarget.All(), TemplateId = "standard" },
                new SignatureRule { Id = "ventes", Priority = 10, Target = RuleTarget.Group("Ventes"), TemplateId = "ventes" },
            ],
            Directory = directory,
        });
    }

    [Fact]
    public void Meme_contenu_publie_sous_un_autre_numero_sans_difference()
    {
        PublicationResult v1 = Compile(1);
        PublicationResult v7 = Compile(7);

        AssignmentDiff diff = PublicationComparer.Compare(v1.Assignments, v7.Assignments);
        Assert.Equal(0, diff.Added + diff.Removed + diff.Changed);
        Assert.Equal(2, diff.Unchanged);
        Assert.Equal(v1.Variants.Select(v => v.Id), v7.Variants.Select(v => v.Id));
    }

    [Fact]
    public void Adresses_ajoutees_retirees_et_modifiees()
    {
        PublicationResult before = Compile(1);
        PublicationResult after = Compile(2, brunoPhone: "09", withChloe: true);

        AssignmentDiff diff = PublicationComparer.Compare(before.Assignments, after.Assignments);
        Assert.Equal(1, diff.Added);
        Assert.Equal(["chloe@exemple.fr"], diff.AddedAddresses);
        Assert.Equal(["bruno@exemple.fr"], diff.ChangedAddresses);
        Assert.Equal(1, diff.Unchanged);

        AssignmentDiff back = PublicationComparer.Compare(after.Assignments, before.Assignments);
        Assert.Equal(["chloe@exemple.fr"], back.RemovedAddresses);
    }

    [Fact]
    public void Calendrier_temporaire_compte_comme_un_changement()
    {
        var rules = new List<SignatureRule>
        {
            new() { Id = "defaut", Priority = 100, Target = RuleTarget.All(), TemplateId = "standard" },
            new() { Id = "ventes", Priority = 10, Target = RuleTarget.Group("Ventes"), TemplateId = "ventes" },
            new() { Id = "salon", Priority = 5, Target = RuleTarget.Group("Communication"), TemplateId = "ventes", ValidFrom = Today.AddDays(3), ValidUntil = Today.AddDays(4) },
        };

        AssignmentDiff diff = PublicationComparer.Compare(Compile(1).Assignments, Compile(2, rules: rules).Assignments);
        Assert.Equal(["alice@exemple.fr"], diff.ChangedAddresses);
    }

    [Fact]
    public void Liste_tronquee_mais_comptes_exacts()
    {
        PublicationResult before = Compile(1);
        PublicationResult after = Compile(2, brunoPhone: "09", withChloe: true);
        AssignmentDiff diff = PublicationComparer.Compare(before.Assignments, after.Assignments, maxListed: 0);
        Assert.Equal(1, diff.Added);
        Assert.Empty(diff.AddedAddresses);
    }

    [Fact]
    public void Lecture_du_paquet_signe_sans_changement_de_format()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var rules = new List<SignatureRule>
        {
            new() { Id = "defaut", Priority = 100, Target = RuleTarget.All(), TemplateId = "standard" },
            new() { Id = "salon", Priority = 5, Target = RuleTarget.Group("Ventes"), TemplateId = "ventes", ValidFrom = Today.AddDays(1), ValidUntil = Today.AddDays(2) },
        };
        PublicationResult result = Compile(4, rules: rules);
        string dir = Path.Combine(workDir, "pkg");
        PublicationCompiler.WritePackage(result, dir, "inst-1", key, "k1", DateTimeOffset.UtcNow);

        IReadOnlyList<PublishedAssignment> read = PublicationComparer.ReadAssignments(File.ReadAllBytes(Path.Combine(dir, PublicationCompiler.AssignmentsFile)));
        Assert.Equal(result.Assignments.Count, read.Count);
        Assert.All(read.Zip(result.Assignments), p => Assert.True(PublicationComparer.SameSignature(p.First, p.Second)));
        Assert.NotNull(read.Single(a => a.Address == "bruno@exemple.fr").Periods);

        var policy = new PackagePolicy("inst-1", [PackageWriter.ExportTrustedKey(key, "k1")]);
        Assert.True(PackageVerifier.Verify(dir, policy, activeVersion: 3).IsValid);
    }
}
