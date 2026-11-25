using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SigMgr.Gateway;
using SigMgr.Gateway.Milter;
using Xunit;

namespace SigMgr.Gateway.Tests;

/// <summary>
/// Tests du protocole milter avec un client qui joue le rôle du MTA (comme Postfix).
/// Les tests d'interopérabilité avec un vrai Postfix sont dans tools/gateway-e2e.sh.
/// </summary>
public sealed class MilterTests
{
    private const string Message =
        "From: Alice Martin <alice@exemple.fr>\r\nTo: client@externe.example\r\nSubject: Devis\r\nMessage-ID: <m2@exemple.fr>\r\nContent-Type: text/html; charset=utf-8\r\n\r\n<p>Bonjour</p>\r\n";

    private sealed class ThrowingProcessor : IMessageProcessor
    {
        public ApplyResult Process(IReadOnlyList<HeaderField> headers, byte[] body, MessageEnvelope envelope) => throw new InvalidOperationException("panne simulée");

        public HeaderChange? FailureStamp(IReadOnlyList<HeaderField> headers) => new(ProcessedStamp.HeaderName, 0, "v1;res=FailOpen");
    }

    private sealed class HangingProcessor : IMessageProcessor
    {
        public ApplyResult Process(IReadOnlyList<HeaderField> headers, byte[] body, MessageEnvelope envelope)
        {
            Thread.Sleep(5000);
            throw new InvalidOperationException("ne doit pas être attendu");
        }

        public HeaderChange? FailureStamp(IReadOnlyList<HeaderField> headers) => null;
    }

    private static PolicyMessageProcessor RealProcessor() =>
        new(() => TestPolicy.Policy, new ProcessedStamp(TestPolicy.Secret), new SignatureApplierOptions());

    private static async Task<(MilterServer Server, List<GatewayEvent> Events)> StartAsync(IMessageProcessor processor, MilterOptions? options = null)
    {
        var events = new List<GatewayEvent>();
        var server = new MilterServer(new IPEndPoint(IPAddress.Loopback, 0), processor, options ?? new MilterOptions(), e => { lock (events) { events.Add(e); } });
        server.Start();
        await Task.Yield();
        return (server, events);
    }

    [Fact]
    public async Task Signature_appliquee_via_le_protocole_milter()
    {
        (MilterServer server, _) = await StartAsync(RealProcessor());
        await using (server)
        {
            using var mta = await FakeMta.ConnectAsync(server.LocalEndpoint);
            EndOfMessage result = await mta.SendMessageAsync(Message);
            Assert.Contains(result.AddedHeaders, h => h.Name == ProcessedStamp.HeaderName);
            Assert.NotNull(result.ReplacedBody);
            Assert.Contains("Alice Martin", Encoding.UTF8.GetString(result.ReplacedBody!), StringComparison.Ordinal);
            Assert.Equal((byte)'c', result.FinalReply);
        }
    }

    [Fact]
    public async Task Signature_dkim_inseree_en_tete_via_le_protocole_milter()
    {
        string store = Path.Combine(Path.GetTempPath(), "sigmgr-milter-dkim-" + Guid.NewGuid().ToString("N"));
        try
        {
            DkimKeyStore.Generate(store, "exemple.fr", "sigmgr-gw1");
            using var dkim = new DkimSigningService(DkimKeyStore.LoadAll(store));
            var processor = new PolicyMessageProcessor(() => TestPolicy.Policy, new ProcessedStamp(TestPolicy.Secret), new SignatureApplierOptions(), () => dkim);
            (MilterServer server, _) = await StartAsync(processor);
            await using (server)
            {
                using var mta = await FakeMta.ConnectAsync(server.LocalEndpoint);
                EndOfMessage result = await mta.SendMessageAsync(Message);
                (int index, string name, string value) = Assert.Single(result.InsertedHeaders);
                Assert.Equal(0, index);
                Assert.Equal("DKIM-Signature", name);
                Assert.StartsWith("v=1; a=rsa-sha256; c=relaxed/relaxed;\n\td=exemple.fr; s=sigmgr-gw1;", value, StringComparison.Ordinal);
                Assert.DoesNotContain(result.AddedHeaders, h => h.Name == "DKIM-Signature");
            }
        }
        finally
        {
            Directory.Delete(store, recursive: true);
        }
    }

    [Fact]
    public async Task Exception_du_module_message_transmis_inchange()
    {
        (MilterServer server, List<GatewayEvent> events) = await StartAsync(new ThrowingProcessor());
        await using (server)
        {
            using var mta = await FakeMta.ConnectAsync(server.LocalEndpoint);
            EndOfMessage result = await mta.SendMessageAsync(Message);
            Assert.Null(result.ReplacedBody);
            Assert.Equal((byte)'c', result.FinalReply);
            Assert.Contains(result.AddedHeaders, h => h.Name == ProcessedStamp.HeaderName); // anti-boucle même en cas d'échec
        }

        Assert.Contains(events, e => e.Level == "critical" && e.Outcome == "FailOpen");
    }

    [Fact]
    public async Task Budget_depasse_message_transmis_inchange_sans_attendre()
    {
        (MilterServer server, List<GatewayEvent> events) = await StartAsync(new HangingProcessor(), new MilterOptions { ProcessingBudget = TimeSpan.FromMilliseconds(200) });
        await using (server)
        {
            using var mta = await FakeMta.ConnectAsync(server.LocalEndpoint);
            var watch = Stopwatch.StartNew();
            EndOfMessage result = await mta.SendMessageAsync(Message);
            watch.Stop();
            Assert.Null(result.ReplacedBody);
            Assert.Equal((byte)'c', result.FinalReply);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), "réponse trop lente : " + watch.Elapsed);
        }

        Assert.Contains(events, e => e.Level == "critical" && e.Detail!.Contains("budget", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Message_trop_volumineux_transmis_sans_traitement()
    {
        (MilterServer server, _) = await StartAsync(RealProcessor(), new MilterOptions { MaxMessageBytes = 100 });
        await using (server)
        {
            using var mta = await FakeMta.ConnectAsync(server.LocalEndpoint);
            EndOfMessage result = await mta.SendMessageAsync(Message.Replace("<p>Bonjour</p>", "<p>" + new string('x', 500) + "</p>", StringComparison.Ordinal));
            Assert.Null(result.ReplacedBody);
            Assert.Equal((byte)'c', result.FinalReply);
        }
    }

    [Fact]
    public async Task Plusieurs_messages_et_abandon_sur_la_meme_connexion()
    {
        (MilterServer server, _) = await StartAsync(RealProcessor());
        await using (server)
        {
            using var mta = await FakeMta.ConnectAsync(server.LocalEndpoint);
            await mta.SendAbortedMessageAsync(Message);
            for (int i = 0; i < 3; i++)
            {
                EndOfMessage result = await mta.SendMessageAsync(Message.Replace("<m2@", "<m2-" + i + "@", StringComparison.Ordinal));
                Assert.NotNull(result.ReplacedBody);
            }
        }
    }

    [Fact]
    public async Task Gros_corps_renvoye_en_plusieurs_morceaux()
    {
        string big = "<p>" + string.Join("<br>", Enumerable.Range(0, 20_000).Select(i => "ligne " + i)) + "</p>";
        (MilterServer server, _) = await StartAsync(RealProcessor());
        await using (server)
        {
            using var mta = await FakeMta.ConnectAsync(server.LocalEndpoint);
            EndOfMessage result = await mta.SendMessageAsync(Message.Replace("<p>Bonjour</p>", big, StringComparison.Ordinal));
            Assert.True(result.ReplacedBodyChunks > 1);
            string replaced = Encoding.UTF8.GetString(result.ReplacedBody!);
            Assert.Contains("ligne 19999", replaced, StringComparison.Ordinal);
            Assert.Contains("Alice Martin", replaced, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Trame_invalide_connexion_fermee_et_serveur_toujours_disponible()
    {
        (MilterServer server, _) = await StartAsync(RealProcessor());
        await using (server)
        {
            using (var garbage = new TcpClient())
            {
                await garbage.ConnectAsync(server.LocalEndpoint);
                NetworkStream stream = garbage.GetStream();
                await stream.WriteAsync(new byte[] { 0x7F, 0xFF, 0xFF, 0xFF, (byte)'Z' });
                byte[] buffer = new byte[16];
                int read = await stream.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(0, read); // connexion fermée par la passerelle
            }

            using var mta = await FakeMta.ConnectAsync(server.LocalEndpoint);
            Assert.NotNull((await mta.SendMessageAsync(Message)).ReplacedBody);
        }
    }

    internal sealed record EndOfMessage(byte FinalReply, byte[]? ReplacedBody, int ReplacedBodyChunks, List<(string Name, string Value)> AddedHeaders, List<(int Index, string Name, string Value)> ChangedHeaders, List<(int Index, string Name, string Value)> InsertedHeaders)
    {
        /// <summary>Destinataires retirés par le filtre (SMFIR_DELRCPT), tels qu'envoyés.</summary>
        public List<string> DeletedRecipients { get; init; } = [];
    }

    /// <summary>Client milter minimal jouant le rôle de Postfix.</summary>
    internal sealed class FakeMta : IDisposable
    {
        private readonly TcpClient client;
        private readonly NetworkStream stream;

        private FakeMta(TcpClient client)
        {
            this.client = client;
            stream = client.GetStream();
        }

        public static async Task<FakeMta> ConnectAsync(IPEndPoint endpoint)
        {
            var client = new TcpClient();
            await client.ConnectAsync(endpoint);
            var mta = new FakeMta(client);
            byte[] negotiation = new byte[12];
            BinaryPrimitives.WriteInt32BigEndian(negotiation, 6);
            BinaryPrimitives.WriteUInt32BigEndian(negotiation.AsSpan(4), 0x1FF);
            BinaryPrimitives.WriteUInt32BigEndian(negotiation.AsSpan(8), 0x1FFFFF);
            await mta.SendAsync('O', negotiation);
            (byte command, _) = await mta.ReceiveAsync();
            Assert.Equal((byte)'O', command);
            return mta;
        }

        public void Dispose()
        {
            stream.Dispose();
            client.Dispose();
        }

        public async Task<EndOfMessage> SendMessageAsync(string raw, IReadOnlyList<string>? recipients = null)
        {
            await SendEnvelopeAndHeadersAsync(raw, recipients);
            byte[] body = Encoding.UTF8.GetBytes(raw[(raw.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..]);
            for (int offset = 0; offset < body.Length; offset += 65535)
            {
                await SendAsync('B', body.AsSpan(offset, Math.Min(65535, body.Length - offset)).ToArray());
                await ExpectContinueAsync();
            }

            await SendAsync('E', []);
            var added = new List<(string, string)>();
            var changed = new List<(int, string, string)>();
            var inserted = new List<(int, string, string)>();
            var deleted = new List<string>();
            using var replaced = new MemoryStream();
            int chunks = 0;
            while (true)
            {
                (byte command, byte[] data) = await ReceiveAsync();
                switch ((char)command)
                {
                    case 'h':
                        string[] h = Encoding.UTF8.GetString(data).TrimEnd('\0').Split('\0');
                        added.Add((h[0], h.Length > 1 ? h[1] : string.Empty));
                        break;
                    case 'i':
                        string[] ins = Encoding.UTF8.GetString(data, 4, data.Length - 4).TrimEnd('\0').Split('\0');
                        inserted.Add((BinaryPrimitives.ReadInt32BigEndian(data), ins[0], ins.Length > 1 ? ins[1] : string.Empty));
                        break;
                    case 'm':
                        string[] m = Encoding.UTF8.GetString(data, 4, data.Length - 4).TrimEnd('\0').Split('\0');
                        changed.Add((BinaryPrimitives.ReadInt32BigEndian(data), m[0], m.Length > 1 ? m[1] : string.Empty));
                        break;
                    case 'b':
                        replaced.Write(data);
                        chunks++;
                        break;
                    case '-':
                        deleted.Add(Encoding.UTF8.GetString(data).TrimEnd('\0'));
                        break;
                    default:
                        return new EndOfMessage(command, chunks > 0 ? replaced.ToArray() : null, chunks, added, changed, inserted) { DeletedRecipients = deleted };
                }
            }
        }

        public async Task SendAbortedMessageAsync(string raw)
        {
            await SendEnvelopeAndHeadersAsync(raw);
            await SendAsync('A', []);
        }

        private async Task SendEnvelopeAndHeadersAsync(string raw, IReadOnlyList<string>? recipients = null)
        {
            await SendAsync('D', Encoding.UTF8.GetBytes("Mi\0QUEUE123\0"));
            await SendAsync('M', Encoding.UTF8.GetBytes("<alice@exemple.fr>\0"));
            await ExpectContinueAsync();
            foreach (string recipient in recipients ?? ["<client@externe.example>"])
            {
                await SendAsync('R', Encoding.UTF8.GetBytes(recipient + "\0"));
                await ExpectContinueAsync();
            }

            string head = raw[..raw.IndexOf("\r\n\r\n", StringComparison.Ordinal)];
            foreach (string line in head.Split("\r\n"))
            {
                int colon = line.IndexOf(':', StringComparison.Ordinal);
                await SendAsync('L', Encoding.UTF8.GetBytes(line[..colon] + "\0" + line[(colon + 1)..].TrimStart() + "\0"));
                await ExpectContinueAsync();
            }

            await SendAsync('N', []);
            await ExpectContinueAsync();
        }

        private async Task ExpectContinueAsync()
        {
            (byte command, _) = await ReceiveAsync();
            Assert.Equal((byte)'c', command);
        }

        private async Task SendAsync(char command, byte[] data)
        {
            byte[] packet = new byte[5 + data.Length];
            BinaryPrimitives.WriteInt32BigEndian(packet, data.Length + 1);
            packet[4] = (byte)command;
            data.CopyTo(packet, 5);
            await stream.WriteAsync(packet);
        }

        private async Task<(byte Command, byte[] Data)> ReceiveAsync()
        {
            byte[] header = new byte[4];
            await stream.ReadExactlyAsync(header).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            int length = BinaryPrimitives.ReadInt32BigEndian(header);
            byte[] packet = new byte[length];
            await stream.ReadExactlyAsync(packet).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            return (packet[0], packet[1..]);
        }
    }
}
