using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SigMgr.Gateway.Milter;

/// <summary>
/// Constantes et trames du protocole milter (version 6), implémenté à partir de sa description publique
/// et vérifié par interopérabilité avec Postfix (ADR-011). Trame : longueur sur 4 octets (big-endian,
/// commande comprise), 1 octet de commande, données.
/// </summary>
internal static class MilterProtocol
{
    public const int Version = 6;
    public const int MaxPacket = 1024 * 1024;
    public const int MaxReplyChunk = 65535;

    // Commandes du MTA.
    public const byte Abort = (byte)'A';
    public const byte Body = (byte)'B';
    public const byte Connect = (byte)'C';
    public const byte Macro = (byte)'D';
    public const byte EndOfBody = (byte)'E';
    public const byte Helo = (byte)'H';
    public const byte QuitNewConnection = (byte)'K';
    public const byte Header = (byte)'L';
    public const byte Mail = (byte)'M';
    public const byte EndOfHeaders = (byte)'N';
    public const byte OptionNegotiation = (byte)'O';
    public const byte Quit = (byte)'Q';
    public const byte Recipient = (byte)'R';
    public const byte Data = (byte)'T';
    public const byte Unknown = (byte)'U';

    // Réponses du filtre.
    public const byte ReplyAccept = (byte)'a';
    public const byte ReplyReplaceBody = (byte)'b';
    public const byte ReplyContinue = (byte)'c';
    public const byte ReplyAddHeader = (byte)'h';
    public const byte ReplyChangeHeader = (byte)'m';
    public const byte ReplyInsertHeader = (byte)'i';
    public const byte ReplyReplyCode = (byte)'y';
    public const byte ReplyDeleteRecipient = (byte)'-';

    // Actions demandées.
    public const uint ActionAddHeaders = 0x01;
    public const uint ActionChangeBody = 0x02;
    public const uint ActionDeleteRecipients = 0x08;
    public const uint ActionChangeHeaders = 0x10;

    // Étapes que nous demandons au MTA de ne pas envoyer (moins d'allers-retours, moins de surface).
    public const uint SkipConnect = 0x01;
    public const uint SkipHelo = 0x02;
    public const uint SkipUnknown = 0x100;
    public const uint SkipData = 0x200;

    public static async Task<(byte Command, byte[] Data)?> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        byte[] header = new byte[4];
        if (!await ReadExactlyOrEndAsync(stream, header, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        int length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length < 1 || length > MaxPacket)
        {
            throw new InvalidDataException("Trame milter de taille invalide : " + length);
        }

        byte[] packet = new byte[length];
        if (!await ReadExactlyOrEndAsync(stream, packet, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return (packet[0], packet.AsSpan(1).ToArray());
    }

    public static async Task WriteAsync(Stream stream, byte command, ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        byte[] packet = new byte[5 + data.Length];
        BinaryPrimitives.WriteInt32BigEndian(packet, data.Length + 1);
        packet[4] = command;
        data.Span.CopyTo(packet.AsSpan(5));
        await stream.WriteAsync(packet, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Chaînes terminées par NUL (encodage UTF-8 toléré).</summary>
    public static string[] SplitNul(byte[] data)
    {
        string text = Encoding.UTF8.GetString(data);
        return text.TrimEnd('\0').Split('\0');
    }

    /// <summary>Données de SMFIR_DELRCPT : le destinataire tel que le MTA l'a transmis (« &lt;adresse&gt; »), terminé par NUL.</summary>
    public static byte[] DeleteRecipient(string recipient) => JoinNul(recipient);

    public static byte[] JoinNul(params string[] values)
    {
        var builder = new StringBuilder();
        foreach (string value in values)
        {
            builder.Append(value).Append('\0');
        }

        return Encoding.UTF8.GetBytes(builder.ToString());
    }

    private static async Task<bool> ReadExactlyOrEndAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false);
            if (n == 0)
            {
                if (read == 0)
                {
                    return false;
                }

                throw new EndOfStreamException("Connexion milter interrompue au milieu d'une trame.");
            }

            read += n;
        }

        return true;
    }
}
