using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using MimeKit;
using SigMgr.Gateway;
using SigMgr.Signature.Core.Fingerprinting;
using Xunit;

namespace SigMgr.Gateway.Tests;

public class SignatureApplierTests
{
    private const string AliceHeaders =
        "From: Alice Martin <alice@exemple.fr>\nTo: client@externe.example\nSubject: Devis\nMessage-ID: <m1@exemple.fr>\nMIME-Version: 1.0\n";

    private static ApplyResult Apply(RawMail mail, SignatureApplierOptions? options = null) =>
        TestPolicy.Applier(options).Apply(mail.Headers, mail.Body, mail.Envelope);

    private static string HtmlOf(RawMail mail) => mail.Parse().HtmlBody ?? string.Empty;

    private static string TextOf(RawMail mail) => mail.Parse().TextBody ?? string.Empty;

    private static string AliceSignatureHtml => TestPolicy.VariantOf("alice@exemple.fr").Html;

    private static int Count(string haystack, string needle) =>
        (haystack.Length - haystack.Replace(needle, string.Empty, StringComparison.Ordinal).Length) / needle.Length;

    [Fact]
    public void Nouveau_message_html_signature_ajoutee_avant_la_fin_du_corps()
    {
        var mail = new RawMail(AliceHeaders + "Content-Type: text/html; charset=utf-8\n\n<html><body><p>Bonjour,</p><p>Voici le devis.</p></body></html>\n");
        ApplyResult result = Apply(mail);

        Assert.Equal(ApplyOutcome.Inserted, result.Outcome);
        string html = HtmlOf(mail.After(result));
        Assert.Contains("Alice Martin", html, StringComparison.Ordinal);
        Assert.Contains("sm1-b.", html, StringComparison.Ordinal);
        Assert.True(html.IndexOf("Voici le devis", StringComparison.Ordinal) < html.IndexOf("Alice Martin", StringComparison.Ordinal));
        Assert.True(html.IndexOf("Alice Martin", StringComparison.Ordinal) < html.IndexOf("</body>", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Message_alternatif_texte_et_html_les_deux_versions_signees()
    {
        var mail = new RawMail(AliceHeaders + "Content-Type: multipart/alternative; boundary=\"b1\"\n\n--b1\nContent-Type: text/plain; charset=utf-8\n\nBonjour,\nVoici le devis.\n\n--b1\nContent-Type: text/html; charset=utf-8\n\n<p>Bonjour,</p><p>Voici le devis.</p>\n--b1--\n");
        ApplyResult result = Apply(mail);

        Assert.Equal(ApplyOutcome.Inserted, result.Outcome);
        RawMail after = mail.After(result);
        Assert.Contains("-- \r\nAlice Martin", TextOf(after).Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("Alice Martin", HtmlOf(after), StringComparison.Ordinal);
    }

    [Fact]
    public void Signature_deja_conforme_aucune_modification()
    {
        var mail = new RawMail(AliceHeaders + "Content-Type: text/html; charset=utf-8\n\n<p>Bonjour</p>" + AliceSignatureHtml + "\n");
        ApplyResult result = Apply(mail);
        Assert.Equal(ApplyOutcome.AlreadyValid, result.Outcome);
        Assert.Null(result.NewBody);
    }

    [Fact]
    public void Signature_presente_mais_marqueur_perdu_par_l_editeur_pas_de_doublon()
    {
        MarkerSearchResult marker = SignatureMarkers.Find(AliceSignatureHtml);
        string rewritten = "<div class=\"MsoNormal\">" + marker.InnerHtml!.Replace("<table", "<table class=\"x\"", StringComparison.Ordinal) + "</div>";
        var mail = new RawMail(AliceHeaders + "Content-Type: text/html; charset=utf-8\n\n<p>Bonjour</p>" + rewritten + "\n");
        Assert.Equal(ApplyOutcome.AlreadyValid, Apply(mail).Outcome);
    }

    [Fact]
    public void Signature_modifiee_par_l_utilisateur_restauree_en_place()
    {
        string tampered = AliceSignatureHtml.Replace("Chargée de communication", "Directrice générale", StringComparison.Ordinal)
            .Replace("Charg&#233;e de communication", "Directrice g&#233;n&#233;rale", StringComparison.Ordinal);
        Assert.NotEqual(AliceSignatureHtml, tampered);
        var mail = new RawMail(AliceHeaders + "Content-Type: text/html; charset=utf-8\n\n<p>Bonjour</p>" + tampered + "\n");
        ApplyResult result = Apply(mail);

        Assert.Equal(ApplyOutcome.Replaced, result.Outcome);
        string html = HtmlOf(mail.After(result));
        Assert.DoesNotContain("Directrice", html, StringComparison.Ordinal);
        Assert.Equal(1, Count(html, "sm1-b."));
    }

    [Fact]
    public void Signature_d_un_autre_expediteur_remplacee()
    {
        var mail = new RawMail(AliceHeaders + "Content-Type: text/html; charset=utf-8\n\n<p>Bonjour</p>" + TestPolicy.VariantOf("bruno@exemple.fr").Html + "\n");
        ApplyResult result = Apply(mail);
        Assert.Equal(ApplyOutcome.Replaced, result.Outcome);
        string html = HtmlOf(mail.After(result));
        Assert.Contains("Alice Martin", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Bruno Leroy", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Reponse_outlook_signature_sous_la_reponse_et_historique_intact()
    {
        string quoted = "<div style=\"border:none;border-top:solid #E1E1E1 1.0pt;padding:3.0pt 0cm 0cm 0cm\"><p><b>De :</b> Bruno</p></div>"
            + "<p>Message précédent</p>" + TestPolicy.VariantOf("bruno@exemple.fr").Html;
        var mail = new RawMail(AliceHeaders + "Content-Type: text/html; charset=utf-8\n\n<html><body><p>Merci Bruno !</p>" + quoted + "</body></html>\n");
        ApplyResult result = Apply(mail);

        Assert.Equal(ApplyOutcome.Inserted, result.Outcome);
        string html = HtmlOf(mail.After(result));
        int alice = html.IndexOf("Alice Martin", StringComparison.Ordinal);
        Assert.True(alice > html.IndexOf("Merci Bruno", StringComparison.Ordinal));
        Assert.True(alice < html.IndexOf("border-top:solid #E1E1E1", StringComparison.Ordinal));
        Assert.Contains("Bruno Leroy", html, StringComparison.Ordinal); // signature citée conservée
    }

    [Fact]
    public void Reponse_gmail_signature_avant_le_bloc_cite()
    {
        var mail = new RawMail(AliceHeaders + "Content-Type: text/html; charset=utf-8\n\n<div dir=\"ltr\">Merci !</div><br><div class=\"gmail_quote\"><div dir=\"ltr\" class=\"gmail_attr\">Le lun. 16 nov., Bruno a écrit :</div><blockquote class=\"gmail_quote\">Texte cité</blockquote></div>\n");
        string html = HtmlOf(mail.After(Apply(mail)));
        Assert.True(html.IndexOf("Alice Martin", StringComparison.Ordinal) < html.IndexOf("gmail_quote", StringComparison.Ordinal));
    }

    [Fact]
    public void Reponse_texte_brut_signature_avant_l_historique()
    {
        var mail = new RawMail(AliceHeaders + "Content-Type: text/plain; charset=utf-8\n\nMerci Bruno.\n\nLe 16 nov. 2026 à 10:00, Bruno Leroy a écrit :\n> Bonjour Alice\n");
        ApplyResult result = Apply(mail);
        Assert.Equal(ApplyOutcome.Inserted, result.Outcome);
        string text = TextOf(mail.After(result));
        Assert.True(text.IndexOf("Alice Martin", StringComparison.Ordinal) < text.IndexOf("a écrit", StringComparison.Ordinal));
        Assert.Contains("> Bonjour Alice", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Pieces_jointes_et_images_inline_identiques_octet_pour_octet()
    {
        byte[] pdf = RandomNumberGenerator.GetBytes(30_000);
        byte[] png = RandomNumberGenerator.GetBytes(4_000);
        string raw = AliceHeaders + "Content-Type: multipart/mixed; boundary=\"mix\"\n\n"
            + "--mix\nContent-Type: multipart/related; boundary=\"rel\"\n\n"
            + "--rel\nContent-Type: text/html; charset=utf-8\n\n<p>Voir le logo <img src=\"cid:logo@x\"></p>\n"
            + "--rel\nContent-Type: image/png\nContent-ID: <logo@x>\nContent-Transfer-Encoding: base64\n\n" + Wrap(Convert.ToBase64String(png)) + "\n--rel--\n"
            + "--mix\nContent-Type: application/pdf; name=\"devis.pdf\"\nContent-Disposition: attachment; filename=\"devis.pdf\"\nContent-Transfer-Encoding: base64\n\n" + Wrap(Convert.ToBase64String(pdf)) + "\n--mix--\n";
        var mail = new RawMail(raw);
        ApplyResult result = Apply(mail);

        Assert.Equal(ApplyOutcome.Inserted, result.Outcome);
        MimeMessage after = mail.After(result).Parse();
        MimePart attachment = after.Attachments.OfType<MimePart>().Single();
        using var pdfOut = new MemoryStream();
        attachment.Content!.DecodeTo(pdfOut);
        Assert.Equal(pdf, pdfOut.ToArray());
        MimePart image = after.BodyParts.OfType<MimePart>().Single(p => p.ContentId == "logo@x");
        using var pngOut = new MemoryStream();
        image.Content!.DecodeTo(pngOut);
        Assert.Equal(png, pngOut.ToArray());
        Assert.Contains("Alice Martin", after.HtmlBody, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("multipart/signed; protocol=\"application/pkcs7-signature\"; micalg=sha-256; boundary=\"s\"", "--s\nContent-Type: text/plain\n\nTexte\n--s\nContent-Type: application/pkcs7-signature\n\nAAAA\n--s--\n")]
    [InlineData("application/pkcs7-mime; smime-type=enveloped-data", "AAAA\n")]
    [InlineData("multipart/encrypted; protocol=\"application/pgp-encrypted\"; boundary=\"p\"", "--p\nContent-Type: application/pgp-encrypted\n\nVersion: 1\n--p\nContent-Type: application/octet-stream\n\n-----BEGIN PGP MESSAGE-----\n--p--\n")]
    public void Messages_signes_ou_chiffres_jamais_modifies(string contentType, string body)
    {
        ApplyResult result = Apply(new RawMail(AliceHeaders + "Content-Type: " + contentType + "\n\n" + body));
        Assert.Equal(ApplyOutcome.SkippedProtected, result.Outcome);
        Assert.Null(result.NewBody);
    }

    [Fact]
    public void Invitation_calendrier_non_modifiee()
    {
        var mail = new RawMail(AliceHeaders + "Content-Type: multipart/alternative; boundary=\"c\"\n\n--c\nContent-Type: text/plain\n\nRéunion\n--c\nContent-Type: text/calendar; method=REQUEST\n\nBEGIN:VCALENDAR\nEND:VCALENDAR\n--c--\n");
        Assert.Equal(ApplyOutcome.SkippedCalendar, Apply(mail).Outcome);
    }

    [Fact]
    public void Rapport_de_remise_non_modifie()
    {
        var mail = new RawMail(AliceHeaders + "Content-Type: multipart/report; report-type=delivery-status; boundary=\"r\"\n\n--r\nContent-Type: text/plain\n\nEchec\n--r\nContent-Type: message/delivery-status\n\nStatus: 5.0.0\n--r--\n");
        Assert.Equal(ApplyOutcome.SkippedReport, Apply(mail).Outcome);
    }

    [Fact]
    public void Reponse_automatique_non_modifiee()
    {
        var mail = new RawMail(AliceHeaders + "Auto-Submitted: auto-replied\nContent-Type: text/plain\n\nJe suis absente.\n");
        Assert.Equal(ApplyOutcome.SkippedAutoSubmitted, Apply(mail).Outcome);
    }

    [Theory]
    [InlineData("inconnu@ailleurs.example", ApplyOutcome.SkippedNoAssignment)]
    [InlineData("noreply@exemple.fr", ApplyOutcome.SkippedNoSignatureRule)]
    [InlineData("francois@exemple.fr", ApplyOutcome.SkippedFillOnly)]
    public void Expediteurs_non_imposes(string from, ApplyOutcome expected)
    {
        var mail = new RawMail("From: " + from + "\nTo: x@externe.example\nSubject: s\nContent-Type: text/plain\n\nBonjour\n");
        ApplyResult result = Apply(mail);
        Assert.Equal(expected, result.Outcome);
        Assert.Null(result.NewBody);
    }

    [Fact]
    public void Destinataires_tous_internes_non_imposes_si_configure()
    {
        var mail = new RawMail(AliceHeaders + "Content-Type: text/plain\n\nBonjour\n");
        mail.Envelope.Recipients.Add("<bruno@exemple.fr>");
        var options = new SignatureApplierOptions { InternalDomains = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase) { "exemple.fr" } };
        Assert.Equal(ApplyOutcome.SkippedAllRecipientsInternal, Apply(mail, options).Outcome);

        mail.Envelope.Recipients.Add("<client@externe.example>");
        Assert.Equal(ApplyOutcome.Inserted, Apply(mail, options).Outcome);
    }

    [Fact]
    public void Tampon_de_traitement_toujours_ajoute_et_authentifie()
    {
        var mail = new RawMail(AliceHeaders + "Content-Type: text/plain\n\nBonjour\n");
        ApplyResult result = Apply(mail);
        HeaderChange stamp = Assert.Single(result.HeaderChanges, c => c.Name == ProcessedStamp.HeaderName && c.Index == 0);
        Assert.True(new ProcessedStamp(TestPolicy.Secret).IsValid("<m1@exemple.fr>", stamp.Value!.Trim()));
    }

    [Fact]
    public void Message_deja_traite_non_retraite()
    {
        var first = new RawMail(AliceHeaders + "Content-Type: text/plain\n\nBonjour\n");
        RawMail after = first.After(Apply(first));
        Assert.Equal(ApplyOutcome.SkippedAlreadyProcessed, Apply(after).Outcome);
    }

    [Fact]
    public void Tampon_forge_par_l_utilisateur_retire_et_message_traite()
    {
        var mail = new RawMail(AliceHeaders + ProcessedStamp.HeaderName + ": v1;pub=4;res=AlreadyValid;mac=00112233445566778899aabbccddeeff\nContent-Type: text/plain\n\nBonjour sans signature\n");
        ApplyResult result = Apply(mail);
        Assert.Equal(ApplyOutcome.Inserted, result.Outcome);
        Assert.Contains(result.HeaderChanges, c => c.Name == ProcessedStamp.HeaderName && c.Index == 1 && c.Value is null);
    }

    [Fact]
    public void Idempotence_un_second_passage_ne_change_rien()
    {
        var mail = new RawMail(AliceHeaders + "Content-Type: multipart/alternative; boundary=\"b1\"\n\n--b1\nContent-Type: text/plain; charset=utf-8\n\nBonjour\n--b1\nContent-Type: text/html; charset=utf-8\n\n<p>Bonjour</p>\n--b1--\n");
        RawMail once = mail.After(Apply(mail));
        // Simule un second passage par une autre instance (tampon retiré) : rien à refaire.
        var withoutStamp = new RawMail(string.Join("\n", once.Headers.Where(h => h.Name != ProcessedStamp.HeaderName).Select(h => h.Name + ": " + h.Value)) + "\n\n" + System.Text.Encoding.UTF8.GetString(once.Body));
        ApplyResult second = Apply(withoutStamp);
        Assert.Equal(ApplyOutcome.AlreadyValid, second.Outcome);
        Assert.Null(second.NewBody);
    }

    [Fact]
    public void Texte_us_ascii_7bit_jeu_de_caracteres_et_encodage_mis_a_jour()
    {
        var mail = new RawMail(AliceHeaders + "Content-Type: text/plain; charset=us-ascii\nContent-Transfer-Encoding: 7bit\n\nHello\n");
        ApplyResult result = Apply(mail);
        Assert.Equal(ApplyOutcome.Inserted, result.Outcome);
        Assert.Contains(result.HeaderChanges, c => c.Name == "Content-Type" && c.Value!.Contains("utf-8", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.HeaderChanges, c => c.Name == "Content-Transfer-Encoding" && c.Value!.Contains("quoted-printable", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("Chargée de communication", TextOf(mail.After(result)), StringComparison.Ordinal);
    }

    [Fact]
    public void Html_quoted_printable_reste_valide()
    {
        var mail = new RawMail(AliceHeaders + "Content-Type: text/html; charset=iso-8859-1\nContent-Transfer-Encoding: quoted-printable\n\n<p>R=E9ponse rapide =C3=A0 votre demande</p>\n");
        ApplyResult result = Apply(mail);
        Assert.Equal(ApplyOutcome.Inserted, result.Outcome);
        string html = HtmlOf(mail.After(result));
        Assert.Contains("Réponse rapide", html, StringComparison.Ordinal);
        Assert.Contains("Alice Martin", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Content-Type: multipart/mixed; boundary=\"absent\"\n\nPas de délimiteur ici\n")]
    [InlineData("Content-Type: multipart/alternative\n\n--x\n\n")]
    [InlineData("Content-Type: text/html; charset=charset-inexistant\n\n<p>x</p>\n")]
    [InlineData("Content-Type: text/html\nContent-Transfer-Encoding: base64\n\n@@@ pas du base64 @@@\n")]
    [InlineData("Content-Type: text/html\n\n<p><a name=\"sm1-b.v-1.1\"></a>début sans fin</p>\n")]
    [InlineData("Content-Type: ///\n\n\0\0\0\n")]
    public void Entrees_malformees_sans_exception(string tail)
    {
        ApplyResult result = Apply(new RawMail(AliceHeaders + tail));
        Assert.True(Enum.IsDefined(result.Outcome));
    }

    private static string Wrap(string base64) => string.Join("\n", Enumerable.Range(0, (base64.Length + 75) / 76).Select(i => base64.Substring(i * 76, Math.Min(76, base64.Length - (i * 76)))));
}
