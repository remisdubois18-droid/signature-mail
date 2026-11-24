using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SigMgr.Rules;
using Xunit;

namespace SigMgr.Rules.Tests;

public class RulesEngineTests
{
    private static readonly IReadOnlySet<string> Templates = new HashSet<string> { "standard", "ventes", "direction", "alice-perso" };

    private static SignatureRule Default(int priority = 100) => new()
    {
        Id = "defaut", Name = "Tous", Priority = priority, Target = RuleTarget.All(), TemplateId = "standard",
    };

    private static SignatureRule ForGroup(string id, string group, string template, int priority) => new()
    {
        Id = id, Name = id, Priority = priority, Target = RuleTarget.Group(group), TemplateId = template,
    };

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

    [Fact]
    public void Regle_par_defaut_pour_tous()
    {
        RuleDecision? decision = RulesEngine.Evaluate([Default()], Alice);
        Assert.Equal("standard", decision!.TemplateId);
        Assert.Equal(LockLevel.Enforced, decision.Lock);
    }

    [Fact]
    public void Regle_de_groupe_prioritaire_sur_le_defaut()
    {
        var rules = new[] { Default(), ForGroup("r-ventes", "Ventes", "ventes", 10) };
        Assert.Equal("ventes", RulesEngine.Evaluate(rules, Bruno)!.TemplateId);
        Assert.Equal("standard", RulesEngine.Evaluate(rules, Alice)!.TemplateId);
    }

    [Fact]
    public void Plus_petite_priorite_gagne_entre_deux_groupes()
    {
        var rules = new[] { Default(), ForGroup("r-ventes", "Ventes", "ventes", 20), ForGroup("r-dir", "Direction", "direction", 10) };
        Assert.Equal("direction", RulesEngine.Evaluate(rules, Chloe)!.TemplateId);
        Assert.Equal("ventes", RulesEngine.Evaluate(rules, Bruno)!.TemplateId);
    }

    [Fact]
    public void Regle_utilisateur_par_identifiant_ou_par_adresse()
    {
        var byId = new SignatureRule { Id = "r-alice", Priority = 1, Target = RuleTarget.User("u-alice"), TemplateId = "alice-perso" };
        var byAddress = new SignatureRule { Id = "r-alice2", Priority = 1, Target = RuleTarget.User("ALICE@exemple.fr"), TemplateId = "alice-perso" };
        Assert.Equal("alice-perso", RulesEngine.Evaluate([Default(), byId], Alice)!.TemplateId);
        Assert.Equal("alice-perso", RulesEngine.Evaluate([Default(), byAddress], Alice)!.TemplateId);
    }

    [Fact]
    public void Exclusion_renvoie_a_la_regle_suivante()
    {
        SignatureRule ventes = ForGroup("r-ventes", "Ventes", "ventes", 10);
        ventes.Exclusions.Add(RuleTarget.User("u-chloe"));
        var rules = new[] { Default(), ventes };
        Assert.Equal("ventes", RulesEngine.Evaluate(rules, Bruno)!.TemplateId);
        Assert.Equal("standard", RulesEngine.Evaluate(rules, Chloe)!.TemplateId);
    }

    [Fact]
    public void Aucune_signature_pour_un_groupe_technique()
    {
        var none = new SignatureRule { Id = "r-tech", Priority = 1, Target = RuleTarget.Group("Comptes techniques"), Action = RuleAction.NoSignature };
        RuleDecision decision = RulesEngine.Evaluate([Default(), none], Person("svc", "noreply@exemple.fr", "Comptes techniques"))!;
        Assert.Equal(RuleAction.NoSignature, decision.Action);
        Assert.Null(decision.TemplateId);
    }

    [Fact]
    public void Regle_desactivee_ignoree()
    {
        SignatureRule ventes = ForGroup("r-ventes", "Ventes", "ventes", 10);
        ventes.Enabled = false;
        Assert.Equal("standard", RulesEngine.Evaluate([Default(), ventes], Bruno)!.TemplateId);
    }

    [Fact]
    public void Groupes_insensibles_a_la_casse()
    {
        Assert.Equal("ventes", RulesEngine.Evaluate([Default(), ForGroup("r", "VENTES", "ventes", 1)], Bruno)!.TemplateId);
    }

    [Fact]
    public void Niveau_de_verrouillage_transmis()
    {
        SignatureRule rule = ForGroup("r", "Ventes", "ventes", 1);
        rule.Lock = LockLevel.FillOnly;
        Assert.Equal(LockLevel.FillOnly, RulesEngine.Evaluate([Default(), rule], Bruno)!.Lock);
    }

    [Fact]
    public void Decision_independante_de_l_ordre_de_saisie()
    {
        var rules = new List<SignatureRule>
        {
            Default(),
            ForGroup("r-ventes", "Ventes", "ventes", 20),
            ForGroup("r-dir", "Direction", "direction", 10),
            new() { Id = "r-alice", Priority = 5, Target = RuleTarget.User("u-alice"), TemplateId = "alice-perso" },
        };
        DirectoryPerson[] people = [Alice, Bruno, Chloe];
        string[] expected = people.Select(p => RulesEngine.Evaluate(rules, p)!.RuleId).ToArray();

        var random = new Random(20261117);
        for (int i = 0; i < 200; i++)
        {
            List<SignatureRule> shuffled = rules.OrderBy(_ => random.Next()).ToList();
            Assert.Equal(expected, people.Select(p => RulesEngine.Evaluate(shuffled, p)!.RuleId).ToArray());
        }
    }

    [Fact]
    public void Validation_exige_une_regle_par_defaut()
    {
        IReadOnlyList<RuleIssue> issues = RulesEngine.Validate([ForGroup("r", "Ventes", "ventes", 1)], Templates);
        Assert.Contains(issues, i => i.Severity == RuleIssueSeverity.Error && i.Message.Contains("défaut", StringComparison.Ordinal));
    }

    [Fact]
    public void Regle_par_defaut_avec_exclusion_ne_compte_pas_comme_defaut()
    {
        SignatureRule withExclusion = Default();
        withExclusion.Exclusions.Add(RuleTarget.Group("Ventes"));
        Assert.Contains(RulesEngine.Validate([withExclusion], Templates), i => i.Severity == RuleIssueSeverity.Error);
    }

    [Fact]
    public void Validation_refuse_les_priorites_en_double()
    {
        var issues = RulesEngine.Validate([Default(), ForGroup("a", "Ventes", "ventes", 10), ForGroup("b", "Direction", "direction", 10)], Templates);
        Assert.Contains(issues, i => i.Severity == RuleIssueSeverity.Error && i.RuleId == "b");
    }

    [Fact]
    public void Validation_refuse_un_modele_inconnu()
    {
        Assert.Contains(RulesEngine.Validate([Default(), ForGroup("a", "Ventes", "inexistant", 1)], Templates), i => i.Severity == RuleIssueSeverity.Error);
    }

    [Fact]
    public void Validation_refuse_une_exclusion_tous()
    {
        SignatureRule rule = ForGroup("a", "Ventes", "ventes", 1);
        rule.Exclusions.Add(RuleTarget.All());
        Assert.Contains(RulesEngine.Validate([Default(), rule], Templates), i => i.Severity == RuleIssueSeverity.Error && i.RuleId == "a");
    }

    [Fact]
    public void Validation_signale_une_regle_masquee_par_le_defaut()
    {
        // « Le plus précis l'emporte » : seule une autre règle « tout le personnel », permanente, placée après la règle
        // par défaut ne peut jamais s'appliquer ; un groupe placé après le défaut passe quand même avant lui.
        var tard = new SignatureRule { Id = "tard", Name = "tard", Priority = 50, Target = RuleTarget.All(), TemplateId = "ventes" };
        var issues = RulesEngine.Validate([Default(priority: 5), tard, ForGroup("groupe", "Ventes", "ventes", 60)], Templates);
        Assert.Contains(issues, i => i.Severity == RuleIssueSeverity.Warning && i.RuleId == "tard");
        Assert.DoesNotContain(issues, i => i.RuleId == "groupe");
        Assert.DoesNotContain(issues, i => i.Severity == RuleIssueSeverity.Error);
    }

    [Fact]
    public void Compilation_couvre_adresse_principale_et_alias()
    {
        DirectoryPerson alice = Person("u-alice", "alice@exemple.fr");
        alice.Aliases.Add("a.martin@exemple.fr");
        alice.Aliases.Add("ALICE@exemple.fr");
        CompiledAssignments compiled = RulesEngine.Compile([Default()], [alice], Templates);
        Assert.Equal(["a.martin@exemple.fr", "alice@exemple.fr"], compiled.Assignments.Select(a => a.Address).ToArray());
        Assert.Single(compiled.Assignments, a => a.IsPrimaryAddress);
    }

    [Fact]
    public void Compilation_ignore_les_comptes_desactives()
    {
        DirectoryPerson gone = Person("u-old", "old@exemple.fr");
        gone.Enabled = false;
        CompiledAssignments compiled = RulesEngine.Compile([Default()], [Alice, gone], Templates);
        Assert.Single(compiled.Assignments);
        Assert.Equal(1, compiled.SkippedPersons);
    }

    [Fact]
    public void Compilation_signale_et_exclut_une_adresse_en_conflit()
    {
        DirectoryPerson a = Person("u-a", "a@exemple.fr");
        a.Aliases.Add("contact@exemple.fr");
        DirectoryPerson b = Person("u-b", "b@exemple.fr");
        b.Aliases.Add("Contact@exemple.fr");
        CompiledAssignments compiled = RulesEngine.Compile([Default()], [a, b], Templates);
        Assert.Single(compiled.Conflicts);
        Assert.DoesNotContain(compiled.Assignments, x => x.Address == "contact@exemple.fr");
        Assert.Equal(2, compiled.Assignments.Count);
    }

    [Fact]
    public void Compilation_refuse_un_ensemble_invalide()
    {
        Assert.Throws<RuleSetValidationException>(() => RulesEngine.Compile([ForGroup("r", "Ventes", "ventes", 1)], [Alice], Templates));
    }

    [Fact]
    public void Compilation_deterministe_quel_que_soit_l_ordre_des_personnes()
    {
        var rules = new[] { Default(), ForGroup("r-ventes", "Ventes", "ventes", 10) };
        DirectoryPerson[] people = [Alice, Bruno, Chloe];
        CompiledAssignments first = RulesEngine.Compile(rules, people, Templates);
        CompiledAssignments second = RulesEngine.Compile(rules, people.Reverse().ToArray(), Templates);
        Assert.Equal(first.Assignments, second.Assignments);
    }

    [Fact]
    public void Compilation_de_5000_personnes_et_50_regles_rapide()
    {
        var rules = new List<SignatureRule> { Default(1000) };
        for (int r = 0; r < 50; r++)
        {
            rules.Add(ForGroup("r" + r, "G" + r, "ventes", r + 1));
        }

        var people = new List<DirectoryPerson>();
        for (int p = 0; p < 5000; p++)
        {
            DirectoryPerson person = Person("u" + p, "user" + p + "@exemple.fr", "G" + (p % 60), "Autre");
            person.Aliases.Add("alias" + p + "@exemple.fr");
            people.Add(person);
        }

        var watch = Stopwatch.StartNew();
        CompiledAssignments compiled = RulesEngine.Compile(rules, people, Templates);
        watch.Stop();

        Assert.Equal(10000, compiled.Assignments.Count);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), "Compilation trop lente : " + watch.Elapsed);
    }

    private static readonly DateOnly Day = new(2027, 3, 1);

    private static SignatureRule Temporary(string id, string group, string template, int priority, DateOnly? from, DateOnly? until) => new()
    {
        Id = id, Name = id, Priority = priority, Target = RuleTarget.Group(group), TemplateId = template, ValidFrom = from, ValidUntil = until,
    };

    [Fact]
    public void Regle_temporaire_appliquee_seulement_pendant_sa_periode()
    {
        SignatureRule salon = Temporary("salon", "Ventes", "direction", 5, Day.AddDays(2), Day.AddDays(4));
        SignatureRule[] rules = [Default(), ForGroup("ventes", "Ventes", "ventes", 10), salon];
        Assert.Equal("ventes", RulesEngine.Evaluate(rules, Bruno, Day)!.TemplateId);
        Assert.Equal("direction", RulesEngine.Evaluate(rules, Bruno, Day.AddDays(2))!.TemplateId);
        Assert.Equal("direction", RulesEngine.Evaluate(rules, Bruno, Day.AddDays(4))!.TemplateId); // dernier jour inclus
        Assert.Equal("ventes", RulesEngine.Evaluate(rules, Bruno, Day.AddDays(5))!.TemplateId);
        Assert.Equal("standard", RulesEngine.Evaluate(rules, Alice, Day.AddDays(3))!.TemplateId);
        Assert.Equal([Day.AddDays(2), Day.AddDays(5)], RulesEngine.ChangeDates(rules, Day));
        Assert.Equal([Day.AddDays(5)], RulesEngine.ChangeDates(rules, Day.AddDays(3)));
    }

    [Fact]
    public void Periode_inversee_refusee_et_regle_par_defaut_temporaire_insuffisante()
    {
        IReadOnlyList<RuleIssue> inverted = RulesEngine.Validate([Default(), Temporary("t", "Ventes", "ventes", 5, Day.AddDays(3), Day)], Templates);
        Assert.Contains(inverted, i => i.Severity == RuleIssueSeverity.Error && i.RuleId == "t");

        SignatureRule temporaryDefault = Default();
        temporaryDefault.ValidUntil = Day;
        IReadOnlyList<RuleIssue> issues = RulesEngine.Validate([temporaryDefault], Templates);
        Assert.Contains(issues, i => i.Severity == RuleIssueSeverity.Error && i.Message.Contains("sans période", StringComparison.Ordinal));
    }
}
