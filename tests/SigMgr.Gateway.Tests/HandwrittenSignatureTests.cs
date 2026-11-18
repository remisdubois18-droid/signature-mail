using System;
using System.Linq;
using SigMgr.Gateway;
using Xunit;

namespace SigMgr.Gateway.Tests;

/// <summary>
/// Signature tapée à la main : remplacée quand c'est clairement une signature (formule de politesse, lignes courtes,
/// nom ou coordonnées), sinon rien n'est retiré.
/// </summary>
public sealed class HandwrittenSignatureTests
{
    private static (ApplyOutcome Outcome, string Body) Send(string body, bool html, SignatureApplierOptions? options = null)
    {
        var mail = new RawMail("From: Alice Martin <alice@exemple.fr>\r\nTo: client@externe.example\r\nSubject: Devis\r\nMIME-Version: 1.0\r\n"
            + "Content-Type: text/" + (html ? "html" : "plain") + "; charset=utf-8\r\n\r\n" + body.Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\n");
        ApplyResult result = TestPolicy.Applier(options).Apply(mail.Headers, mail.Body, mail.Envelope);
        MimeKit.MimeMessage after = mail.After(result).Parse();
        return (result.Outcome, ((html ? after.HtmlBody : after.TextBody) ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public void Texte_signature_maison_remplacee_formule_conservee()
    {
        (ApplyOutcome outcome, string body) = Send("Bonjour,\n\nVoici le devis.\n\nCordialement,\nAlice M.\nResponsable communication\n06 99 99 99 99", html: false);
        Assert.Equal(ApplyOutcome.ReplacedHandwritten, outcome);
        Assert.StartsWith("Bonjour,\n\nVoici le devis.\n\nCordialement,\n\n-- \nAlice Martin\nChargée de communication — Exemple SA", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Alice M.\n", body, StringComparison.Ordinal);
        Assert.DoesNotContain("06 99 99 99 99", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Responsable communication", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Texte_apres_separateur_remplace_sans_doubler_le_separateur()
    {
        (ApplyOutcome outcome, string body) = Send("Bonjour,\n\nC'est noté.\n\n--\nAlice\nalice.perso@exemple.fr", html: false);
        Assert.Equal(ApplyOutcome.ReplacedHandwritten, outcome);
        Assert.Equal(1, body.Split("--", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain("alice.perso", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Html_outlook_paragraphes_remplaces_balises_equilibrees()
    {
        const string html = "<html><head><style>p.MsoNormal{margin:0}</style></head><body>"
            + "<p class=MsoNormal>Bonjour,<o:p></o:p></p><p class=MsoNormal>Voici le devis.<o:p></o:p></p>"
            + "<p class=MsoNormal>Bien cordialement,<o:p></o:p></p>"
            + "<p class=MsoNormal><b><span style='color:#1F3864'>Alice MARTIN</span></b><o:p></o:p></p>"
            + "<p class=MsoNormal><span>Directrice générale</span><o:p></o:p></p>"
            + "<p class=MsoNormal>Tél. : +33 6 99 99 99 99<o:p></o:p></p></body></html>";
        (ApplyOutcome outcome, string body) = Send(html, html: true);
        Assert.Equal(ApplyOutcome.ReplacedHandwritten, outcome);
        Assert.Contains("Bien cordialement,", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Directrice générale", body, StringComparison.Ordinal);
        Assert.DoesNotContain("99 99 99 99", body, StringComparison.Ordinal);
        Assert.True(body.Contains("Alice Martin", StringComparison.Ordinal), body);
        int signature = body.IndexOf("sm1-b.", StringComparison.Ordinal);
        Assert.True(signature > body.IndexOf("Bien cordialement,", StringComparison.Ordinal));

        // La signature n'hérite pas du gras ni de la couleur de la ligne retirée.
        string beforeSignature = body[..signature];
        Assert.Equal(Count(beforeSignature, "<b>"), Count(beforeSignature, "</b>"));
        Assert.Equal(Count(beforeSignature, "<span"), Count(beforeSignature, "</span>"));
    }

    [Fact]
    public void Html_gmail_divs_et_retours_a_la_ligne()
    {
        (ApplyOutcome outcome, string body) = Send("<div dir=\"ltr\"><div>Bonjour,</div><div><br></div><div>Merci pour votre retour.</div><div><br></div>"
            + "<div>Cordialement,<br><b>Alice</b><br>www.exemple.fr</div></div>", html: true);
        Assert.Equal(ApplyOutcome.ReplacedHandwritten, outcome);
        Assert.DoesNotContain("www.exemple.fr</div>", body, StringComparison.Ordinal);
        string beforeSignature = body[..body.IndexOf("sm1-b.", StringComparison.Ordinal)];
        Assert.Equal(Count(beforeSignature, "<b>"), Count(beforeSignature, "</b>"));
    }

    [Fact]
    public void Reponse_signature_maison_remplacee_historique_intact()
    {
        const string html = "<html><body><p>Oui, c'est possible.</p><p>Cordialement,<br>Alice Martin<br>06 99 99 99 99</p>"
            + "<div id=\"divRplyFwdMsg\"><hr><p><b>De :</b> Client</p></div><p>Pouvez-vous confirmer ?</p><p>Cordialement,<br>Paul Client<br>01 98 76 54 32</p></body></html>";
        (ApplyOutcome outcome, string body) = Send(html, html: true);
        Assert.Equal(ApplyOutcome.ReplacedHandwritten, outcome);
        Assert.DoesNotContain("06 99 99 99 99", body, StringComparison.Ordinal);
        Assert.Contains("Paul Client<br>01 98 76 54 32", body, StringComparison.Ordinal);
        Assert.True(body.IndexOf("sm1-b.", StringComparison.Ordinal) < body.IndexOf("divRplyFwdMsg", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Bonjour,\n\nVoici le devis.\n\nAlice M.\n06 99 99 99 99")] // pas de formule de politesse
    [InlineData("Bonjour,\n\nCordialement,\nAlice\n\nPS : le devis est joint.")] // post-scriptum
    [InlineData("Bonjour,\n\nCordialement,\nAlice\nPouvez-vous me rappeler ?")] // question
    [InlineData("Bonjour,\n\nCordialement,\nL'équipe projet")] // ni nom ni coordonnées
    [InlineData("Bonjour,\n\nCordialement,\nAlice\nJe vous joins également le planning de la semaine prochaine.")] // phrase
    [InlineData("Bonjour,\n\nCordialement, Alice\n06 99 99 99 99")] // formule et nom sur la même ligne
    [InlineData("Bonjour,\n\nVoici le devis.\n\nCordialement,")] // formule seule
    public void Doute_rien_n_est_retire(string message)
    {
        (ApplyOutcome outcome, string body) = Send(message, html: false);
        Assert.Equal(ApplyOutcome.Inserted, outcome);
        Assert.StartsWith(message, body, StringComparison.Ordinal);
        Assert.Contains("Alice Martin", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Trop_de_lignes_rien_n_est_retire()
    {
        string message = "Bonjour,\n\nCordialement,\nAlice\n" + string.Join('\n', new string('x', 10), "a", "b", "c", "d", "e", "f", "g", "06 99 99 99 99");
        Assert.Equal(ApplyOutcome.Inserted, Send(message, html: false).Outcome);
    }

    [Fact]
    public void Option_desactivee_signature_maison_conservee()
    {
        const string message = "Bonjour,\n\nCordialement,\nAlice M.\n06 99 99 99 99";
        (ApplyOutcome outcome, string body) = Send(message, html: false, new SignatureApplierOptions { ReplaceHandwritten = false });
        Assert.Equal(ApplyOutcome.Inserted, outcome);
        Assert.StartsWith(message, body, StringComparison.Ordinal);
    }

    [Fact]
    public void Signature_officielle_deja_la_rien_ne_change()
    {
        (ApplyOutcome _, string first) = Send("Bonjour,\n\nCordialement,\nAlice M.\n06 99 99 99 99", html: false);
        Assert.Equal(ApplyOutcome.AlreadyValid, Send(first, html: false).Outcome);
    }

    [Fact]
    public void Remplacement_html_equilibre_les_balises()
    {
        const string html = "<div><b>Cordialement,<br>Alice</b><br><a href=\"tel:0699\">06 99</a></div>";
        int start = html.IndexOf("Alice", StringComparison.Ordinal);
        int end = html.IndexOf("06 99", StringComparison.Ordinal) + 5;
        Assert.Equal("<div><b>Cordialement,<br></b>[SIG]<a href=\"tel:0699\"></a></div>", HandwrittenSignature.ReplaceBalanced(html, start, end, "[SIG]"));
    }

    // Forme produite par l'éditeur d'Outlook classique (signet « _MailAutoSig » au début de la signature insérée).
    private const string OutlookOldSignature = "<p class=MsoNormal><a name=\"_MailAutoSig\"><b><span style='color:#7030A0'>Rémi D.</span></b></a><o:p></o:p></p>"
        + "<p class=MsoNormal><span>Ancienne fonction</span><o:p></o:p></p><p class=MsoNormal>www.ancien-site.fr<o:p></o:p></p>"
        + "<p class=MsoNormal><img width=120 height=40 src=\"cid:image001.png@01DB0000.00000000\" alt=\"Ancien logo\"><o:p></o:p></p>";

    [Fact]
    public void Ancienne_signature_choisie_dans_outlook_remplacee_logo_compris()
    {
        string html = "<html><body><div class=WordSection1><p class=MsoNormal>Bonjour,<o:p></o:p></p><p class=MsoNormal>Voici le devis.<o:p></o:p></p>"
            + "<p class=MsoNormal><o:p>&nbsp;</o:p></p>" + OutlookOldSignature + "</div></body></html>";
        (ApplyOutcome outcome, string body) = Send(html, html: true);
        Assert.Equal(ApplyOutcome.ReplacedOutlookSignature, outcome);
        Assert.Contains("Voici le devis.", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Ancienne fonction", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ancien-site", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Ancien logo", body, StringComparison.Ordinal);
        Assert.Contains("Alice Martin", body, StringComparison.Ordinal);
        string beforeSignature = body[..body.IndexOf("sm1-b.", StringComparison.Ordinal)];
        Assert.Equal(Count(beforeSignature, "<b>"), Count(beforeSignature, "</b>"));
        Assert.Contains("</div>", body[body.IndexOf("sm1-e", StringComparison.Ordinal)..], StringComparison.Ordinal);
        Assert.Equal(ApplyOutcome.AlreadyValid, Send(body, html: true).Outcome);
    }

    [Fact]
    public void Ancienne_signature_dans_une_reponse_historique_intact()
    {
        string html = "<html><body><p class=MsoNormal>Oui, c'est possible.<o:p></o:p></p>" + OutlookOldSignature
            + "<div style='border:none;border-top:solid #E1E1E1 1.0pt;padding:3.0pt 0cm 0cm 0cm'><p class=MsoNormal><b>De :</b> Client<o:p></o:p></p></div>"
            + "<p class=MsoNormal>Pouvez-vous confirmer ?<o:p></o:p></p><p class=MsoNormal>Paul Client<o:p></o:p></p></body></html>";
        (ApplyOutcome outcome, string body) = Send(html, html: true);
        Assert.Equal(ApplyOutcome.ReplacedOutlookSignature, outcome);
        Assert.DoesNotContain("Ancienne fonction", body, StringComparison.Ordinal);
        Assert.Contains("Pouvez-vous confirmer ?", body, StringComparison.Ordinal);
        Assert.Contains("Paul Client", body, StringComparison.Ordinal);
        Assert.True(body.IndexOf("sm1-b.", StringComparison.Ordinal) < body.IndexOf("border-top:solid #E1E1E1", StringComparison.Ordinal));
    }

    [Fact]
    public void Repere_outlook_en_double_ou_texte_trop_long_rien_n_est_retire()
    {
        // Deux repères (l'un vient d'un message cité) : on ne sait pas lequel est le bon.
        string twice = "<html><body><p>Bonjour<o:p></o:p></p>" + OutlookOldSignature + "<p>Message transféré :</p>" + OutlookOldSignature + "</body></html>";
        (ApplyOutcome outcome, string body) = Send(twice, html: true);
        Assert.Equal(ApplyOutcome.Inserted, outcome);
        Assert.Equal(2, Count(body, "Ancienne fonction"));

        // Après le repère, beaucoup plus de texte qu'une signature : rien n'est retiré.
        string longText = string.Concat(Enumerable.Repeat("<p class=MsoNormal>Une ligne de texte du message, assez longue pour compter.</p>", 30));
        (ApplyOutcome outcome2, string body2) = Send("<html><body><p class=MsoNormal><a name=\"_MailAutoSig\">Rémi</a></p>" + longText + "</body></html>", html: true);
        Assert.Equal(ApplyOutcome.Inserted, outcome2);
        Assert.Equal(30, Count(body2, "Une ligne de texte du message"));
    }

    [Fact]
    public void Option_desactivee_ancienne_signature_outlook_conservee()
    {
        string html = "<html><body><p class=MsoNormal>Bonjour<o:p></o:p></p>" + OutlookOldSignature + "</body></html>";
        (ApplyOutcome outcome, string body) = Send(html, html: true, new SignatureApplierOptions { ReplaceHandwritten = false });
        Assert.Equal(ApplyOutcome.Inserted, outcome);
        Assert.Contains("Ancienne fonction", body, StringComparison.Ordinal);
    }

    private static int Count(string value, string token) => value.Split(token).Length - 1;
}
