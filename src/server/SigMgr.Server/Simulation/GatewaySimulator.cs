using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MimeKit;
using SigMgr.Gateway;
using SigMgr.Publishing;
using SigMgr.Rules;
using SigMgr.Server.Workspace;

namespace SigMgr.Server.Simulation;

/// <summary>Demande de simulation : un expéditeur, une situation, un texte.</summary>
/// <param name="Date">Jour d'envoi simulé (« aaaa-mm-jj ») pour voir une signature temporaire ; aujourd'hui par défaut.</param>
public sealed record SimulationRequest(string? From, string? Scenario, string? Format, string? Subject, string? Message, string? Date = null);

/// <summary>Contenu affichable d'un message (avant ou après la passerelle).</summary>
public sealed record SimulatedMessage(string? Html, string? Text, string Raw);

public sealed record SimulationResult(
    string Outcome,
    string Verdict,
    string Explanation,
    string Kind,
    string? RuleName,
    string? TemplateName,
    SimulatedMessage Before,
    SimulatedMessage After,
    IReadOnlyList<string> Changes,
    long PolicyVersion);

/// <summary>
/// « Tester la passerelle » : fait passer un message construit dans la console par le <b>moteur réel</b> de la passerelle
/// (<see cref="SignatureApplier"/>), avec une politique chargée depuis les octets exacts du paquet que produirait la
/// publication (<see cref="PublicationCompiler.PackageFiles"/>). Seuls la signature DKIM et le jeton de soumission,
/// propres au serveur de messagerie, ne sont pas simulés.
/// </summary>
public static partial class GatewaySimulator
{
    public const string Recipient = "client@destinataire.example";
    public const int MaxMessageLength = 20_000;

    /// <summary>Adresse où la console sert les images envoyées depuis le PC.</summary>
    public const string AssetPreviewBase = "/api/assets/";

    [GeneratedRegex(@"^[^@\s<>""(),;:\\\[\]]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}$", RegexOptions.CultureInvariant)]
    private static partial Regex AddressPattern();

    private static readonly Dictionary<ApplyOutcome, (string Verdict, string Explanation, string Kind)> Labels = new()
    {
        [ApplyOutcome.Inserted] = ("Signature ajoutée", "La passerelle a ajouté la signature attribuée à cet expéditeur, sous son texte.", "ok"),
        [ApplyOutcome.Replaced] = ("Signature rétablie", "La signature présente ne correspondait pas à la signature officielle : la passerelle l'a remplacée.", "ok"),
        [ApplyOutcome.ReplacedOutlookSignature] = ("Ancienne signature remplacée", "L'utilisateur avait choisi une autre signature dans Outlook : la passerelle l'a remplacée par la signature officielle (logo compris). Le reste du message n'est pas touché.", "ok"),
        [ApplyOutcome.ReplacedHandwritten] = ("Signature tapée à la main remplacée", "Les lignes tapées sous la formule de politesse (nom, titre, téléphone) ont été remplacées par la signature officielle ; la formule est gardée. En cas de doute, la passerelle ne retire rien et ajoute la signature en dessous.", "ok"),
        [ApplyOutcome.AlreadyValid] = ("Déjà conforme", "La signature officielle était déjà présente et intacte : le message passe tel quel.", "ok"),
        [ApplyOutcome.SkippedNoSignatureRule] = ("Transmis sans signature", "La règle de cet expéditeur est « aucune signature » : la passerelle ne modifie rien.", "neutral"),
        [ApplyOutcome.SkippedNoAssignment] = ("Expéditeur inconnu", "Cette adresse n'est pas dans l'annuaire publié : la passerelle laisse passer le message sans le modifier.", "warning"),
        [ApplyOutcome.SkippedFillOnly] = ("Signature non imposée", "La règle de cet expéditeur remplit la signature dans les logiciels sans l'imposer : la passerelle n'intervient pas.", "neutral"),
        [ApplyOutcome.SkippedProtected] = ("Message protégé, non modifié", "Un message signé ou chiffré numériquement serait invalidé par la moindre modification : la passerelle n'y touche jamais.", "neutral"),
        [ApplyOutcome.SkippedAllRecipientsInternal] = ("Destinataires internes", "Tous les destinataires sont internes : la signature n'est pas imposée.", "neutral"),
        [ApplyOutcome.SkippedAlreadyProcessed] = ("Déjà traité", "Le message est déjà passé par la passerelle.", "neutral"),
        [ApplyOutcome.SkippedNoSender] = ("Expéditeur absent", "Le message n'indique pas d'expéditeur : il passe sans modification.", "warning"),
        [ApplyOutcome.SkippedReport] = ("Rapport de remise", "Les avis de remise ne sont jamais modifiés.", "neutral"),
        [ApplyOutcome.SkippedCalendar] = ("Invitation", "Les invitations de calendrier ne sont pas modifiées dans cette version.", "neutral"),
        [ApplyOutcome.SkippedAutoSubmitted] = ("Réponse automatique", "Les messages automatiques ne sont pas modifiés.", "neutral"),
        [ApplyOutcome.SkippedTooLarge] = ("Message trop volumineux", "Au-delà de 25 Mo, le message passe sans signature.", "warning"),
        [ApplyOutcome.SkippedUnsupported] = ("Format non pris en charge", "Le message n'a pas de partie texte modifiable : il passe sans modification.", "warning"),
        [ApplyOutcome.SkippedIntegrityCheck] = ("Laissé intact par prudence", "Le contrôle d'intégrité a échoué : la passerelle préfère ne rien modifier.", "warning"),
        [ApplyOutcome.SkippedDkimFailure] = ("Laissé intact (DKIM)", "La signature DKIM ne pouvait pas être produite : le message n'est pas modifié.", "warning"),
        [ApplyOutcome.RejectedUnauthorized] = ("Refusé", "Le message ne porte pas le code secret de la messagerie : il est refusé.", "warning"),
    };

    /// <exception cref="ArgumentException">Demande invalide (message lisible pour l'utilisateur).</exception>
    public static SimulationResult Run(PublicationResult draft, IReadOnlyList<DirectoryRecord> directory, IReadOnlyList<SignatureRule> rules,
        IReadOnlyDictionary<string, SigMgr.Rendering.SignatureTemplate> templates, SimulationRequest request)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(request);
        string from = (request.From ?? string.Empty).Trim();
        if (!AddressPattern().IsMatch(from))
        {
            throw new ArgumentException("Adresse d'expéditeur invalide : " + from);
        }

        string scenario = request.Scenario ?? "new";
        if (scenario is not ("new" or "modified" or "handwritten" or "outlook" or "reply" or "protected"))
        {
            throw new ArgumentException("Situation inconnue : " + scenario);
        }

        bool html = !string.Equals(request.Format, "text", StringComparison.OrdinalIgnoreCase);
        string subject = SingleLine(request.Subject, "Essai de la passerelle");
        string text = (request.Message ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        if (text.Length == 0)
        {
            text = "Bonjour,\n\nVoici les informations demandées.\n\nCordialement,";
        }

        if (text.Length > MaxMessageLength)
        {
            throw new ArgumentException("Message trop long pour un essai (20 000 caractères au plus).");
        }

        IReadOnlyDictionary<string, byte[]> files = PublicationCompiler.PackageFiles(draft);
        // Images du PC servies par la console, comme si la passerelle avait une adresse d'hébergement (SIGMGR_ASSET_BASE_URL).
        GatewayPolicy policy = GatewayPolicy.FromFiles(files[PublicationCompiler.AssignmentsFile], files[PublicationCompiler.VariantsFile], AssetPreviewBase);
        DirectoryRecord? person = directory.FirstOrDefault(p => p.Email.Equals(from, StringComparison.OrdinalIgnoreCase)
            || p.Aliases.Any(a => a.Equals(from, StringComparison.OrdinalIgnoreCase)));
        PublishedVariant? variant = draft.VariantFor(from);

        if (scenario == "handwritten" || (scenario == "outlook" && !html))
        {
            text = WithHandwrittenSignature(text, person?.DisplayName ?? from[..from.IndexOf('@', StringComparison.Ordinal)]);
        }

        byte[] raw = BuildMessage(from, person?.DisplayName, subject, text, html, scenario, variant);
        // (« outlook » en HTML : l'ancienne signature est ajoutée par BuildMessage, sous la forme produite par Outlook.)
        (List<HeaderField> headers, byte[] body) = SignatureApplier.Split(raw);
        var envelope = new MessageEnvelope { MailFrom = from };
        envelope.Recipients.Add(Recipient);
        // Horloge au jour simulé (midi) : la passerelle choisit la signature en vigueur ce jour-là.
        DateTimeOffset at = DateOnly.TryParseExact(request.Date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateOnly day)
            ? new DateTimeOffset(day.ToDateTime(new TimeOnly(12, 0)), TimeZoneInfo.Local.GetUtcOffset(day.ToDateTime(new TimeOnly(12, 0))))
            : DateTimeOffset.Now;
        var applier = new SignatureApplier(policy, new ProcessedStamp(RandomNumberGenerator.GetBytes(32)), new SignatureApplierOptions { Clock = new FixedClock(at) });
        ApplyResult result = applier.Apply(headers, body, envelope);
        byte[] after = SignatureApplier.Rewrite(headers, body, result);

        (string verdict, string explanation, string kind) = Labels.TryGetValue(result.Outcome, out var label)
            ? label
            : (result.Outcome.ToString(), result.Detail, "neutral");
        PublishedAssignment? assignment = draft.Assignments.FirstOrDefault(a => a.Address.Equals(from, StringComparison.OrdinalIgnoreCase));
        string? ruleName = assignment is null ? null : rules.FirstOrDefault(r => r.Id == assignment.RuleId)?.Name ?? assignment.RuleId;
        string? templateName = assignment?.TemplateId is { } id && templates.TryGetValue(id, out var template) ? template.Name : null;

        return new SimulationResult(result.Outcome.ToString(), verdict, explanation, kind, ruleName, templateName,
            Display(raw), Display(after), Changes(result), draft.Version);
    }

    private static byte[] BuildMessage(string from, string? displayName, string subject, string text, bool html, string scenario, PublishedVariant? variant)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(displayName ?? string.Empty, from));
        message.To.Add(new MailboxAddress("Client", Recipient));
        message.Subject = subject;
        message.Date = DateTimeOffset.Now;
        message.MessageId = "essai-" + Guid.NewGuid().ToString("N") + "@" + from[(from.IndexOf('@', StringComparison.Ordinal) + 1)..];

        if (scenario == "protected")
        {
            // Message signé numériquement (S/MIME) : structure réelle, signature factice — la passerelle ne doit pas y toucher.
            string signedBody = "--essai-smime\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Transfer-Encoding: 8bit\r\n\r\n" + text.Replace("\n", "\r\n", StringComparison.Ordinal)
                + "\r\n--essai-smime\r\nContent-Type: application/pkcs7-signature; name=smime.p7s\r\nContent-Transfer-Encoding: base64\r\n\r\n"
                + "MIAGCSqGSIb3DQEHAqCAMIACAQExDzANBglghkgBZQMEAgEFADCABgkqhkiG9w0BBwEAAA==\r\n--essai-smime--\r\n";
            string entity = "Content-Type: multipart/signed; protocol=\"application/pkcs7-signature\"; micalg=sha-256; boundary=\"essai-smime\"\r\n\r\n" + signedBody;
            using var entityStream = new MemoryStream(Encoding.UTF8.GetBytes(entity), writable: false);
            message.Body = MimeEntity.Load(entityStream);
            return Serialize(message);
        }

        string bodyContent;
        if (html)
        {
            var builder = new StringBuilder("<html><body>");
            foreach (string paragraph in text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
            {
                builder.Append("<p>").Append(WebUtility.HtmlEncode(paragraph.Trim()).Replace("\n", "<br>", StringComparison.Ordinal)).Append("</p>");
            }

            if (scenario == "modified" && variant is not null)
            {
                builder.Append(TamperHtml(variant.Html));
            }

            if (scenario == "outlook")
            {
                builder.Append(OutlookOldSignature(displayName ?? from));
            }

            if (scenario == "reply")
            {
                builder.Append("<div id=\"divRplyFwdMsg\"><hr><p><b>De :</b> Client &lt;").Append(Recipient).Append("&gt;<br><b>Envoyé :</b> hier<br><b>Objet :</b> ")
                    .Append(WebUtility.HtmlEncode(subject)).Append("</p></div><p>Bonjour, pouvez-vous me confirmer le délai de livraison ? Merci.</p>");
            }

            bodyContent = builder.Append("</body></html>").ToString();
        }
        else
        {
            var builder = new StringBuilder(text);
            if (scenario == "modified" && variant is not null)
            {
                builder.Append("\n\n").Append(variant.Text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd()).Append("\nPoste : Directeur général (modifié à la main)");
            }

            if (scenario == "reply")
            {
                builder.Append("\n\n-----Message d'origine-----\nDe : Client <").Append(Recipient).Append(">\nEnvoyé : hier\nObjet : ").Append(subject)
                    .Append("\n\nBonjour, pouvez-vous me confirmer le délai de livraison ? Merci.");
            }

            bodyContent = builder.ToString();
        }

        message.Body = new TextPart(html ? "html" : "plain")
        {
            Text = bodyContent.Replace("\n", "\r\n", StringComparison.Ordinal),
            ContentTransferEncoding = ContentEncoding.QuotedPrintable,
        };
        return Serialize(message);
    }

    /// <summary>
    /// Signature tapée par l'utilisateur sous sa formule de politesse : prénom et initiale, un autre titre, un autre
    /// numéro (ajoute « Cordialement, » si le texte ne se termine pas déjà par une formule).
    /// </summary>
    private static string WithHandwrittenSignature(string text, string displayName)
    {
        string[] names = displayName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string shortName = names.Length > 1 ? names[0] + " " + char.ToUpperInvariant(names[^1][0]) + "." : displayName;
        string last = text.Split('\n').LastOrDefault(l => l.Trim().Length > 0)?.Trim().TrimEnd(',', '.').ToLowerInvariant() ?? string.Empty;
        bool closing = last is "cordialement" or "bien cordialement" or "bien à vous" or "sincères salutations" or "amicalement";
        return text.TrimEnd() + (closing ? string.Empty : "\n\nCordialement,") + "\n" + shortName + "\nDirecteur général\n06 99 99 99 99";
    }

    /// <summary>
    /// Ancienne signature choisie dans le menu « Signature » d'Outlook classique : l'éditeur d'Outlook pose le signet
    /// « _MailAutoSig » au début de la signature insérée (forme reproduite ici, à confirmer sur des messages réels).
    /// </summary>
    private static string OutlookOldSignature(string displayName)
    {
        string[] names = displayName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string shortName = names.Length > 1 ? names[0] + " " + char.ToUpperInvariant(names[^1][0]) + "." : displayName;
        return "<p class=MsoNormal><a name=\"_MailAutoSig\"><b><span style='color:#7030A0'>" + WebUtility.HtmlEncode(shortName) + "</span></b></a></p>"
            + "<p class=MsoNormal style='color:#7030A0'>Ancienne signature — Directeur général</p>"
            + "<p class=MsoNormal style='color:#7030A0'>Tél. 06 99 99 99 99 · www.ancien-site.example</p>";
    }

    /// <summary>Simule une retouche de l'utilisateur : une ligne ajoutée à l'intérieur du bloc de signature.</summary>
    private static string TamperHtml(string signatureHtml)
    {
        const string endMarker = "<a name=\"sm1-e\"></a>";
        const string edit = "<p style=\"color:#b00020;margin:4px 0\">Poste : Directeur général (modifié à la main)</p>";
        int end = signatureHtml.LastIndexOf(endMarker, StringComparison.Ordinal);
        return end < 0 ? signatureHtml + edit : signatureHtml[..end] + edit + signatureHtml[end..];
    }

    private static byte[] Serialize(MimeMessage message)
    {
        FormatOptions format = FormatOptions.Default.Clone();
        format.NewLineFormat = NewLineFormat.Dos;
        using var stream = new MemoryStream();
        message.WriteTo(format, stream);
        return stream.ToArray();
    }

    private static SimulatedMessage Display(byte[] raw)
    {
        using var stream = new MemoryStream(raw, writable: false);
        MimeMessage message = MimeMessage.Load(stream);
        return new SimulatedMessage(message.HtmlBody, message.TextBody ?? (message.Body as TextPart)?.Text, Encoding.UTF8.GetString(raw));
    }

    private static List<string> Changes(ApplyResult result)
    {
        var changes = new List<string>();
        if (result.NewBody is not null)
        {
            changes.Add("Contenu du message modifié (signature insérée ou remplacée) ; pièces jointes inchangées.");
        }

        foreach (HeaderChange change in result.HeaderChanges)
        {
            changes.Add(change.Name == ProcessedStamp.HeaderName && change.Index == 0
                ? "En-tête technique « " + change.Name + " » ajouté (évite qu'un message soit traité deux fois)."
                : change.Value is null
                    ? "En-tête « " + change.Name + " » retiré."
                    : "En-tête « " + change.Name + " » " + (change.Index == 0 ? "ajouté." : "modifié."));
        }

        if (changes.Count == 0)
        {
            changes.Add("Aucune modification.");
        }

        return changes;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }

    private static string SingleLine(string? value, string fallback)
    {
        string line = (value ?? string.Empty).Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Trim();
        return line.Length == 0 ? fallback : line.Length > 200 ? line[..200] : line;
    }
}
