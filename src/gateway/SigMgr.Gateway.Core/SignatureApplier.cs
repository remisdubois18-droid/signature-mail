using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using MimeKit;
using MimeKit.IO;
using SigMgr.Signature.Core.Fingerprinting;

namespace SigMgr.Gateway;

public sealed record HeaderField(string Name, string Value);

/// <summary>
/// Modification d'en-tête à appliquer par le MTA. Index 0 = ajout (en fin d'en-têtes, ou en tête si
/// <paramref name="Prepend"/>) ; sinon n-ième occurrence (valeur nulle = suppression).
/// </summary>
public sealed record HeaderChange(string Name, int Index, string? Value, bool Prepend = false);

public sealed class MessageEnvelope
{
    public string? MailFrom { get; set; }

    public List<string> Recipients { get; } = [];
}

/// <summary>Résultat du traitement d'un message. Aucune donnée de contenu n'est conservée.</summary>
public enum ApplyOutcome
{
    AlreadyValid,
    Inserted,
    Replaced,
    SkippedAlreadyProcessed,
    SkippedNoSender,
    SkippedNoAssignment,
    SkippedNoSignatureRule,
    SkippedFillOnly,
    SkippedAllRecipientsInternal,
    SkippedProtected,
    SkippedReport,
    SkippedCalendar,
    SkippedAutoSubmitted,
    SkippedTooLarge,
    SkippedUnsupported,
    SkippedIntegrityCheck,

    /// <summary>Le domaine attend une signature DKIM impossible à produire : message laissé intact.</summary>
    SkippedDkimFailure,

    /// <summary>Jeton de soumission absent ou invalide : message refusé (550 5.7.1), jamais signé.</summary>
    RejectedUnauthorized,

    /// <summary>Signature tapée à la main (après « Cordialement »…) remplacée par la signature officielle.</summary>
    ReplacedHandwritten,

    /// <summary>Autre signature choisie dans Outlook (menu « Signature ») remplacée par la signature officielle.</summary>
    ReplacedOutlookSignature,
}

public sealed class ApplyResult
{
    internal ApplyResult(ApplyOutcome outcome, string detail, byte[]? newBody, IReadOnlyList<HeaderChange> headerChanges, string? variantId)
    {
        Outcome = outcome;
        Detail = detail;
        NewBody = newBody;
        HeaderChanges = headerChanges;
        VariantId = variantId;
    }

    public ApplyOutcome Outcome { get; }

    public string Detail { get; }

    /// <summary>Nouveau corps complet (CRLF), ou <c>null</c> si le corps ne change pas.</summary>
    public byte[]? NewBody { get; }

    public IReadOnlyList<HeaderChange> HeaderChanges { get; }

    public string? VariantId { get; }

    public bool BodyChanged => NewBody is not null;

    /// <summary>
    /// Séparation de l'envoi (destinataires internes et extérieurs mélangés, signatures différentes) : ce résultat est
    /// celui des destinataires internes ; la copie des destinataires extérieurs est à réinjecter d'abord. <c>null</c> :
    /// pas de séparation.
    /// </summary>
    public SplitDelivery? Split { get; init; }
}

/// <summary>
/// Envoi séparé en deux : la copie des destinataires extérieurs (signature vers l'extérieur, en-têtes « À » et « Cc »
/// inchangés), réinjectée par SMTP, puis le message d'origine, réservé aux destinataires internes (signature interne).
/// </summary>
public sealed class SplitDelivery
{
    /// <summary>Expéditeur d'enveloppe d'origine, entre chevrons (« &lt;&gt; » pour l'expéditeur vide).</summary>
    public required string MailFrom { get; init; }

    /// <summary>Destinataires d'enveloppe extérieurs, tels que reçus du MTA : retirés du message d'origine si la copie est acceptée.</summary>
    public required IReadOnlyList<string> ExternalRecipients { get; init; }

    /// <summary>Destinataires d'enveloppe internes : ils gardent le message d'origine, avec la signature interne.</summary>
    public required IReadOnlyList<string> InternalRecipients { get; init; }

    /// <summary>Copie complète des destinataires extérieurs (en-têtes et corps, CRLF), avec l'en-tête anti-boucle.</summary>
    public required byte[] ExternalMessage { get; init; }

    /// <summary>Si la copie ne peut pas être réinjectée : signature vers l'extérieur pour tous (comportement sûr).</summary>
    public required ApplyResult Fallback { get; init; }
}

public sealed class SignatureApplierOptions
{
    public long MaxMessageBytes { get; set; } = 25L * 1024 * 1024;

    /// <summary>Domaines internes : si tous les destinataires y appartiennent, la signature n'est pas imposée (H-006). Vide = toujours imposer.</summary>
    public IReadOnlySet<string> InternalDomains { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Horloge des signatures temporaires (tests, simulation à une date donnée).</summary>
    public TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>Jeton de soumission exigé (T-33) ; <c>null</c> = relais autorisé sur la seule base de Postfix (IP, certificat).</summary>
    public SubmissionToken? SubmissionToken { get; set; }

    /// <summary>
    /// Remplacer une signature personnelle : tapée à la main quand c'est clairement une signature, ou choisie dans le menu
    /// « Signature » d'Outlook classique (voir <see cref="HandwrittenSignature"/>). Sinon, la signature officielle est ajoutée en dessous.
    /// </summary>
    public bool ReplaceHandwritten { get; set; } = true;

    /// <summary>
    /// Séparer l'envoi quand des destinataires internes et extérieurs reçoivent des signatures différentes
    /// (<see cref="SignatureApplier.ApplyForDelivery"/>) ; exige un point de réinjection SMTP sans milter.
    /// </summary>
    public bool SplitMixedRecipients { get; set; }

    /// <summary>
    /// Valeur de l'en-tête anti-boucle <see cref="SignatureApplier.SplitHeader"/> (identifiant d'installation) : un
    /// message qui le porte déjà n'est jamais séparé de nouveau.
    /// </summary>
    public string SplitGuard { get; set; } = "1";
}

/// <summary>
/// Application de la signature attendue à un message (ADR-004, ADR-011). Ne modifie que les parties
/// texte/HTML de la nouvelle rédaction ; vérifie après coup que toutes les autres parties sont restées
/// identiques octet pour octet, sinon renonce à toute modification.
/// </summary>
public sealed class SignatureApplier
{
    private static readonly string[] ProtectedTypes = ["multipart/signed", "multipart/encrypted", "application/pkcs7-mime", "application/x-pkcs7-mime"];
    private readonly GatewayPolicy policy;
    private readonly ProcessedStamp stamp;
    private readonly SignatureApplierOptions options;
    private readonly DkimSigningService? dkim;

    public SignatureApplier(GatewayPolicy policy, ProcessedStamp stamp, SignatureApplierOptions? options = null, DkimSigningService? dkim = null)
    {
        this.dkim = dkim;
        this.policy = policy ?? throw new ArgumentNullException(nameof(policy));
        this.stamp = stamp ?? throw new ArgumentNullException(nameof(stamp));
        this.options = options ?? new SignatureApplierOptions();
    }

    public long PolicyVersion => policy.Version;

    /// <summary>En-tête anti-boucle posé sur la copie réinjectée d'un envoi séparé.</summary>
    public const string SplitHeader = "X-SigMgr-Split";

    // Résultats qui laissent le message intact ou le signent normalement : les seuls où une séparation a un sens. Les
    // messages signés ou chiffrés, rapports, invitations, messages trop gros… ne sont jamais séparés.
    private static readonly HashSet<ApplyOutcome> Splittable =
    [
        ApplyOutcome.AlreadyValid, ApplyOutcome.Inserted, ApplyOutcome.Replaced, ApplyOutcome.ReplacedHandwritten,
        ApplyOutcome.ReplacedOutlookSignature, ApplyOutcome.SkippedNoSignatureRule, ApplyOutcome.SkippedFillOnly,
        ApplyOutcome.SkippedAllRecipientsInternal,
    ];

    /// <summary>
    /// Traitement à la remise : comme <see cref="Apply"/>, mais quand les destinataires d'enveloppe mélangent internes
    /// et extérieurs et que l'expéditeur a une signature différente pour les messages internes, le résultat porte une
    /// séparation (<see cref="ApplyResult.Split"/>) : signature interne pour le message d'origine (destinataires
    /// internes), copie signée vers l'extérieur pour les autres.
    /// </summary>
    public ApplyResult ApplyForDelivery(IReadOnlyList<HeaderField> headers, byte[] body, MessageEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(envelope);
        return (options.SplitMixedRecipients ? TrySplit(headers, body, envelope) : null) ?? Apply(headers, body, envelope);
    }

    /// <summary>Destinataires d'enveloppe internes (domaines publiés avec le paquet, sous-domaines compris) et extérieurs.</summary>
    public (IReadOnlyList<string> Internal, IReadOnlyList<string> External) Partition(IEnumerable<string> recipients)
    {
        ArgumentNullException.ThrowIfNull(recipients);
        var inside = new List<string>();
        var outside = new List<string>();
        foreach (string recipient in recipients)
        {
            (policy.IsInternalAddress(recipient) ? inside : outside).Add(recipient);
        }

        return (inside, outside);
    }

    private ApplyResult? TrySplit(IReadOnlyList<HeaderField> headers, byte[] body, MessageEnvelope envelope)
    {
        if (policy.InternalDomains.Count == 0 || envelope.Recipients.Count < 2
            || headers.Any(h => h.Name.Equals(SplitHeader, StringComparison.OrdinalIgnoreCase) && string.Equals(h.Value.Trim(), options.SplitGuard, StringComparison.Ordinal)))
        {
            return null;
        }

        (IReadOnlyList<string> inside, IReadOnlyList<string> outside) = Partition(envelope.Recipients);
        if (inside.Count == 0 || outside.Count == 0)
        {
            return null;
        }

        ApplyResult external = Apply(headers, body, Envelope(envelope.MailFrom, outside));
        ApplyResult internalResult = Apply(headers, body, Envelope(envelope.MailFrom, inside));
        if (!Splittable.Contains(external.Outcome) || !Splittable.Contains(internalResult.Outcome)
            || string.Equals(external.VariantId, internalResult.VariantId, StringComparison.Ordinal))
        {
            return null;
        }

        // Copie extérieure : en-têtes d'origine (« À », « Cc », Message-ID inchangés), signature vers l'extérieur, plus
        // l'en-tête anti-boucle (ajouté après DKIM, hors des en-têtes signés).
        var copyChanges = new List<HeaderChange>(external.HeaderChanges) { new(SplitHeader, 0, options.SplitGuard) };
        byte[] copy = RawMessage(headers, copyChanges, external.NewBody ?? body);
        string sender = (envelope.MailFrom ?? string.Empty).Trim().Trim('<', '>');
        return new ApplyResult(internalResult.Outcome, internalResult.Detail, internalResult.NewBody, internalResult.HeaderChanges, internalResult.VariantId)
        {
            Split = new SplitDelivery
            {
                MailFrom = "<" + sender + ">",
                ExternalRecipients = outside,
                InternalRecipients = inside,
                ExternalMessage = copy,
                Fallback = external,
            },
        };
    }

    private static MessageEnvelope Envelope(string? mailFrom, IEnumerable<string> recipients)
    {
        var envelope = new MessageEnvelope { MailFrom = mailFrom };
        envelope.Recipients.AddRange(recipients);
        return envelope;
    }

    public ApplyResult Apply(IReadOnlyList<HeaderField> headers, byte[] body, MessageEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(envelope);

        string messageId = (Header(headers, "Message-ID") ?? string.Empty).Trim();
        // Le jeton de soumission ne doit jamais sortir de la passerelle (son contrôle a lieu avant, IMessageProcessor.IsAuthorized).
        List<HeaderChange> changes = options.SubmissionToken is null ? [] : SubmissionToken.Removals(headers);
        int stampIndex = 0;
        bool validStamp = false;
        var forged = new List<int>();
        foreach (HeaderField header in headers)
        {
            if (!header.Name.Equals(ProcessedStamp.HeaderName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            stampIndex++;
            if (stamp.IsValid(messageId, header.Value.Trim()))
            {
                validStamp = true;
            }
            else
            {
                forged.Add(stampIndex);
            }
        }

        if (validStamp)
        {
            return new ApplyResult(ApplyOutcome.SkippedAlreadyProcessed, "déjà traité par la passerelle", null, changes, null);
        }

        // Tout en-tête de traitement non authentifié est retiré (du dernier au premier : les index restent valides).
        foreach (int index in forged.OrderByDescending(i => i))
        {
            changes.Add(new HeaderChange(ProcessedStamp.HeaderName, index, null));
        }

        int baseline = changes.Count;
        ApplyResult result = ApplyCore(headers, body, envelope, changes);
        var withStamp = new List<HeaderChange>(result.HeaderChanges)
        {
            new(ProcessedStamp.HeaderName, 0, stamp.Create(messageId, policy.Version, result.Outcome.ToString())),
        };
        string detail = result.Detail;
        if (dkim is not null && result.Outcome != ApplyOutcome.SkippedTooLarge)
        {
            // DKIM en dernier, sur le message final (en-têtes modifiés + corps éventuellement remplacé).
            // Inséré en tête : avant toute signature DKIM existante (RFC 6376 §5.6).
            try
            {
                string? signature = dkim.Sign(FinalHeaders(headers, withStamp), result.NewBody ?? body);
                if (signature is not null)
                {
                    withStamp.Add(new HeaderChange("DKIM-Signature", 0, signature, Prepend: true));
                }
                else if (result.NewBody is not null)
                {
                    // Aucune clé pour le domaine expéditeur (ni un domaine parent) : même règle qu'une signature en échec.
                    return Unchanged("aucune clé DKIM pour le domaine expéditeur");
                }
            }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException or CryptographicException or IOException)
            {
                return Unchanged(ex.Message);
            }
        }

        return new ApplyResult(result.Outcome, detail, result.NewBody, withStamp, result.VariantId);

        // Délivrabilité d'abord : un corps modifié sans DKIM valide échouerait à DMARC, alors qu'intact
        // il garde la signature DKIM éventuelle de la plateforme amont. On renonce donc à le modifier.
        ApplyResult Unchanged(string reason)
        {
            var unchanged = changes.Take(baseline).ToList();
            unchanged.Add(new HeaderChange(ProcessedStamp.HeaderName, 0, stamp.Create(messageId, policy.Version, nameof(ApplyOutcome.SkippedDkimFailure))));
            return new ApplyResult(ApplyOutcome.SkippedDkimFailure, "signature DKIM impossible (" + reason + ") : message laissé intact", null, unchanged, null);
        }
    }

    private ApplyResult ApplyCore(IReadOnlyList<HeaderField> headers, byte[] body, MessageEnvelope envelope, List<HeaderChange> changes)
    {
        ApplyResult Skip(ApplyOutcome outcome, string detail) => new(outcome, detail, null, changes, null);

        if (body.LongLength > options.MaxMessageBytes)
        {
            return Skip(ApplyOutcome.SkippedTooLarge, "message trop volumineux");
        }

        string? autoSubmitted = Header(headers, "Auto-Submitted");
        if (autoSubmitted is not null && !autoSubmitted.Trim().StartsWith("no", StringComparison.OrdinalIgnoreCase))
        {
            return Skip(ApplyOutcome.SkippedAutoSubmitted, "message automatique");
        }

        MimeMessage message;
        try
        {
            message = Parse(headers, body);
        }
        catch (FormatException ex)
        {
            return Skip(ApplyOutcome.SkippedUnsupported, "MIME illisible : " + ex.Message);
        }

        string topType = message.Body?.ContentType.MimeType ?? "text/plain";
        if (ProtectedTypes.Contains(topType, StringComparer.OrdinalIgnoreCase))
        {
            return Skip(ApplyOutcome.SkippedProtected, "message signé ou chiffré : jamais modifié");
        }

        if (topType.Equals("multipart/report", StringComparison.OrdinalIgnoreCase))
        {
            return Skip(ApplyOutcome.SkippedReport, "rapport de remise");
        }

        List<MimeEntity> leaves = Leaves(message.Body).ToList();
        if (leaves.Any(l => l.ContentType.IsMimeType("text", "calendar") || l.ContentType.IsMimeType("application", "ics")))
        {
            return Skip(ApplyOutcome.SkippedCalendar, "invitation de calendrier (non modifiée en V1)");
        }

        if (leaves.Any(l => l.ContentType.IsMimeType("application", "ms-tnef")))
        {
            return Skip(ApplyOutcome.SkippedUnsupported, "contenu TNEF");
        }

        string? sender = message.From.Mailboxes.FirstOrDefault()?.Address?.Trim();
        if (string.IsNullOrEmpty(sender))
        {
            return Skip(ApplyOutcome.SkippedNoSender, "expéditeur absent");
        }

        // Message interne (tous les destinataires dans les domaines publiés avec le paquet) : la signature prévue pour les
        // messages internes, si l'expéditeur en a une ; sinon (un destinataire extérieur ou inconnu) celle de base.
        bool internalSignature = policy.IsInternalMessage(envelope.Recipients) && policy.HasInternal(sender);
        GatewayAssignment? assignment = policy.Find(sender, options.Clock.GetUtcNow(), internalSignature);
        if (assignment is null)
        {
            return Skip(ApplyOutcome.SkippedNoAssignment, "expéditeur non géré");
        }

        if (assignment.Action == GatewayAction.NoSignature || assignment.VariantId is null)
        {
            return Skip(ApplyOutcome.SkippedNoSignatureRule, "règle « aucune signature »");
        }

        if (assignment.Lock == GatewayLock.FillOnly)
        {
            return Skip(ApplyOutcome.SkippedFillOnly, "signature seulement remplie, non imposée");
        }

        // Domaines internes réglés sur la passerelle (H-006) : signature non imposée entre collègues, sauf si l'organisation
        // a prévu une signature pour les messages internes (elle est alors appliquée).
        if (!internalSignature && options.InternalDomains.Count > 0 && envelope.Recipients.Count > 0 && envelope.Recipients.All(IsInternal))
        {
            return Skip(ApplyOutcome.SkippedAllRecipientsInternal, "destinataires tous internes");
        }

        GatewayVariant variant = policy.Variant(assignment.VariantId);
        TextPart? html = leaves.OfType<TextPart>().FirstOrDefault(p => !p.IsAttachment && p.IsHtml);
        TextPart? plain = leaves.OfType<TextPart>().FirstOrDefault(p => !p.IsAttachment && p.IsPlain);
        if (html is null && plain is null)
        {
            return Skip(ApplyOutcome.SkippedUnsupported, "aucune partie texte modifiable");
        }

        // Clé : index de la feuille dans l'ordre de parcours de l'arbre d'origine.
        var modified = new Dictionary<int, string>();
        Decision htmlDecision = Decision.Valid;
        if (html is not null)
        {
            (htmlDecision, string? newHtml) = DecideHtml(html.Text, variant, options.ReplaceHandwritten && !variant.AppendOnly);
            if (newHtml is not null)
            {
                modified[leaves.IndexOf(html)] = newHtml;
            }
        }

        Decision textDecision = Decision.Valid;
        if (plain is not null)
        {
            (textDecision, string? newText) = DecideText(plain.Text, variant, options.ReplaceHandwritten && !variant.AppendOnly);
            if (newText is not null)
            {
                modified[leaves.IndexOf(plain)] = newText;
            }
        }

        if (modified.Count == 0)
        {
            return new ApplyResult(ApplyOutcome.AlreadyValid, "signature conforme", null, changes, variant.Id);
        }

        string? originalContentType = Header(headers, "Content-Type");
        string? originalEncoding = Header(headers, "Content-Transfer-Encoding");
        foreach ((int index, string text) in modified)
        {
            SetText((TextPart)leaves[index], text);
        }

        byte[] newBody = SerializeBody(message.Body!);
        if (message.Body is not Multipart)
        {
            AddTopLevelChange(changes, headers, "Content-Type", originalContentType, message.Body!.Headers[HeaderId.ContentType]);
            AddTopLevelChange(changes, headers, "Content-Transfer-Encoding", originalEncoding, message.Body!.Headers[HeaderId.ContentTransferEncoding]);
        }

        if (!IntegrityPreserved(headers, body, changes, newBody, modified))
        {
            changes.RemoveAll(c => c.Name is "Content-Type" or "Content-Transfer-Encoding");
            return Skip(ApplyOutcome.SkippedIntegrityCheck, "contrôle d'intégrité en échec : message laissé intact");
        }

        ApplyOutcome outcome = htmlDecision == Decision.Replace || textDecision == Decision.Replace ? ApplyOutcome.Replaced
            : htmlDecision == Decision.ReplaceOutlookSignature ? ApplyOutcome.ReplacedOutlookSignature
            : htmlDecision == Decision.ReplaceHandwritten || textDecision == Decision.ReplaceHandwritten ? ApplyOutcome.ReplacedHandwritten
            : ApplyOutcome.Inserted;
        string detail = outcome switch
        {
            ApplyOutcome.ReplacedHandwritten => "signature manuelle remplacée",
            ApplyOutcome.ReplacedOutlookSignature => "autre signature d'Outlook remplacée",
            _ => "signature appliquée",
        };
        return new ApplyResult(outcome, detail, newBody, changes, variant.Id);
    }

    /// <summary>
    /// Contrôle d'un message au moment où l'utilisateur clique sur « Envoyer » dans Outlook (agent, mode strict) : même
    /// logique que la passerelle, mais la signature déjà présente est reconnue avec tolérance — l'éditeur d'Outlook la
    /// remet en forme et perd ses marqueurs : il suffit d'y retrouver 70 % des lignes de la signature officielle. Ainsi la
    /// signature n'est jamais ajoutée deux fois ; elle est remise si elle a été effacée ou remplacée par une autre.
    /// </summary>
    /// <returns>Le résultat et le nouveau corps (<c>null</c> si rien ne change).</returns>
    public static (ApplyOutcome Outcome, string? Body) CheckOutgoing(string body, bool html, GatewayVariant variant, bool replacePersonal)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(variant);
        string zone;
        if (html)
        {
            int boundary = QuoteBoundary.FindInHtml(body);
            zone = SignatureFingerprint.CanonicalizeHtml(body[..(boundary >= 0 ? boundary : QuoteBoundary.EndOfHtmlContent(body))]).Text;
        }
        else
        {
            string normalized = body.Replace("\r\n", "\n", StringComparison.Ordinal);
            int boundary = QuoteBoundary.FindInText(normalized);
            zone = SignatureFingerprint.CanonicalizeText(boundary >= 0 ? normalized[..boundary] : normalized);
        }

        List<string> lines = [.. variant.PlainSignature.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')
            .Select(SignatureFingerprint.CanonicalizeText).Where(l => l.Length >= 3)];
        int found = lines.Count(l => zone.Contains(l, StringComparison.Ordinal));
        if (lines.Count > 0 && found * 10 >= lines.Count * 7)
        {
            return (ApplyOutcome.AlreadyValid, null);
        }

        // Complément : jamais à la place de la signature personnelle, seulement ajouté s'il manque.
        bool replace = replacePersonal && !variant.AppendOnly;
        (Decision decision, string? newBody) = html ? DecideHtml(body, variant, replace) : DecideText(body, variant, replace);
        ApplyOutcome outcome = decision switch
        {
            Decision.Valid => ApplyOutcome.AlreadyValid,
            Decision.Replace => ApplyOutcome.Replaced,
            Decision.ReplaceHandwritten => ApplyOutcome.ReplacedHandwritten,
            Decision.ReplaceOutlookSignature => ApplyOutcome.ReplacedOutlookSignature,
            _ => ApplyOutcome.Inserted,
        };
        return (outcome, newBody is null ? null : html ? newBody : newBody.Replace("\n", "\r\n", StringComparison.Ordinal));
    }

    private enum Decision
    {
        Valid,
        Insert,
        Replace,
        ReplaceHandwritten,
        ReplaceOutlookSignature,
    }

    private static (Decision Decision, string? NewText) DecideHtml(string html, GatewayVariant variant, bool replaceHandwritten)
    {
        int boundary = QuoteBoundary.FindInHtml(html);
        int zoneEnd = boundary >= 0 ? boundary : QuoteBoundary.EndOfHtmlContent(html);
        string zone = html[..zoneEnd];

        MarkerSearchResult marker = SignatureMarkers.Find(zone);
        if (marker.Status == MarkerSearchStatus.Found)
        {
            if (SignatureFingerprint.FromHtml(marker.InnerHtml!) == variant.HtmlFingerprint)
            {
                return (Decision.Valid, null);
            }

            // Obsolète, modifiée, d'un autre expéditeur ou marqueur recopié : remplacement en place.
            return (Decision.Replace, html[..marker.BlockStart] + variant.Html + html[marker.BlockEnd..]);
        }

        if (marker.Status == MarkerSearchStatus.NotFound
            && variant.CanonicalHtmlText.Length > 0
            && SignatureFingerprint.CanonicalizeHtml(zone).Text.Contains(variant.CanonicalHtmlText, StringComparison.Ordinal))
        {
            // Signature présente mais marqueur perdu par l'éditeur : rien à faire (anti-doublon).
            return (Decision.Valid, null);
        }

        if (replaceHandwritten && marker.Status == MarkerSearchStatus.NotFound)
        {
            List<HandwrittenSignature.Line> lines = HandwrittenSignature.HtmlLines(zone);
            if (HandwrittenSignature.FindOutlookSignature(html, zone, lines) is (int start, int textEnd, int end))
            {
                return (Decision.ReplaceOutlookSignature, HandwrittenSignature.ReplaceBalanced(html, start, end, variant.Html, textEnd));
            }

            if (HandwrittenSignature.Find([.. lines.Select(l => l.Text)], variant.PlainSignature) is (int first, int last))
            {
                return (Decision.ReplaceHandwritten, HandwrittenSignature.ReplaceBalanced(html, lines[first].Start, lines[last].End, variant.Html));
            }
        }

        return (Decision.Insert, html[..zoneEnd] + "<br>" + variant.Html + html[zoneEnd..]);
    }

    private static (Decision Decision, string? NewText) DecideText(string text, GatewayVariant variant, bool replaceHandwritten)
    {
        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        int boundary = QuoteBoundary.FindInText(normalized);
        int zoneEnd = boundary >= 0 ? boundary : normalized.Length;
        string zone = normalized[..zoneEnd];
        if (variant.CanonicalPlainText.Length == 0
            || SignatureFingerprint.CanonicalizeText(zone).Contains(variant.CanonicalPlainText, StringComparison.Ordinal))
        {
            return (Decision.Valid, null);
        }

        string signature = variant.Text.Replace("\r\n", "\n", StringComparison.Ordinal);
        string before = zone.TrimEnd('\n', ' ');
        string after = normalized[zoneEnd..];
        if (replaceHandwritten)
        {
            string[] raw = before.Split('\n');
            List<int> visible = [.. Enumerable.Range(0, raw.Length).Where(i => raw[i].Trim().Length > 0)];
            if (HandwrittenSignature.Find([.. visible.Select(i => raw[i].Trim())], variant.PlainSignature) is (int first, _))
            {
                string kept = string.Join('\n', raw[..visible[first]]).TrimEnd('\n', ' ');
                return (Decision.ReplaceHandwritten, kept + "\n\n" + signature + "\n" + (after.Length > 0 ? "\n" + after : string.Empty));
            }
        }

        string result = before + "\n\n" + signature + "\n" + (after.Length > 0 ? "\n" + after : string.Empty);
        return (Decision.Insert, result);
    }

    private bool IsInternal(string recipient)
    {
        string address = recipient.Trim().Trim('<', '>');
        int at = address.LastIndexOf('@');
        return at > 0 && options.InternalDomains.Contains(address[(at + 1)..]);
    }

    private static void SetText(TextPart part, string text)
    {
        string crlf = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);
        Encoding encoding = part.ContentType.CharsetEncoding ?? Encoding.UTF8;
        if (!CanRoundTrip(encoding, crlf))
        {
            encoding = Encoding.UTF8;
        }

        ContentEncoding current = part.ContentTransferEncoding;
        part.SetText(encoding, crlf);
        bool nonAscii = crlf.Any(c => c > 127);
        bool longLines = crlf.Split("\r\n").Any(line => encoding.GetByteCount(line) > 900);
        bool unencoded = current is ContentEncoding.Unspecified or ContentEncoding.SevenBit or ContentEncoding.EightBit or ContentEncoding.Binary;
        if (unencoded && (longLines || (nonAscii && current != ContentEncoding.EightBit && current != ContentEncoding.Binary)))
        {
            part.ContentTransferEncoding = ContentEncoding.QuotedPrintable;
        }
        else
        {
            part.ContentTransferEncoding = current;
        }
    }

    private static bool CanRoundTrip(Encoding encoding, string text)
    {
        try
        {
            Encoding strict = Encoding.GetEncoding(encoding.CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            return strict.GetString(strict.GetBytes(text)) == text;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static MimeMessage Parse(IReadOnlyList<HeaderField> headers, byte[] body)
    {
        using var stream = new MemoryStream(RawMessage(headers, [], body), writable: false);
        return MimeMessage.Load(stream);
    }

    /// <summary>Message complet tel que le MTA l'émettra après application du résultat (simulation, outils).</summary>
    public static byte[] Rewrite(IReadOnlyList<HeaderField> headers, byte[] body, ApplyResult result)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(result);
        return RawMessage(headers, result.HeaderChanges, result.NewBody ?? body);
    }

    /// <summary>
    /// Découpe un message brut en en-têtes (comme un MTA les transmet au milter : valeur sans l'espace initial,
    /// lignes de continuation rattachées) et corps (CRLF).
    /// </summary>
    public static (List<HeaderField> Headers, byte[] Body) Split(byte[] raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        string text = Encoding.UTF8.GetString(raw).Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);
        int split = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        string head = split < 0 ? text : text[..split];
        var headers = new List<HeaderField>();
        foreach (string line in head.Split("\r\n"))
        {
            if ((line.StartsWith(' ') || line.StartsWith('\t')) && headers.Count > 0)
            {
                headers[^1] = headers[^1] with { Value = headers[^1].Value + "\r\n" + line };
                continue;
            }

            int colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0)
            {
                headers.Add(new HeaderField(line[..colon], line[(colon + 1)..].TrimStart()));
            }
        }

        return (headers, Encoding.UTF8.GetBytes(split < 0 ? string.Empty : text[(split + 4)..]));
    }

    /// <summary>En-têtes tels que le MTA les émettra après application des modifications.</summary>
    private static List<HeaderField> FinalHeaders(IReadOnlyList<HeaderField> headers, IReadOnlyList<HeaderChange> changes)
    {
        var list = headers.Select(h => (h.Name, Value: (string?)h.Value)).ToList();
        foreach (HeaderChange change in changes)
        {
            if (change.Index == 0)
            {
                if (change.Prepend)
                {
                    list.Insert(0, (change.Name, change.Value));
                }
                else
                {
                    list.Add((change.Name, change.Value));
                }

                continue;
            }

            int seen = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Name.Equals(change.Name, StringComparison.OrdinalIgnoreCase) && ++seen == change.Index)
                {
                    list[i] = (list[i].Name, change.Value);
                    break;
                }
            }
        }

        return list.Where(h => h.Value is not null).Select(h => new HeaderField(h.Name, h.Value!)).ToList();
    }

    private static byte[] RawMessage(IReadOnlyList<HeaderField> headers, IReadOnlyList<HeaderChange> changes, byte[] body)
    {
        var builder = new StringBuilder();
        foreach ((string name, string value) in FinalHeaders(headers, changes))
        {
            builder.Append(name).Append(':');
            if (value.Length == 0 || (value[0] != ' ' && value[0] != '\t'))
            {
                builder.Append(' ');
            }

            builder.Append(value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal)).Append("\r\n");
        }

        builder.Append("\r\n");
        byte[] head = Encoding.UTF8.GetBytes(builder.ToString());
        var raw = new byte[head.Length + body.Length];
        Buffer.BlockCopy(head, 0, raw, 0, head.Length);
        Buffer.BlockCopy(body, 0, raw, head.Length, body.Length);
        return raw;
    }

    private static byte[] SerializeBody(MimeEntity body)
    {
        FormatOptions format = FormatOptions.Default.Clone();
        format.NewLineFormat = NewLineFormat.Dos;
        using var stream = new MemoryStream();
        body.WriteTo(format, stream, contentOnly: true);
        return stream.ToArray();
    }

    private static void AddTopLevelChange(List<HeaderChange> changes, IReadOnlyList<HeaderField> headers, string name, string? original, string? updated)
    {
        if (updated is null || string.Equals(Normalize(original), Normalize(updated), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        bool exists = headers.Any(h => h.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        changes.Add(new HeaderChange(name, exists ? 1 : 0, " " + updated.Trim()));

        static string Normalize(string? value) => string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Re-lit le message modifié et vérifie : même arborescence, parties non modifiées identiques octet pour
    /// octet (contenu encodé), parties modifiées décodées conformes au texte voulu.
    /// </summary>
    private static bool IntegrityPreserved(IReadOnlyList<HeaderField> headers, byte[] originalBody, IReadOnlyList<HeaderChange> changes, byte[] newBody, Dictionary<int, string> modified)
    {
        MimeMessage before = Parse(headers, originalBody);
        MimeMessage after;
        using (var stream = new MemoryStream(RawMessage(headers, changes, newBody), writable: false))
        {
            after = MimeMessage.Load(stream);
        }

        List<MimeEntity> beforeLeaves = Leaves(before.Body).ToList();
        List<MimeEntity> afterLeaves = Leaves(after.Body).ToList();
        if (beforeLeaves.Count != afterLeaves.Count)
        {
            return false;
        }

        for (int i = 0; i < beforeLeaves.Count; i++)
        {
            if (!beforeLeaves[i].ContentType.MimeType.Equals(afterLeaves[i].ContentType.MimeType, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            bool ok = modified.TryGetValue(i, out string? expected)
                ? afterLeaves[i] is TextPart text && SameText(text.Text, expected)
                : SameEncodedContent(beforeLeaves[i], afterLeaves[i]);
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameText(string actual, string expected) =>
        actual.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n') == expected.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');

    private static bool SameEncodedContent(MimeEntity before, MimeEntity after)
    {
        if (before is MimePart a && after is MimePart b)
        {
            return Hash(a) == Hash(b);
        }

        if (before is MessagePart ma && after is MessagePart mb)
        {
            return Serialize(ma) == Serialize(mb);
        }

        return false;

        static string Hash(MimePart part)
        {
            Stream? raw = part.Content?.Stream;
            if (raw is null)
            {
                return string.Empty;
            }

            using var copy = new MemoryStream();
            raw.Position = 0;
            raw.CopyTo(copy);
            return Convert.ToHexString(SHA256.HashData(copy.ToArray()));
        }

        static string Serialize(MessagePart part)
        {
            FormatOptions format = FormatOptions.Default.Clone();
            format.NewLineFormat = NewLineFormat.Dos;
            using var stream = new MemoryStream();
            part.Message?.WriteTo(format, stream);
            return Convert.ToHexString(SHA256.HashData(stream.ToArray()));
        }
    }

    /// <summary>Feuilles de l'arbre MIME, sans descendre dans les messages joints (message/rfc822).</summary>
    private static IEnumerable<MimeEntity> Leaves(MimeEntity? root)
    {
        if (root is null)
        {
            yield break;
        }

        if (root is Multipart multipart)
        {
            foreach (MimeEntity child in multipart)
            {
                foreach (MimeEntity leaf in Leaves(child))
                {
                    yield return leaf;
                }
            }

            yield break;
        }

        yield return root;
    }

    private static string? Header(IReadOnlyList<HeaderField> headers, string name) =>
        headers.FirstOrDefault(h => h.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
}
