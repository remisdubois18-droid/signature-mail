using System;
using System.Collections.Generic;
using System.Linq;
using SigMgr.Rules;
using Xunit;

namespace SigMgr.Rules.Tests;

/// <summary>Ajouts sous la signature (bannières) et brouillons gardés pour plus tard.</summary>
public class AdditionsTests
{
    private static readonly IReadOnlySet<string> Templates = new HashSet<string> { "standard", "noel", "logo", "salon" };

    private static readonly DirectoryPerson Alice = Person("u-alice", "alice@exemple.fr", "Communication");
    private static readonly DirectoryPerson Robot = Person("u-robot", "robot@exemple.fr", "Techniques");

    private static DirectoryPerson Person(string id, string address, params string[] groups)
    {
        var person = new DirectoryPerson { Id = id, PrimaryAddress = address };
        foreach (string g in groups)
        {
            person.Groups.Add(g);
        }

        return person;
    }

    private static List<SignatureRule> Base(RuleAction action = RuleAction.ApplyTemplate) =>
    [
        new SignatureRule { Id = "techniques", Priority = 1, Target = RuleTarget.Group("Techniques"), Action = RuleAction.NoSignature },
        new SignatureRule { Id = "defaut", Priority = 100, Target = RuleTarget.All(), Action = action, TemplateId = action == RuleAction.ApplyTemplate ? "standard" : null },
    ];

    private static SignatureRule Banner(string id, string template, int priority, DateOnly? from = null, DateOnly? until = null) => new()
    {
        Id = id, Name = id, Layer = RuleLayer.Addition, Priority = priority, Target = RuleTarget.All(), TemplateId = template, ValidFrom = from, ValidUntil = until,
    };

    [Fact]
    public void La_banniere_s_ajoute_sous_la_signature_sans_la_remplacer()
    {
        List<SignatureRule> rules = [.. Base(), Banner("noel", "noel", 1)];
        RuleDecision decision = RulesEngine.Evaluate(rules, Alice)!;
        Assert.Equal("defaut", decision.RuleId);
        Assert.Equal("standard", decision.TemplateId);
        Assert.Equal([new RuleAddition("noel", "noel")], decision.Additions);
    }

    [Fact]
    public void Les_ajouts_s_empilent_dans_l_ordre_et_jamais_pour_aucune_signature()
    {
        List<SignatureRule> rules = [.. Base(RuleAction.KeepPersonal), Banner("logo", "logo", 1), Banner("noel", "noel", 2)];
        RuleDecision alice = RulesEngine.Evaluate(rules, Alice)!;
        Assert.Equal(RuleAction.KeepPersonal, alice.Action);
        Assert.Equal(["logo", "noel"], alice.Additions.Select(a => a.TemplateId));
        Assert.Empty(RulesEngine.Evaluate(rules, Robot)!.Additions);
        Assert.DoesNotContain(RulesEngine.Validate(rules, Templates), i => i.Severity == RuleIssueSeverity.Error);
    }

    [Fact]
    public void La_periode_d_un_ajout_est_incluse_et_change_le_calendrier()
    {
        var from = new DateOnly(2026, 12, 1);
        var until = new DateOnly(2026, 12, 31);
        List<SignatureRule> rules = [.. Base(), Banner("noel", "noel", 1, from, until)];
        Assert.Empty(RulesEngine.Evaluate(rules, Alice, from.AddDays(-1))!.Additions);
        Assert.Single(RulesEngine.Evaluate(rules, Alice, from)!.Additions);
        Assert.Single(RulesEngine.Evaluate(rules, Alice, until)!.Additions);
        Assert.Empty(RulesEngine.Evaluate(rules, Alice, until.AddDays(1))!.Additions);
        Assert.Equal([from, until.AddDays(1)], RulesEngine.ChangeDates(rules, new DateOnly(2026, 11, 20)));
    }

    [Fact]
    public void Un_brouillon_n_est_ni_evalue_ni_valide_ni_programme()
    {
        SignatureRule draft = Banner("noel", "noel", 1, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        draft.Draft = true;
        // Brouillon incomplet (pas encore d'image) : aucune erreur tant qu'il est gardé pour plus tard.
        var incomplete = new SignatureRule { Id = "brouillon", Draft = true, Priority = 1, Target = RuleTarget.Group(string.Empty), Layer = RuleLayer.Addition };
        List<SignatureRule> rules = [.. Base(), draft, incomplete];
        Assert.Empty(RulesEngine.Evaluate(rules, Alice, new DateOnly(2026, 12, 10))!.Additions);
        Assert.Empty(RulesEngine.ChangeDates(rules, new DateOnly(2026, 11, 20)));
        Assert.DoesNotContain(RulesEngine.Validate(rules, Templates), i => i.Severity == RuleIssueSeverity.Error);

        // Un brouillon de signature ne décide jamais, même prioritaire.
        var signatureDraft = new SignatureRule { Id = "direction", Priority = 2, Draft = true, Target = RuleTarget.All(), TemplateId = "salon" };
        Assert.Equal("defaut", RulesEngine.Evaluate([.. Base(), signatureDraft], Alice)!.RuleId);
        Assert.Equal(RuleTraceStatus.Draft, RulesExplainer.Explain([.. Base(), signatureDraft], Alice, DateOnly.FromDateTime(DateTime.Today)).Single(s => s.RuleId == "direction").Status);
    }

    [Fact]
    public void Priorites_par_couche_et_regle_par_defaut_hors_ajouts()
    {
        // Même numéro de priorité dans deux couches différentes : autorisé.
        List<SignatureRule> rules = [.. Base(), Banner("noel", "noel", 1)];
        Assert.DoesNotContain(RulesEngine.Validate(rules, Templates), i => i.Severity == RuleIssueSeverity.Error);

        // Un ajout « tout le monde » ne remplace pas la règle par défaut de la couche signature.
        List<SignatureRule> onlyBanner = [Banner("noel", "noel", 1)];
        Assert.Contains(RulesEngine.Validate(onlyBanner, Templates), i => i.Severity == RuleIssueSeverity.Error && i.Message.Contains("par défaut", StringComparison.Ordinal));

        // Un ajout doit appliquer une bannière.
        var wrong = Banner("x", "noel", 2);
        wrong.Action = RuleAction.NoSignature;
        Assert.Contains(RulesEngine.Validate([.. Base(), wrong], Templates), i => i.RuleId == "x" && i.Severity == RuleIssueSeverity.Error);
    }

    [Fact]
    public void Plusieurs_groupes_ou_personnes_vises()
    {
        var bob = Person("u-bob", "bob@exemple.fr", "Ventes");
        var carla = Person("u-carla", "carla@exemple.fr", "Direction");
        SignatureRule salon = Banner("salon", "salon", 1);
        salon.Target = RuleTarget.Group("Communication");
        salon.AlsoTargets = [RuleTarget.Group("Ventes"), RuleTarget.User("carla@exemple.fr")];
        List<SignatureRule> rules = [.. Base(), salon];
        Assert.Single(RulesEngine.Evaluate(rules, Alice)!.Additions);
        Assert.Single(RulesEngine.Evaluate(rules, bob)!.Additions);
        Assert.Single(RulesEngine.Evaluate(rules, carla)!.Additions);
        Assert.Empty(RulesEngine.Evaluate(rules, Person("u-dan", "dan@exemple.fr", "RH"))!.Additions);

        salon.AlsoTargets.Add(RuleTarget.Group(string.Empty));
        Assert.Contains(RulesEngine.Validate(rules, Templates), i => i.RuleId == "salon" && i.Severity == RuleIssueSeverity.Error);
    }

    [Fact]
    public void Couverture_d_un_ajout()
    {
        SignatureRule noel = Banner("noel", "noel", 1);
        noel.Exclusions.Add(RuleTarget.User("alice@exemple.fr"));
        var bob = Person("u-bob", "bob@exemple.fr", "Communication");
        RuleCoverage coverage = RulesExplainer.AdditionCoverage([.. Base(), noel], [Alice, Robot, bob], DateOnly.FromDateTime(DateTime.Today)).Single();
        Assert.Equal(["u-bob"], coverage.Applied);
        Assert.Equal(["u-alice"], coverage.Excluded);
        Assert.Equal("u-robot", Assert.Single(coverage.Shadowed).PersonId);
    }
}
