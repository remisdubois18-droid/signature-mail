using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SigMgr.Gateway.Milter;

/// <summary>Traitement d'un message par la passerelle (abstraction testable de la politique courante).</summary>
public interface IMessageProcessor
{
    /// <summary>
    /// Autorisation de relais (jeton de soumission, T-33), contrôlée avant tout traitement, y compris pour un
    /// message trop volumineux. Un refus n'est pas un échec : c'est le seul cas où la passerelle rejette un message.
    /// </summary>
    bool IsAuthorized(IReadOnlyList<HeaderField> headers) => true;

    ApplyResult Process(IReadOnlyList<HeaderField> headers, byte[] body, MessageEnvelope envelope);

    /// <summary>Tampon à apposer quand le traitement a échoué (évite les boucles de routage, ADR-012).</summary>
    HeaderChange? FailureStamp(IReadOnlyList<HeaderField> headers);
}

public sealed class MilterOptions
{
    /// <summary>Budget de traitement d'un message ; au-delà, le message passe inchangé (fail-open).</summary>
    public TimeSpan ProcessingBudget { get; set; } = TimeSpan.FromSeconds(2);

    public long MaxMessageBytes { get; set; } = 25L * 1024 * 1024;

    /// <summary>
    /// Réinjection de la copie extérieure d'un envoi séparé (écoute SMTP locale sans milter) ; <c>null</c> : jamais de
    /// séparation, signature vers l'extérieur pour tous.
    /// </summary>
    public IReinjector? Reinjector { get; set; }
}

/// <summary>Événement de journal technique : aucune adresse ni aucun contenu de message (RGPD, H-015).</summary>
public sealed record GatewayEvent(string Level, string Event, string? Outcome, double DurationMs, long? PolicyVersion, string? QueueId, string? Detail);

/// <summary>
/// Session milter côté filtre. Règle absolue : toute erreur, tout dépassement de budget ou toute situation
/// inattendue se termine par « continuer sans modification » ; une erreur de protocole ferme la connexion,
/// et Postfix applique alors <c>milter_default_action = accept</c>.
/// </summary>
internal sealed class MilterSession : IDisposable
{
    private readonly Stream stream;
    private readonly IMessageProcessor processor;
    private readonly MilterOptions options;
    private readonly Action<GatewayEvent> log;
    private readonly List<HeaderField> headers = [];
    private readonly MemoryStream body = new();
    private MessageEnvelope envelope = new();
    private bool tooLarge;
    private uint actions;
    private uint protocol;
    private string? queueId;

    public MilterSession(Stream stream, IMessageProcessor processor, MilterOptions options, Action<GatewayEvent> log)
    {
        this.stream = stream;
        this.processor = processor;
        this.options = options;
        this.log = log;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                (byte Command, byte[] Data)? packet = await MilterProtocol.ReadAsync(stream, cancellationToken).ConfigureAwait(false);
                if (packet is null || !await HandleAsync(packet.Value.Command, packet.Value.Data, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ObjectDisposedException or OperationCanceledException)
        {
            log(new GatewayEvent("warning", "session", null, 0, null, queueId, ex.GetType().Name + " : " + ex.Message));
        }
    }

    public void Dispose() => body.Dispose();

    /// <returns>Faux pour terminer la session.</returns>
    private async Task<bool> HandleAsync(byte command, byte[] data, CancellationToken cancellationToken)
    {
        switch (command)
        {
            case MilterProtocol.OptionNegotiation:
                await NegotiateAsync(data, cancellationToken).ConfigureAwait(false);
                return true;
            case MilterProtocol.Macro:
                CaptureMacros(data);
                return true; // pas de réponse attendue
            case MilterProtocol.Connect:
            case MilterProtocol.Helo:
            case MilterProtocol.Data:
            case MilterProtocol.Unknown:
            case MilterProtocol.EndOfHeaders:
                await ContinueAsync(cancellationToken).ConfigureAwait(false);
                return true;
            case MilterProtocol.Mail:
                ResetMessage();
                envelope.MailFrom = FirstArgument(data);
                await ContinueAsync(cancellationToken).ConfigureAwait(false);
                return true;
            case MilterProtocol.Recipient:
                string? recipient = FirstArgument(data);
                if (recipient is not null)
                {
                    envelope.Recipients.Add(recipient);
                }

                await ContinueAsync(cancellationToken).ConfigureAwait(false);
                return true;
            case MilterProtocol.Header:
                string[] parts = MilterProtocol.SplitNul(data);
                if (parts.Length >= 1 && parts[0].Length > 0)
                {
                    headers.Add(new HeaderField(parts[0], parts.Length > 1 ? parts[1] : string.Empty));
                }

                await ContinueAsync(cancellationToken).ConfigureAwait(false);
                return true;
            case MilterProtocol.Body:
                AppendBody(data);
                await ContinueAsync(cancellationToken).ConfigureAwait(false);
                return true;
            case MilterProtocol.EndOfBody:
                AppendBody(data);
                await EndOfMessageAsync(cancellationToken).ConfigureAwait(false);
                ResetMessage();
                return true;
            case MilterProtocol.Abort:
                ResetMessage();
                return true; // pas de réponse attendue
            case MilterProtocol.QuitNewConnection:
                ResetMessage();
                return true;
            case MilterProtocol.Quit:
                return false;
            default:
                throw new InvalidDataException("Commande milter inconnue : " + command);
        }
    }

    private async Task NegotiateAsync(byte[] data, CancellationToken cancellationToken)
    {
        if (data.Length < 12)
        {
            throw new InvalidDataException("Négociation milter incomplète.");
        }

        int mtaVersion = BinaryPrimitives.ReadInt32BigEndian(data);
        uint mtaActions = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4));
        uint mtaProtocol = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(8));
        // Retrait de destinataires : demandé seulement si l'envoi séparé est possible (réinjection configurée).
        uint wanted = MilterProtocol.ActionAddHeaders | MilterProtocol.ActionChangeBody | MilterProtocol.ActionChangeHeaders
            | (options.Reinjector is null ? 0 : MilterProtocol.ActionDeleteRecipients);
        actions = wanted & mtaActions;
        protocol = (MilterProtocol.SkipConnect | MilterProtocol.SkipHelo | MilterProtocol.SkipUnknown | MilterProtocol.SkipData) & mtaProtocol;

        byte[] reply = new byte[12];
        BinaryPrimitives.WriteInt32BigEndian(reply, Math.Min(MilterProtocol.Version, mtaVersion));
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(4), actions);
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(8), protocol);
        await MilterProtocol.WriteAsync(stream, MilterProtocol.OptionNegotiation, reply, cancellationToken).ConfigureAwait(false);
    }

    private async Task EndOfMessageAsync(CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        ApplyResult? result = null;
        string level = "info";
        string? detail = null;
        IReadOnlyList<HeaderField> snapshotHeaders = headers.ToList();
        MessageEnvelope snapshotEnvelope = envelope;
        byte[] snapshotBody = body.ToArray();

        bool authorized;
        try
        {
            authorized = processor.IsAuthorized(snapshotHeaders);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            authorized = false;
            detail = ex.GetType().Name;
        }

        if (!authorized)
        {
            await MilterProtocol.WriteAsync(stream, MilterProtocol.ReplyReplyCode, MilterProtocol.JoinNul("550 5.7.1 Relay denied: missing or invalid submission token"), cancellationToken).ConfigureAwait(false);
            log(new GatewayEvent("warning", "message", nameof(ApplyOutcome.RejectedUnauthorized), watch.Elapsed.TotalMilliseconds, null, queueId, "jeton de soumission absent ou invalide : message refusé" + (detail is null ? string.Empty : " (" + detail + ")")));
            return;
        }

        if (tooLarge)
        {
            detail = "message trop volumineux : transmis sans traitement";
        }
        else
        {
            try
            {
                Task<ApplyResult> work = Task.Run(() => processor.Process(snapshotHeaders, snapshotBody, snapshotEnvelope), cancellationToken);
                result = await work.WaitAsync(options.ProcessingBudget, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                level = "critical";
                detail = "budget de traitement dépassé : message transmis inchangé (fail-open)";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                level = "critical";
                detail = "erreur interne : message transmis inchangé (fail-open) — " + ex.GetType().Name;
            }
        }

        string? outcome = result?.Outcome.ToString();
        if (result?.Split is { } split)
        {
            // Envoi séparé : la copie des destinataires extérieurs est remise d'abord ; seulement si elle est acceptée,
            // ils sont retirés de ce message, qui garde la signature interne. Sinon : signature vers l'extérieur pour tous.
            (bool accepted, string why) = await ReinjectAsync(split, cancellationToken).ConfigureAwait(false);
            if (accepted)
            {
                foreach (string recipient in split.ExternalRecipients)
                {
                    await MilterProtocol.WriteAsync(stream, MilterProtocol.ReplyDeleteRecipient, MilterProtocol.DeleteRecipient(recipient), cancellationToken).ConfigureAwait(false);
                }

                outcome = "Split" + result.Outcome;
                detail = "envoi séparé : " + split.InternalRecipients.Count + " destinataire(s) interne(s) avec la signature interne, copie pour "
                    + split.ExternalRecipients.Count + " destinataire(s) extérieur(s) avec la signature vers l'extérieur";
            }
            else
            {
                result = split.Fallback;
                outcome = result.Outcome.ToString();
                level = "warning";
                detail = "envoi non séparé (" + why + ") : signature vers l'extérieur pour tous les destinataires";
            }
        }

        if (result is not null)
        {
            foreach (HeaderChange change in result.HeaderChanges)
            {
                await SendHeaderChangeAsync(change, cancellationToken).ConfigureAwait(false);
            }

            if (result.NewBody is not null && (actions & MilterProtocol.ActionChangeBody) != 0)
            {
                for (int offset = 0; offset < result.NewBody.Length; offset += MilterProtocol.MaxReplyChunk)
                {
                    int length = Math.Min(MilterProtocol.MaxReplyChunk, result.NewBody.Length - offset);
                    await MilterProtocol.WriteAsync(stream, MilterProtocol.ReplyReplaceBody, result.NewBody.AsMemory(offset, length), cancellationToken).ConfigureAwait(false);
                }
            }

            detail ??= result.Detail;
        }
        else
        {
            HeaderChange? stamp = SafeFailureStamp(snapshotHeaders);
            if (stamp is not null)
            {
                await SendHeaderChangeAsync(stamp, cancellationToken).ConfigureAwait(false);
            }
        }

        await ContinueAsync(cancellationToken).ConfigureAwait(false);
        log(new GatewayEvent(level, "message", outcome ?? (tooLarge ? "SkippedTooLarge" : "FailOpen"), watch.Elapsed.TotalMilliseconds, null, queueId, detail));
    }

    private async Task<(bool Accepted, string Why)> ReinjectAsync(SplitDelivery split, CancellationToken cancellationToken)
    {
        if (options.Reinjector is null || (actions & MilterProtocol.ActionDeleteRecipients) == 0)
        {
            return (false, "retrait de destinataires non disponible");
        }

        try
        {
            ReinjectResult sent = await options.Reinjector.SubmitAsync(split.MailFrom, split.ExternalRecipients, split.ExternalMessage, cancellationToken).ConfigureAwait(false);
            return (sent.Accepted, sent.Detail);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            return (false, ex.GetType().Name);
        }
    }

    private HeaderChange? SafeFailureStamp(IReadOnlyList<HeaderField> snapshot)
    {
        try
        {
            return processor.FailureStamp(snapshot);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private async Task SendHeaderChangeAsync(HeaderChange change, CancellationToken cancellationToken)
    {
        string value = (change.Value ?? string.Empty).TrimStart(' ', '\t');
        if (change.Index == 0)
        {
            if ((actions & MilterProtocol.ActionAddHeaders) == 0 || change.Value is null)
            {
                return;
            }

            if (change.Prepend)
            {
                // SMFIR_INSHEADER, position 0 : en tête des en-têtes.
                byte[] inserted = MilterProtocol.JoinNul(change.Name, value);
                byte[] insertPayload = new byte[4 + inserted.Length];
                inserted.CopyTo(insertPayload, 4);
                await MilterProtocol.WriteAsync(stream, MilterProtocol.ReplyInsertHeader, insertPayload, cancellationToken).ConfigureAwait(false);
                return;
            }

            await MilterProtocol.WriteAsync(stream, MilterProtocol.ReplyAddHeader, MilterProtocol.JoinNul(change.Name, value), cancellationToken).ConfigureAwait(false);
            return;
        }

        if ((actions & MilterProtocol.ActionChangeHeaders) == 0)
        {
            return;
        }

        byte[] nameValue = MilterProtocol.JoinNul(change.Name, value);
        byte[] payload = new byte[4 + nameValue.Length];
        BinaryPrimitives.WriteInt32BigEndian(payload, change.Index);
        nameValue.CopyTo(payload, 4);
        await MilterProtocol.WriteAsync(stream, MilterProtocol.ReplyChangeHeader, payload, cancellationToken).ConfigureAwait(false);
    }

    private Task ContinueAsync(CancellationToken cancellationToken) =>
        MilterProtocol.WriteAsync(stream, MilterProtocol.ReplyContinue, ReadOnlyMemory<byte>.Empty, cancellationToken);

    private void AppendBody(byte[] data)
    {
        if (tooLarge || data.Length == 0)
        {
            return;
        }

        if (body.Length + data.Length > options.MaxMessageBytes)
        {
            tooLarge = true;
            body.SetLength(0);
            return;
        }

        body.Write(data);
    }

    private void CaptureMacros(byte[] data)
    {
        if (data.Length < 2)
        {
            return;
        }

        string[] pairs = Encoding.UTF8.GetString(data, 1, data.Length - 1).TrimEnd('\0').Split('\0');
        for (int i = 0; i + 1 < pairs.Length; i += 2)
        {
            if (pairs[i] is "i" or "{i}")
            {
                queueId = pairs[i + 1];
            }
        }
    }

    private void ResetMessage()
    {
        headers.Clear();
        body.SetLength(0);
        tooLarge = false;
        envelope = new MessageEnvelope();
    }

    private static string? FirstArgument(byte[] data)
    {
        string[] args = MilterProtocol.SplitNul(data);
        return args.Length > 0 && args[0].Length > 0 ? args[0] : null;
    }
}
