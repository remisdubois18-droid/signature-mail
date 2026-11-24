using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SigMgr.Rules;
using Xunit;

namespace SigMgr.Rules.Tests;

/// <summary>
/// « Le plus précis l'emporte » (personne nommée, puis groupe, puis tout le personnel ; campagne avant signature
/// permanente ; « aucune signature » d'un groupe toujours d'abord), jours de la semaine et égalités « À décider ».
/// </summary>
public class PrecisionEtJoursTests
{
    private static readonly IReadOnlySet<string> Templates = new HashSet<string> { "standard", "ventes", "direction", "culture", "sport", "salon" };

    // Lundi 1er mars 2027.
    private static readonly DateOnly Monday = new(2027, 3, 1);
    private static readonly DateOnly Tuesday = Monday.AddDays(1);
    private static readonly DateOnly Wednesday = Monday.AddDays(2);

    private static DirectoryPerson Person(string id, string address, params string[] groups)
    {
        var person = new DirectoryPerson { Id = id, PrimaryAddress = address };
        foreach (string g in groups)
        {
            person.Groups.Add(g);
        }

        return person;
    }

    private static readonly DirectoryPerson Alice = Person("u-alice", "alice@exemple.fr", "Communication");
    private static readonly DirectoryPerson Bruno = Person("u-bruno", "bruno@exemple.fr", "Ventes");
    private static readonly DirectoryPerson Chloe = Person("u-chloe", "chloe@exemple.fr", "Ventes", "Direction");
    private static readonly DirectoryPerson Camille = Person("u-camille", "camille@exemple.fr", "Sport");
    private static readonly DirectoryPerson Robot = Person("u-robot", "robot@exemple.fr", "Techniques");

    private static SignatureRule Default(int priority = 100) => new() { Id = "defaut", Name = "Tous", Priority = priority, Target = RuleTarget.All(), TemplateId = "standard" };

    private static SignatureRule Rule(string id, RuleTarget target, string? template, int priority, RuleAction action = RuleAction.ApplyTemplate) => new()
    {
        Id = id, Name = id, Priority = priority, Target = target, TemplateId = template, Action = action,
    };

    private static SignatureRule Days(SignatureRule rule, params DayOfWeek[] days)
    {
        rule.Days = [.. days];
        return rule;
    }

    [Fact]
    public void Personne_nommee_puis_groupe_puis_tout_le_personnel_quelle_que_soit_la_priorite()
    {
        // Priorités volontairement « à l'envers » : la précision décide.
        SignatureRule[] rules = [Default(priority: 1), Rule("ventes", RuleTarget.Group("Ventes"), "ventes", 50), Rule("bruno", RuleTarget.User("bruno@exemple.fr"), "direction", 99)];
        Assert.Equal("bruno", RulesEngine.Evaluate(rules, Bruno)!.RuleId);
        Assert.Equal("ventes", RulesEngine.Evaluate(rules, Chloe)!.RuleId);
        Assert.Equal("defaut", RulesEngine.Evaluate(rules, Alice)!.RuleId);

        // Une personne nommée dans les cibles supplémentaires compte comme nommée.
        SignatureRule mixed = Rule("mixte", RuleTarget.Group("Communication"), "salon", 98);
        mixed.AlsoTargets = [RuleTarget.User("chloe@exemple.fr")];
        Assert.Equal("mixte", RulesEngine.Evaluate([.. rules, mixed], Chloe)!.RuleId);
        RuleCandidate first = RulesEngine.Candidates([.. rules, mixed], Chloe, Monday)[0];
        Assert.Equal(MatchLevel.Person, first.Level);
        Assert.Equal(MatchLevel.Group, RulesEngine.Candidates([.. rules, mixed], Alice, Monday)[0].Level);
        Assert.DoesNotContain(RulesEngine.Validate([.. rules, mixed], Templates), i => i.Severity == RuleIssueSeverity.Error);
    }

    [Fact]
    public void Pendant_ses_dates_une_campagne_passe_avant_une_signature_permanente()
    {
        SignatureRule salon = Rule("salon", RuleTarget.Group("Ventes"), "salon", 90);
        salon.ValidFrom = Tuesday;
        salon.ValidUntil = Wednesday;
        SignatureRule[] rules = [Default(), Rule("bruno", RuleTarget.User("u-bruno"), "direction", 1), salon];
        Assert.Equal("bruno", RulesEngine.Evaluate(rules, Bruno, Monday)!.RuleId);
        Assert.Equal("salon", RulesEngine.Evaluate(rules, Bruno, Tuesday)!.RuleId); // même face à une personne nommée
        Assert.Equal("bruno", RulesEngine.Evaluate(rules, Bruno, Wednesday.AddDays(1))!.RuleId);

        IReadOnlyList<RuleCandidate> ranked = RulesEngine.Candidates(rules, Bruno, Tuesday);
        Assert.Equal(["salon", "bruno", "defaut"], ranked.Select(c => c.Rule.Id));
        Assert.Equal("pendant ses dates, passe avant une signature permanente", RulesExplainer.WhyWins(ranked[0], ranked[1]));
    }

    [Fact]
    public void Aucune_signature_pour_un_groupe_gagne_toujours_mais_pas_pour_tout_le_personnel()
    {
        SignatureRule campagne = Rule("campagne", RuleTarget.All(), "salon", 2);
        campagne.ValidFrom = Monday;
        SignatureRule[] rules =
        [
            Default(),
            Rule("techniques", RuleTarget.Group("Techniques"), null, 90, RuleAction.NoSignature),
            Rule("robot", RuleTarget.User("robot@exemple.fr"), "direction", 1),
            campagne,
        ];
        RuleDecision robot = RulesEngine.Evaluate(rules, Robot, Monday)!;
        Assert.Equal(RuleAction.NoSignature, robot.Action);
        Assert.Equal("techniques", robot.RuleId);
        RuleCandidate winner = RulesEngine.Candidates(rules, Robot, Monday)[0];
        Assert.True(winner.AlwaysWithout);
        Assert.Equal("« sans signature » passe toujours avant", RulesExplainer.WhyWins(winner, RulesEngine.Candidates(rules, Robot, Monday)[1]));

        // « Tout le personnel : aucune signature » n'est qu'une règle par défaut : un groupe passe avant.
        var none = new SignatureRule { Id = "rien", Priority = 1, Target = RuleTarget.All(), Action = RuleAction.NoSignature };
        Assert.Equal("ventes", RulesEngine.Evaluate([none, Rule("ventes", RuleTarget.Group("Ventes"), "ventes", 50)], Bruno, Monday)!.RuleId);
    }

    [Fact]
    public void Jours_de_la_semaine_lundi_et_mardi_puis_signature_habituelle()
    {
        SignatureRule culture = Days(Rule("culture", RuleTarget.User("u-camille"), "culture", 50), DayOfWeek.Monday, DayOfWeek.Tuesday);
        SignatureRule[] rules = [Default(), culture, Rule("sport", RuleTarget.Group("Sport"), "sport", 10)];

        Assert.True(culture.IsActiveOn(Monday));
        Assert.True(culture.IsActiveOn(Tuesday));
        Assert.False(culture.IsActiveOn(Wednesday));
        Assert.True(culture.HasDays);
        Assert.True(culture.IsTimeLimited);
        Assert.False(culture.IsTemporary);
        Assert.Empty(RulesEngine.ChangeDates(rules, Monday)); // les jours ne sont pas des dates de changement

        Assert.Equal("culture", RulesEngine.Evaluate(rules, Camille, Monday)!.TemplateId);
        Assert.Equal("culture", RulesEngine.Evaluate(rules, Camille, Tuesday.AddDays(7))!.TemplateId);
        Assert.Equal("sport", RulesEngine.Evaluate(rules, Camille, Wednesday)!.TemplateId);
        Assert.Equal("sport", RulesEngine.Evaluate(rules, Camille, Monday.AddDays(6))!.TemplateId); // dimanche

        // Explication : pourquoi ce jour-là, et pourquoi pas le mercredi.
        RuleTraceStep monday = RulesExplainer.Explain(rules, Camille, Monday).Single(s => s.RuleId == "culture");
        Assert.Equal(RuleTraceStatus.Applied, monday.Status);
        Assert.Equal(MatchLevel.Person, monday.Level);
        Assert.Equal("le lundi et le mardi, passe avant la signature habituelle", monday.Reason);
        RuleTraceStep wednesday = RulesExplainer.Explain(rules, Camille, Wednesday).Single(s => s.RuleId == "culture");
        Assert.Equal(RuleTraceStatus.OutsidePeriod, wednesday.Status);
        Assert.Equal("pas ce jour-là (seulement le lundi et le mardi)", wednesday.Reason);
        Assert.Equal("le lundi, le mercredi et le dimanche", RulesExplainer.DaysText([DayOfWeek.Sunday, DayOfWeek.Wednesday, DayOfWeek.Monday]));
    }

    [Fact]
    public void Validation_des_jours_et_regle_par_defaut_valable_tous_les_jours()
    {
        SignatureRule weekdayDefault = Days(Default(), DayOfWeek.Monday);
        Assert.Contains(RulesEngine.Validate([weekdayDefault], Templates), i => i.Severity == RuleIssueSeverity.Error && i.Message.Contains("tous les jours", StringComparison.Ordinal));

        SignatureRule allDays = Days(Default(), Enum.GetValues<DayOfWeek>());
        Assert.False(allDays.HasDays);
        Assert.DoesNotContain(RulesEngine.Validate([allDays], Templates), i => i.Severity == RuleIssueSeverity.Error);

        SignatureRule unknown = Days(Rule("x", RuleTarget.Group("Ventes"), "ventes", 5), (DayOfWeek)9);
        Assert.Contains(RulesEngine.Validate([Default(), unknown], Templates), i => i.Severity == RuleIssueSeverity.Error && i.RuleId == "x");
    }

    [Fact]
    public void Normalisation_des_jours_et_des_choix_faits()
    {
        SignatureRule a = Days(Rule("a", RuleTarget.Group("Ventes"), "ventes", 5), DayOfWeek.Sunday, DayOfWeek.Tuesday, DayOfWeek.Monday, DayOfWeek.Tuesday);
        a.WinsOver = ["b", "a", "inconnue", "b", string.Empty];
        SignatureRule b = Days(Rule("b", RuleTarget.Group("Direction"), "direction", 6), Enum.GetValues<DayOfWeek>());
        b.WinsOver = [];
        SignatureRule c = Days(Rule("c", RuleTarget.Group("Direction"), "direction", 7));
        RulesEngine.Normalize([a, b, c]);

        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Sunday], a.Days!);
        Assert.Equal(["b"], a.WinsOver!);
        Assert.Null(b.Days);
        Assert.Null(b.WinsOver);
        Assert.Null(c.Days);
    }

    [Fact]
    public void Un_choix_fait_dans_A_decider_departage_une_egalite()
    {
        SignatureRule ventes = Rule("ventes", RuleTarget.Group("Ventes"), "ventes", 20);
        SignatureRule direction = Rule("direction", RuleTarget.Group("Direction"), "direction", 10);
        List<SignatureRule> rules = [Default(), ventes, direction];

        // À égalité (deux groupes), la priorité départage en attendant ; l'égalité est signalée.
        Assert.Equal("direction", RulesEngine.Evaluate(rules, Chloe, Monday)!.RuleId);
        RuleConflict conflict = Assert.Single(RulesEngine.Conflicts(rules, [Alice, Bruno, Chloe], [Monday, Tuesday]));
        Assert.Equal(("direction", "ventes", "direction"), (conflict.FirstRuleId, conflict.SecondRuleId, conflict.WinnerRuleId));
        Assert.Equal(["u-chloe"], conflict.PersonIds);
        Assert.Equal(2, RulesEngine.Undecided(RulesEngine.Candidates(rules, Chloe, Monday)).Count);

        RuleTraceStep tied = RulesExplainer.Explain(rules, Chloe, Monday).Single(s => s.RuleId == "ventes");
        Assert.Equal(RuleTraceStatus.NotReached, tied.Status);
        Assert.True(tied.Undecided);
        Assert.Equal("à décider : en attendant, le premier de la liste l'emporte", tied.Reason);
        TiedPerson tie = Assert.Single(RulesExplainer.Coverage(rules, [Alice, Bruno, Chloe], Monday).Single(c => c.RuleId == "ventes").Tied);
        Assert.Equal(new TiedPerson("u-chloe", "direction", WinsNow: false), tie);

        // Décidé : « Ventes » l'emporte pour Chloé, plus rien à décider.
        ventes.WinsOver = ["direction"];
        Assert.Equal("ventes", RulesEngine.Evaluate(rules, Chloe, Monday)!.RuleId);
        Assert.Empty(RulesEngine.Conflicts(rules, [Alice, Bruno, Chloe], [Monday]));
        IReadOnlyList<RuleCandidate> ranked = RulesEngine.Candidates(rules, Chloe, Monday);
        Assert.Equal("choix fait dans « À décider »", RulesExplainer.WhyWins(ranked[0], ranked[1]));
        Assert.Empty(RulesExplainer.Coverage(rules, [Chloe], Monday).SelectMany(c => c.Tied));
    }

    [Fact]
    public void Pas_d_egalite_a_decider_pour_tout_le_personnel_ni_pour_une_meme_signature()
    {
        // « Tout le personnel sauf la direction » placé avant la règle par défaut : départagé par la priorité, sans rien à décider.
        var saufDirection = new SignatureRule { Id = "sauf", Priority = 50, Target = RuleTarget.All(), TemplateId = "ventes" };
        saufDirection.Exclusions.Add(RuleTarget.Group("Direction"));
        List<SignatureRule> rules = [Default(), saufDirection];
        Assert.Equal("sauf", RulesEngine.Evaluate(rules, Alice, Monday)!.RuleId);
        Assert.Equal("defaut", RulesEngine.Evaluate(rules, Chloe, Monday)!.RuleId);
        Assert.Empty(RulesEngine.Conflicts(rules, [Alice, Bruno, Chloe], [Monday]));
        Assert.DoesNotContain(RulesEngine.Validate(rules, Templates), i => i.RuleId == "sauf");

        // Deux groupes qui donnent la même signature : rien à décider.
        List<SignatureRule> same = [Default(), Rule("v", RuleTarget.Group("Ventes"), "ventes", 20), Rule("d", RuleTarget.Group("Direction"), "ventes", 10)];
        Assert.Empty(RulesEngine.Conflicts(same, [Chloe], [Monday]));

        // Une campagne d'un groupe face à la signature permanente d'un autre : pas le même rang, rien à décider.
        SignatureRule campagne = Rule("campagne", RuleTarget.Group("Ventes"), "salon", 30);
        campagne.ValidFrom = Monday;
        Assert.Empty(RulesEngine.Conflicts([Default(), campagne, Rule("d", RuleTarget.Group("Direction"), "direction", 10)], [Chloe], [Monday]));
    }

    [Fact]
    public void Decision_deterministe_avec_jours_et_choix_faits()
    {
        SignatureRule ventes = Rule("ventes", RuleTarget.Group("Ventes"), "ventes", 20);
        ventes.WinsOver = new Collection<string> { "direction" };
        var rules = new List<SignatureRule>
        {
            Default(),
            ventes,
            Rule("direction", RuleTarget.Group("Direction"), "direction", 10),
            Days(Rule("culture", RuleTarget.User("u-camille"), "culture", 5), DayOfWeek.Monday, DayOfWeek.Tuesday),
            Rule("sport", RuleTarget.Group("Sport"), "sport", 30),
        };
        DirectoryPerson[] people = [Alice, Bruno, Chloe, Camille, Robot];
        DateOnly[] days = [Monday, Tuesday, Wednesday];
        string[] expected = [.. days.SelectMany(d => people.Select(p => RulesEngine.Evaluate(rules, p, d)!.RuleId))];
        var random = new Random(20261124);
        for (int i = 0; i < 100; i++)
        {
            List<SignatureRule> shuffled = [.. rules.OrderBy(_ => random.Next())];
            Assert.Equal(expected, days.SelectMany(d => people.Select(p => RulesEngine.Evaluate(shuffled, p, d)!.RuleId)).ToArray());
        }
    }
}
