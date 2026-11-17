using SigMgr.Signature.Core.Fingerprinting;
using Xunit;

namespace SigMgr.Signature.Core.Tests;

public class SignatureFingerprintTests
{
    private const string Reference =
        "<table><tr><td style=\"font-family:Arial\"><b>Alice Martin</b><br>Chargée de communication</td></tr>"
        + "<tr><td>Tél. : <a href=\"tel:+33 1 23 45 67 89\">+33 1 23 45 67 89</a></td></tr></table>";

    [Fact]
    public void Empreinte_identique_si_seuls_les_styles_et_balises_changent()
    {
        // Réécriture typique d'un éditeur : balises différentes, styles ajoutés, espaces insécables.
        const string rewritten =
            "<div class=\"MsoNormal\"><span style=\"font-size:10pt\"><strong>Alice&nbsp;Martin</strong></span></div>"
            + "<p>Chargée de\r\n communication</p><p>Tél.&nbsp;: <a href='tel:+33.1.23.45.67.89'>+33 1 23 45 67 89</a></p>";

        Assert.Equal(SignatureFingerprint.FromHtml(Reference), SignatureFingerprint.FromHtml(rewritten));
    }

    [Fact]
    public void Empreinte_differente_si_le_texte_visible_change()
    {
        string modified = Reference.Replace("Chargée de communication", "Directrice", System.StringComparison.Ordinal);
        Assert.NotEqual(SignatureFingerprint.FromHtml(Reference), SignatureFingerprint.FromHtml(modified));
    }

    [Fact]
    public void Empreinte_differente_si_une_cible_de_lien_change()
    {
        string modified = Reference.Replace("tel:+33 1 23 45 67 89", "tel:+33 9 99 99 99 99", System.StringComparison.Ordinal);
        Assert.NotEqual(SignatureFingerprint.FromHtml(Reference), SignatureFingerprint.FromHtml(modified));
    }

    [Fact]
    public void Commentaires_scripts_et_styles_ignores()
    {
        string withNoise = "<!-- commentaire --><style>p{color:red}</style><script>alert(1)</script>" + Reference;
        Assert.Equal(SignatureFingerprint.FromHtml(Reference), SignatureFingerprint.FromHtml(withNoise));
    }

    [Fact]
    public void Caracteres_de_largeur_nulle_ignores()
    {
        string withZeroWidth = Reference.Replace("Alice", "Al​ice", System.StringComparison.Ordinal);
        Assert.Equal(SignatureFingerprint.FromHtml(Reference), SignatureFingerprint.FromHtml(withZeroWidth));
    }

    [Fact]
    public void Normalisation_unicode_nfc()
    {
        // « é » précomposé vs « e » + accent combinant.
        string decomposed = Reference.Replace("é", "é", System.StringComparison.Ordinal);
        Assert.Equal(SignatureFingerprint.FromHtml(Reference), SignatureFingerprint.FromHtml(decomposed));
    }

    [Fact]
    public void Entites_html_decodees()
    {
        CanonicalSignature canonical = SignatureFingerprint.CanonicalizeHtml("<p>R&amp;D &lt;Lyon&gt;</p>");
        Assert.Equal("R&D <Lyon>", canonical.Text);
    }

    [Fact]
    public void Liens_normalises_et_dans_l_ordre()
    {
        CanonicalSignature canonical = SignatureFingerprint.CanonicalizeHtml(
            "<a href=\"MAILTO:Alice@Exemple.FR\">x</a><a href=\"tel:+33 (0)1-23\">y</a><a href=\"https://exemple.fr/a\">z</a>");
        Assert.Equal(new[] { "mailto:alice@exemple.fr", "tel:+330123", "https://exemple.fr/a" }, canonical.Links);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<")]
    [InlineData("<<<>>>")]
    [InlineData("<a href=")]
    [InlineData("<!-- non fermé")]
    [InlineData("<style>non fermé")]
    [InlineData("texte < 5 et > 3")]
    [InlineData("<a href='x>y'>lien</a>")]
    public void Entree_malformee_ne_leve_pas_d_exception(string html)
    {
        string fingerprint = SignatureFingerprint.FromHtml(html);
        Assert.Equal(64, fingerprint.Length);
    }

    [Fact]
    public void Texte_brut_normalise()
    {
        Assert.Equal(
            SignatureFingerprint.FromPlainText("Alice Martin\nChargée de communication"),
            SignatureFingerprint.FromPlainText("  Alice   Martin\r\n\r\nChargée de communication \n"));
    }

    [Fact]
    public void Empreinte_deterministe()
    {
        Assert.Equal(SignatureFingerprint.FromHtml(Reference), SignatureFingerprint.FromHtml(Reference));
    }
}
