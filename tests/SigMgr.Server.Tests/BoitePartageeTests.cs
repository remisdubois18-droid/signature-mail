using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SigMgr.Agent;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// Boîte partagée (ex. culture@…) : ajoutée comme compte séparé dans Outlook, chaque compte a sa propre signature par
/// défaut (changer « De » change la signature) et retrouve la sienne à la désinstallation ; choisie dans « De » d'un même
/// compte, la signature du message est remplacée à l'envoi par celle de la boîte (fonction pure, testée ici).
/// </summary>
public sealed class BoitePartageeTests : IDisposable
{
    private const string Alice = "alice.martin@exemple.fr";
    private const string CultureBox = "culture@exemple.fr";
    private const string NoReply = "noreply@exemple.fr";
    private const string AliceKey = @"Outlook\9375CFF0413111d3B88A00104B2A6676\00000002";
    private const string CultureKey = @"Outlook\9375CFF0413111d3B88A00104B2A6676\00000003";
    private const string Logo = "0123456789abcdef0123456789abcdef.png";

    private static readonly PackageVariant AliceVariant =
        FakeAgentConsole.Variant("v-alice", "Alice Martin", ["Alice Martin", "Chargée de mission", "Pôle Culture", "Mairie de Villeneuve", "01 23 45 67 89"]);

    // Lignes toutes présentes dans la signature d'Alice : la boîte partagée reprend le service, la mairie et le standard.
    private static readonly PackageVariant CultureVariant =
        FakeAgentConsole.Variant("v-boite-culture", "Pôle Culture", ["Pôle Culture", "Mairie de Villeneuve", "01 23 45 67 89"], image: Logo);

    private static readonly PackageVariant BobVariant =
        FakeAgentConsole.Variant("v-bob", "Bob Durand", ["Bob Durand", "Service technique", "01 11 22 33 44"]);

    private readonly FakeAgentConsole console = new();
    private readonly string state = Path.Combine(Path.GetTempPath(), "sigmgr-agent-partagee-" + Guid.NewGuid().ToString("N"));
    private readonly List<FakeOutlookProfile> profiles = [];
    private readonly List<string> log = [];

    public void Dispose()
    {
        console.Dispose();
        profiles.ForEach(p => p.Delete());
        if (Directory.Exists(state))
        {
            Directory.Delete(state, recursive: true);
        }
    }

    private FakeOutlookProfile Outlook(params string[] accounts)
    {
        var profile = new FakeOutlookProfile(accounts);
        profiles.Add(profile);
        return profile;
    }

    private void Publish() =>
        console.Publish(
            [FakeAgentConsole.Assignment(Alice, "v-alice"), FakeAgentConsole.Assignment(CultureBox, "v-boite-culture"), FakeAgentConsole.Assignment(NoReply, null)],
            [AliceVariant, CultureVariant, BobVariant],
            new Dictionary<string, byte[]> { [Logo] = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3] });

    private static SwapSignature Signature(PackageVariant variant) => new(variant.Id, variant.Html, variant.Text);

    [Fact]
    public void Deux_comptes_chacun_sa_signature_par_defaut_puis_desinstallation()
    {
        FakeOutlookProfile outlook = Outlook(Alice, CultureBox);
        outlook.WritePersonal("Alice perso");
        outlook.AccountChoices[AliceKey] = ("Alice perso", "Alice perso", Alice);
        outlook.AccountChoices[CultureKey] = (null, null, CultureBox);
        outlook.Settings[AgentRunner.NewSignatureSetting] = SignatureInstaller.BaseName; // laissé par une ancienne version de l'agent
        Publish();
        var runner = new AgentRunner(outlook, console, state, log.Add);

        CycleReport report = runner.RunCycle();

        string aliceName = SignatureInstaller.BaseName + " (" + Alice + ")";
        string cultureName = SignatureInstaller.BaseName + " (" + CultureBox + ")";
        Assert.Equal([aliceName, cultureName], report.Accounts.Select(a => a.SignatureName));
        Assert.Equal((aliceName, aliceName, Alice), outlook.AccountChoices[AliceKey]);
        Assert.Equal((cultureName, cultureName, CultureBox), outlook.AccountChoices[CultureKey]);
        // Le réglage commun imposerait la signature d'Alice à la boîte partagée : il n'est pas posé (et retiré s'il venait de l'agent).
        Assert.False(outlook.Settings.ContainsKey(AgentRunner.NewSignatureSetting));
        Assert.False(outlook.Settings.ContainsKey(AgentRunner.ReplySignatureSetting));
        Assert.Contains("Pôle Culture", outlook.Html(cultureName), StringComparison.Ordinal);

        // La personne change la signature par défaut de la boîte partagée dans Outlook : remise en place.
        outlook.AccountChoices[CultureKey] = ("Alice perso", cultureName, CultureBox);
        Assert.Equal(1, runner.RunCycle(contactConsole: false).Corrections);
        Assert.Equal((cultureName, cultureName, CultureBox), outlook.AccountChoices[CultureKey]);
        Assert.Equal(0, runner.RunCycle().Corrections);

        // Désinstallation : chaque compte retrouve son réglage d'avant l'agent, la signature personnelle est intacte.
        runner.Uninstall();
        Assert.Equal(("Alice perso", "Alice perso", Alice), outlook.AccountChoices[AliceKey]);
        Assert.Equal(((string?)null, (string?)null, CultureBox), outlook.AccountChoices[CultureKey]);
        Assert.False(outlook.Settings.ContainsKey(AgentRunner.NewSignatureSetting));
        Assert.Equal(["Alice perso"], outlook.Signatures());
    }

    [Fact]
    public void Boite_partagee_ajoutee_apres_coup_et_compte_aucune_signature()
    {
        // D'abord un seul compte : réglage commun (comportement inchangé).
        FakeOutlookProfile outlook = Outlook(Alice);
        outlook.WritePersonal("Alice perso");
        outlook.AccountChoices[AliceKey] = ("Alice perso", null, Alice);
        Publish();
        var runner = new AgentRunner(outlook, console, state, log.Add);
        runner.RunCycle();
        Assert.Equal(SignatureInstaller.BaseName, outlook.Settings[AgentRunner.NewSignatureSetting]);
        outlook.AccountChoices[AliceKey] = (SignatureInstaller.BaseName, SignatureInstaller.BaseName, Alice); // recopié par Outlook

        // La boîte partagée et une adresse « aucune signature » sont ajoutées comme comptes : un réglage par compte.
        const string NoReplyKey = @"Outlook\9375CFF0413111d3B88A00104B2A6676\00000004";
        outlook.Accounts.AddRange([CultureBox, NoReply]);
        outlook.AccountChoices[CultureKey] = (null, null, CultureBox);
        outlook.AccountChoices[NoReplyKey] = (SignatureInstaller.BaseName, null, NoReply); // recopié par Outlook
        runner.RunCycle();
        string aliceName = SignatureInstaller.BaseName + " (" + Alice + ")";
        Assert.False(outlook.Settings.ContainsKey(AgentRunner.NewSignatureSetting));
        Assert.Equal(aliceName, outlook.AccountChoices[AliceKey].New);
        Assert.Equal(SignatureInstaller.BaseName + " (" + CultureBox + ")", outlook.AccountChoices[CultureKey].Reply);
        Assert.Equal("Alice perso", outlook.AccountChoices[NoReplyKey].New); // jamais une signature de l'agent sur « aucune signature »

        runner.Uninstall();
        Assert.Equal(("Alice perso", (string?)null, Alice), outlook.AccountChoices[AliceKey]);
        Assert.Equal(((string?)null, (string?)null, CultureBox), outlook.AccountChoices[CultureKey]);
        Assert.False(outlook.Settings.ContainsKey(AgentRunner.NewSignatureSetting));
    }

    [Fact]
    public void Comptes_non_retrouves_dans_outlook_reglage_commun_comme_avant()
    {
        FakeOutlookProfile outlook = Outlook(Alice, CultureBox);
        outlook.AccountChoices[AliceKey] = (null, null, null); // adresse illisible
        Publish();
        new AgentRunner(outlook, console, state, log.Add).RunCycle();

        Assert.Equal(SignatureInstaller.BaseName + " (" + Alice + ")", outlook.Settings[AgentRunner.NewSignatureSetting]);
        Assert.Null(outlook.AccountChoices[AliceKey].New);
    }

    private const string NewMessageStart = "<html><head><meta charset=utf-8></head><body><div class=WordSection1>"
        + "<p class=MsoNormal>Bonjour,<o:p></o:p></p><p class=MsoNormal>Voici le programme de la saison.<o:p></o:p></p><p class=MsoNormal><o:p>&nbsp;</o:p></p>";

    private const string NewMessageEnd = "<p class=MsoNormal><o:p>&nbsp;</o:p></p></div></body></html>";

    /// <summary>Réponse : signature insérée par Outlook (repère « _MailAutoSig », marqueurs perdus) puis message cité de Bob, signé.</summary>
    private static string ReplyWithOutlookSignature() =>
        "<html><body><div class=WordSection1><p class=MsoNormal>Merci Bob, c'est noté.<o:p></o:p></p><p class=MsoNormal><o:p>&nbsp;</o:p></p>"
        + "<p class=MsoNormal><a name=\"_MailAutoSig\"><span style='color:#1F3864'>Alice Martin</span></a><span><br>Chargée de mission<br>Pôle Culture"
        + "<br>Mairie de Villeneuve<br>01 23 45 67 89<o:p></o:p></span></p><p class=MsoNormal><o:p>&nbsp;</o:p></p>"
        + "<div style='border:none;border-top:solid #E1E1E1 1.0pt;padding:3.0pt 0cm 0cm 0cm'><p class=MsoNormal><b>De :</b> Bob Durand</p></div>"
        + "<p class=MsoNormal>Peux-tu confirmer ?</p>" + BobVariant.Html + "</div></body></html>";

    [Fact]
    public void Bloc_marque_du_compte_remplace_par_la_signature_de_la_boite()
    {
        string body = NewMessageStart + AliceVariant.Html + NewMessageEnd;

        SwapResult result = SignatureSwap.Apply(body, html: true, Signature(CultureVariant), ["v-alice"], [AliceVariant.Text]);

        Assert.Equal(SwapOutcome.Replaced, result.Outcome);
        Assert.Contains("Voici le programme de la saison.", result.Body, StringComparison.Ordinal);
        Assert.Contains("sm1-b.v-boite-culture.", result.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("Alice Martin", result.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("Chargée de mission", result.Body, StringComparison.Ordinal);
        Assert.EndsWith(NewMessageEnd, result.Body, StringComparison.Ordinal);

        // Déjà la signature de la boîte : rien à changer (jamais deux fois).
        Assert.Equal(new SwapResult(SwapOutcome.Unchanged, null), SignatureSwap.Apply(result.Body!, html: true, Signature(CultureVariant), ["v-alice"], [AliceVariant.Text]));
    }

    [Fact]
    public void Signature_inseree_par_outlook_remplacee_sans_toucher_au_message_cite()
    {
        string body = ReplyWithOutlookSignature();

        SwapResult result = SignatureSwap.Apply(body, html: true, Signature(CultureVariant), ["v-alice"], [AliceVariant.Text]);

        Assert.Equal(SwapOutcome.Replaced, result.Outcome);
        string reply = result.Body![..result.Body!.IndexOf("border-top", StringComparison.Ordinal)];
        Assert.Contains("Merci Bob, c'est noté.", reply, StringComparison.Ordinal);
        Assert.Contains("sm1-b.v-boite-culture.", reply, StringComparison.Ordinal);
        Assert.DoesNotContain("Alice Martin", reply, StringComparison.Ordinal);
        Assert.DoesNotContain("_MailAutoSig", reply, StringComparison.Ordinal);
        // Message cité intact : la signature de Bob, avec ses marqueurs, n'est jamais touchée.
        Assert.EndsWith("<p class=MsoNormal>Peux-tu confirmer ?</p>" + BobVariant.Html + "</div></body></html>", result.Body, StringComparison.Ordinal);
        // Balises équilibrées : le paragraphe ouvert avant le repère est refermé après la nouvelle signature.
        Assert.Equal(Count(result.Body, "<p"), Count(result.Body, "</p>"));
    }

    private static int Count(string text, string part) => (text.Length - text.Replace(part, string.Empty, StringComparison.Ordinal).Length) / part.Length;

    [Fact]
    public void Boite_avec_la_regle_aucune_signature_bloc_retire()
    {
        SwapResult marked = SignatureSwap.Apply(NewMessageStart + AliceVariant.Html + NewMessageEnd, html: true, null, ["v-alice"], [AliceVariant.Text]);
        Assert.Equal(SwapOutcome.Removed, marked.Outcome);
        Assert.Equal(NewMessageStart + NewMessageEnd, marked.Body);

        SwapResult outlookInserted = SignatureSwap.Apply(ReplyWithOutlookSignature(), html: true, null, ["v-alice"], [AliceVariant.Text]);
        Assert.Equal(SwapOutcome.Removed, outlookInserted.Outcome);
        Assert.DoesNotContain("Alice Martin", outlookInserted.Body, StringComparison.Ordinal);
        Assert.Contains("Merci Bob, c'est noté.", outlookInserted.Body, StringComparison.Ordinal);
        Assert.Contains(BobVariant.Html, outlookInserted.Body, StringComparison.Ordinal);

        // Rien de l'agent dans le message : rien à retirer.
        Assert.Equal(new SwapResult(SwapOutcome.Unchanged, null), SignatureSwap.Apply(NewMessageStart + NewMessageEnd, html: true, null, ["v-alice"], [AliceVariant.Text]));
    }

    [Fact]
    public void Aucune_de_nos_signatures_celle_de_la_boite_ajoutee_sans_reprendre_celle_du_compte()
    {
        // Signature personnelle tapée à la main (pas la nôtre) : laissée, la signature de la boîte est ajoutée sous la rédaction.
        string body = NewMessageStart + "<p class=MsoNormal>Alice (perso)</p>" + NewMessageEnd;
        SwapResult result = SignatureSwap.Apply(body, html: true, Signature(CultureVariant), ["v-alice"], [AliceVariant.Text]);
        Assert.Equal(SwapOutcome.Inserted, result.Outcome);
        Assert.Contains("Alice (perso)", result.Body, StringComparison.Ordinal);
        Assert.Contains("<br>" + CultureVariant.Html + "</body>", result.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("Chargée de mission", result.Body, StringComparison.Ordinal);

        // Réponse sans signature : ajoutée avant le message cité.
        string reply = "<html><body><p>Merci.</p><div id=\"divRplyFwdMsg\">De : Bob</div><p>Question</p></body></html>";
        SwapResult answered = SignatureSwap.Apply(reply, html: true, Signature(CultureVariant), ["v-alice"], [AliceVariant.Text]);
        Assert.StartsWith("<html><body><p>Merci.</p><br>" + CultureVariant.Html + "<div id=\"divRplyFwdMsg\">", answered.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void Signature_de_la_boite_deja_inseree_a_la_main_celle_du_compte_retiree()
    {
        string body = NewMessageStart + AliceVariant.Html + "<p class=MsoNormal>Pôle Culture<br>Mairie de Villeneuve<br>01 23 45 67 89</p>" + NewMessageEnd;

        SwapResult result = SignatureSwap.Apply(body, html: true, Signature(CultureVariant), ["v-alice"], [AliceVariant.Text]);

        Assert.Equal(SwapOutcome.Replaced, result.Outcome);
        Assert.DoesNotContain("Alice Martin", result.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("sm1-b.v-boite-culture", result.Body, StringComparison.Ordinal); // pas de doublon
        Assert.Contains("Pôle Culture<br>Mairie de Villeneuve", result.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void Texte_brut_signature_du_compte_remplacee_retiree_ou_ajoutee()
    {
        // Telle qu'Outlook l'insère depuis le fichier .txt (sans « -- »).
        const string Body = "Bonjour,\r\n\r\nVoici le programme.\r\n\r\nAlice Martin\r\nChargée de mission\r\nPôle Culture\r\nMairie de Villeneuve\r\n01 23 45 67 89\r\n";
        string aliceText = AliceVariant.Text;

        SwapResult replaced = SignatureSwap.Apply(Body, html: false, Signature(CultureVariant), ["v-alice"], [aliceText]);
        Assert.Equal(SwapOutcome.Replaced, replaced.Outcome);
        Assert.Equal("Bonjour,\r\n\r\nVoici le programme.\r\n\r\nPôle Culture\r\nMairie de Villeneuve\r\n01 23 45 67 89\r\n", replaced.Body);

        SwapResult removed = SignatureSwap.Apply(Body, html: false, null, ["v-alice"], [aliceText]);
        Assert.Equal(SwapOutcome.Removed, removed.Outcome);
        Assert.Equal("Bonjour,\r\n\r\nVoici le programme.\r\n\r\n\r\n", removed.Body);

        // Remise à l'envoi (mode strict) avec « -- » : le séparateur part avec la signature retirée.
        SwapResult separated = SignatureSwap.Apply("Bonjour,\n\n-- \nAlice Martin\nChargée de mission\nPôle Culture\nMairie de Villeneuve\n01 23 45 67 89\n", html: false, null, ["v-alice"], [aliceText]);
        Assert.Equal("Bonjour,\n\n\n", separated.Body);

        SwapResult inserted = SignatureSwap.Apply("Bonjour,\r\n\r\nCordialement,\r\n\r\n> Message cité\r\n", html: false, Signature(CultureVariant), ["v-alice"], [aliceText]);
        Assert.Equal(SwapOutcome.Inserted, inserted.Outcome);
        Assert.Equal("Bonjour,\r\n\r\nCordialement,\r\n\r\n-- \r\nPôle Culture\r\nMairie de Villeneuve\r\n01 23 45 67 89\r\n\r\n> Message cité\r\n", inserted.Body);

        Assert.Equal(SwapOutcome.Unchanged, SignatureSwap.Apply(replaced.Body!, html: false, Signature(CultureVariant), ["v-alice"], [aliceText]).Outcome);
    }

    [Fact]
    public void Adresse_d_envoi_reelle_lue_avec_prudence()
    {
        Func<string?> fails = () => throw new InvalidOperationException("ne doit pas être lu");

        Assert.Null(SignatureSwap.EffectiveSender(null, fails, fails)); // envoi par le compte lui-même : rien n'est lu
        Assert.Null(SignatureSwap.EffectiveSender("  ", fails, fails));
        Assert.Equal(CultureBox, SignatureSwap.EffectiveSender("Pôle Culture", () => CultureBox, fails));
        Assert.Equal(CultureBox, SignatureSwap.EffectiveSender("Pôle Culture", () => null, () => " " + CultureBox + " "));
        Assert.Equal(CultureBox, SignatureSwap.EffectiveSender("Pôle Culture <culture@exemple.fr>", () => "pas une adresse", () => null));
        Assert.Equal(CultureBox, SignatureSwap.EffectiveSender(CultureBox, null, null));
        Assert.Null(SignatureSwap.EffectiveSender("Pôle Culture", () => "/o=Mairie/ou=Exchange/cn=culture", () => null));
        Assert.Equal(CultureBox, SignatureSwap.AddressIn("SMTP:culture@exemple.fr"));
    }

    [Fact]
    public void Envoi_au_nom_de_la_boite_partagee_par_l_agent()
    {
        FakeOutlookProfile outlook = Outlook(Alice);
        Publish();
        var runner = new AgentRunner(outlook, console, state, log.Add);
        runner.RunCycle();
        Assert.False(runner.SendCheckEnabled);
        Assert.True(runner.SendGuardWanted); // suivi des envois même sans mode strict
        string body = NewMessageStart + AliceVariant.Html + NewMessageEnd;

        // Sans mode strict : la signature de la boîte remplace celle d'Alice, avec son logo à joindre.
        SenderSwap swap = runner.ForSender(Alice, CultureBox, body, html: true)!;
        Assert.Equal(SwapOutcome.Replaced, swap.Outcome);
        Assert.Equal(CultureBox, swap.Sender);
        Assert.Contains("sm1-b.v-boite-culture.", swap.NewBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Chargée de mission", swap.NewBody, StringComparison.Ordinal);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 }, File.ReadAllBytes(swap.Images[Logo]));

        // Signature telle qu'installée sur le PC (fichier texte) : retrouvée aussi en texte brut.
        string text = "Bonjour,\r\n\r\n" + outlook.Text();
        Assert.Equal(SwapOutcome.Replaced, runner.ForSender(Alice, CultureBox, text, html: false)!.Outcome);

        // Adresse « aucune signature » : signature retirée ; adresse inconnue ou le compte lui-même : rien à faire.
        Assert.Equal(SwapOutcome.Removed, runner.ForSender(Alice, NoReply, body, html: true)!.Outcome);
        Assert.Null(runner.ForSender(Alice, "inconnu@ailleurs.example", body, html: true));
        Assert.Null(runner.ForSender(Alice, "ALICE.MARTIN@exemple.fr", body, html: true));
        Assert.Null(runner.ForSender(null, Alice, body, html: true));

        // Mode strict : le contrôle porte sur l'adresse d'envoi réelle ; après l'échange, la signature de la boîte est correcte
        // (la signature d'Alice n'est jamais remise).
        console.Strict = true;
        runner.RunCycle();
        Assert.True(runner.SendCheckEnabled);
        SenderSwap strictSwap = runner.ForSender(Alice, CultureBox, body, html: true)!;
        Assert.Null(runner.CheckOutgoing(CultureBox, strictSwap.NewBody!, html: true)!.NewBody);
        Assert.Null(runner.CheckOutgoing(NoReply, body, html: true)); // « aucune signature » : rien à contrôler
    }
}
