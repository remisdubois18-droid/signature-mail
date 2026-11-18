using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using MimeKit;

namespace SigMgr.Gateway;

/// <summary>Clé DKIM d'un domaine, identifiée par son sélecteur.</summary>
/// <param name="Domain">Domaine signataire (d=).</param>
/// <param name="Selector">Sélecteur (s=) : un par instance de passerelle, la clé privée ne quitte jamais sa machine.</param>
/// <param name="PrivateKeyPath">Fichier PEM, lisible par le seul compte de la passerelle.</param>
public sealed record DkimKey(string Domain, string Selector, string PrivateKeyPath)
{
    /// <summary>Nom de l'enregistrement DNS TXT à publier.</summary>
    public string DnsName => Selector + "._domainkey." + Domain;

    /// <summary>Clé de rotation générée, pas encore utilisée pour signer (en attente de publication DNS).</summary>
    public bool IsPending => PrivateKeyPath.EndsWith(DkimKeyStore.PendingExtension, StringComparison.Ordinal);
}

/// <summary>
/// Clés DKIM de la passerelle : <c>&lt;stockage&gt;/dkim/&lt;domaine&gt;/&lt;sélecteur&gt;.pem</c> (clé active),
/// <c>&lt;sélecteur&gt;.pem.next</c> (rotation en attente), <c>retired/</c> (anciennes clés, conservées).
/// Une paire de clés par domaine et par instance (sélecteur distinct) : en haute disponibilité, chaque instance
/// publie son propre enregistrement DNS, aucune clé privée n'est copiée d'une machine à l'autre.
/// <para>
/// Rotation sans interruption : <c>dkim-keygen --rotate</c> crée la clé en attente et affiche l'enregistrement DNS ;
/// une fois celui-ci publié, <c>dkim-activate</c> la met en service (la passerelle la recharge à chaud) et range
/// l'ancienne, dont l'enregistrement DNS doit rester publié quelques jours (messages en transit).
/// </para>
/// </summary>
public static partial class DkimKeyStore
{
    public const string PendingExtension = ".pem.next";
    private const string ActiveExtension = ".pem";

    [GeneratedRegex("^(?=.{1,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?)(\\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?)+$", RegexOptions.CultureInvariant)]
    private static partial Regex DomainPattern();

    [GeneratedRegex("^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex SelectorPattern();

    /// <summary>Sélecteur par défaut, unique par génération (pas de collision entre instances) : sigmgr-AAAAMM-xxxx.</summary>
    public static string DefaultSelector(DateTimeOffset now) =>
        "sigmgr-" + now.ToString("yyyyMM", CultureInfo.InvariantCulture) + "-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(2));

    /// <summary>
    /// Génère une clé RSA (2048 bits par défaut) et renvoie la valeur TXT à publier dans le DNS. Si le domaine a déjà
    /// une clé active, <paramref name="rotate"/> est exigé : la nouvelle clé est alors créée « en attente ».
    /// </summary>
    public static (DkimKey Key, string DnsTxtValue) Generate(string storeRoot, string domain, string selector, int bits = 2048, bool rotate = false)
    {
        ArgumentNullException.ThrowIfNull(storeRoot);
        domain = NormalizeDomain(domain);
        selector = (selector ?? string.Empty).Trim().ToLowerInvariant();
        if (!SelectorPattern().IsMatch(selector))
        {
            throw new ArgumentException("Sélecteur invalide (lettres minuscules, chiffres, tirets) : " + selector, nameof(selector));
        }

        if (bits is not (2048 or 3072 or 4096))
        {
            throw new ArgumentOutOfRangeException(nameof(bits), "Taille de clé autorisée : 2048, 3072 ou 4096 bits.");
        }

        string directory = Path.Combine(storeRoot, "dkim", domain);
        Directory.CreateDirectory(directory);
        if (File.Exists(Path.Combine(directory, selector + ActiveExtension)) || File.Exists(Path.Combine(directory, selector + PendingExtension))
            || File.Exists(Path.Combine(directory, "retired", selector + ActiveExtension)))
        {
            throw new InvalidOperationException("Sélecteur déjà utilisé pour " + domain + " : " + selector + " (un sélecteur ne se réutilise jamais).");
        }

        List<string> active = Files(directory, ActiveExtension);
        if (active.Count > 0 && !rotate)
        {
            throw new InvalidOperationException("Le domaine " + domain + " a déjà une clé active (sélecteur " + SelectorOf(active[0], ActiveExtension)
                + "). Pour la remplacer : --rotate, puis dkim-activate une fois l'enregistrement DNS publié.");
        }

        if (active.Count > 0 && Files(directory, PendingExtension).Count > 0)
        {
            throw new InvalidOperationException("Une rotation est déjà en attente pour " + domain + " : terminez-la avec dkim-activate.");
        }

        string path = Path.Combine(directory, selector + (active.Count > 0 ? PendingExtension : ActiveExtension));
        string temporary = Path.Combine(directory, "." + selector + ".tmp");
        using RSA rsa = RSA.Create(bits);
        using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            stream.Write(Encoding.ASCII.GetBytes(rsa.ExportPkcs8PrivateKeyPem()));
        }

        File.Move(temporary, path); // la passerelle ne voit jamais un fichier à moitié écrit
        return (new DkimKey(domain, selector, path), DnsTxtValue(rsa));
    }

    /// <summary>
    /// Met en service la clé en attente du domaine et range l'ancienne dans <c>retired/</c>. La nouvelle est activée
    /// avant le retrait de l'ancienne : le domaine n'est jamais sans clé.
    /// </summary>
    public static (DkimKey Activated, DkimKey? Retired) Activate(string storeRoot, string domain)
    {
        ArgumentNullException.ThrowIfNull(storeRoot);
        domain = NormalizeDomain(domain);
        string directory = Path.Combine(storeRoot, "dkim", domain);
        List<string> pending = Directory.Exists(directory) ? Files(directory, PendingExtension) : [];
        if (pending.Count == 0)
        {
            throw new InvalidOperationException("Aucune clé en attente pour " + domain + " (dkim-keygen --rotate d'abord).");
        }

        List<string> previous = Files(directory, ActiveExtension);
        string selector = SelectorOf(pending[0], PendingExtension);
        string target = Path.Combine(directory, selector + ActiveExtension);
        File.Move(pending[0], target);

        DkimKey? retired = null;
        foreach (string file in previous)
        {
            string retiredDirectory = Path.Combine(directory, "retired");
            Directory.CreateDirectory(retiredDirectory);
            string destination = Path.Combine(retiredDirectory, Path.GetFileName(file));
            File.Move(file, destination);
            retired = new DkimKey(domain, SelectorOf(file, ActiveExtension), destination);
        }

        return (new DkimKey(domain, selector, target), retired);
    }

    /// <summary>Valeur TXT (v=DKIM1) correspondant à une clé existante.</summary>
    public static string DnsTxtValue(DkimKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        using RSA rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(key.PrivateKeyPath));
        return DnsTxtValue(rsa);
    }

    /// <summary>Clés actives (celles qui signent), par domaine puis par sélecteur.</summary>
    public static IReadOnlyList<DkimKey> LoadAll(string storeRoot) => Enumerate(storeRoot, ActiveExtension);

    /// <summary>Clés actives et clés en attente (affichage des enregistrements DNS à publier).</summary>
    public static IReadOnlyList<DkimKey> ListWithPending(string storeRoot) =>
        [.. Enumerate(storeRoot, ActiveExtension), .. Enumerate(storeRoot, PendingExtension)];

    private static List<DkimKey> Enumerate(string storeRoot, string extension)
    {
        ArgumentNullException.ThrowIfNull(storeRoot);
        string root = Path.Combine(storeRoot, "dkim");
        var keys = new List<DkimKey>();
        if (!Directory.Exists(root))
        {
            return keys;
        }

        foreach (string domainDirectory in Directory.GetDirectories(root).OrderBy(d => d, StringComparer.Ordinal))
        {
            string domain = Path.GetFileName(domainDirectory);
            if (!DomainPattern().IsMatch(domain))
            {
                continue;
            }

            foreach (string file in Files(domainDirectory, extension))
            {
                keys.Add(new DkimKey(domain, SelectorOf(file, extension), file));
            }
        }

        return keys;
    }

    /// <summary>Fichiers de clé d'un répertoire de domaine portant exactement cette extension et un sélecteur valide.</summary>
    private static List<string> Files(string directory, string extension) =>
        Directory.GetFiles(directory)
            .Where(f => f.EndsWith(extension, StringComparison.Ordinal) && SelectorPattern().IsMatch(SelectorOf(f, extension)))
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();

    private static string SelectorOf(string file, string extension)
    {
        string name = Path.GetFileName(file);
        return name[..^extension.Length];
    }

    private static string NormalizeDomain(string domain)
    {
        domain = (domain ?? string.Empty).Trim().TrimEnd('.').ToLowerInvariant();
        return DomainPattern().IsMatch(domain) ? domain : throw new ArgumentException("Domaine invalide : " + domain, nameof(domain));
    }

    private static string DnsTxtValue(RSA rsa) => "v=DKIM1; k=rsa; p=" + Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());
}

/// <summary>
/// Clés DKIM rechargées à chaud (génération, rotation, retrait), hors du chemin des messages : la passerelle
/// n'a pas à redémarrer, donc aucune fenêtre sans signature (R-22).
/// </summary>
public sealed class DkimProvider : IDisposable
{
    private readonly string storeRoot;
    private readonly int lineLengthLimit;
    private readonly Action<Milter.GatewayEvent> log;
    private readonly object gate = new();
    private string? fingerprint;
    private volatile DkimSigningService? current;
    private Timer? timer;

    /// <param name="lineLengthLimit"><c>smtp_line_length_limit</c> du Postfix de la passerelle (voir <see cref="DkimSigningService"/>).</param>
    public DkimProvider(string storeRoot, Action<Milter.GatewayEvent> log, int lineLengthLimit = DkimSigningService.PostfixLineLengthLimit)
    {
        this.lineLengthLimit = lineLengthLimit;
        this.storeRoot = storeRoot ?? throw new ArgumentNullException(nameof(storeRoot));
        this.log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public DkimSigningService? Current => current;

    /// <returns>Vrai si l'ensemble des clés actives a changé et a été rechargé.</returns>
    public bool Reload()
    {
        lock (gate)
        {
            IReadOnlyList<DkimKey> keys = DkimKeyStore.LoadAll(storeRoot);
            var print = new StringBuilder();
            foreach (DkimKey key in keys)
            {
                var info = new FileInfo(key.PrivateKeyPath);
                print.Append(key.PrivateKeyPath).Append(':').Append(info.Length).Append(':').Append(info.LastWriteTimeUtc.Ticks).Append('|');
            }

            string next = print.ToString();
            if (next == fingerprint)
            {
                return false;
            }

            DkimSigningService? service = keys.Count == 0 ? null : new DkimSigningService(keys, null, lineLengthLimit);
            foreach ((string domain, string reason) in service?.UnusableKeys ?? new Dictionary<string, string>())
            {
                log(new Milter.GatewayEvent("critical", "dkim", "Unusable", 0, null, null, domain + " : " + reason + " — messages de ce domaine transmis sans modification"));
            }

            // L'instance précédente n'est pas libérée : un message peut être en cours de signature avec elle.
            // Ses clés seront libérées par le ramasse-miettes (changement rare : génération ou rotation).
            current = service;
            fingerprint = next;
            log(new Milter.GatewayEvent("info", "dkim", "Loaded", 0, null, null,
                service is null ? "aucune clé DKIM" : "domaines signés : " + string.Join(", ", keys.Where(k => service.Domains.Contains(k.Domain)).Select(k => k.Domain + " (" + k.Selector + ")"))));
            return true;
        }
    }

    public void StartWatching(TimeSpan interval)
    {
        timer = new Timer(_ =>
        {
            try
            {
                Reload();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                log(new Milter.GatewayEvent("critical", "dkim", "Error", 0, null, null, ex.GetType().Name + " : " + ex.Message));
            }
        }, null, interval, interval);
    }

    public void Dispose()
    {
        timer?.Dispose();
        current?.Dispose();
    }
}

/// <summary>
/// Signature DKIM (RFC 6376) du message <b>tel qu'il sortira de la passerelle</b> (après ajout de la signature
/// de mail) : rsa-sha256, canonicalisation relaxed/relaxed. Indispensable en remise directe (Google Workspace,
/// ADR-012) : toute modification du corps invalide la signature DKIM posée en amont par la plateforme.
/// <para>
/// Implémentation directe de la RFC sur le RSA natif de .NET : environ 15 fois plus rapide que la signature
/// de MimeKit, qui passe par BouncyCastle (0,65 ms contre 9,8 ms par message, mesure du 17/11/2026).
/// Contrôlée par deux vérificateurs indépendants : MimeKit (tests unitaires) et dkimpy (test de bout en bout).
/// </para>
/// </summary>
public sealed class DkimSigningService : IDisposable
{
    /// <summary>
    /// En-têtes signés lorsqu'ils sont présents (chaque occurrence), jamais Received ni nos en-têtes techniques.
    /// List-Unsubscribe(-Post) : exigé couvert par DKIM pour le désabonnement en un clic (RFC 8058).
    /// </summary>
    private static readonly string[] SignedHeaders =
    [
        "From", "Sender", "Reply-To", "Subject", "Date", "To", "Cc", "Message-ID", "In-Reply-To", "References",
        "MIME-Version", "Content-Type", "Content-Transfer-Encoding", "List-Unsubscribe", "List-Unsubscribe-Post",
    ];

    private readonly Dictionary<string, Signer> signers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> unusable = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider clock;
    private readonly int lineLengthLimit;

    /// <param name="keys">Clés disponibles ; une clé illisible rend son domaine « non signable » (voir <see cref="Sign"/>).</param>
    /// <param name="clock">Horloge de la balise t= (tests).</param>
    /// <param name="lineLengthLimit">
    /// Valeur de <c>smtp_line_length_limit</c> du Postfix de la passerelle (998 par défaut, 0 = aucune limite) : Postfix coupe
    /// en sortie, après le milter, les lignes plus longues en insérant CRLF + espace. La signature est calculée sur le
    /// message tel qu'il sera réellement émis.
    /// </param>
    public DkimSigningService(IEnumerable<DkimKey> keys, TimeProvider? clock = null, int lineLengthLimit = PostfixLineLengthLimit)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentOutOfRangeException.ThrowIfNegative(lineLengthLimit);
        this.clock = clock ?? TimeProvider.System;
        this.lineLengthLimit = lineLengthLimit;
        foreach (DkimKey key in keys)
        {
            if (signers.ContainsKey(key.Domain) || unusable.ContainsKey(key.Domain))
            {
                continue; // un seul sélecteur actif par domaine et par instance
            }

            RSA rsa = RSA.Create();
            try
            {
                rsa.ImportFromPem(File.ReadAllText(key.PrivateKeyPath)); // PKCS#8 ou PKCS#1 (clé reprise d'un autre outil)
                if (rsa.KeySize < 2048)
                {
                    throw new CryptographicException("clé de " + rsa.KeySize.ToString(CultureInfo.InvariantCulture) + " bits : 2048 bits minimum");
                }

                signers[key.Domain] = new Signer(key, rsa);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or CryptographicException)
            {
                rsa.Dispose();
                unusable[key.Domain] = key.Selector + " : " + ex.Message;
            }
        }
    }

    /// <summary>Valeur par défaut de <c>smtp_line_length_limit</c> (manuel postconf(5) de Postfix 3.8).</summary>
    public const int PostfixLineLengthLimit = 998;

    public IReadOnlyCollection<string> Domains => signers.Keys;

    /// <summary>Domaines dont la clé est inutilisable, avec la raison (journalisés au démarrage).</summary>
    public IReadOnlyDictionary<string, string> UnusableKeys => unusable;

    /// <summary>
    /// Valeur de l'en-tête DKIM-Signature pour le message final, ou <c>null</c> si le domaine de l'expéditeur
    /// (ou un domaine parent) n'a pas de clé. Lève <see cref="InvalidOperationException"/> si le domaine attend
    /// une signature qui ne peut pas être produite : l'appelant renonce alors à modifier le message.
    /// La valeur est repliée par « \n\t » (convention milter : le MTA ajoute les CR).
    /// </summary>
    public string? Sign(IReadOnlyList<HeaderField> headers, byte[] body)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(body);
        string? domain = SenderDomain(headers);
        if (domain is null)
        {
            return null;
        }

        Signer? signer = null;
        for (string? candidate = domain; candidate is not null; candidate = Parent(candidate))
        {
            if (unusable.TryGetValue(candidate, out string? reason))
            {
                throw new InvalidOperationException("clé DKIM inutilisable pour " + candidate + " (" + reason + ")");
            }

            if (signers.TryGetValue(candidate, out signer))
            {
                break;
            }
        }

        if (signer is null)
        {
            return null;
        }

        // h= : chaque occurrence présente, de bas en haut (RFC 6376 §5.4.2), puis From sur-signé (§8.15) :
        // un From ajouté après coup invaliderait la signature. Un en-tête dont une ligne serait coupée par Postfix
        // n'est pas signé (toutes ses occurrences : le vérificateur les prend dans l'ordre) ; From, lui, est obligatoire.
        var names = new List<string>();
        var selected = new List<HeaderField>();
        foreach (string name in SignedHeaders)
        {
            var instances = new List<HeaderField>();
            for (int i = headers.Count - 1; i >= 0; i--)
            {
                if (headers[i].Name.TrimEnd(' ', '\t').Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    instances.Add(headers[i]);
                }
            }

            if (instances.Exists(TooLongForPostfix))
            {
                if (name == "From")
                {
                    throw new InvalidOperationException("en-tête From trop long : Postfix le couperait après signature");
                }

                continue;
            }

            foreach (HeaderField instance in instances)
            {
                names.Add(name.ToLowerInvariant());
                selected.Add(instance);
            }
        }

        names.Add("from");
        string bodyHash = Convert.ToBase64String(RelaxedBodyHash(AsEmitted(body, lineLengthLimit)));
        // Lignes de 78 caractères au plus (RFC 5322) : h= replié avant un « : », comme le font les grands opérateurs.
        var unsignedBuilder = new StringBuilder("v=1; a=rsa-sha256; c=relaxed/relaxed;\n\td=").Append(signer.Key.Domain)
            .Append("; s=").Append(signer.Key.Selector)
            .Append("; t=").Append(clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)).Append(";\n\th=");
        int column = 3;
        for (int i = 0; i < names.Count; i++)
        {
            string piece = (i == 0 ? string.Empty : ":") + names[i];
            if (i > 0 && column + piece.Length > 76)
            {
                unsignedBuilder.Append("\n\t");
                column = 1;
            }

            unsignedBuilder.Append(piece);
            column += piece.Length;
        }

        string unsigned = unsignedBuilder.Append(";\n\tbh=").Append(bodyHash).Append(";\n\tb=").ToString();

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (HeaderField header in selected)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(RelaxedHeader(header.Name, header.Value) + "\r\n"));
        }

        hash.AppendData(Encoding.UTF8.GetBytes(RelaxedHeader("DKIM-Signature", unsigned))); // sans CRLF final (§3.7)
        byte[] digest = hash.GetHashAndReset();
        byte[] signature;
        lock (signer.Gate)
        {
            signature = signer.Rsa.SignHash(digest, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }

        string b = Convert.ToBase64String(signature);
        var folded = new StringBuilder(unsigned, unsigned.Length + b.Length + (b.Length / 64 * 2));
        for (int i = 0; i < b.Length; i += 64)
        {
            folded.Append(i == 0 ? string.Empty : "\n\t").Append(b, i, Math.Min(64, b.Length - i));
        }

        return folded.ToString();
    }

    public void Dispose()
    {
        foreach (Signer signer in signers.Values)
        {
            signer.Rsa.Dispose();
        }

        signers.Clear();
    }

    /// <summary>
    /// Corps tel que Postfix l'émettra : toute ligne de plus de <paramref name="limit"/> octets est coupée en insérant
    /// CRLF + espace (postconf(5), <c>smtp_line_length_limit</c>) — d'abord <paramref name="limit"/> octets, puis des
    /// suites « espace + limit − 1 octets ». Vérifié par signature puis vérification après passage dans Postfix 3.8.6
    /// (tools/gateway_e2e.py, lignes de 997 à 5 000 octets). Renvoie le tableau d'origine s'il n'y a rien à couper.
    /// </summary>
    internal static byte[] AsEmitted(byte[] body, int limit)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (limit <= 0 || !HasLongLine(body, limit))
        {
            return body;
        }

        using var output = new MemoryStream(body.Length + (body.Length / limit * 3) + 3);
        int start = 0;
        while (start < body.Length)
        {
            int newline = Array.IndexOf(body, (byte)'\n', start);
            int end = newline < 0 ? body.Length : newline;           // fin de ligne logique (avant LF)
            int contentEnd = end > start && body[end - 1] == (byte)'\r' ? end - 1 : end;
            int length = contentEnd - start;
            int first = Math.Min(length, limit);
            output.Write(body, start, first);
            for (int offset = first; offset < length; offset += limit - 1)
            {
                output.Write("\r\n "u8);
                output.Write(body, start + offset, Math.Min(limit - 1, length - offset));
            }

            output.Write(body, contentEnd, (newline < 0 ? body.Length : newline + 1) - contentEnd); // terminaison d'origine
            start = newline < 0 ? body.Length : newline + 1;
        }

        return output.ToArray();
    }

    private static bool HasLongLine(byte[] body, int limit)
    {
        int lineStart = 0;
        for (int i = 0; i <= body.Length; i++)
        {
            if (i == body.Length || body[i] == (byte)'\n')
            {
                int end = i > lineStart && body[i - 1] == (byte)'\r' ? i - 1 : i;
                if (end - lineStart > limit)
                {
                    return true;
                }

                lineStart = i + 1;
            }
        }

        return false;
    }

    /// <summary>Vrai si une ligne physique « Nom: valeur » de l'en-tête dépasserait la limite de Postfix (marge prudente).</summary>
    private bool TooLongForPostfix(HeaderField header)
    {
        if (lineLengthLimit <= 0)
        {
            return false;
        }

        string[] lines = (header.Name + ": " + header.Value).Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n');
        foreach (string line in lines)
        {
            if (Encoding.UTF8.GetByteCount(line) > lineLengthLimit - 8)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Canonicalisation « relaxed » d'un en-tête (RFC 6376 §3.4.2), sans CRLF final.</summary>
    internal static string RelaxedHeader(string name, string value)
    {
        var builder = new StringBuilder(name.Length + value.Length + 1);
        builder.Append(name.TrimEnd(' ', '\t').ToLowerInvariant()).Append(':');
        bool space = false;
        bool started = false;
        foreach (char c in value)
        {
            if (c is '\r' or '\n')
            {
                continue; // dépliage : les sauts de ligne d'une valeur d'en-tête ne sont que des replis
            }

            if (c is ' ' or '\t')
            {
                space = started;
                continue;
            }

            if (space)
            {
                builder.Append(' ');
                space = false;
            }

            builder.Append(c);
            started = true;
        }

        return builder.ToString();
    }

    /// <summary>
    /// Empreinte SHA-256 du corps canonicalisé « relaxed » (RFC 6376 §3.4.4), calculée au fil de l'eau :
    /// espaces de fin de ligne retirés, suites d'espaces réduites à une, lignes vides finales ignorées,
    /// CRLF ajouté à une dernière ligne non terminée. Un LF isolé compte comme fin de ligne (le MTA émet CRLF).
    /// </summary>
    internal static byte[] RelaxedBodyHash(ReadOnlySpan<byte> body)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var output = new HashWriter(hash);
        int emptyLines = 0;
        bool space = false;
        bool content = false;
        bool carriageReturn = false;
        foreach (byte value in body)
        {
            if (value == (byte)'\n')
            {
                carriageReturn = false;
                space = false;
                if (content)
                {
                    output.NewLine();
                    content = false;
                }
                else
                {
                    emptyLines++;
                }

                continue;
            }

            if (carriageReturn)
            {
                carriageReturn = false;
                Data((byte)'\r'); // CR isolé : caractère ordinaire
            }

            if (value == (byte)'\r')
            {
                carriageReturn = true;
            }
            else if (value is (byte)' ' or (byte)'\t')
            {
                space = true;
            }
            else
            {
                Data(value);
            }
        }

        if (carriageReturn)
        {
            Data((byte)'\r');
        }

        if (content)
        {
            output.NewLine();
        }

        return output.Finish();

        void Data(byte value)
        {
            for (; emptyLines > 0; emptyLines--)
            {
                output.NewLine();
            }

            if (space)
            {
                output.Put((byte)' ');
                space = false;
            }

            output.Put(value);
            content = true;
        }
    }

    /// <summary>Domaine de l'unique en-tête From (une seule boîte attendue), en minuscules.</summary>
    private static string? SenderDomain(IReadOnlyList<HeaderField> headers)
    {
        HeaderField? from = null;
        foreach (HeaderField header in headers)
        {
            if (header.Name.TrimEnd(' ', '\t').Equals("From", StringComparison.OrdinalIgnoreCase))
            {
                if (from is not null)
                {
                    return null; // plusieurs From : message non conforme, jamais signé
                }

                from = header;
            }
        }

        if (from is null || !InternetAddressList.TryParse(from.Value, out InternetAddressList? addresses))
        {
            return null;
        }

        string? domain = addresses.Mailboxes.FirstOrDefault()?.Domain;
        return string.IsNullOrWhiteSpace(domain) ? null : domain.Trim().TrimEnd('.').ToLowerInvariant();
    }

    /// <summary>Domaine parent (alignement DMARC relâché) ; jamais au-delà de deux étiquettes.</summary>
    private static string? Parent(string domain)
    {
        int dot = domain.IndexOf('.', StringComparison.Ordinal);
        string parent = dot < 0 ? string.Empty : domain[(dot + 1)..];
        return parent.Contains('.', StringComparison.Ordinal) ? parent : null;
    }

    private sealed class Signer(DkimKey key, RSA rsa)
    {
        public DkimKey Key { get; } = key;

        public RSA Rsa { get; } = rsa;

        public object Gate { get; } = new();
    }

    /// <summary>Tampon d'écriture vers l'empreinte (évite un appel par octet).</summary>
    private sealed class HashWriter(IncrementalHash hash)
    {
        private readonly byte[] buffer = new byte[16 * 1024];
        private int used;

        public void Put(byte value)
        {
            if (used == buffer.Length)
            {
                hash.AppendData(buffer, 0, used);
                used = 0;
            }

            buffer[used++] = value;
        }

        public void NewLine()
        {
            Put((byte)'\r');
            Put((byte)'\n');
        }

        public byte[] Finish()
        {
            hash.AppendData(buffer, 0, used);
            return hash.GetHashAndReset();
        }
    }
}
