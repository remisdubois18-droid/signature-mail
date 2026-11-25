using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SigMgr.Gateway;

/// <summary>Résultat d'une réinjection : acceptée (250 après DATA) ou non, avec la raison (sans adresse ni contenu).</summary>
public sealed record ReinjectResult(bool Accepted, string Detail);

/// <summary>Remise d'une copie de message au MTA (écoute de réinjection sans milter).</summary>
public interface IReinjector
{
    Task<ReinjectResult> SubmitAsync(string mailFrom, IReadOnlyList<string> recipients, byte[] message, CancellationToken cancellationToken);
}

/// <summary>
/// Client SMTP minimal pour réinjecter la copie des destinataires extérieurs d'un envoi séparé dans le Postfix local
/// (écoute dédiée, sans milter, réservée à 127.0.0.1) : EHLO, MAIL, RCPT, DATA (points doublés), QUIT, délai global.
/// Tout refus, même d'un seul destinataire, fait renoncer à la copie (le message d'origine part alors à tous).
/// </summary>
public sealed class SmtpReinjector : IReinjector
{
    private readonly string host;
    private readonly int port;
    private readonly TimeSpan timeout;
    private readonly string heloName;

    public SmtpReinjector(string host, int port, TimeSpan timeout, string heloName = "sigmgr-gateway")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        this.host = host;
        this.port = port;
        this.timeout = timeout;
        this.heloName = heloName;
    }

    public string Endpoint => host + ":" + port.ToString(CultureInfo.InvariantCulture);

    public async Task<ReinjectResult> SubmitAsync(string mailFrom, IReadOnlyList<string> recipients, byte[] message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mailFrom);
        ArgumentNullException.ThrowIfNull(recipients);
        ArgumentNullException.ThrowIfNull(message);
        if (recipients.Count == 0)
        {
            return new ReinjectResult(false, "aucun destinataire");
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        try
        {
            using var client = new TcpClient { NoDelay = true };
            await client.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
            await using NetworkStream stream = client.GetStream();
            var reader = new SmtpReader(stream);

            Expect(await reader.ReadAsync(cts.Token).ConfigureAwait(false), 220, "accueil");
            await WriteLineAsync(stream, "EHLO " + heloName, cts.Token).ConfigureAwait(false);
            (int code, IReadOnlyList<string> lines) = await reader.ReadAsync(cts.Token).ConfigureAwait(false);
            Expect((code, lines), 250, "EHLO");
            var extensions = new HashSet<string>(lines.Select(l => l.Split(' ')[0].ToUpperInvariant()), StringComparer.Ordinal);

            string parameters = string.Empty;
            if (message.Any(b => b >= 0x80) && extensions.Contains("8BITMIME"))
            {
                parameters += " BODY=8BITMIME";
            }

            if ((!IsAscii(mailFrom) || recipients.Any(r => !IsAscii(r))) && extensions.Contains("SMTPUTF8"))
            {
                parameters += " SMTPUTF8";
            }

            await WriteLineAsync(stream, "MAIL FROM:" + Bracket(mailFrom) + parameters, cts.Token).ConfigureAwait(false);
            Expect(await reader.ReadAsync(cts.Token).ConfigureAwait(false), 250, "MAIL");
            foreach (string recipient in recipients)
            {
                await WriteLineAsync(stream, "RCPT TO:" + Bracket(recipient), cts.Token).ConfigureAwait(false);
                (int rcpt, _) = await reader.ReadAsync(cts.Token).ConfigureAwait(false);
                if (rcpt is not (250 or 251))
                {
                    return new ReinjectResult(false, "destinataire refusé (" + rcpt.ToString(CultureInfo.InvariantCulture) + ")");
                }

            }

            await WriteLineAsync(stream, "DATA", cts.Token).ConfigureAwait(false);
            Expect(await reader.ReadAsync(cts.Token).ConfigureAwait(false), 354, "DATA");
            await stream.WriteAsync(DotStuff(message), cts.Token).ConfigureAwait(false);
            (int accepted, _) = await reader.ReadAsync(cts.Token).ConfigureAwait(false);
            if (accepted != 250)
            {
                return new ReinjectResult(false, "copie refusée (" + accepted.ToString(CultureInfo.InvariantCulture) + ")");
            }

            try
            {
                await WriteLineAsync(stream, "QUIT", cts.Token).ConfigureAwait(false);
            }
            catch (IOException)
            {
                // La copie est acceptée : la fin de session n'a plus d'importance.
            }

            return new ReinjectResult(true, "copie acceptée par " + Endpoint);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ReinjectResult(false, "délai dépassé (" + Endpoint + ")");
        }
        catch (Exception ex) when (ex is SocketException or IOException or InvalidDataException)
        {
            return new ReinjectResult(false, ex.GetType().Name + " (" + Endpoint + ")");
        }
    }

    /// <summary>Corps DATA : fins de ligne CRLF, ligne commençant par « . » doublée, puis « CRLF.CRLF ».</summary>
    public static byte[] DotStuff(byte[] message)
    {
        ArgumentNullException.ThrowIfNull(message);
        using var output = new MemoryStream(message.Length + 64);
        bool lineStart = true;
        for (int i = 0; i < message.Length; i++)
        {
            byte b = message[i];
            if (b == (byte)'\n' && (i == 0 || message[i - 1] != (byte)'\r'))
            {
                output.WriteByte((byte)'\r');
            }

            if (lineStart && b == (byte)'.')
            {
                output.WriteByte((byte)'.');
            }

            output.WriteByte(b);
            lineStart = b == (byte)'\n';
        }

        if (!lineStart)
        {
            output.Write("\r\n"u8);
        }

        output.Write(".\r\n"u8);
        return output.ToArray();
    }

    private static string Bracket(string address)
    {
        string value = address.Trim();
        return value.StartsWith('<') && value.EndsWith('>') ? value : "<" + value.Trim('<', '>') + ">";
    }

    private static bool IsAscii(string value) => value.All(c => c < 0x80);

    private static void Expect((int Code, IReadOnlyList<string> Lines) reply, int expected, string step)
    {
        if (reply.Code != expected)
        {
            throw new InvalidDataException(step + " refusé (" + reply.Code.ToString(CultureInfo.InvariantCulture) + ")");
        }
    }

    private static Task WriteLineAsync(NetworkStream stream, string line, CancellationToken cancellationToken)
    {
        if (line.Contains('\r', StringComparison.Ordinal) || line.Contains('\n', StringComparison.Ordinal))
        {
            throw new InvalidDataException("commande SMTP invalide");
        }

        return stream.WriteAsync(Encoding.UTF8.GetBytes(line + "\r\n"), cancellationToken).AsTask();
    }

    /// <summary>Lecture des réponses SMTP (une ou plusieurs lignes « 250-… » puis « 250 … »).</summary>
    private sealed class SmtpReader(NetworkStream stream)
    {
        private readonly byte[] buffer = new byte[4096];
        private readonly StringBuilder pending = new();

        public async Task<(int Code, IReadOnlyList<string> Lines)> ReadAsync(CancellationToken cancellationToken)
        {
            var lines = new List<string>();
            while (true)
            {
                string line = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line.Length < 3 || !int.TryParse(line.AsSpan(0, 3), NumberStyles.None, CultureInfo.InvariantCulture, out int code))
                {
                    throw new InvalidDataException("réponse SMTP illisible");
                }

                lines.Add(line.Length > 4 ? line[4..] : string.Empty);
                if (line.Length == 3 || line[3] == ' ')
                {
                    return (code, lines);
                }

                if (lines.Count > 100)
                {
                    throw new InvalidDataException("réponse SMTP trop longue");
                }
            }
        }

        private async Task<string> ReadLineAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                string text = pending.ToString();
                int end = text.IndexOf('\n', StringComparison.Ordinal);
                if (end >= 0)
                {
                    pending.Remove(0, end + 1);
                    return text[..end].TrimEnd('\r');
                }

                if (pending.Length > 8192)
                {
                    throw new InvalidDataException("ligne SMTP trop longue");
                }

                int read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    throw new IOException("connexion SMTP fermée");
                }

                pending.Append(Encoding.ASCII.GetString(buffer, 0, read));
            }
        }
    }
}
