using System;
using System.Collections.Generic;
using System.Linq;
using SigMgr.Rules;
using Xunit;

namespace SigMgr.Rules.Tests;

/// <summary>
/// Une signature pour les messages internes (tous les destinataires dans l'organisation), une autre vers l'extérieur :
/// la règle réservée à ces messages passe avant les autres, sans changer l'affectation de base.
/// </summary>
public class MessagesInternesTests
{
    private static readonly IReadOnlySet<string> Templates = new HashSet<string> { "standard", "ventes", "courte", "noel" };
    private static readonly DateOnly Day = new(2027, 3, 1);

    private static DirectoryPerson Person(string id, params string[] groups)
    {
        var person = new DirectoryPerson { Id = id, PrimaryAddress = id + "@exemple.fr" };
        foreach (string g in groups)
        {
            person.Groups.Add(g);
        }

        return person;
    }

    private static readonly DirectoryPerson Alice = Person("alice", "Communication");
    private static readonly DirectoryPerson Bruno = Person("bruno", "Ventes");
    private static readonly DirectoryPerson Robot = Person("robot", "Techniques");
    private static readonly DirectoryPerson Chloe = Person("chloe", "Ventes", "Direction");

    private static SignatureRule Default() => new() { Id = "defaut", Name = "Tous", Priority = 100, Target = RuleTarget.All(), TemplateId = "standard" };

    private static SignatureRule Courte(MessageScope? scope = MessageScope.Internal) => new()
    {
        Id = "courte", Name = "Signature courte", Priority = 90, Target = RuleTarget.All(), TemplateId = "courte", Messages = scope,
    };

    private static List<SignatureRule> Rules() =>
    [
        Default(),
        new SignatureRule { Id = "ventes", Name = "Ventes", Priority = 10, Target = RuleTarget.Group("Ventes"), TemplateId = "ventes" },
        new SignatureRule { Id = "techniques", Priority = 1, Target = RuleTarget.Group("Techniques"), Action = RuleAction.NoSignature },
        Courte(),
    ];

    [Fact]
    public void Regle_des_messages_internes_l_emporte_pour_eux_et_jamais_vers_l_exterieur()
    {
        List<SignatureRule> rules = Rules();
        // Vers l'extérieur (base) : rien ne change.
        Assert.Equal("ventes", RulesEngine.Evaluate(rules, Bruno, Day)!.RuleId);
        Assert.Equal("defaut", RulesEngine.Evaluate(rules, Alice, Day)!.RuleId);
        // Messages internes : la signature prévue pour eux passe avant le groupe, mais pas avant « sans signature ».
        Assert.Equal("courte", RulesEngine.Evaluate(rules, Bruno, Day, MessageKind.Internal)!.RuleId);
        Assert.Equal("courte", RulesEngine.Evaluate(rules, Alice, Day, MessageKind.Internal)!.RuleId);
        Assert.Equal(RuleAction.NoSignature, RulesEngine.Evaluate(rules, Robot, Day, MessageKind.Internal)!.Action);

        IReadOnlyList<RuleCandidate> ranked = RulesEngine.Candidates(rules, Bruno, Day, MessageKind.Internal);
        Assert.True(ranked[0].Scoped);
        Assert.Equal("messages internes : la signature prévue pour eux passe avant le reste", RulesExplainer.WhyWins(ranked[0], ranked[1]));
        Assert.DoesNotContain(RulesEngine.Candidates(rules, Bruno, Day), c => c.Rule.Id == "courte");

        // Explication vers l'extérieur : la règle interne est écartée, avec la raison.
        RuleTraceStep step = RulesExplainer.Explain(rules, Bruno, Day).Single(s => s.RuleId == "courte");
        Assert.Equal(RuleTraceStatus.OtherMessages, step.Status);
        Assert.Equal("seulement pour les messages internes", step.Reason);
        Assert.Equal(RuleTraceStatus.Applied, RulesExplainer.Explain(rules, Bruno, Day, MessageKind.Internal).Single(s => s.RuleId == "courte").Status);

        // Réservée aux messages vers l'extérieur : l'inverse.
        List<SignatureRule> outside = [.. Rules().Where(r => r.Id != "courte"), Courte(MessageScope.External)];
        Assert.Equal("courte", RulesEngine.Evaluate(outside, Bruno, Day)!.RuleId);
        Assert.Equal("ventes", RulesEngine.Evaluate(outside, Bruno, Day, MessageKind.Internal)!.RuleId);
    }

    [Fact]
    public void Regle_par_defaut_pour_tous_les_messages_et_type_connu()
    {
        Assert.Contains(RulesEngine.Validate([Courte()], Templates), i => i.Severity == RuleIssueSeverity.Error && i.Message.Contains("tous les messages", StringComparison.Ordinal));
        Assert.DoesNotContain(RulesEngine.Validate(Rules(), Templates), i => i.Severity == RuleIssueSeverity.Error);
        // Une règle « tout le personnel » réservée aux messages internes n'est jamais « masquée » par la règle par défaut.
        Assert.DoesNotContain(RulesEngine.Validate(Rules(), Templates), i => i.RuleId == "courte");

        SignatureRule unknown = Courte((MessageScope)7);
        Assert.Contains(RulesEngine.Validate([Default(), unknown], Templates), i => i.Severity == RuleIssueSeverity.Error && i.RuleId == "courte");
        RulesEngine.Normalize([unknown]);
        Assert.Null(unknown.Messages);
    }

    [Fact]
    public void Banniere_reservee_aux_messages_vers_l_exterieur()
    {
        List<SignatureRule> rules = Rules();
        rules.Add(new SignatureRule { Id = "noel", Priority = 1, Layer = RuleLayer.Addition, Target = RuleTarget.All(), TemplateId = "noel", Messages = MessageScope.External });
        Assert.Single(RulesEngine.Evaluate(rules, Alice, Day)!.Additions);
        Assert.Empty(RulesEngine.Evaluate(rules, Alice, Day, MessageKind.Internal)!.Additions);
        Assert.Equal(RuleTraceStatus.OtherMessages, RulesExplainer.ExplainAdditions(rules, Alice, Day, RuleAction.ApplyTemplate, MessageKind.Internal).Single().Status);

        RuleCoverage banner = RulesExplainer.AdditionCoverage(rules, [Alice, Bruno, Robot], Day).Single();
        Assert.Equal(MessageKind.External, banner.Messages);
        Assert.Equal(["alice", "bruno"], banner.Applied);
    }

    [Fact]
    public void Pour_qui_chaque_regle_dans_sa_sorte_de_messages()
    {
        IReadOnlyList<RuleCoverage> coverage = RulesExplainer.Coverage(Rules(), [Alice, Bruno, Robot], Day);
        RuleCoverage courte = coverage.Single(c => c.RuleId == "courte");
        Assert.Equal(MessageKind.Internal, courte.Messages);
        Assert.Equal(["alice", "bruno"], courte.Applied);
        Assert.Equal("robot", Assert.Single(courte.Shadowed).PersonId);

        RuleCoverage ventes = coverage.Single(c => c.RuleId == "ventes");
        Assert.Equal(MessageKind.External, ventes.Messages);
        Assert.Equal(["bruno"], ventes.Applied);
        Assert.Equal(["alice"], coverage.Single(c => c.RuleId == "defaut").Applied);
    }

    [Fact]
    public void Egalites_a_decider_pour_les_messages_internes()
    {
        List<SignatureRule> rules =
        [
            Default(),
            new SignatureRule { Id = "ventes-int", Priority = 10, Target = RuleTarget.Group("Ventes"), TemplateId = "ventes", Messages = MessageScope.Internal },
            new SignatureRule { Id = "dir-int", Priority = 20, Target = RuleTarget.Group("Direction"), TemplateId = "courte", Messages = MessageScope.Internal },
        ];
        Assert.Empty(RulesEngine.Conflicts(rules, [Bruno, Chloe], [Day]));
        RuleConflict conflict = Assert.Single(RulesEngine.Conflicts(rules, [Bruno, Chloe], [Day], MessageKind.Internal));
        Assert.Equal(("ventes-int", "dir-int"), (conflict.FirstRuleId, conflict.SecondRuleId));
        Assert.Equal(MessageKind.Internal, conflict.Messages);
        Assert.Equal(["chloe"], conflict.PersonIds);
    }
}
