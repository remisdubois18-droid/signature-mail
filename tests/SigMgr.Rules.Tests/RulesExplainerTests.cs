using System;
using System.Collections.Generic;
using System.Linq;
using SigMgr.Rules;
using Xunit;

namespace SigMgr.Rules.Tests;

public class RulesExplainerTests
{
    private static readonly DateOnly Day = new(2026, 11, 19);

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

    private static List<SignatureRule> Rules()
    {
        var ventes = new SignatureRule { Id = "ventes", Priority = 10, Target = RuleTarget.Group("Ventes"), TemplateId = "ventes" };
        ventes.Exclusions.Add(RuleTarget.User("chloe@exemple.fr"));
        return
        [
            new SignatureRule { Id = "defaut", Priority = 100, Target = RuleTarget.All(), TemplateId = "standard" },
            ventes,
            new SignatureRule { Id = "salon", Priority = 5, Target = RuleTarget.Group("Communication"), TemplateId = "salon", ValidFrom = Day.AddDays(2), ValidUntil = Day.AddDays(4) },
            new SignatureRule { Id = "ancienne", Priority = 7, Target = RuleTarget.All(), TemplateId = "vieux", Enabled = false },
        ];
    }

    [Fact]
    public void Explication_suit_l_ordre_et_donne_le_sort_de_chaque_regle()
    {
        IReadOnlyList<RuleTraceStep> trace = RulesExplainer.Explain(Rules(), Chloe, Day);

        // Ordre général : campagne d'abord, puis groupe, puis tout le personnel (priorité entre les deux « Tous »).
        Assert.Equal(["salon", "ventes", "ancienne", "defaut"], trace.Select(s => s.RuleId));
        Assert.Equal([1, 2, 3, 4], trace.Select(s => s.Position));
        Assert.Equal(RuleTraceStatus.OutsidePeriod, trace[0].Status);
        Assert.Equal(RuleTraceStatus.Excluded, trace[1].Status);
        Assert.Equal("chloe@exemple.fr", trace[1].MatchedExclusion!.Value);
        Assert.Equal(RuleTraceStatus.Disabled, trace[2].Status);
        Assert.Equal(RuleTraceStatus.Applied, trace[3].Status);
    }

    [Fact]
    public void Regles_apres_la_decision_ne_sont_pas_atteintes()
    {
        IReadOnlyList<RuleTraceStep> trace = RulesExplainer.Explain(Rules(), Bruno, Day);
        Assert.Equal(RuleTraceStatus.Applied, trace.Single(s => s.RuleId == "ventes").Status);
        RuleTraceStep fallback = trace.Single(s => s.RuleId == "defaut");
        Assert.Equal(RuleTraceStatus.NotReached, fallback.Status);
        Assert.True(fallback.Targets);
        Assert.Equal(RuleTraceStatus.NotTargeted, RulesExplainer.Explain(Rules(), Alice, Day).Single(s => s.RuleId == "ventes").Status);
    }

    [Fact]
    public void Periode_prise_en_compte_selon_la_date()
    {
        Assert.Equal(RuleTraceStatus.Applied, RulesExplainer.Explain(Rules(), Alice, Day.AddDays(3)).Single(s => s.RuleId == "salon").Status);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(10)]
    public void Explication_identique_a_la_decision_du_moteur(int offset)
    {
        DateOnly on = Day.AddDays(offset);
        foreach (DirectoryPerson person in new[] { Alice, Bruno, Chloe })
        {
            string? expected = RulesEngine.Evaluate(Rules(), person, on)?.RuleId;
            string? explained = RulesExplainer.Explain(Rules(), person, on).SingleOrDefault(s => s.Status == RuleTraceStatus.Applied)?.RuleId;
            Assert.Equal(expected, explained);
        }
    }

    [Fact]
    public void Pour_qui_chaque_regle_s_applique()
    {
        var disabled = Person("u-off", "off@exemple.fr", "Ventes");
        disabled.Enabled = false;
        IReadOnlyList<RuleCoverage> coverage = RulesExplainer.Coverage(Rules(), [Alice, Bruno, Chloe, disabled], Day);

        RuleCoverage ventes = coverage.Single(c => c.RuleId == "ventes");
        Assert.True(ventes.Active);
        Assert.Equal(["u-bruno"], ventes.Applied);
        Assert.Equal(["u-chloe"], ventes.Excluded);

        RuleCoverage defaut = coverage.Single(c => c.RuleId == "defaut");
        Assert.Equal(["u-alice", "u-chloe"], defaut.Applied);
        ShadowedPerson shadowed = Assert.Single(defaut.Shadowed);
        Assert.Equal(("u-bruno", "ventes"), (shadowed.PersonId, shadowed.DecidedByRuleId));
        Assert.Equal("son groupe « Ventes » passe avant tout le personnel", shadowed.Reason);

        RuleCoverage ancienne = coverage.Single(c => c.RuleId == "ancienne");
        Assert.False(ancienne.Active);
        Assert.Empty(ancienne.Applied);
        Assert.Equal(3, ancienne.Shadowed.Count);

        Assert.False(coverage.Single(c => c.RuleId == "salon").Active);
    }

    [Fact]
    public void Brouillon_incomplet_tolere()
    {
        var rules = new List<SignatureRule>
        {
            new() { Id = "sans-cible", Priority = 1, Target = null!, TemplateId = "x" },
            new() { Id = string.Empty, Priority = 2, Target = RuleTarget.Group(string.Empty), TemplateId = "x" },
            new() { Id = "defaut", Priority = 3, Target = RuleTarget.All(), TemplateId = "standard" },
        };
        rules[2].Exclusions.Add(null!);

        IReadOnlyList<RuleTraceStep> trace = RulesExplainer.Explain(rules, Alice, Day);
        Assert.Equal(RuleTraceStatus.NotTargeted, trace[0].Status);
        Assert.Equal(RuleTraceStatus.Applied, trace[2].Status);
        Assert.Equal(3, RulesExplainer.Coverage(rules, [Alice], Day).Count);
    }
}
