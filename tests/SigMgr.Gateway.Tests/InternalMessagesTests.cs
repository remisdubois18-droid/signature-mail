using System;
using System.Collections.Generic;
using SigMgr.Gateway;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;
using Xunit;

namespace SigMgr.Gateway.Tests;

/// <summary>
/// Messages internes : quand tous les destinataires sont dans les domaines publiés avec le paquet, la passerelle
/// applique la signature prévue pour eux ; dès qu'un destinataire est extérieur (ou inconnu), celle de base.
/// </summary>
public sealed class InternalMessagesTests
{
    private static readonly DateOnly Monday = new(2027, 3, 1);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }

    private static GatewayPolicy Policy(bool withDays = false)
    {
        var standard = new SignatureTemplate { Id = "std", Name = "Standard", Blocks = { new TextBlock { Text = "{{displayName}} — Mairie de Villeneuve, 1 place de la Mairie" } } };
        var courte = new SignatureTemplate { Id = "courte", Name = "Courte", Blocks = { new TextBlock { Text = "{{displayName}} — poste 204" } } };
        var bruno = new DirectoryPerson { Id = "u-bruno", PrimaryAddress = "bruno@mairie.example" };
        var agent = new DirectoryPerson { Id = "u-agent", PrimaryAddress = "agent@ecole.mairie.example" };
        var courteRule = new SignatureRule { Id = "courte", Priority = 5, Target = RuleTarget.User("u-bruno"), TemplateId = "courte", Messages = MessageScope.Internal };
        if (withDays)
        {
            courteRule.Days = [DayOfWeek.Monday];
        }

        PublicationResult result = PublicationCompiler.Compile(new PublicationInput
        {
            InstallationId = "inst",
            Version = 1,
            Templates = new Dictionary<string, SignatureTemplate> { ["std"] = standard, ["courte"] = courte },
            Rules =
            [
                new SignatureRule { Id = "defaut", Priority = 100, Target = RuleTarget.All(), TemplateId = "std" },
                courteRule,
            ],
            Directory =
            [
                new DirectoryEntry(bruno, new SignatureProfile().Set(ProfileFields.DisplayName, "Bruno Leroy")),
                new DirectoryEntry(agent, new SignatureProfile().Set(ProfileFields.DisplayName, "Agent")),
            ],
            Today = Monday,
            TimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris"),
            InternalDomains = ["mairie.example"],
        });
        IReadOnlyDictionary<string, byte[]> files = PublicationCompiler.PackageFiles(result);
        return GatewayPolicy.FromFiles(files[PublicationCompiler.AssignmentsFile], files[PublicationCompiler.VariantsFile]);
    }

    private static string Signed(GatewayPolicy policy, string from, IEnumerable<string> recipients, SignatureApplierOptions? options = null, DateTimeOffset? at = null)
    {
        var mail = new RawMail("From: Expéditeur <" + from + ">\r\nTo: x@x.example\r\nSubject: s\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nBonjour\r\n");
        mail.Envelope.Recipients.AddRange(recipients);
        options ??= new SignatureApplierOptions();
        options.Clock = new FixedClock(at ?? new DateTimeOffset(2027, 3, 1, 10, 0, 0, TimeSpan.FromHours(1)));
        var applier = new SignatureApplier(policy, new ProcessedStamp(TestPolicy.Secret), options);
        ApplyResult result = applier.Apply(mail.Headers, mail.Body, mail.Envelope);
        return mail.After(result).Parse().TextBody ?? string.Empty;
    }

    [Fact]
    public void Tous_les_destinataires_internes_signature_interne_sinon_celle_de_base()
    {
        GatewayPolicy policy = Policy();
        Assert.Equal(["mairie.example"], policy.InternalDomains);
        Assert.Contains("poste 204", Signed(policy, "bruno@mairie.example", ["<alice@mairie.example>", "agent@ECOLE.Mairie.example"]), StringComparison.Ordinal);
        Assert.Contains("1 place de la Mairie", Signed(policy, "bruno@mairie.example", ["alice@mairie.example", "client@exterieur.example"]), StringComparison.Ordinal);
        Assert.Contains("1 place de la Mairie", Signed(policy, "bruno@mairie.example", []), StringComparison.Ordinal); // destinataires inconnus
        Assert.Contains("1 place de la Mairie", Signed(policy, "bruno@mairie.example", ["x@fausse-mairie.example"]), StringComparison.Ordinal);
        // Sans signature interne propre : celle de base, même entre collègues.
        Assert.Contains("1 place de la Mairie", Signed(policy, "agent@ecole.mairie.example", ["bruno@mairie.example"]), StringComparison.Ordinal);

        Assert.True(policy.IsInternalAddress("a@sous.service.mairie.example"));
        Assert.False(policy.IsInternalAddress("a@mairie.example.attaque.example"));
        Assert.False(policy.IsInternalMessage([]));
    }

    [Fact]
    public void Signature_interne_appliquee_meme_si_la_passerelle_laisse_les_messages_internes_sans_signature()
    {
        GatewayPolicy policy = Policy();
        var options = new SignatureApplierOptions { InternalDomains = new HashSet<string>(["mairie.example"], StringComparer.OrdinalIgnoreCase) };
        Assert.Contains("poste 204", Signed(policy, "bruno@mairie.example", ["alice@mairie.example"], options), StringComparison.Ordinal);
        // Expéditeur sans signature interne propre : réglage de la passerelle respecté (rien n'est imposé).
        Assert.DoesNotContain("Mairie de Villeneuve", Signed(policy, "agent@ecole.mairie.example", ["bruno@mairie.example"], new SignatureApplierOptions
        {
            InternalDomains = new HashSet<string>(["mairie.example", "ecole.mairie.example"], StringComparer.OrdinalIgnoreCase),
        }), StringComparison.Ordinal);
    }

    [Fact]
    public void Signature_interne_selon_le_jour()
    {
        GatewayPolicy policy = Policy(withDays: true);
        var paris = TimeSpan.FromHours(1);
        Assert.Contains("poste 204", Signed(policy, "bruno@mairie.example", ["alice@mairie.example"], at: new DateTimeOffset(2027, 3, 8, 9, 0, 0, paris)), StringComparison.Ordinal);
        Assert.Contains("1 place de la Mairie", Signed(policy, "bruno@mairie.example", ["alice@mairie.example"], at: new DateTimeOffset(2027, 3, 9, 9, 0, 0, paris)), StringComparison.Ordinal);
    }
}
