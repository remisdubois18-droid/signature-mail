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
/// Paquet : signatures selon le jour de la semaine (périodes « days »), signatures au choix pour la journée
/// (« alternatives ») et nom affiché des variantes (« name »).
/// </summary>
public sealed class PublicationJoursTests
{
    // Lundi 1er mars 2027 ; heure de Paris (UTC+1 en mars avant le changement d'heure).
    private static readonly DateOnly Monday = new(2027, 3, 1);
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
    private static readonly TimeSpan Winter = TimeSpan.FromHours(1);

    private static SignatureTemplate Template(string id, string name, TemplatePlacement placement = TemplatePlacement.Replace) => new()
    {
        Id = id,
        Name = name,
        Placement = placement,
        Blocks = { new TextBlock { Text = "{{displayName}}" }, new TextBlock { Text = name } },
    };

    private static DirectoryEntry Entry(string id, string name, params string[] groups)
    {
        var person = new DirectoryPerson { Id = id, PrimaryAddress = id + "@exemple.fr" };
        foreach (string g in groups)
        {
            person.Groups.Add(g);
        }

        return new DirectoryEntry(person, new SignatureProfile().Set(ProfileFields.DisplayName, name));
    }

    private static readonly Dictionary<string, SignatureTemplate> Templates = new()
    {
        ["standard"] = Template("standard", "Mairie"),
        ["culture"] = Template("culture", "Pôle Culture"),
        ["sport"] = Template("sport", "Pôle Sport"),
        ["salon"] = Template("salon", "Salon du sport"),
        ["noel"] = Template("noel", "Noël", TemplatePlacement.AppendToPersonal),
    };

    private static List<SignatureRule> Rules() =>
    [
        new SignatureRule { Id = "defaut", Name = "Tous", Priority = 100, Target = RuleTarget.All(), TemplateId = "standard" },
        new SignatureRule { Id = "culture", Name = "Camille culture", Priority = 50, Target = RuleTarget.User("camille"), TemplateId = "culture", Days = [DayOfWeek.Monday, DayOfWeek.Tuesday] },
        new SignatureRule { Id = "sport", Name = "Pôle Sport", Priority = 10, Target = RuleTarget.Group("Sport"), TemplateId = "sport" },
        new SignatureRule { Id = "techniques", Name = "Techniques", Priority = 1, Target = RuleTarget.Group("Techniques"), Action = RuleAction.NoSignature },
    ];

    private static readonly List<DirectoryEntry> Directory =
    [
        Entry("camille", "Camille Morel", "Sport"),
        Entry("bruno", "Bruno Leroy", "Accueil"),
        Entry("robot", "Robot", "Techniques", "Sport"),
    ];

    private static PublicationResult Compile(List<SignatureRule> rules, DateOnly today, List<DirectoryEntry>? directory = null, Dictionary<string, SignatureTemplate>? templates = null) =>
        PublicationCompiler.Compile(new PublicationInput
        {
            InstallationId = "inst",
            Version = 1,
            Templates = templates ?? Templates,
            Rules = rules,
            Directory = directory ?? Directory,
            Today = today,
            TimeZone = Paris,
        });

    private static PublishedAssignment Of(PublicationResult result, string person) => result.Assignments.Single(a => a.PersonId == person);

    [Fact]
    public void Jours_de_la_semaine_des_la_premiere_tranche()
    {
        PublicationResult result = Compile(Rules(), Monday);
        PublishedAssignment camille = Of(result, "camille");
        Assert.Equal("culture", camille.TemplateId); // lundi : base
        PublishedPeriod other = Assert.Single(camille.Periods!);
        Assert.Equal(new DateTimeOffset(2027, 3, 1, 0, 0, 0, Winter), other.From);
        Assert.Null(other.Until);
        Assert.Equal("sport", other.TemplateId);
        Assert.Equal([3, 4, 5, 6, 7], other.Days!);
        Assert.Contains(result.Variants, v => v.Id == other.VariantId);
        Assert.Null(Of(result, "bruno").Periods);
        Assert.Empty(result.ScheduledChanges);

        string json = Encoding.UTF8.GetString(PublicationCompiler.PackageFiles(result)[PublicationCompiler.AssignmentsFile]);
        Assert.Contains("\"days\":[3,4,5,6,7]", json, StringComparison.Ordinal);

        // Publié un mercredi : la base est « Pôle Sport », le lundi et le mardi « Pôle Culture ».
        PublishedAssignment wednesday = Of(Compile(Rules(), Monday.AddDays(2)), "camille");
        Assert.Equal("sport", wednesday.TemplateId);
        PublishedPeriod culture = Assert.Single(wednesday.Periods!);
        Assert.Equal("culture", culture.TemplateId);
        Assert.Equal([1, 2], culture.Days!);
        Assert.Equal(new DateTimeOffset(2027, 3, 3, 0, 0, 0, Winter), culture.From);
    }

    [Fact]
    public void Tranches_de_dates_et_jours_regroupes()
    {
        List<SignatureRule> rules = Rules();
        rules.Add(new SignatureRule { Id = "salon", Name = "Salon", Priority = 20, Target = RuleTarget.Group("Sport"), TemplateId = "salon", ValidFrom = Monday.AddDays(9), ValidUntil = Monday.AddDays(11) });
        PublicationResult result = Compile(rules, Monday);
        IReadOnlyList<PublishedPeriod> periods = Of(result, "camille").Periods!;

        Assert.Equal(3, periods.Count);
        // Jusqu'au salon : « Pôle Sport » du mercredi au dimanche.
        Assert.Equal((new DateTimeOffset(2027, 3, 1, 0, 0, 0, Winter), new DateTimeOffset(2027, 3, 10, 0, 0, 0, Winter)), (periods[0].From, periods[0].Until!.Value));
        Assert.Equal("sport", periods[0].TemplateId);
        Assert.Equal([3, 4, 5, 6, 7], periods[0].Days!);
        // Salon du mercredi 10 au vendredi 12 : tous les jours de la tranche, sans « days ».
        Assert.Equal((new DateTimeOffset(2027, 3, 10, 0, 0, 0, Winter), new DateTimeOffset(2027, 3, 13, 0, 0, 0, Winter)), (periods[1].From, periods[1].Until!.Value));
        Assert.Equal("salon", periods[1].TemplateId);
        Assert.Null(periods[1].Days);
        // Après le salon : de nouveau « Pôle Sport » sauf le lundi et le mardi.
        Assert.Equal(new DateTimeOffset(2027, 3, 13, 0, 0, 0, Winter), periods[2].From);
        Assert.Null(periods[2].Until);
        Assert.Equal([3, 4, 5, 6, 7], periods[2].Days!);
        Assert.Equal([Monday.AddDays(9), Monday.AddDays(12)], result.ScheduledChanges);
    }

    [Fact]
    public void Sans_regle_de_jours_paquet_identique_octet_pour_octet()
    {
        List<SignatureRule> plain = [.. Rules().Where(r => r.Id != "culture")];
        // Règles avec des jours mais qui ne partent pas (brouillon, arrêtée) : aucun effet sur le paquet.
        List<SignatureRule> withInactive =
        [
            .. plain,
            new SignatureRule { Id = "brouillon", Priority = 40, Draft = true, Target = RuleTarget.User("bruno"), TemplateId = "culture", Days = [DayOfWeek.Friday] },
            new SignatureRule { Id = "arretee", Priority = 41, Enabled = false, Target = RuleTarget.User("bruno"), TemplateId = "culture", Days = [DayOfWeek.Friday] },
        ];
        IReadOnlyDictionary<string, byte[]> a = PublicationCompiler.PackageFiles(Compile(plain, Monday));
        IReadOnlyDictionary<string, byte[]> b = PublicationCompiler.PackageFiles(Compile(withInactive, Monday));
        Assert.Equal(a.Keys.Order(), b.Keys.Order());
        foreach (string file in a.Keys)
        {
            Assert.Equal(a[file], b[file]);
        }

        Assert.DoesNotContain("\"days\"", Encoding.UTF8.GetString(a[PublicationCompiler.AssignmentsFile]), StringComparison.Ordinal);
        Assert.DoesNotContain("\"periods\"", Encoding.UTF8.GetString(a[PublicationCompiler.AssignmentsFile]), StringComparison.Ordinal);
    }

    [Fact]
    public void Signatures_au_choix_pour_la_journee_et_nom_des_variantes()
    {
        List<SignatureRule> rules = Rules();
        rules.Add(new SignatureRule { Id = "ancienne", Priority = 30, Target = RuleTarget.Group("Sport"), TemplateId = "salon", ValidFrom = Monday.AddDays(-20), ValidUntil = Monday.AddDays(-1) });
        PublicationResult result = Compile(rules, Monday);

        PublishedAssignment camille = Of(result, "camille");
        IReadOnlyList<string> choices = camille.Alternatives!;
        Assert.Equal(camille.VariantId, choices[0]); // la variante de base d'abord
        Assert.Equal(choices.Skip(1).Order(StringComparer.Ordinal), choices.Skip(1));
        // Culture et sport : ni la signature de tout le personnel (un service a sa propre signature), ni la campagne terminée.
        Assert.Equal(2, choices.Count);
        Dictionary<string, PublishedVariant> variants = result.Variants.ToDictionary(v => v.Id);
        Assert.All(choices, id => Assert.True(variants.ContainsKey(id)));
        Assert.Equal(["Pôle Culture", "Pôle Sport"], choices.Select(id => variants[id].Name!).Order(StringComparer.Ordinal));
        Assert.All(result.Variants, v => Assert.False(string.IsNullOrEmpty(v.Name)));

        // Compte « sans signature » : jamais de choix ; une seule signature possible : pas de choix non plus.
        Assert.Null(Of(result, "robot").Alternatives);
        Assert.Null(Of(result, "bruno").Alternatives);

        string assignments = Encoding.UTF8.GetString(PublicationCompiler.PackageFiles(result)[PublicationCompiler.AssignmentsFile]);
        string variantsJson = Encoding.UTF8.GetString(PublicationCompiler.PackageFiles(result)[PublicationCompiler.VariantsFile]);
        Assert.Contains("\"alternatives\":[\"" + camille.VariantId + "\"", assignments, StringComparison.Ordinal);
        Assert.Contains("\"name\":\"Pôle Culture\"", variantsJson, StringComparison.Ordinal);
    }

    [Fact]
    public void Nom_signature_personnelle_pour_un_complement()
    {
        List<SignatureRule> rules =
        [
            new SignatureRule { Id = "defaut", Priority = 100, Target = RuleTarget.All(), Action = RuleAction.KeepPersonal },
            new SignatureRule { Id = "noel", Priority = 1, Layer = RuleLayer.Addition, Target = RuleTarget.All(), TemplateId = "noel" },
        ];
        PublicationResult result = Compile(rules, Monday);
        PublishedVariant variant = result.VariantFor("bruno@exemple.fr")!;
        Assert.Equal(PublishedVariant.AppendToPersonal, variant.Placement);
        Assert.Equal("Signature personnelle", variant.Name);
        Assert.Null(Of(result, "bruno").Alternatives);
    }
}
