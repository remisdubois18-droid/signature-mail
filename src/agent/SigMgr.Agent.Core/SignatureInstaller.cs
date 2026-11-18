using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SigMgr.Signature.Core.Assets;

namespace SigMgr.Agent;

/// <summary>Signature installée par l'agent, avec l'empreinte des fichiers attendus (verrou logiciel).</summary>
public sealed record InstalledSignature(string Name, string HtmlSha256, string TextSha256)
{
    /// <summary>Empreinte des images déposées à côté de la signature ; <c>null</c> sans image.</summary>
    public string? ImagesSha256 { get; init; }
}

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

    /// <summary>Dossier des images d'une signature, à côté du fichier .htm (convention d'Outlook : « Nom_files »).</summary>
    public static string ImagesFolder(string name) => name + "_files";

    /// <summary>HTML tel qu'écrit sur le poste : chaque image du PC pointe vers le dossier « Nom_files » voisin.</summary>
    public static string LocalHtml(string name, string html) =>
        SignatureAssets.Rewrite(html ?? string.Empty, asset => Uri.EscapeDataString(ImagesFolder(name)) + "/" + asset);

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
    public static InstalledSignature Expected(string name, string html, string text, IReadOnlyDictionary<string, byte[]>? images = null) =>
        new(name, Hash(HtmlDocument(LocalHtml(name, html))), Hash(TextDocument(text))) { ImagesSha256 = ImagesHash(images) };

    public InstalledSignature Install(string name, string html, string text, IReadOnlyDictionary<string, byte[]>? images = null)
    {
        byte[] htmlBytes = HtmlDocument(LocalHtml(name, html));
        byte[] textBytes = TextDocument(text);
        var expected = new InstalledSignature(name, Hash(htmlBytes), Hash(textBytes)) { ImagesSha256 = ImagesHash(images) };
        WriteImages(name, images);
        Write(name + ".htm", htmlBytes);
        Write(name + ".txt", textBytes);
        return expected;
    }

    /// <summary>Remet les fichiers attendus s'ils ont été modifiés ou supprimés. Renvoie vrai si une correction a eu lieu.</summary>
    public bool Enforce(InstalledSignature expected, string html, string text, IReadOnlyDictionary<string, byte[]>? images = null)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (Matches(expected.Name + ".htm", expected.HtmlSha256)
            && Matches(expected.Name + ".txt", expected.TextSha256)
            && (images ?? new Dictionary<string, byte[]>()).All(i => Matches(Path.Combine(ImagesFolder(expected.Name), i.Key), Hash(i.Value))))
        {
            return false;
        }

        Install(expected.Name, html, text, images);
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

    /// <summary>Dépose les images de la signature et retire celles qui ne servent plus (seulement les fichiers de l'agent).</summary>
    private void WriteImages(string name, IReadOnlyDictionary<string, byte[]>? images)
    {
        string folder = Path.Combine(directory, ImagesFolder(name));
        if (Directory.Exists(folder))
        {
            foreach (string file in Directory.GetFiles(folder))
            {
                string fileName = Path.GetFileName(file);
                if (SignatureAssets.IsValidName(fileName) && (images is null || !images.ContainsKey(fileName)))
                {
                    File.Delete(file);
                }
            }
        }

        foreach ((string asset, byte[] content) in images ?? new Dictionary<string, byte[]>())
        {
            if (SignatureAssets.IsValidName(asset))
            {
                Write(Path.Combine(ImagesFolder(name), asset), content);
            }
        }
    }

    private static string? ImagesHash(IReadOnlyDictionary<string, byte[]>? images)
    {
        if (images is null || images.Count == 0)
        {
            return null;
        }

        var builder = new StringBuilder();
        foreach ((string asset, byte[] content) in images.OrderBy(i => i.Key, StringComparer.Ordinal))
        {
            builder.Append(asset).Append('=').Append(Hash(content)).Append('\n');
        }

        return Hash(Encoding.UTF8.GetBytes(builder.ToString()));
    }

    private bool Matches(string file, string sha256)
    {
        string path = Path.Combine(directory, file);
        return File.Exists(path) && Hash(File.ReadAllBytes(path)) == sha256;
    }

    private void Write(string file, byte[] content)
    {
        string path = Path.Combine(directory, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".sigmgr-tmp";
        File.WriteAllBytes(temporary, content);
        File.Move(temporary, path, overwrite: true);
    }

    private static string Hash(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));
}
