using System;
using System.Collections.Generic;
using SigMgr.Gateway;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;
using Xunit;

namespace SigMgr.Gateway.Tests;

/// <summary>Signatures temporaires : la passerelle applique d'elle-même la signature de la période en cours.</summary>
public sealed class TemporarySignatureTests
{
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }

    private static readonly DateOnly Today = new(2027, 3, 1);

    private static GatewayPolicy Policy()
    {
        var template = new SignatureTemplate { Id = "std", Name = "Standard", Blocks = { new TextBlock { Text = "{{displayName}} — Exemple SA" } } };
        var salon = new SignatureTemplate { Id = "salon", Name = "Salon", Blocks = { new TextBlock { Text = "{{displayName}} — Retrouvez-nous au Salon, stand B12" } } };
        var person = new DirectoryPerson { Id = "u-bruno", PrimaryAddress = "bruno@exemple.fr" };
        person.Groups.Add("Ventes");
        PublicationResult result = PublicationCompiler.Compile(new PublicationInput
        {
            InstallationId = "inst",
            Version = 1,
            Templates = new Dictionary<string, SignatureTemplate> { ["std"] = template, ["salon"] = salon },
            Rules =
            [
                new SignatureRule { Id = "defaut", Priority = 100, Target = RuleTarget.All(), TemplateId = "std" },
                new SignatureRule { Id = "salon", Priority = 5, Target = RuleTarget.Group("Ventes"), TemplateId = "salon", ValidFrom = Today.AddDays(2), ValidUntil = Today.AddDays(4) },
            ],
            Directory = [new DirectoryEntry(person, new SignatureProfile().Set(ProfileFields.DisplayName, "Bruno Leroy"))],
            Today = Today,
            TimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris"),
        });
        IReadOnlyDictionary<string, byte[]> files = PublicationCompiler.PackageFiles(result);
        return GatewayPolicy.FromFiles(files[PublicationCompiler.AssignmentsFile], files[PublicationCompiler.VariantsFile]);
    }

    private static string Signed(GatewayPolicy policy, DateTimeOffset at)
    {
        var mail = new RawMail("From: Bruno Leroy <bruno@exemple.fr>\r\nTo: x@externe.example\r\nSubject: s\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nBonjour\r\n");
        var applier = new SignatureApplier(policy, new ProcessedStamp(TestPolicy.Secret), new SignatureApplierOptions { Clock = new FixedClock(at) });
        ApplyResult result = applier.Apply(mail.Headers, mail.Body, mail.Envelope);
        return mail.After(result).Parse().TextBody ?? string.Empty;
    }

    [Fact]
    public void Signature_du_salon_pendant_la_periode_seulement()
    {
        GatewayPolicy policy = Policy();
        var paris = TimeSpan.FromHours(1);
        Assert.DoesNotContain("Salon", Signed(policy, new DateTimeOffset(2027, 3, 2, 23, 59, 0, paris)), StringComparison.Ordinal);
        Assert.Contains("Salon, stand B12", Signed(policy, new DateTimeOffset(2027, 3, 3, 0, 0, 0, paris)), StringComparison.Ordinal);
        Assert.Contains("Salon, stand B12", Signed(policy, new DateTimeOffset(2027, 3, 5, 23, 59, 0, paris)), StringComparison.Ordinal);
        Assert.DoesNotContain("Salon", Signed(policy, new DateTimeOffset(2027, 3, 6, 0, 0, 0, paris)), StringComparison.Ordinal);
        Assert.Equal(policy.Find("bruno@exemple.fr", new DateTimeOffset(2027, 3, 1, 12, 0, 0, paris))!.VariantId,
            policy.Find("BRUNO@exemple.fr", new DateTimeOffset(2027, 4, 1, 12, 0, 0, paris))!.VariantId);
    }

    [Fact]
    public void Signature_selon_le_jour_de_la_semaine()
    {
        // Le lundi et le mardi « Pôle Culture », les autres jours « Pôle Sport » (publié un lundi).
        var culture = new SignatureTemplate { Id = "culture", Name = "Pôle Culture", Blocks = { new TextBlock { Text = "{{displayName}} — Pôle Culture" } } };
        var sport = new SignatureTemplate { Id = "sport", Name = "Pôle Sport", Blocks = { new TextBlock { Text = "{{displayName}} — Pôle Sport" } } };
        var person = new DirectoryPerson { Id = "u-camille", PrimaryAddress = "bruno@exemple.fr" };
        person.Groups.Add("Sport");
        PublicationResult result = PublicationCompiler.Compile(new PublicationInput
        {
            InstallationId = "inst",
            Version = 1,
            Templates = new Dictionary<string, SignatureTemplate> { ["culture"] = culture, ["sport"] = sport },
            Rules =
            [
                new SignatureRule { Id = "defaut", Priority = 100, Target = RuleTarget.All(), TemplateId = "sport" },
                new SignatureRule { Id = "culture", Priority = 5, Target = RuleTarget.User("u-camille"), TemplateId = "culture", Days = [DayOfWeek.Monday, DayOfWeek.Tuesday] },
            ],
            Directory = [new DirectoryEntry(person, new SignatureProfile().Set(ProfileFields.DisplayName, "Camille Morel"))],
            Today = Today,
            TimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris"),
        });
        IReadOnlyDictionary<string, byte[]> files = PublicationCompiler.PackageFiles(result);
        GatewayPolicy policy = GatewayPolicy.FromFiles(files[PublicationCompiler.AssignmentsFile], files[PublicationCompiler.VariantsFile]);

        var paris = TimeSpan.FromHours(1);
        Assert.Contains("Pôle Culture", Signed(policy, new DateTimeOffset(2027, 3, 1, 9, 0, 0, paris)), StringComparison.Ordinal); // lundi
        Assert.Contains("Pôle Culture", Signed(policy, new DateTimeOffset(2027, 3, 2, 23, 59, 0, paris)), StringComparison.Ordinal); // mardi soir
        Assert.Contains("Pôle Sport", Signed(policy, new DateTimeOffset(2027, 3, 3, 0, 0, 0, paris)), StringComparison.Ordinal); // mercredi
        Assert.Contains("Pôle Sport", Signed(policy, new DateTimeOffset(2027, 3, 7, 12, 0, 0, paris)), StringComparison.Ordinal); // dimanche
        Assert.Contains("Pôle Culture", Signed(policy, new DateTimeOffset(2027, 3, 8, 12, 0, 0, paris)), StringComparison.Ordinal); // lundi suivant

        // Le jour est celui de l'heure locale de la période : mardi 23 h 30 à Paris = mardi 22 h 30 UTC, toujours mardi.
        Assert.Contains("Pôle Culture", Signed(policy, new DateTimeOffset(2027, 3, 2, 22, 30, 0, TimeSpan.Zero)), StringComparison.Ordinal);
        // Mardi 23 h 30 UTC = mercredi 0 h 30 à Paris : « Pôle Sport ».
        Assert.Contains("Pôle Sport", Signed(policy, new DateTimeOffset(2027, 3, 2, 23, 30, 0, TimeSpan.Zero)), StringComparison.Ordinal);
    }
}
