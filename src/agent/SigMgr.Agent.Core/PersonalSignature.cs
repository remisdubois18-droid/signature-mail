using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SigMgr.Agent;

/// <summary>
/// Signature que la personne a écrite elle-même dans Outlook (« Nom.htm », « Nom.txt » et son dossier d'images
/// « Nom_files » ou « Nom_fichiers » selon la langue d'Office). Lue sans jamais être modifiée.
/// </summary>
public sealed partial class PersonalSignature
{
    private PersonalSignature(string name, string html, string text, string? folder, IReadOnlyDictionary<string, byte[]> files)
    {
        Name = name;
        Html = html;
        Text = text;
        Folder = folder;
        Files = files;
    }

    public string Name { get; }

    /// <summary>Document HTML complet tel qu'Outlook l'a enregistré (déjà décodé).</summary>
    public string Html { get; }

    public string Text { get; }

    /// <summary>Nom du dossier des images (« Nom_files »…), ou null.</summary>
    public string? Folder { get; }

    /// <summary>Fichiers du dossier d'images : nom → contenu.</summary>
    public IReadOnlyDictionary<string, byte[]> Files { get; }

    /// <summary>Préfixe des fichiers de la signature personnelle recopiés à côté de la signature composée.</summary>
    public const string CopyPrefix = "perso-";

    static PersonalSignature()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>Lit la signature <paramref name="name"/> dans <paramref name="directory"/>, ou null si elle n'y est pas.</summary>
    public static PersonalSignature? Read(string directory, string name)
    {
        string htmPath = Path.Combine(directory, name + ".htm");
        if (!File.Exists(htmPath))
        {
            return null;
        }

        string html = DecodeHtml(File.ReadAllBytes(htmPath));
        string txtPath = Path.Combine(directory, name + ".txt");
        string text = File.Exists(txtPath) ? DecodeText(File.ReadAllBytes(txtPath)) : string.Empty;

        // Dossier d'images : celui que le HTML utilise parmi « Nom_* » (nom exact, sans confusion avec « Nom 2_files »).
        string? folder = Directory.Exists(directory)
            ? Directory.GetDirectories(directory, name + "_*")
                .Select(Path.GetFileName)
                .OfType<string>()
                .Where(f => !f.Contains('/', StringComparison.Ordinal))
                .FirstOrDefault(f => References(html).Any(r => r.StartsWith(f + "/", StringComparison.OrdinalIgnoreCase)))
            : null;
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        if (folder is not null)
        {
            foreach (string file in Directory.GetFiles(Path.Combine(directory, folder)).Where(f => new FileInfo(f).Length <= 5_000_000).Take(200))
            {
                files[Path.GetFileName(file)] = File.ReadAllBytes(file);
            }
        }

        return new PersonalSignature(name, html, text, folder, files);
    }

    /// <summary>
    /// Signature composée : celle de la personne, intacte (sauf les images à retirer qu'on y reconnaît), puis le
    /// complément géré. Les images de la personne sont recopiées (préfixe « perso- ») à côté de la signature composée.
    /// </summary>
    /// <param name="managedHtml">HTML du complément (références « asset: » réécrites ensuite par l'installateur).</param>
    /// <param name="removeImages">Images à retirer (contenu) : ancien logo…</param>
    /// <param name="removeAll">
    /// Retirer toutes les images de la signature personnelle (logos différents selon l'époque, photo, icônes, images
    /// en ligne) : le texte et la mise en forme sont conservés.
    /// </param>
    public Composition Compose(string targetName, string managedHtml, string managedText, IReadOnlyList<byte[]> removeImages, bool removeAll = false)
    {
        ArgumentNullException.ThrowIfNull(managedHtml);
        ArgumentNullException.ThrowIfNull(removeImages);
        string targetFolder = Uri.EscapeDataString(SignatureInstaller.ImagesFolder(targetName));
        var copied = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var removedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string file, byte[] content) in Files)
        {
            if (removeImages.Any(r => ImageFingerprint.SameImage(content, r)))
            {
                removedFiles.Add(file);
            }
        }

        string html = Html;
        int removed = 0;
        if (removeAll)
        {
            // Variante VML d'une image (Outlook) : retirée ; puis chaque image, avec le lien qui n'entoure qu'elle.
            html = VmlBlock().Replace(html, m => m.Value.Contains("imagedata", StringComparison.OrdinalIgnoreCase) ? string.Empty : m.Value);
            html = LinkedImage().Replace(html, _ =>
            {
                removed++;
                return string.Empty;
            });
            html = ImageTag().Replace(html, _ =>
            {
                removed++;
                return string.Empty;
            });
        }
        else if (removedFiles.Count > 0)
        {
            // Variante VML d'Outlook (<!--[if gte vml 1]> … <v:imagedata src=…> … <![endif]-->) : bloc retiré en entier.
            html = VmlBlock().Replace(html, m => LocalFile(m.Value) is { } f && removedFiles.Contains(f) ? string.Empty : m.Value);
            // Lien qui n'entoure que l'image (logo cliquable), puis l'image seule.
            html = LinkedImage().Replace(html, m =>
            {
                if (LocalFile(m.Groups["img"].Value) is { } f && removedFiles.Contains(f))
                {
                    removed++;
                    return string.Empty;
                }

                return m.Value;
            });
            html = ImageTag().Replace(html, m =>
            {
                if (LocalFile(m.Value) is { } f && removedFiles.Contains(f))
                {
                    removed++;
                    return string.Empty;
                }

                return m.Value;
            });
        }

        // Références vers le dossier de la personne → copies à côté de la signature composée.
        if (Folder is not null)
        {
            html = Reference().Replace(html, m =>
            {
                string value = m.Groups["value"].Value;
                string decoded = SafeUnescape(value);
                if (!decoded.StartsWith(Folder + "/", StringComparison.OrdinalIgnoreCase))
                {
                    return m.Value;
                }

                string file = decoded[(Folder.Length + 1)..];
                if (!Files.ContainsKey(file) || !IsSafeFileName(file))
                {
                    return m.Value;
                }

                copied[CopyPrefix + file] = Files[file];
                return m.Groups["attr"].Value + m.Groups["quote"].Value + targetFolder + "/" + Uri.EscapeDataString(CopyPrefix + file) + m.Groups["quote"].Value;
            });
        }

        // Le document est réenregistré en UTF-8 : la déclaration de jeu de caractères suit.
        html = Charset().Replace(html, m => "charset=" + m.Groups["quote"].Value + "utf-8");
        string block = "<div class=\"sigmgr-complement\">" + managedHtml + "</div>";
        int body = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        html = body >= 0 ? html[..body] + block + "\r\n" + html[body..] : html + block;

        string text = Text.TrimEnd('\r', '\n', ' ');
        string managed = (managedText ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Trim('\n');
        if (managed.StartsWith("-- \n", StringComparison.Ordinal))
        {
            managed = managed[4..];
        }

        string combined = text.Length == 0 ? managed : managed.Length == 0 ? text : text + "\n\n" + managed;
        return new Composition(html, combined, copied, removed);
    }

    /// <summary>Résultat de la composition : document HTML complet, texte, images de la personne recopiées, images retirées.</summary>
    public sealed record Composition(string Html, string Text, IReadOnlyDictionary<string, byte[]> CopiedFiles, int RemovedImages);

    /// <summary>Nom de fichier sans chemin ni caractère spécial (copie dans le dossier de la signature composée).</summary>
    public static bool IsSafeFileName(string name) =>
        name.Length is > 0 and <= 120 && SafeName().IsMatch(name) && !name.Contains("..", StringComparison.Ordinal);

    /// <summary>Premier fichier du dossier de la personne référencé dans ce fragment (image, image VML).</summary>
    private string? LocalFile(string tag)
    {
        if (Folder is null)
        {
            return null;
        }

        foreach (Match m in Reference().Matches(tag))
        {
            string decoded = SafeUnescape(m.Groups["value"].Value);
            if (decoded.StartsWith(Folder + "/", StringComparison.OrdinalIgnoreCase))
            {
                return decoded[(Folder.Length + 1)..];
            }
        }

        return null;
    }

    private static IEnumerable<string> References(string html) => Reference().Matches(html).Select(m => SafeUnescape(m.Groups["value"].Value));

    private static string SafeUnescape(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value);
        }
        catch (UriFormatException)
        {
            return value;
        }
    }

    private static string DecodeHtml(byte[] bytes)
    {
        if (TryBom(bytes, out string? withBom))
        {
            return withBom!;
        }

        // Jeu de caractères déclaré dans le document (Outlook : windows-1252 le plus souvent), sinon UTF-8.
        string probe = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 4096));
        Match declared = Charset().Match(probe);
        Encoding encoding = Encoding.UTF8;
        if (declared.Success)
        {
            try
            {
                encoding = Encoding.GetEncoding(declared.Groups["name"].Value);
            }
            catch (ArgumentException)
            {
                encoding = Encoding.UTF8;
            }
        }

        return encoding.GetString(bytes);
    }

    private static string DecodeText(byte[] bytes) =>
        TryBom(bytes, out string? withBom) ? withBom! : Encoding.GetEncoding(1252).GetString(bytes);

    private static bool TryBom(byte[] bytes, out string? text)
    {
        text = null;
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            text = Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }
        else if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        return text is not null;
    }

    [GeneratedRegex(@"(?<attr>(?:\b|:)(?:src|href)\s*=\s*)(?<quote>[""']?)(?<value>[^""'\s>]+)\k<quote>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Reference();

    [GeneratedRegex(@"<!--\[if gte vml 1\]>.*?<!\[endif\]-->", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex VmlBlock();

    [GeneratedRegex(@"<a\b[^>]*>\s*(?<img><img\b[^>]*>)\s*</a\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex LinkedImage();

    [GeneratedRegex(@"<img\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex ImageTag();

    [GeneratedRegex(@"charset\s*=\s*(?<quote>[""']?)(?<name>[A-Za-z0-9_\-]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Charset();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._\-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeName();
}
