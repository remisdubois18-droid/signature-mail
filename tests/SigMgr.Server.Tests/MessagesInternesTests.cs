using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SigMgr.Agent;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// « Une signature quand c'est un mail interne et une signature quand c'est un mail externe » : Outlook met la signature
/// habituelle en écrivant ; à l'envoi, si tous les destinataires sont internes (domaines internes publiés par la console,
/// ou annuaire Exchange de l'organisation), l'agent met la signature des messages internes — avec ou sans mode strict, y
/// compris pour une boîte partagée choisie dans « De ». Au moindre doute, le message est externe.
/// </summary>
public sealed class MessagesInternesTests : IDisposable
{
    private const string Alice = "alice.martin@exemple.fr";
    private const string Bruno = "bruno.leroy@exemple.fr";
    private const string CultureBox = "culture@exemple.fr";
    private static readonly string[] Domains = ["exemple.fr", "conservatoire.example"];

    // Lundi 23 novembre 2026, 9 h à l'heure du PC (UTC+1) ; les tests se placent le mardi sauf mention contraire.
    private static readonly DateTimeOffset Monday = new(2026, 11, 23, 9, 0, 0, TimeSpan.FromHours(1));

    private static readonly PackageVariant External =
        FakeAgentConsole.Variant("v-externe", "Signature habituelle", ["Alice Martin", "Chargée de mission", "Pôle Culture", "01 23 45 67 89", "Ce message et ses pièces jointes sont confidentiels."]);

    private static readonly PackageVariant InternalSig = FakeAgentConsole.Variant("v-interne", "Interne", ["Alice Martin", "Pôle Culture", "Poste 4589"]);

    private static readonly PackageVariant InternalMonday = FakeAgentConsole.Variant("v-interne-lundi", "Interne du lundi", ["Alice Martin", "Pôle Culture (permanence du lundi)", "Poste 4590"]);

    private static readonly PackageVariant Sport = FakeAgentConsole.Variant("v-sport", "Pôle Sport", ["Alice Martin", "Éducatrice sportive", "Pôle Sport", "01 98 76 54 32"]);

    private static readonly PackageVariant BrunoExternal = FakeAgentConsole.Variant("v-bruno", "Bruno", ["Bruno Leroy", "Service technique", "01 11 22 33 44"]);

    private static readonly PackageVariant BrunoInternal = FakeAgentConsole.Variant("v-bruno-interne", "Bruno interne", ["Bruno Leroy", "Poste 1200"]);

    private static readonly PackageVariant CultureBoxExternal = FakeAgentConsole.Variant("v-boite-culture", "Pôle Culture", ["Pôle Culture", "Mairie de Villeneuve", "01 23 45 67 00"]);

    private static readonly PackageVariant CultureBoxInternal = FakeAgentConsole.Variant("v-boite-culture-interne", "Pôle Culture (interne)", ["Boîte du Pôle Culture", "Poste 4500"]);

    private const string Start = "<html><body><div class=WordSection1><p class=MsoNormal>Bonjour,<o:p></o:p></p><p class=MsoNormal>Voici le programme.<o:p></o:p></p>"
        + "<p class=MsoNormal><o:p>&nbsp;</o:p></p>";

    private const string End = "<p class=MsoNormal><o:p>&nbsp;</o:p></p></div></body></html>";

    private readonly FakeAgentConsole console = new();
    private readonly TestClock clock = new(Monday.AddDays(1), TestClock.Paris);
    private readonly List<FakeOutlookProfile> profiles = [];
    private readonly List<string> states = [];
    private readonly List<string> log = [];

    public void Dispose()
    {
        console.Dispose();
        profiles.ForEach(p => p.Delete());
        foreach (string state in states.Where(Directory.Exists))
        {
            Directory.Delete(state, recursive: true);
        }
    }

    private (FakeOutlookProfile Outlook, AgentRunner Runner) Pc(params string[] accounts)
    {
        var outlook = new FakeOutlookProfile(accounts);
        profiles.Add(outlook);
        string state = Path.Combine(Path.GetTempPath(), "sigmgr-agent-interne-" + Guid.NewGuid().ToString("N"));
        states.Add(state);
        return (outlook, new AgentRunner(outlook, console, state, log.Add, clock));
    }

    /// <summary>Alice : signature habituelle (ou Pôle Sport au choix), interne ; interne du lundi le lundi. Bruno : interne « aucune signature ».</summary>
    private void Publish(bool withInternal = true, bool brunoInternalSignature = false)
    {
        object? aliceInternal = withInternal
            ? FakeAgentConsole.Internal(InternalSig.Id, [FakeAgentConsole.Period(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), null, InternalMonday.Id, [1])])
            : null;
        object? brunoInternal = withInternal ? FakeAgentConsole.Internal(brunoInternalSignature ? BrunoInternal.Id : null) : null;
        console.Publish(
            [
                FakeAgentConsole.Assignment(Alice, External.Id, null, [External.Id, Sport.Id], aliceInternal),
                FakeAgentConsole.Assignment(Bruno, BrunoExternal.Id, null, null, brunoInternal),
                FakeAgentConsole.Assignment(CultureBox, CultureBoxExternal.Id, null, null, withInternal ? FakeAgentConsole.Internal(CultureBoxInternal.Id) : null),
            ],
            [External, InternalSig, InternalMonday, Sport, BrunoExternal, BrunoInternal, CultureBoxExternal, CultureBoxInternal],
            internalDomains: withInternal ? ["Exemple.FR", "@conservatoire.example"] : null);
    }

    [Fact]
    public void Paquet_lu_domaines_internes_et_signature_des_messages_internes()
    {
        string package = Path.Combine(Path.GetTempPath(), "sigmgr-paquet-interne-" + Guid.NewGuid().ToString("N"));
        states.Add(package);
        Directory.CreateDirectory(Path.Combine(package, "data"));
        File.WriteAllText(Path.Combine(package, "data", "assignments.json"), """
            {"version":4,"internalDomains":["Exemple.FR","@conservatoire.example"," ","exemple.fr"],"assignments":[
              {"address":"alice.martin@exemple.fr","action":"ApplyTemplate","lock":"FillOnly","variantId":"v-externe",
               "internal":{"ruleId":"r-int","action":"ApplyTemplate","lock":"FillOnly","templateId":"t","variantId":"v-interne",
                 "periods":[{"from":"2026-01-01T00:00:00Z","until":null,"action":"ApplyTemplate","lock":"FillOnly","variantId":"v-interne-lundi","days":[1]},
                            {"from":"2026-12-24T00:00:00Z","until":"2026-12-26T00:00:00Z","action":"NoSignature","lock":"FillOnly","variantId":null}]}},
              {"address":"bruno.leroy@exemple.fr","action":"ApplyTemplate","lock":"FillOnly","variantId":"v-externe",
               "internal":{"action":"NoSignature","lock":"FillOnly","variantId":null}},
              {"address":"ancien@exemple.fr","action":"ApplyTemplate","lock":"FillOnly","variantId":"v-externe"}]}
            """);
        File.WriteAllText(Path.Combine(package, "data", "variants.json"), """
            {"version":4,"variants":[
              {"id":"v-externe","name":"Signature habituelle","html":"<p>Externe</p>","text":"-- \nExterne"},
              {"id":"v-interne","name":"Interne","html":"<p>Interne</p>","text":"-- \nInterne"},
              {"id":"v-interne-lundi","name":"Interne du lundi","html":"<p>Lundi</p>","text":"-- \nLundi"}]}
            """);

        PublishedSignatures published = PublishedSignatures.Load(package);

        Assert.Equal(["exemple.fr", "conservatoire.example"], published.InternalDomains);
        Assert.True(published.HasInternalSignatures);
        Assert.True(published.HasInternal(Alice));
        Assert.False(published.HasInternal("ancien@exemple.fr"));
        // Périodes et jours de la semaine de la signature interne ; la signature de base n'en dépend pas.
        Assert.Equal("v-interne-lundi", published.FindInternal(Alice, Monday, TestClock.Paris)!.VariantId);
        Assert.Equal("v-interne", published.FindInternal(Alice, Monday.AddDays(1), TestClock.Paris)!.VariantId);
        Assert.Equal("NoSignature", published.FindInternal(Alice, new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.FromHours(1)), TestClock.Paris)!.Action);
        Assert.Equal("v-externe", published.Find(Alice, Monday, TestClock.Paris)!.VariantId);
        Assert.Equal("NoSignature", published.FindInternal(Bruno, Monday)!.Action);
        Assert.Null(published.FindInternal("ancien@exemple.fr", Monday));
        Assert.Equal(["v-externe", "v-interne", "v-interne-lundi"], published.VariantIdsOf(Alice).Order(StringComparer.Ordinal));
        // Réveil au début de la période interne de Noël.
        Assert.Equal(new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero), published.NextBoundary(Alice, Monday));
    }

    [Fact]
    public void Message_interne_seulement_si_tous_les_destinataires_le_sont()
    {
        static MessageRecipient R(string? address, bool organization) => new(address, organization);
        AudienceKind Kind(params MessageRecipient[] recipients) => MessageAudience.Decide(recipients, Domains);

        Assert.Equal(AudienceKind.Internal, Kind(R("bob@exemple.fr", false), R("CHLOE@Service.Exemple.FR", false), R("prof@conservatoire.example", false)));
        Assert.Equal(AudienceKind.Internal, Kind(R("Bob Durand <bob@exemple.fr>", false)));
        // Un seul destinataire extérieur : message externe.
        Assert.Equal(AudienceKind.External, Kind(R("bob@exemple.fr", false), R("client@ailleurs.example", false)));
        // Domaines voisins, pas des sous-domaines.
        Assert.Equal(AudienceKind.External, Kind(R("x@evil-exemple.fr", false)));
        Assert.Equal(AudienceKind.External, Kind(R("x@exemple.fr.ailleurs.example", false)));
        // Adresse Exchange (sans adresse e-mail lisible) reconnue dans l'annuaire de l'organisation : interne.
        Assert.Equal(AudienceKind.Internal, Kind(R("/o=Mairie/ou=Exchange/cn=Recipients/cn=bob", true)));
        // Inconnu, illisible : externe.
        Assert.Equal(AudienceKind.External, Kind(R("/o=Mairie/ou=Exchange/cn=Recipients/cn=bob", false)));
        Assert.Equal(AudienceKind.External, Kind(R(null, false)));
        Assert.Equal(AudienceKind.External, Kind());
        // Dans l'annuaire mais adresse principale hors des domaines internes (contact extérieur) : externe.
        Assert.Equal(AudienceKind.External, Kind(R("partenaire@ailleurs.example", true)));
        // Aucun domaine publié : seul l'annuaire Exchange compte.
        Assert.Equal(AudienceKind.Internal, MessageAudience.Decide([R("bob@exemple.fr", true)], []));
        Assert.Equal(AudienceKind.External, MessageAudience.Decide([R("bob@exemple.fr", false)], []));
        // Trop de destinataires pour les regarder un par un : externe.
        Assert.Equal(AudienceKind.External, MessageAudience.Decide(Enumerable.Repeat(new MessageRecipient("a@exemple.fr", false), MessageAudience.MaxRecipients + 1), Domains));

        // La lecture s'arrête au premier destinataire extérieur (les suivants ne sont pas lus dans Outlook).
        static IEnumerable<MessageRecipient> StopsEarly()
        {
            yield return new MessageRecipient("client@ailleurs.example", false);
            throw new InvalidOperationException("ne doit pas être lu");
        }

        Assert.Equal(AudienceKind.External, MessageAudience.Decide(StopsEarly(), Domains));
        Assert.Equal("exemple.fr", MessageAudience.NormalizeDomain(" @Exemple.FR. "));
        Assert.Null(MessageAudience.NormalizeDomain("pas un domaine"));
    }

    [Fact]
    public void Message_interne_signature_des_messages_internes_mise_a_l_envoi_puis_retiree_si_un_externe_s_ajoute()
    {
        Publish();
        (FakeOutlookProfile outlook, AgentRunner runner) = Pc(Alice);
        runner.RunCycle();
        Assert.True(runner.InternalSignaturesPublished && runner.InternalSignaturesForAccounts);
        Assert.Equal(["exemple.fr", "conservatoire.example"], runner.InternalDomains);
        Assert.False(runner.SendCheckEnabled); // sans mode strict
        string external = Start + External.Html + End;

        // Tous les destinataires internes : la signature des messages internes à la place de la signature habituelle.
        SenderSwap toInternal = runner.ForMessage(Alice, null, external, html: true, AudienceKind.Internal)!;
        Assert.Equal(SwapOutcome.Replaced, toInternal.Outcome);
        Assert.Contains("sm1-b.v-interne.", toInternal.NewBody, StringComparison.Ordinal);
        Assert.Contains("Poste 4589", toInternal.NewBody, StringComparison.Ordinal);
        Assert.DoesNotContain("confidentiels", toInternal.NewBody, StringComparison.Ordinal);

        // Signature effacée par la personne : rien n'est ajouté sans mode strict (seul un échange est fait).
        Assert.Null(runner.ForMessage(Alice, null, Start + End, html: true, AudienceKind.Internal)!.NewBody);

        // Un destinataire extérieur ajouté ensuite (brouillon repris) : la signature habituelle revient.
        SenderSwap back = runner.ForMessage(Alice, null, toInternal.NewBody!, html: true, AudienceKind.External)!;
        Assert.Equal(SwapOutcome.Replaced, back.Outcome);
        Assert.Contains("confidentiels", back.NewBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Poste 4589", back.NewBody, StringComparison.Ordinal);

        // Message externe avec la signature habituelle : rien à changer.
        Assert.Null(runner.ForMessage(Alice, null, external, html: true, AudienceKind.External)!.NewBody);
        // Déjà la signature des messages internes : rien à changer (jamais deux fois).
        Assert.Null(runner.ForMessage(Alice, null, toInternal.NewBody!, html: true, AudienceKind.Internal)!.NewBody);

        // Insérée par Outlook (marqueurs perdus, repère « _MailAutoSig ») : remplacée aussi.
        string outlookInserted = Start + "<p class=MsoNormal><a name=\"_MailAutoSig\">Alice Martin</a><br>Chargée de mission<br>Pôle Culture<br>01 23 45 67 89"
            + "<br>Ce message et ses pièces jointes sont confidentiels.</p>" + End;
        Assert.Null(runner.ForMessage(Alice, null, outlookInserted, html: true, AudienceKind.External)!.NewBody);
        SenderSwap fromOutlook = runner.ForMessage(Alice, null, outlookInserted, html: true, AudienceKind.Internal)!;
        Assert.Equal(SwapOutcome.Replaced, fromOutlook.Outcome);
        Assert.DoesNotContain("confidentiels", fromOutlook.NewBody, StringComparison.Ordinal);

        // Le lundi : signature interne du lundi (jours de la semaine, heure du PC).
        clock.Now = Monday;
        Assert.Contains("permanence du lundi", runner.ForMessage(Alice, null, external, html: true, AudienceKind.Internal)!.NewBody, StringComparison.Ordinal);

        // Texte brut : tel qu'Outlook insère le fichier .txt.
        clock.Now = Monday.AddDays(1);
        runner.RunCycle();
        SenderSwap text = runner.ForMessage(Alice, null, "Bonjour,\r\n\r\n" + outlook.Text(), html: false, AudienceKind.Internal)!;
        Assert.Equal("Bonjour,\r\n\r\nAlice Martin\r\nPôle Culture\r\nPoste 4589", text.NewBody);
    }

    [Fact]
    public void Choix_du_jour_pour_l_exterieur_seulement_et_regle_interne_aucune_signature()
    {
        Publish();
        (_, AgentRunner runner) = Pc(Alice);
        runner.RunCycle();

        // « Aujourd'hui je travaille pour… Pôle Sport » : vaut pour l'extérieur ; les messages internes gardent la leur.
        runner.ChooseForToday(Alice, Sport.Id);
        string sport = Start + Sport.Html + End;
        Assert.Null(runner.ForMessage(Alice, null, sport, html: true, AudienceKind.External)!.NewBody);
        Assert.Contains("Poste 4589", runner.ForMessage(Alice, null, sport, html: true, AudienceKind.Internal)!.NewBody, StringComparison.Ordinal);

        // Signature au choix insérée à la main dans un message externe : jamais remplacée ni doublée.
        runner.ChooseForToday(Alice, null);
        Assert.Null(runner.ForMessage(Alice, null, sport, html: true, AudienceKind.External)!.NewBody);
        string sportByHand = Start + "<p class=MsoNormal><a name=\"_MailAutoSig\">Alice Martin</a><br>Éducatrice sportive<br>Pôle Sport<br>01 98 76 54 32</p>" + End;
        Assert.Null(runner.ForMessage(Alice, null, sportByHand, html: true, AudienceKind.External)!.NewBody);

        // Bruno : « aucune signature » pour les messages internes → la sienne est retirée ; aucune signature interne installée.
        (FakeOutlookProfile brunoOutlook, AgentRunner bruno) = Pc(Bruno);
        bruno.RunCycle();
        SenderSwap removed = bruno.ForMessage(Bruno, null, Start + BrunoExternal.Html + End, html: true, AudienceKind.Internal)!;
        Assert.Equal(SwapOutcome.Removed, removed.Outcome);
        Assert.Equal(Start + End, removed.NewBody);
        Assert.DoesNotContain(brunoOutlook.Signatures(), s => s.Contains("messages internes", StringComparison.Ordinal));
        Assert.Equal([new InternalSignatureInfo(Bruno, Bruno, null, null)], bruno.DescribeInternal().Accounts);
    }

    [Fact]
    public void Mode_strict_la_signature_attendue_depend_du_type_de_message()
    {
        console.Strict = true;
        Publish();
        (_, AgentRunner runner) = Pc(Alice);
        runner.RunCycle();
        Assert.True(runner.SendCheckEnabled);
        string erased = Start + End;

        // Signature effacée : celle du type de message est remise.
        OutgoingCheck internalErased = runner.CheckOutgoing(Alice, erased, html: true, AudienceKind.Internal)!;
        Assert.Equal(SigMgr.Gateway.ApplyOutcome.Inserted, internalErased.Outcome);
        Assert.Contains("Poste 4589", internalErased.NewBody, StringComparison.Ordinal);
        Assert.DoesNotContain("confidentiels", internalErased.NewBody, StringComparison.Ordinal);
        Assert.Contains("confidentiels", runner.CheckOutgoing(Alice, erased, html: true, AudienceKind.External)!.NewBody, StringComparison.Ordinal);

        // Signature interne dans un message interne : correcte. Dans un message avec un destinataire extérieur : remplacée.
        string withInternal = Start + InternalSig.Html + End;
        Assert.Null(runner.CheckOutgoing(Alice, withInternal, html: true, AudienceKind.Internal)!.NewBody);
        OutgoingCheck mixed = runner.CheckOutgoing(Alice, withInternal, html: true, AudienceKind.External)!;
        Assert.Equal(SigMgr.Gateway.ApplyOutcome.Replaced, mixed.Outcome);
        Assert.Contains("confidentiels", mixed.NewBody, StringComparison.Ordinal);

        // Signature habituelle dans un message interne : remplacée, jamais remise.
        OutgoingCheck internalMessage = runner.CheckOutgoing(Alice, Start + External.Html + End, html: true, AudienceKind.Internal)!;
        Assert.Contains("Poste 4589", internalMessage.NewBody, StringComparison.Ordinal);
        Assert.DoesNotContain("confidentiels", internalMessage.NewBody, StringComparison.Ordinal);

        // Comme à l'envoi : échange d'abord, puis contrôle → rien de plus à faire.
        SenderSwap swapped = runner.ForMessage(Alice, null, Start + External.Html + End, html: true, AudienceKind.Internal)!;
        Assert.Null(runner.CheckOutgoing(Alice, swapped.NewBody!, html: true, AudienceKind.Internal)!.NewBody);
    }

    [Fact]
    public void Signature_des_messages_internes_installee_retiree_et_desinstallee()
    {
        Publish();
        (FakeOutlookProfile outlook, AgentRunner runner) = Pc(Alice);
        runner.RunCycle();

        string internalName = SignatureInstaller.InternalName();
        Assert.Equal(SignatureInstaller.BaseName + " (messages internes)", internalName);
        Assert.True(outlook.Exists(internalName));
        Assert.Contains("Poste 4589", outlook.Text(internalName), StringComparison.Ordinal);
        Assert.True(AgentRunner.IsOurs(internalName));
        Assert.Equal(SignatureInstaller.BaseName, outlook.Settings[AgentRunner.NewSignatureSetting]); // jamais par défaut
        Assert.Equal([new InternalSignatureInfo(Alice, Alice, internalName, "Interne")], runner.DescribeInternal().Accounts);
        Assert.Equal(["exemple.fr", "conservatoire.example"], runner.DescribeInternal().Domains);

        // Le lundi, la signature interne du lundi (sans nouvelle publication).
        clock.Now = Monday.AddDays(7);
        runner.RunCycle();
        Assert.Contains("permanence du lundi", outlook.Text(internalName), StringComparison.Ordinal);

        // Mode strict : jamais masquée.
        console.Strict = true;
        runner.RunCycle();
        Assert.True(outlook.Exists(internalName));

        // Plus de signature interne publiée : retirée.
        Publish(withInternal: false);
        runner.RunCycle();
        Assert.False(outlook.Exists(internalName));
        Assert.False(runner.InternalSignaturesPublished);

        // De nouveau publiée, puis désinstallation : retirée avec le reste.
        Publish();
        runner.RunCycle();
        Assert.True(outlook.Exists(internalName));
        runner.Uninstall();
        Assert.Empty(outlook.Signatures());
    }

    [Fact]
    public void Deux_comptes_avec_des_signatures_internes_differentes()
    {
        Publish(brunoInternalSignature: true);
        (FakeOutlookProfile outlook, AgentRunner runner) = Pc(Alice, Bruno);
        runner.RunCycle();

        string alice = SignatureInstaller.InternalName(Alice);
        string bruno = SignatureInstaller.InternalName(Bruno);
        Assert.Equal(SignatureInstaller.BaseName + " (messages internes, " + Alice + ")", alice);
        Assert.Contains("Poste 4589", outlook.Text(alice), StringComparison.Ordinal);
        Assert.Contains("Poste 1200", outlook.Text(bruno), StringComparison.Ordinal);
        Assert.False(outlook.Exists(SignatureInstaller.InternalName()));
    }

    [Fact]
    public void Boite_partagee_choisie_dans_de_et_message_interne()
    {
        Publish();
        (_, AgentRunner runner) = Pc(Alice);
        runner.RunCycle();
        string body = Start + External.Html + End;

        // Au nom de la boîte partagée, tous destinataires internes : la signature interne de la boîte.
        SenderSwap internalBox = runner.ForMessage(Alice, CultureBox, body, html: true, AudienceKind.Internal)!;
        Assert.Equal(SwapOutcome.Replaced, internalBox.Outcome);
        Assert.Contains("Boîte du Pôle Culture", internalBox.NewBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Alice Martin", internalBox.NewBody, StringComparison.Ordinal);

        // Un destinataire extérieur : la signature habituelle de la boîte.
        SenderSwap externalBox = runner.ForMessage(Alice, CultureBox, body, html: true, AudienceKind.External)!;
        Assert.Contains("Mairie de Villeneuve", externalBox.NewBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Alice Martin", externalBox.NewBody, StringComparison.Ordinal);

        // Message préparé en interne puis un destinataire extérieur ajouté : la signature interne de la boîte est remplacée.
        Assert.Contains("Mairie de Villeneuve", runner.ForMessage(Alice, CultureBox, internalBox.NewBody!, html: true, AudienceKind.External)!.NewBody, StringComparison.Ordinal);

        // Mode strict : contrôle pour la boîte et le type de message, rien de plus à faire après l'échange.
        console.Strict = true;
        runner.RunCycle();
        Assert.Null(runner.CheckOutgoing(CultureBox, internalBox.NewBody!, html: true, AudienceKind.Internal)!.NewBody);
    }

    [Fact]
    public void Signature_deja_correcte_jamais_remplacee_meme_sans_marqueurs()
    {
        // Signature des messages internes dont toutes les lignes sont dans la signature habituelle.
        PackageVariant shortInternal = FakeAgentConsole.Variant("v-court", "Interne", ["Alice Martin", "Pôle Culture"]);
        string outlookInserted = Start + "<p class=MsoNormal><a name=\"_MailAutoSig\">Alice Martin</a><br>Chargée de mission<br>Pôle Culture<br>01 23 45 67 89"
            + "<br>Ce message et ses pièces jointes sont confidentiels.</p>" + End;
        var external = new SwapSignature(External.Id, External.Html, External.Text);

        // Message externe : la signature habituelle insérée par Outlook ressemble à notre signature interne, mais c'est la bonne.
        Assert.Equal(new SwapResult(SwapOutcome.Unchanged, null), SignatureSwap.Apply(outlookInserted, html: true, external, [shortInternal.Id], [shortInternal.Text]));

        // Message interne : remplacée par la signature interne.
        SwapResult toInternal = SignatureSwap.Apply(outlookInserted, html: true, new SwapSignature(shortInternal.Id, shortInternal.Html, shortInternal.Text), [External.Id], [External.Text]);
        Assert.Equal(SwapOutcome.Replaced, toInternal.Outcome);
        Assert.DoesNotContain("confidentiels", toInternal.Body, StringComparison.Ordinal);

        // Signature au choix déjà dans le message : acceptée, rien n'est ajouté.
        var sport = new SwapSignature(Sport.Id, Sport.Html, Sport.Text);
        Assert.Equal(SwapOutcome.Unchanged, SignatureSwap.Apply(Start + Sport.Html + End, html: true, external, [shortInternal.Id], [shortInternal.Text], [sport]).Outcome);
        Assert.Equal(SwapOutcome.Inserted, SignatureSwap.Apply(Start + Sport.Html + End, html: true, external, [shortInternal.Id], [shortInternal.Text]).Outcome);
    }
}
