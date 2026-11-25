using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using SigMgr.Signature.Core.Assets;
using SigMgr.Signature.Core.Fingerprinting;

namespace SigMgr.Gateway;

/// <summary>Ce que la passerelle doit faire pour une adresse d'expédition.</summary>
public enum GatewayAction
{
    ApplyTemplate,
    NoSignature,
}

public enum GatewayLock
{
    /// <summary>La passerelle impose la signature.</summary>
    Enforced,

    /// <summary>Signature seulement remplie dans les logiciels : la passerelle n'intervient pas.</summary>
    FillOnly,
}

/// <summary>Variante de signature prête à insérer, avec ses formes canoniques précalculées.</summary>
public sealed class GatewayVariant
{
    internal GatewayVariant(string id, string html, string text, string htmlFingerprint, bool appendOnly = false)
    {
        Id = id;
        AppendOnly = appendOnly;
        Html = html;
        Text = text;
        HtmlFingerprint = htmlFingerprint;
        MarkerSearchResult marker = SignatureMarkers.Find(html);
        string inner = marker.Status == MarkerSearchStatus.Found ? marker.InnerHtml! : html;
        CanonicalHtmlText = SignatureFingerprint.CanonicalizeHtml(inner).Text;
        PlainSignature = StripSeparator(text);
        CanonicalPlainText = SignatureFingerprint.CanonicalizeText(PlainSignature);
    }

    public string Id { get; }

    /// <summary>
    /// Complément (bannière, logo…) ajouté sous la signature que la personne a écrite elle-même : il est seulement
    /// ajouté s'il manque, jamais à la place de la signature personnelle.
    /// </summary>
    public bool AppendOnly { get; }

    /// <summary>HTML avec marqueurs de bloc (ADR-004).</summary>
    public string Html { get; }

    /// <summary>Texte brut, séparateur « -- » compris.</summary>
    public string Text { get; }

    public string HtmlFingerprint { get; }

    internal string CanonicalHtmlText { get; }

    internal string PlainSignature { get; }

    internal string CanonicalPlainText { get; }

    private static string StripSeparator(string text)
    {
        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        return normalized.StartsWith("-- \n", StringComparison.Ordinal) ? normalized[4..] : normalized;
    }
}

public sealed record GatewayAssignment(GatewayAction Action, GatewayLock Lock, string? VariantId);

/// <summary>Affectation programmée (règle temporaire) : de <see cref="From"/> inclus à <see cref="Until"/> exclu (null = sans fin).</summary>
public sealed record GatewayPeriod(DateTimeOffset From, DateTimeOffset? Until, GatewayAssignment Assignment)
{
    /// <summary>
    /// Jours de la semaine (ISO : 1 = lundi … 7 = dimanche) où la période s'applique, à l'heure locale de son début ;
    /// <c>null</c> : tous les jours.
    /// </summary>
    public IReadOnlyList<int>? Days { get; init; }

    /// <summary>Vrai si la période s'applique à cet instant (dates, puis jour de la semaine).</summary>
    public bool Covers(DateTimeOffset at) =>
        From <= at && (Until is null || at < Until)
        && (Days is null || Days.Contains(IsoDay(at.ToOffset(From.Offset).DayOfWeek)));

    private static int IsoDay(DayOfWeek day) => day == DayOfWeek.Sunday ? 7 : (int)day;
}

/// <summary>
/// Politique locale de la passerelle, construite depuis un paquet de publication <b>déjà vérifié</b>
/// (signature, intégrité, version : ADR-006). Immuable : un rechargement crée une nouvelle instance.
/// </summary>
public sealed class GatewayPolicy
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Dictionary<string, GatewayAssignment> assignments;
    private readonly Dictionary<string, List<GatewayPeriod>> periods;
    private readonly Dictionary<string, GatewayAssignment> internalAssignments;
    private readonly Dictionary<string, List<GatewayPeriod>> internalPeriods;
    private readonly Dictionary<string, GatewayVariant> variants;
    private readonly HashSet<string> internalDomains;

    private GatewayPolicy(
        long version,
        Dictionary<string, GatewayAssignment> assignments,
        Dictionary<string, List<GatewayPeriod>> periods,
        Dictionary<string, GatewayAssignment> internalAssignments,
        Dictionary<string, List<GatewayPeriod>> internalPeriods,
        Dictionary<string, GatewayVariant> variants,
        HashSet<string> internalDomains)
    {
        Version = version;
        this.assignments = assignments;
        this.periods = periods;
        this.internalAssignments = internalAssignments;
        this.internalPeriods = internalPeriods;
        this.variants = variants;
        this.internalDomains = internalDomains;
    }

    public long Version { get; }

    /// <summary>Domaines de l'organisation publiés avec le paquet (messages internes) ; vide dans les paquets antérieurs.</summary>
    public IReadOnlyCollection<string> InternalDomains => internalDomains;

    public int AddressCount => assignments.Count;

    /// <summary>Charge la politique depuis le répertoire d'un paquet vérifié.</summary>
    /// <param name="assetBaseUrl">Adresse où sont hébergées les images du paquet (voir <see cref="ResolveAssets"/>).</param>
    public static GatewayPolicy Load(string packageDirectory, string? assetBaseUrl = null)
    {
        ArgumentNullException.ThrowIfNull(packageDirectory);
        return FromFiles(
            File.ReadAllBytes(Path.Combine(packageDirectory, "data", "assignments.json")),
            File.ReadAllBytes(Path.Combine(packageDirectory, "data", "variants.json")),
            assetBaseUrl);
    }

    /// <summary>
    /// Images envoyées depuis le PC (<c>asset:</c>) : avec une adresse d'hébergement (ex.
    /// <c>https://www.exemple.fr/signatures/</c>, où l'on copie le dossier <c>assets</c> du paquet), chaque image
    /// pointe vers cette adresse ; sans adresse, l'image est retirée (jamais de lien cassé dans les messages).
    /// </summary>
    public static string ResolveAssets(string html, string? assetBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(html);
        if (assetBaseUrl == KeepAssetReferences)
        {
            return html;
        }

        if (string.IsNullOrEmpty(assetBaseUrl))
        {
            return SignatureAssets.RemoveImages(html);
        }

        string prefix = assetBaseUrl.EndsWith('/') ? assetBaseUrl : assetBaseUrl + "/";
        return SignatureAssets.Rewrite(html, name => prefix + name);
    }

    /// <summary>
    /// Valeur spéciale pour <c>assetBaseUrl</c> : les références <c>asset:</c> sont gardées telles quelles (agent Outlook, qui
    /// joint lui-même les images au message).
    /// </summary>
    public const string KeepAssetReferences = "asset:";

    /// <summary>Adresse d'hébergement des images acceptée : https (ou chemin local commençant par « / » pour la console).</summary>
    public static bool IsValidAssetBaseUrl(string? value) =>
        value is not null
        && ((Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment))
            || (value.StartsWith('/') && !value.StartsWith("//", StringComparison.Ordinal)))
        && !value.Any(c => c is '"' or '\'' or '<' or '>' or ' ' || char.IsControl(c));

    /// <summary>
    /// Charge la politique depuis le contenu des fichiers du paquet (<c>data/assignments.json</c>, <c>data/variants.json</c>).
    /// Sert aussi à la simulation dans la console : exactement les octets que lirait la passerelle.
    /// </summary>
    public static GatewayPolicy FromFiles(byte[] assignmentsJson, byte[] variantsJson, string? assetBaseUrl = null)
    {
        if (assetBaseUrl is not null && assetBaseUrl != KeepAssetReferences && !IsValidAssetBaseUrl(assetBaseUrl))
        {
            throw new ArgumentException("Adresse d'hébergement des images invalide (https://… attendu) : " + assetBaseUrl, nameof(assetBaseUrl));
        }

        ArgumentNullException.ThrowIfNull(assignmentsJson);
        ArgumentNullException.ThrowIfNull(variantsJson);
        AssignmentsFile assignmentsFile = JsonSerializer.Deserialize<AssignmentsFile>(assignmentsJson, Json)
            ?? throw new InvalidDataException("assignments.json vide");
        VariantsFile variantsFile = JsonSerializer.Deserialize<VariantsFile>(variantsJson, Json)
            ?? throw new InvalidDataException("variants.json vide");

        return Create(
            assignmentsFile.Version,
            assignmentsFile.Assignments,
            variantsFile.Variants.Select(v => v with { Html = ResolveAssets(v.Html, assetBaseUrl) }),
            assignmentsFile.InternalDomains);
    }

    internal static GatewayPolicy Create(long version, IEnumerable<AssignmentDto> assignmentDtos, IEnumerable<VariantDto> variantDtos, IEnumerable<string>? internalDomainList = null)
    {
        var variants = new Dictionary<string, GatewayVariant>(StringComparer.Ordinal);
        foreach (VariantDto v in variantDtos)
        {
            variants[v.Id] = new GatewayVariant(v.Id, v.Html, v.Text, v.HtmlFingerprint, string.Equals(v.Placement, "appendToPersonal", StringComparison.Ordinal));
        }

        var assignments = new Dictionary<string, GatewayAssignment>(StringComparer.OrdinalIgnoreCase);
        var periods = new Dictionary<string, List<GatewayPeriod>>(StringComparer.OrdinalIgnoreCase);
        var internalAssignments = new Dictionary<string, GatewayAssignment>(StringComparer.OrdinalIgnoreCase);
        var internalPeriods = new Dictionary<string, List<GatewayPeriod>>(StringComparer.OrdinalIgnoreCase);
        static List<GatewayPeriod> Periods(List<PeriodDto> list) =>
            [.. list.Select(p => new GatewayPeriod(p.From, p.Until, new GatewayAssignment(p.Action, p.Lock, p.VariantId)) { Days = p.Days })];
        foreach (AssignmentDto a in assignmentDtos)
        {
            IEnumerable<string?> referenced = (a.Periods ?? []).Select(p => p.VariantId).Append(a.VariantId)
                .Concat(a.Internal is null ? [] : (a.Internal.Periods ?? []).Select(p => p.VariantId).Append(a.Internal.VariantId));
            foreach (string? id in referenced)
            {
                if (id is not null && !variants.ContainsKey(id))
                {
                    throw new InvalidDataException("Variante inconnue référencée : " + id);
                }
            }

            string address = a.Address.Trim();
            assignments[address] = new GatewayAssignment(a.Action, a.Lock, a.VariantId);
            if (a.Periods is { Count: > 0 })
            {
                periods[address] = Periods(a.Periods);
            }

            // Messages internes (tous les destinataires dans l'organisation) : affectation propre, avec son calendrier.
            if (a.Internal is { } inside)
            {
                internalAssignments[address] = new GatewayAssignment(inside.Action, inside.Lock, inside.VariantId);
                internalPeriods[address] = inside.Periods is { Count: > 0 } ? Periods(inside.Periods) : [];
            }
        }

        var domains = new HashSet<string>((internalDomainList ?? []).Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d.Trim().TrimStart('@').ToLowerInvariant()), StringComparer.Ordinal);
        return new GatewayPolicy(version, assignments, periods, internalAssignments, internalPeriods, variants, domains);
    }

    /// <summary>
    /// Vrai si l'adresse est dans un domaine de l'organisation publié avec le paquet (même domaine ou sous-domaine,
    /// sans tenir compte des majuscules).
    /// </summary>
    public bool IsInternalAddress(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        string value = address.Trim().Trim('<', '>');
        int at = value.LastIndexOf('@');
        if (at <= 0 || at == value.Length - 1 || internalDomains.Count == 0)
        {
            return false;
        }

        // Le domaine lui-même, puis chaque domaine parent (service.exemple.fr → exemple.fr → fr).
        string candidate = value[(at + 1)..].TrimEnd('.').ToLowerInvariant();
        while (candidate.Length > 0)
        {
            if (internalDomains.Contains(candidate))
            {
                return true;
            }

            int dot = candidate.IndexOf('.', StringComparison.Ordinal);
            candidate = dot < 0 ? string.Empty : candidate[(dot + 1)..];
        }

        return false;
    }

    /// <summary>Vrai si le message est interne : au moins un destinataire, et tous dans les domaines de l'organisation.</summary>
    public bool IsInternalMessage(IReadOnlyCollection<string> recipients)
    {
        ArgumentNullException.ThrowIfNull(recipients);
        return internalDomains.Count > 0 && recipients.Count > 0 && recipients.All(IsInternalAddress);
    }

    /// <summary>Vrai si l'adresse a une affectation propre aux messages internes.</summary>
    public bool HasInternal(string address) => internalAssignments.ContainsKey((address ?? string.Empty).Trim());

    /// <summary>Affectation en vigueur maintenant.</summary>
    public GatewayAssignment? Find(string address) => Find(address, DateTimeOffset.UtcNow);

    /// <summary>
    /// Affectation en vigueur à l'instant donné : période programmée en cours (dates et, s'il y en a, jours de la semaine),
    /// sinon affectation de base.
    /// </summary>
    public GatewayAssignment? Find(string address, DateTimeOffset at) => Find(address, at, internalMessage: false);

    /// <summary>
    /// Affectation en vigueur à l'instant donné, pour un message interne (tous les destinataires dans l'organisation)
    /// ou non : l'affectation des messages internes de l'adresse si elle en a une, sinon celle de base ; chacune avec
    /// sa période programmée en cours.
    /// </summary>
    public GatewayAssignment? Find(string address, DateTimeOffset at, bool internalMessage)
    {
        ArgumentNullException.ThrowIfNull(address);
        string key = address.Trim();
        bool inside = internalMessage && internalAssignments.ContainsKey(key);
        if ((inside ? internalPeriods : periods).TryGetValue(key, out List<GatewayPeriod>? scheduled))
        {
            GatewayPeriod? current = scheduled.FirstOrDefault(p => p.Covers(at));
            if (current is not null)
            {
                return current.Assignment;
            }
        }

        return (inside ? internalAssignments : assignments).TryGetValue(key, out GatewayAssignment? assignment) ? assignment : null;
    }

    public GatewayVariant Variant(string id) => variants[id];

    internal sealed record AssignmentsFile(long Version, List<AssignmentDto> Assignments)
    {
        /// <summary>Domaines de l'organisation (messages internes) ; absent dans les paquets antérieurs.</summary>
        public List<string>? InternalDomains { get; init; }
    }

    internal sealed record VariantsFile(long Version, List<VariantDto> Variants);

    internal sealed record AssignmentDto(string Address, GatewayAction Action, GatewayLock Lock, string? VariantId, List<PeriodDto>? Periods)
    {
        /// <summary>Affectation des messages internes ; absente : comme les autres messages.</summary>
        public InternalDto? Internal { get; init; }
    }

    internal sealed record InternalDto(GatewayAction Action, GatewayLock Lock, string? VariantId, List<PeriodDto>? Periods);

    internal sealed record PeriodDto(DateTimeOffset From, DateTimeOffset? Until, GatewayAction Action, GatewayLock Lock, string? VariantId)
    {
        /// <summary>Jours de la semaine ISO (1 = lundi … 7 = dimanche) ; absent : tous les jours.</summary>
        public List<int>? Days { get; init; }
    }

    internal sealed record VariantDto(string Id, string Html, string Text, string HtmlFingerprint)
    {
        /// <summary>« appendToPersonal » : complément ajouté sous la signature personnelle.</summary>
        public string? Placement { get; init; }
    }
}
