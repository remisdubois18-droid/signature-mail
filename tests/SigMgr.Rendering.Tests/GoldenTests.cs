using System;
using System.IO;
using System.Runtime.CompilerServices;
using SigMgr.Rendering;
using Xunit;

namespace SigMgr.Rendering.Tests;

/// <summary>
/// Tests « golden files » : la sortie exacte est figée et relue humainement.
/// Pour régénérer après un changement volontaire : SIGMGR_UPDATE_GOLDEN=1 dotnet test, puis relire le diff.
/// </summary>
public class GoldenTests
{
    public static TheoryData<string> Cases() => ["classique-alice", "classique-bruno", "colonnes-alice", "colonnes-bruno", "campagne-alice", "campagne-bruno"];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Sortie_conforme_au_golden(string name)
    {
        RenderedSignature rendered = RenderCase(name);
        AssertGolden(name + ".html", rendered.Html);
        AssertGolden(name + ".txt", rendered.Text);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Sortie_conforme_a_la_liste_blanche_email(string name)
    {
        Assert.Empty(EmailSafeHtmlPolicy.FindViolations(RenderCase(name).Html));
    }

    internal static RenderedSignature RenderCase(string name)
    {
        string[] parts = name.Split('-');
        SignatureTemplate template = parts[0] switch
        {
            "classique" => Fixtures.Classic(),
            "campagne" => Fixtures.Campaign(),
            _ => Fixtures.Columns(),
        };
        SignatureProfile profile = parts[1] == "alice" ? Fixtures.Alice() : Fixtures.Bruno();
        return SignatureRenderer.Render(template, profile);
    }

    private static void AssertGolden(string fileName, string actual, [CallerFilePath] string sourceFile = "")
    {
        string path = Path.Combine(Path.GetDirectoryName(sourceFile)!, "Golden", fileName);
        if (Environment.GetEnvironmentVariable("SIGMGR_UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, actual);
        }

        Assert.True(File.Exists(path), "Golden manquant : " + path + " (lancer avec SIGMGR_UPDATE_GOLDEN=1)");
        Assert.Equal(File.ReadAllText(path), actual);
    }
}
