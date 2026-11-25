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

    /// <summary>
    /// Nom de la signature des messages internes dans la liste d'Outlook (« Signature Manager (messages internes) ») ;
    /// avec l'adresse du compte quand plusieurs comptes ont des signatures internes différentes. Jamais par défaut :
    /// l'agent la met à l'envoi quand tous les destinataires sont internes ; elle peut aussi être choisie à la main.
    /// </summary>
    public static string InternalName(string? account = null) =>
        BaseName + (account is null ? " (messages internes)" : " (messages internes, " + account + ")");

    /// <summary>Longueur maximale du nom d'une signature au choix (après « Signature Manager - »).</summary>
    public const int MaxAlternativeNameLength = 60;

    /// <summary>
    /// Nom, dans la liste des signatures d'Outlook, d'une signature au choix (« Signature Manager - Pôle Culture ») :
    /// caractères interdits dans un nom de fichier Windows remplacés par « - », espaces et points retirés aux bords.
    /// Commence toujours par <see cref="BaseName"/> : reconnue comme signature de l'agent (retirée à la désinstallation,
    /// jamais masquée en mode strict).
    /// </summary>
    public static string AlternativeName(string displayName)
    {
        var builder = new StringBuilder();
        bool space = false;
        foreach (char c in (displayName ?? string.Empty).Trim())
        {
            if (char.IsWhiteSpace(c))
            {
                space = builder.Length > 0;
                continue;
            }

            if (space)
            {
                builder.Append(' ');
                space = false;
            }

            builder.Append(char.IsControl(c) || WindowsForbidden.Contains(c, StringComparison.Ordinal) ? '-' : c);
        }

        string name = builder.ToString();
        while (name.Contains("..", StringComparison.Ordinal))
        {
            name = name.Replace("..", ".", StringComparison.Ordinal);
        }

        if (name.Length > MaxAlternativeNameLength)
        {
            name = name[..MaxAlternativeNameLength];
        }

        name = name.Trim(' ', '.');
        return BaseName + " - " + (name.Length == 0 ? "signature" : name);
    }

    /// <summary>Caractères interdits dans un nom de fichier Windows (en plus des caractères de contrôle).</summary>
    private const string WindowsForbidden = "<>:\"/\\|?*";

    /// <summary>Dossier des images d'une signature, à côté du fichier .htm (convention d'Outlook : « Nom_files »).</summary>
    public static string ImagesFolder(string name) => name + "_files";

    /// <summary>HTML tel qu'écrit sur le poste : chaque image du PC pointe vers le dossier « Nom_files » voisin.</summary>
    public static string LocalHtml(string name, string html) =>
        SignatureAssets.Rewrite(html ?? string.Empty, asset => Uri.EscapeDataString(ImagesFolder(name)) + "/" + asset);

    /// <summary>
    /// Document .htm : la signature est enveloppée dans un document minimal ; une signature composée (complément ajouté
    /// à la signature personnelle) est déjà un document complet et reste tel quel.
    /// </summary>
    public static byte[] HtmlDocument(string signatureHtml) => (signatureHtml ?? string.Empty).Contains("<body", StringComparison.OrdinalIgnoreCase)
        ? Encoding.UTF8.GetBytes(signatureHtml!)
        : Encoding.UTF8.GetBytes(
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
                if (IsManagedFile(fileName) && (images is null || !images.ContainsKey(fileName)))
                {
                    File.Delete(file);
                }
            }
        }

        foreach ((string asset, byte[] content) in images ?? new Dictionary<string, byte[]>())
        {
            if (IsManagedFile(asset))
            {
                Write(Path.Combine(ImagesFolder(name), asset), content);
            }
        }
    }

    /// <summary>Fichiers déposés par l'agent : images de la console, ou copies de la signature personnelle (« perso-… »).</summary>
    private static bool IsManagedFile(string fileName) =>
        SignatureAssets.IsValidName(fileName)
        || (fileName.StartsWith(PersonalSignature.CopyPrefix, StringComparison.Ordinal) && PersonalSignature.IsSafeFileName(fileName));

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

    /// <summary>Signatures de l'utilisateur présentes dans le dossier d'Outlook (toutes sauf celles de l'agent).</summary>
    public IReadOnlyList<string> OtherSignatures()
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return [.. Directory.GetFiles(directory)
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".htm" or ".rtf" or ".txt")
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .Where(n => !n.StartsWith(BaseName, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Met de côté une signature de l'utilisateur dans <paramref name="target"/> : ses fichiers (.htm, .rtf, .txt) et son
    /// dossier d'images (« Nom_files », « Nom_fichiers »… selon la langue d'Office). Rien n'est effacé.
    /// </summary>
    public void MoveSignatureTo(string name, string target)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        Directory.CreateDirectory(target);
        IReadOnlyList<string> all = OtherSignatures();
        foreach (string extension in new[] { ".htm", ".rtf", ".txt" })
        {
            string file = Path.Combine(directory, name + extension);
            if (File.Exists(file))
            {
                File.Move(file, Path.Combine(target, name + extension));
            }
        }

        foreach (string folder in Directory.GetDirectories(directory, name + "_*"))
        {
            // Le dossier appartient à la signature au nom le plus long qui le préfixe (« Perso_2_files » est à « Perso_2 »).
            string folderName = Path.GetFileName(folder);
            string owner = all.Where(n => folderName.StartsWith(n + "_", StringComparison.OrdinalIgnoreCase)).MaxBy(n => n.Length) ?? name;
            if (string.Equals(owner, name, StringComparison.OrdinalIgnoreCase))
            {
                Directory.Move(folder, Path.Combine(target, folderName));
            }
        }
    }

    /// <summary>Remet dans le dossier d'Outlook ce qui a été mis de côté ; renvoie le nombre d'éléments laissés (nom déjà pris).</summary>
    public int RestoreFrom(string source)
    {
        if (!Directory.Exists(source))
        {
            return 0;
        }

        Directory.CreateDirectory(directory);
        int left = 0;
        foreach (string file in Directory.GetFiles(source))
        {
            string destination = Path.Combine(directory, Path.GetFileName(file));
            if (File.Exists(destination) || Directory.Exists(destination))
            {
                left++;
                continue;
            }

            File.Move(file, destination);
        }

        foreach (string folder in Directory.GetDirectories(source))
        {
            string destination = Path.Combine(directory, Path.GetFileName(folder));
            if (File.Exists(destination) || Directory.Exists(destination))
            {
                left++;
                continue;
            }

            Directory.Move(folder, destination);
        }

        return left;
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
