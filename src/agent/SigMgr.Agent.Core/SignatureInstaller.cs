using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SigMgr.Agent;

/// <summary>Signature installée par l'agent, avec l'empreinte des fichiers attendus (verrou logiciel).</summary>
public sealed record InstalledSignature(string Name, string HtmlSha256, string TextSha256);

/// <summary>
/// Écrit les fichiers d'une signature dans le dossier d'Outlook classique et vérifie qu'ils n'ont pas été modifiés.
/// Écriture atomique (fichier temporaire puis renommage) : Outlook ne lit jamais un fichier à moitié écrit.
/// </summary>
public sealed class SignatureInstaller
{
    /// <summary>Nom affiché dans la liste des signatures d'Outlook.</summary>
    public const string BaseName = "Signature Manager";

    private readonly string directory;

    public SignatureInstaller(string signaturesDirectory)
    {
        directory = signaturesDirectory ?? throw new ArgumentNullException(nameof(signaturesDirectory));
    }

    public static string NameFor(string account, bool several) => several ? BaseName + " (" + account + ")" : BaseName;

    public static byte[] HtmlDocument(string signatureHtml) => Encoding.UTF8.GetBytes(
        "<html>\r\n<head>\r\n<meta http-equiv=\"Content-Type\" content=\"text/html; charset=utf-8\">\r\n"
        + "<meta name=\"Generator\" content=\"Signature Manager\">\r\n</head>\r\n<body>\r\n"
        + (signatureHtml ?? string.Empty) + "\r\n</body>\r\n</html>\r\n");

    /// <summary>Texte : UTF-16 avec indicateur d'ordre des octets, sans le séparateur « -- » (Outlook n'en met pas).</summary>
    public static byte[] TextDocument(string signatureText)
    {
        string text = (signatureText ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal);
        if (text.StartsWith("-- \n", StringComparison.Ordinal))
        {
            text = text[4..];
        }

        return [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(text.Replace("\n", "\r\n", StringComparison.Ordinal))];
    }

    /// <summary>Empreintes attendues pour cette signature, sans rien écrire.</summary>
    public static InstalledSignature Expected(string name, string html, string text) =>
        new(name, Hash(HtmlDocument(html)), Hash(TextDocument(text)));

    public InstalledSignature Install(string name, string html, string text)
    {
        byte[] htmlBytes = HtmlDocument(html);
        byte[] textBytes = TextDocument(text);
        var expected = new InstalledSignature(name, Hash(htmlBytes), Hash(textBytes));
        Write(name + ".htm", htmlBytes);
        Write(name + ".txt", textBytes);
        return expected;
    }

    /// <summary>Remet les fichiers attendus s'ils ont été modifiés ou supprimés. Renvoie vrai si une correction a eu lieu.</summary>
    public bool Enforce(InstalledSignature expected, string html, string text)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (Matches(expected.Name + ".htm", expected.HtmlSha256) && Matches(expected.Name + ".txt", expected.TextSha256))
        {
            return false;
        }

        Install(expected.Name, html, text);
        return true;
    }

    /// <summary>Retire une signature installée par l'agent (fichiers et éventuel dossier d'images créé par Outlook).</summary>
    public void Remove(string name)
    {
        foreach (string extension in new[] { ".htm", ".txt", ".rtf" })
        {
            File.Delete(Path.Combine(directory, name + extension));
        }

        string files = Path.Combine(directory, name + "_files");
        if (Directory.Exists(files))
        {
            Directory.Delete(files, recursive: true);
        }
    }

    private bool Matches(string file, string sha256)
    {
        string path = Path.Combine(directory, file);
        return File.Exists(path) && Hash(File.ReadAllBytes(path)) == sha256;
    }

    private void Write(string file, byte[] content)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, file);
        string temporary = path + ".sigmgr-tmp";
        File.WriteAllBytes(temporary, content);
        File.Move(temporary, path, overwrite: true);
    }

    private static string Hash(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));
}
