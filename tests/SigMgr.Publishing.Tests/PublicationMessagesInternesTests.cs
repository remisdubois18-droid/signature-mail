using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;
using Xunit;

namespace SigMgr.Publishing.Tests;

/// <summary>
/// Paquet : signature des messages internes (« internal » par adresse) et domaines de l'organisation
/// (« internalDomains »), écrits seulement si une règle envoyée est réservée à certains messages.
/// </summary>
public sealed class PublicationMessagesInternesTests
{
    private static readonly DateOnly Monday = new(2027, 3, 1);
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");

    private static SignatureTemplate Template(string id, string name) => new()
    {
        Id = id,
        Name = name,
        Blocks = { new TextBlock { Text = "{{displayName}}" }, new TextBlock { Text = name } },
    };

    private static readonly Dictionary<string, SignatureTemplate> Templates = new()
    {
        ["standard"] = Template("standard", "Mairie"),
        ["courte"] = Template("courte", "Courte"),
        ["ventes"] = Template("ventes", "Ventes"),
    };

    private static DirectoryEntry Entry(string address, string name, params string[] groups)
    {
        var person = new DirectoryPerson { Id = address, PrimaryAddress = address };
        foreach (string g in groups)
        {
            person.Groups.Add(g);
        }

        return new DirectoryEntry(person, new SignatureProfile().Set(ProfileFields.DisplayName, name));
    }

    private static List<DirectoryEntry> Directory()
    {
        DirectoryEntry camille = Entry("camille@Conservatoire.example", "Camille Morel", "Ventes");
        camille.Person.Aliases.Add("c.morel@ville.example");
        DirectoryEntry old = Entry("ancien@ailleurs.example", "Ancien");
        old.Person.Enabled = false;
        return [Entry("alice@exemple.fr", "Alice Martin"), camille, old];
    }

    private static List<SignatureRule> Rules(MessageScope? scope = MessageScope.Internal) =>
    [
        new SignatureRule { Id = "defaut", Name = "Tous", Priority = 100, Target = RuleTarget.All(), TemplateId = "standard" },
        new SignatureRule { Id = "ventes", Name = "Ventes", Priority = 10, Target = RuleTarget.Group("Ventes"), TemplateId = "ventes" },
        new SignatureRule { Id = "courte", Name = "Courte en interne", Priority = 50, Target = RuleTarget.All(), TemplateId = "courte", Messages = scope },
    ];

    private static PublicationResult Compile(List<SignatureRule> rules, IReadOnlyList<string>? domains = null) => PublicationCompiler.Compile(new PublicationInput
    {
        InstallationId = "inst",
        Version = 1,
        Templates = Templates,
        Rules = rules,
        Directory = Directory(),
        Today = Monday,
        TimeZone = Paris,
        InternalDomains = domains,
    });

    [Fact]
    public void Affectation_des_messages_internes_et_domaines_de_l_organisation()
    {
        PublicationResult result = Compile(Rules());
        Assert.Equal(["conservatoire.example", "exemple.fr", "ville.example"], result.InternalDomains!);

        PublishedAssignment alice = result.Assignments.Single(a => a.Address == "alice@exemple.fr");
        Assert.Equal("standard", alice.TemplateId); // base inchangée
        PublishedInternalAssignment inside = alice.Internal!;
        Assert.Equal(("courte", "courte", RuleAction.ApplyTemplate), (inside.RuleId, inside.TemplateId, inside.Action));
        Assert.Equal("Courte", result.Variants.Single(v => v.Id == inside.VariantId).Name);
        Assert.Equal("courte", result.InternalDecisions["alice@exemple.fr"].RuleId);
        Assert.Equal("defaut", result.Decisions["alice@exemple.fr"].RuleId);

        string json = Encoding.UTF8.GetString(PublicationCompiler.PackageFiles(result)[PublicationCompiler.AssignmentsFile]);
        Assert.StartsWith("{\"version\":1,\"internalDomains\":[\"conservatoire.example\",\"exemple.fr\",\"ville.example\"],\"assignments\":[", json, StringComparison.Ordinal);
        Assert.Contains("\"internal\":{\"ruleId\":\"courte\",\"action\":\"ApplyTemplate\",\"lock\":\"Enforced\",\"templateId\":\"courte\",\"variantId\":\"" + inside.VariantId + "\"}", json, StringComparison.Ordinal);

        // Domaines donnés par la console (annuaire complet + Réglages) : utilisés tels quels, en minuscules et triés.
        Assert.Equal(["mairie.example", "z.example"], Compile(Rules(), ["Z.example", "mairie.example", "mairie.example"]).InternalDomains!);
    }

    [Fact]
    public void Sans_regle_reservee_paquet_identique_octet_pour_octet()
    {
        List<SignatureRule> plain = [.. Rules().Where(r => r.Id != "courte")];
        List<SignatureRule> withDraft = [.. plain, .. Rules().Where(r => r.Id == "courte").Select(r => { r.Draft = true; return r; })];
        IReadOnlyDictionary<string, byte[]> a = PublicationCompiler.PackageFiles(Compile(plain));
        IReadOnlyDictionary<string, byte[]> b = PublicationCompiler.PackageFiles(Compile(withDraft));
        foreach (string file in a.Keys)
        {
            Assert.Equal(a[file], b[file]);
        }

        string json = Encoding.UTF8.GetString(a[PublicationCompiler.AssignmentsFile]);
        Assert.DoesNotContain("internal", json, StringComparison.Ordinal);
        Assert.Null(Compile(plain).InternalDomains);
    }

    [Fact]
    public void Messages_internes_identiques_a_la_base_non_ecrits()
    {
        // « Ventes » réservée aux messages vers l'extérieur : en interne, Camille reçoit la signature de tout le monde ;
        // Alice reçoit la même chose dans les deux cas.
        List<SignatureRule> rules =
        [
            new SignatureRule { Id = "defaut", Priority = 100, Target = RuleTarget.All(), TemplateId = "standard" },
            new SignatureRule { Id = "ventes", Priority = 10, Target = RuleTarget.Group("Ventes"), TemplateId = "ventes", Messages = MessageScope.External },
        ];
        PublicationResult result = Compile(rules);
        Assert.Null(result.Assignments.Single(a => a.Address == "alice@exemple.fr").Internal);
        PublishedAssignment camille = result.Assignments.Single(a => a.Address == "camille@conservatoire.example");
        Assert.Equal("ventes", camille.TemplateId);
        Assert.Equal("standard", camille.Internal!.TemplateId);
        Assert.Equal(camille.Internal, result.Assignments.Single(a => a.Address == "c.morel@ville.example").Internal);
    }

    [Fact]
    public void Messages_internes_selon_le_jour_de_la_semaine()
    {
        List<SignatureRule> rules = Rules();
        rules.Single(r => r.Id == "courte").Days = [DayOfWeek.Monday, DayOfWeek.Tuesday];
        PublicationResult result = Compile(rules);
        PublishedAssignment alice = result.Assignments.Single(a => a.Address == "alice@exemple.fr");
        Assert.Null(alice.Periods); // vers l'extérieur : tous les jours la même chose
        PublishedInternalAssignment inside = alice.Internal!;
        Assert.Equal("courte", inside.TemplateId); // lundi
        PublishedPeriod other = Assert.Single(inside.Periods!);
        Assert.Equal("standard", other.TemplateId);
        Assert.Equal([3, 4, 5, 6, 7], other.Days!);
        Assert.Contains(result.Variants, v => v.Id == other.VariantId);
    }
}
