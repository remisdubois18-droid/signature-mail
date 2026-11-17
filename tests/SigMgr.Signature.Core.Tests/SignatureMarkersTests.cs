using System;
using SigMgr.Signature.Core.Fingerprinting;
using Xunit;

namespace SigMgr.Signature.Core.Tests;

public class SignatureMarkersTests
{
    [Fact]
    public void Wrap_puis_Find_retrouve_le_bloc_et_le_jeton()
    {
        string wrapped = SignatureMarkers.Wrap("<p>Alice</p>", "v-123", 42);
        string body = "<p>Bonjour,</p>" + wrapped + "<div>Historique</div>";

        MarkerSearchResult result = SignatureMarkers.Find(body);

        Assert.Equal(MarkerSearchStatus.Found, result.Status);
        Assert.Equal("v-123", result.VariantId);
        Assert.Equal(42, result.PublicationVersion);
        Assert.Equal("<p>Alice</p>", result.InnerHtml);
        Assert.Equal(wrapped, body.Substring(result.BlockStart, result.BlockEnd - result.BlockStart));
    }

    [Fact]
    public void Find_tolere_la_reecriture_des_guillemets_et_de_la_casse()
    {
        string body = "<A NAME='sm1-b.abc.7'></A><p>x</p><a name=sm1-e></a>";
        MarkerSearchResult result = SignatureMarkers.Find(body);
        Assert.Equal(MarkerSearchStatus.Found, result.Status);
        Assert.Equal("abc", result.VariantId);
        Assert.Equal(7, result.PublicationVersion);
    }

    [Fact]
    public void Absence_de_marqueur()
    {
        Assert.Equal(MarkerSearchStatus.NotFound, SignatureMarkers.Find("<p>Rien</p>").Status);
    }

    [Fact]
    public void Debut_sans_fin_detecte()
    {
        MarkerSearchResult result = SignatureMarkers.Find("<a name=\"sm1-b.abc.1\"></a><p>x</p>");
        Assert.Equal(MarkerSearchStatus.BeginWithoutEnd, result.Status);
    }

    [Fact]
    public void Fin_sans_debut_detectee()
    {
        Assert.Equal(MarkerSearchStatus.EndWithoutBegin, SignatureMarkers.Find("<p>x</p><a name=\"sm1-e\"></a>").Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("avec espace")]
    [InlineData("accentué")]
    [InlineData("<script>")]
    public void Identifiant_de_variante_invalide_refuse(string variantId)
    {
        Assert.Throws<ArgumentException>(() => SignatureMarkers.Wrap("<p>x</p>", variantId, 1));
    }

    [Fact]
    public void Version_trop_grande_ne_leve_pas_d_exception()
    {
        MarkerSearchResult result = SignatureMarkers.Find("<a name=\"sm1-b.abc.999999999999999999\"></a>x<a name=\"sm1-e\"></a>");
        Assert.Equal(MarkerSearchStatus.Found, result.Status);
    }
}
