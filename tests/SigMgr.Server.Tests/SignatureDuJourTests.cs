using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SigMgr.Agent;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// Signature selon le jour de la semaine (« le lundi, Pôle Sport ») et « Aujourd'hui je travaille pour… » : la personne
/// choisit sa signature de la journée parmi celles proposées par la console ; toutes ses signatures possibles sont aussi
/// installées dans Outlook pour être choisies à la main ; en mode strict, aucune n'est remplacée à l'envoi.
/// Paquets écrits à la main (format attendu de la console), signés et servis par une console simulée.
/// </summary>
public sealed class SignatureDuJourTests : IDisposable
{
    private const string Alice = "alice.martin@exemple.fr";
    private const string Culture = "v-culture";
    private const string Sport = "v-sport";

    // Lundi 23 novembre 2026, 9 h à l'heure du PC (UTC+1).
    private static readonly DateTimeOffset Monday = new(2026, 11, 23, 9, 0, 0, TimeSpan.FromHours(1));

    private readonly FakeAgentConsole console = new();
    private readonly FakeOutlookProfile outlook = new(Alice);
    private readonly TestClock clock = new(Monday, TestClock.Paris);
    private readonly string state = Path.Combine(Path.GetTempPath(), "sigmgr-agent-jour-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> log = [];

    public void Dispose()
    {
        console.Dispose();
        outlook.Delete();
        if (Directory.Exists(state))
        {
            Directory.Delete(state, recursive: true);
        }
    }

    private AgentRunner Runner() => new(outlook, console, state, log.Add, clock);

    private static PackageVariant CultureVariant(string? name = "Pôle Culture") =>
        FakeAgentConsole.Variant(Culture, name, ["Alice Martin", "Chargée de mission", "Pôle Culture", "01 23 45 67 89"]);

    private static PackageVariant SportVariant(string? name = "Pôle Sport") =>
        FakeAgentConsole.Variant(Sport, name, ["Alice Martin", "Éducatrice sportive", "Pôle Sport", "01 98 76 54 32"]);

    /// <summary>Alice : Pôle Culture par défaut, Pôle Sport le lundi ; les deux au choix.</summary>
    private void PublishCultureAndSport(bool alternatives = true, string? sportName = "Pôle Sport")
    {
        console.Publish(
            [FakeAgentConsole.Assignment(Alice, Culture,
                [FakeAgentConsole.Period(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), null, Sport, [1])],
                alternatives ? [Culture, Sport] : null)],
            [CultureVariant(), SportVariant(sportName)]);
    }

    [Fact]
    public void Paquet_lu_jours_signatures_au_choix_et_noms()
    {
        string package = Path.Combine(state, "paquet");
        Directory.CreateDirectory(Path.Combine(package, "data"));
        File.WriteAllText(Path.Combine(package, "data", "assignments.json"), """
            {"version":7,"assignments":[
              {"address":"alice.martin@exemple.fr","action":"ApplyTemplate","lock":"FillOnly","variantId":"v-culture",
               "periods":[{"from":"2026-01-01T00:00:00Z","until":null,"action":"ApplyTemplate","lock":"FillOnly","variantId":"v-sport","days":[1,3]}],
               "alternatives":["v-culture","v-sport","v-inconnue"]},
              {"address":"bruno.leroy@exemple.fr","action":"ApplyTemplate","lock":"FillOnly","variantId":"v-culture","alternatives":["v-culture"]},
              {"address":"ancien@exemple.fr","action":"ApplyTemplate","lock":"FillOnly","variantId":"v-sport"}]}
            """);
        File.WriteAllText(Path.Combine(package, "data", "variants.json"), """
            {"version":7,"variants":[
              {"id":"v-culture","name":"Pôle Culture","html":"<p>Culture</p>","text":"-- \nCulture"},
              {"id":"v-sport","html":"<p>Sport</p>","text":"-- \nSport"}]}
            """);

        PublishedSignatures published = PublishedSignatures.Load(package);

        Assert.Equal(7, published.Version);
        // Période du lundi et du mercredi : appliquée ces jours-là seulement (heure du PC).
        Assert.Equal(Sport, published.Find(Alice, Monday, TestClock.Paris)!.VariantId);
        Assert.Equal(Culture, published.Find(Alice, Monday.AddDays(1), TestClock.Paris)!.VariantId);
        Assert.Equal(Sport, published.Find(Alice, Monday.AddDays(2), TestClock.Paris)!.VariantId);
        Assert.Equal([Culture, Sport, "v-inconnue"], published.Find(Alice, Monday, TestClock.Paris)!.Alternatives!);
        Assert.Equal("Pôle Culture", published.VariantById(Culture)!.DisplayName);
        Assert.Equal("v-sport", published.VariantById(Sport)!.DisplayName); // sans nom : l'identifiant
        Assert.Equal([Culture, Sport], published.AlternativesFor(Alice)); // variante inconnue ignorée
        Assert.Empty(published.AlternativesFor("bruno.leroy@exemple.fr")); // une seule : pas de choix
        Assert.Empty(published.AlternativesFor("ancien@exemple.fr")); // ancien format
        Assert.Equal(Sport, published.Find("ancien@exemple.fr", Monday)!.VariantId);
    }

    [Fact]
    public void Periode_du_lundi_pas_appliquee_le_mercredi()
    {
        PublishCultureAndSport();
        AgentRunner runner = Runner();
        runner.RunCycle();
        Assert.Contains("Pôle Sport", outlook.Html(), StringComparison.Ordinal);

        // Mercredi : la période du lundi ne s'applique pas, signature de base.
        clock.Now = Monday.AddDays(2);
        runner.RunCycle();
        Assert.Contains("Pôle Culture", outlook.Html(), StringComparison.Ordinal);
        Assert.DoesNotContain("Pôle Sport", outlook.Html(), StringComparison.Ordinal);

        // Le jour se lit à l'heure du PC : dimanche 23 h 30 UTC = lundi 0 h 30 à Paris (UTC+1).
        clock.Now = new DateTimeOffset(2026, 11, 29, 23, 30, 0, TimeSpan.Zero);
        runner.RunCycle();
        Assert.Contains("Pôle Sport", outlook.Html(), StringComparison.Ordinal);
        Assert.Equal(1, PublishedSignatures.IsoDay(clock.Now, TestClock.Paris));
        Assert.Equal(7, PublishedSignatures.IsoDay(clock.Now, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Reveil_a_minuit_et_au_debut_d_une_periode()
    {
        PublishCultureAndSport();
        AgentRunner runner = Runner();

        // Sans période proche : minuit à l'heure du PC (mardi 0 h à Paris = lundi 23 h UTC).
        CycleReport report = runner.RunCycle();
        Assert.Equal(new DateTimeOffset(2026, 11, 24, 0, 0, 0, TimeSpan.FromHours(1)), report.NextChange);

        // Une période qui commence cet après-midi : réveil à son début.
        DateTimeOffset afternoon = Monday.AddHours(5);
        console.Publish(
            [FakeAgentConsole.Assignment(Alice, Culture, [FakeAgentConsole.Period(afternoon, afternoon.AddDays(3), Sport)])],
            [CultureVariant(), SportVariant()]);
        report = runner.RunCycle();
        Assert.Equal(afternoon, report.NextChange);
        Assert.Contains("Pôle Culture", outlook.Html(), StringComparison.Ordinal);
        clock.Now = afternoon;
        runner.RunCycle();
        Assert.Contains("Pôle Sport", outlook.Html(), StringComparison.Ordinal);
    }

    [Fact]
    public void Choix_du_jour_applique_aussitot_puis_oublie_le_lendemain()
    {
        PublishCultureAndSport();
        AgentRunner runner = Runner();
        clock.Now = Monday.AddDays(1); // mardi : Pôle Culture prévue
        CycleReport report = runner.RunCycle();
        Assert.Contains("Pôle Culture", outlook.Html(), StringComparison.Ordinal);
        Assert.Equal(
            [(Culture, "Pôle Culture", true, false, true), (Sport, "Pôle Sport", false, false, false)],
            report.DayChoices.Select(c => (c.VariantId, c.Name, c.IsAutomatic, c.IsChosen, c.IsCurrent)));
        Assert.All(report.DayChoices, c => Assert.Equal((Alice, Alice), (c.Account, c.Address)));
        Assert.Equal("Signature à jour (envoi n° 1)", TrayStatus.Describe(report, true, TimeSpan.FromMinutes(1)));

        // « Aujourd'hui je travaille pour… Pôle Sport » : appliqué tout de suite, sans contacter la console.
        int reports = console.Reports.Count;
        CycleReport chosen = runner.ChooseForToday(Alice, Sport)!;
        Assert.False(chosen.ConsoleReached);
        Assert.Equal(reports, console.Reports.Count);
        Assert.Contains("Pôle Sport", outlook.Html(), StringComparison.Ordinal);
        Assert.Equal([Sport], chosen.DayChoices.Where(c => c.IsChosen && c.IsCurrent).Select(c => c.VariantId));
        Assert.Equal("Aujourd'hui : « Pôle Sport » (votre choix)", TrayStatus.Describe(chosen, true, TimeSpan.FromMinutes(1)));
        Assert.Contains("« Pôle Sport » choisie pour aujourd'hui", chosen.Accounts[0].Detail, StringComparison.Ordinal);
        Assert.Equal(SignatureInstaller.BaseName, outlook.Settings[AgentRunner.NewSignatureSetting]); // le défaut ne change pas de nom

        // Le choix tient toute la journée, même après un passage normal (console jointe).
        runner.RunCycle();
        Assert.Contains("Pôle Sport", outlook.Html(), StringComparison.Ordinal);
        Assert.Single(AgentState.Load(state).TodayChoices);

        // Lendemain : choix oublié, retour à la signature prévue (mercredi : Pôle Culture).
        clock.Now = Monday.AddDays(2);
        report = runner.RunCycle();
        Assert.Contains("Pôle Culture", outlook.Html(), StringComparison.Ordinal);
        Assert.DoesNotContain(report.DayChoices, c => c.IsChosen);
        Assert.Empty(AgentState.Load(state).TodayChoices);
        Assert.Contains(log, l => l.StartsWith("Nouvelle journée", StringComparison.Ordinal));

        // Retour à l'automatique dans la journée.
        runner.ChooseForToday(Alice, Sport);
        Assert.Contains("Pôle Sport", outlook.Html(), StringComparison.Ordinal);
        Assert.Single(runner.ChoicesForToday(), c => c.IsChosen);
        runner.ChooseForToday(Alice, null);
        Assert.Contains("Pôle Culture", outlook.Html(), StringComparison.Ordinal);
        Assert.DoesNotContain(runner.ChoicesForToday(), c => c.IsChosen);
    }

    [Fact]
    public void Choix_hors_des_signatures_proposees_ignore()
    {
        console.Publish(
            [FakeAgentConsole.Assignment(Alice, Culture, null, [Culture, Sport])],
            [CultureVariant(), SportVariant(), FakeAgentConsole.Variant("v-autre", "Autre service", ["Quelqu'un d'autre"])]);
        AgentRunner runner = Runner();
        runner.RunCycle();

        Assert.Null(runner.ChooseForToday(Alice, "v-autre")); // existe dans le paquet mais pas proposée à Alice
        Assert.Null(runner.ChooseForToday(Alice, "v-inconnue"));
        Assert.Null(runner.ChooseForToday("inconnu@ailleurs.example", Sport)); // pas un compte de cet Outlook
        Assert.Empty(AgentState.Load(state).TodayChoices);

        // Choix noté puis retiré des signatures proposées par une nouvelle publication : ignoré.
        runner.ChooseForToday(Alice, Sport);
        Assert.Contains("Pôle Sport", outlook.Html(), StringComparison.Ordinal);
        console.Publish([FakeAgentConsole.Assignment(Alice, Culture)], [CultureVariant(), SportVariant()]);
        CycleReport report = runner.RunCycle();
        Assert.Contains("Pôle Culture", outlook.Html(), StringComparison.Ordinal);
        Assert.Empty(report.DayChoices);
    }

    [Fact]
    public void Signatures_au_choix_installees_retirees_et_desinstallees()
    {
        outlook.WritePersonal("Alice perso");
        PublishCultureAndSport(sportName: "Pôle Sport / Jeunesse : été ?");
        AgentRunner runner = Runner();
        runner.RunCycle();

        string culture = SignatureInstaller.BaseName + " - Pôle Culture";
        string sport = SignatureInstaller.BaseName + " - Pôle Sport - Jeunesse - été -";
        Assert.Equal(new[] { "Alice perso", SignatureInstaller.BaseName, sport, culture }.Order(StringComparer.Ordinal), outlook.Signatures());
        Assert.Contains("Chargée de mission", outlook.Html(culture), StringComparison.Ordinal);
        Assert.Contains("Éducatrice sportive", outlook.Text(sport), StringComparison.Ordinal);
        Assert.True(AgentRunner.IsOurs(culture) && AgentRunner.IsOurs(sport));
        // Jamais par défaut : la signature par défaut reste « Signature Manager ».
        Assert.Equal(SignatureInstaller.BaseName, outlook.Settings[AgentRunner.NewSignatureSetting]);
        Assert.Equal(SignatureInstaller.BaseName, outlook.Settings[AgentRunner.ReplySignatureSetting]);

        // Modifiée à la main dans Outlook : remise en place comme la signature principale.
        File.WriteAllText(Path.Combine(outlook.SignaturesDirectory, culture + ".htm"), "<p>retouchée</p>");
        Assert.Equal(1, runner.RunCycle(contactConsole: false).Corrections);
        Assert.Contains("Chargée de mission", outlook.Html(culture), StringComparison.Ordinal);

        // Mode strict : les signatures au choix ne sont jamais masquées (seule la signature personnelle l'est).
        console.Strict = true;
        runner.RunCycle();
        Assert.True(outlook.Exists(culture) && outlook.Exists(sport));
        Assert.False(outlook.Exists("Alice perso"));
        console.Strict = false;
        runner.RunCycle();
        Assert.True(outlook.Exists("Alice perso"));

        // Plus proposées par la console : retirées.
        PublishCultureAndSport(alternatives: false);
        runner.RunCycle();
        Assert.False(outlook.Exists(culture) || outlook.Exists(sport));
        Assert.True(outlook.Exists(SignatureInstaller.BaseName));

        // De nouveau proposées, puis désinstallation : tout ce que l'agent a posé est retiré, la signature personnelle reste.
        PublishCultureAndSport();
        runner.RunCycle();
        Assert.True(outlook.Exists(SignatureInstaller.BaseName + " - Pôle Sport"));
        runner.Uninstall();
        Assert.Equal(["Alice perso"], outlook.Signatures());
        Assert.False(outlook.Settings.ContainsKey(AgentRunner.NewSignatureSetting));
    }

    [Fact]
    public void Signatures_au_choix_de_meme_nom_departagees()
    {
        console.Publish(
            [FakeAgentConsole.Assignment(Alice, Culture, null, [Culture, Sport])],
            [CultureVariant("Mairie"), SportVariant("mairie")]);
        Runner().RunCycle();

        Assert.True(outlook.Exists(SignatureInstaller.BaseName + " - Mairie"));
        Assert.True(outlook.Exists(SignatureInstaller.BaseName + " - mairie (2)"));
    }

    [Fact]
    public void Nom_de_signature_au_choix_valide_pour_windows()
    {
        Assert.Equal("Signature Manager - Pôle Culture", SignatureInstaller.AlternativeName("  Pôle   Culture "));
        Assert.Equal("Signature Manager - a-b-c-d-e-f-g-h-i-j", SignatureInstaller.AlternativeName("a<b>c:d\"e/f\\g|h?i*j"));
        Assert.Equal("Signature Manager - x.y", SignatureInstaller.AlternativeName("x..y..."));
        Assert.Equal("Signature Manager - signature", SignatureInstaller.AlternativeName(" .. "));
        Assert.Equal("Signature Manager - tab-nul", SignatureInstaller.AlternativeName("tab\u0001nul"));
        Assert.Equal(SignatureInstaller.BaseName.Length + 3 + SignatureInstaller.MaxAlternativeNameLength, SignatureInstaller.AlternativeName(new string('a', 200)).Length);
    }

    [Fact]
    public void Mode_strict_une_signature_au_choix_est_acceptee()
    {
        console.Strict = true;
        PublishCultureAndSport();
        AgentRunner runner = Runner();
        clock.Now = Monday.AddDays(1); // mardi : Pôle Culture prévue
        runner.RunCycle();
        Assert.True(runner.SendCheckEnabled);
        const string Start = "<html><body><div class=WordSection1><p class=MsoNormal>Bonjour,</p><p class=MsoNormal>Voici le programme.</p>";

        // Pôle Sport insérée à la main (Insérer > Signature), marqueurs perdus : acceptée, jamais remplacée.
        string sportText = "<p class=MsoNormal><a name=\"_MailAutoSig\">Alice Martin</a><br>Éducatrice sportive<br>Pôle Sport<br>01 98 76 54 32</p>";
        OutgoingCheck check = runner.CheckOutgoing(Alice, Start + sportText + "</div></body></html>", html: true)!;
        Assert.Equal(SigMgr.Gateway.ApplyOutcome.AlreadyValid, check.Outcome);
        Assert.Null(check.NewBody);

        // Avec ses marqueurs : acceptée aussi.
        string marked = Start + SportVariant().Html + "</div></body></html>";
        Assert.Null(runner.CheckOutgoing(Alice, marked, html: true)!.NewBody);

        // Signature effacée : la signature du jour (Pôle Culture) est remise.
        OutgoingCheck erased = runner.CheckOutgoing(Alice, Start + "</div></body></html>", html: true)!;
        Assert.Equal(SigMgr.Gateway.ApplyOutcome.Inserted, erased.Outcome);
        Assert.Contains("Pôle Culture", erased.NewBody, StringComparison.Ordinal);

        // Choix du jour : la signature remise à l'envoi est celle choisie.
        runner.ChooseForToday(Alice, Sport);
        OutgoingCheck chosen = runner.CheckOutgoing(Alice, Start + "</div></body></html>", html: true)!;
        Assert.Contains("Pôle Sport", chosen.NewBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Pôle Culture", chosen.NewBody, StringComparison.Ordinal);
    }
}
