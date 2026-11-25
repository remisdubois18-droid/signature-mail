using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SigMgr.Gateway;
using SigMgr.Gateway.Milter;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;
using Xunit;

namespace SigMgr.Gateway.Tests;

/// <summary>
/// Envoi séparé : un message adressé à la fois à des collègues et à des personnes extérieures part en deux copies,
/// chacune avec sa signature ; la copie extérieure est réinjectée par SMTP, et seulement si elle est acceptée, les
/// destinataires extérieurs sont retirés du message d'origine (SMFIR_DELRCPT).
/// </summary>
public sealed class SplitDeliveryTests
{
    private const string Guard = "inst-split";
    private const string Internal = "poste 204";
    private const string External = "1 place de la Mairie";

    private static readonly Lazy<GatewayPolicy> SharedPolicy = new(BuildPolicy);

    private static GatewayPolicy BuildPolicy()
    {
        var standard = new SignatureTemplate { Id = "std", Name = "Standard", Blocks = { new TextBlock { Text = "{{displayName}} — Mairie de Villeneuve, " + External } } };
        var courte = new SignatureTemplate { Id = "courte", Name = "Courte", Blocks = { new TextBlock { Text = "{{displayName}} — " + Internal } } };
        var bruno = new DirectoryPerson { Id = "u-bruno", PrimaryAddress = "bruno@mairie.example" };
        var agent = new DirectoryPerson { Id = "u-agent", PrimaryAddress = "agent@mairie.example" };
        PublicationResult result = PublicationCompiler.Compile(new PublicationInput
        {
            InstallationId = "inst",
            Version = 1,
            Templates = new Dictionary<string, SignatureTemplate> { ["std"] = standard, ["courte"] = courte },
            Rules =
            [
                new SignatureRule { Id = "defaut", Priority = 100, Target = RuleTarget.All(), TemplateId = "std" },
                new SignatureRule { Id = "courte", Priority = 5, Target = RuleTarget.User("u-bruno"), TemplateId = "courte", Messages = MessageScope.Internal },
            ],
            Directory =
            [
                new DirectoryEntry(bruno, new SignatureProfile().Set(ProfileFields.DisplayName, "Bruno Leroy")),
                new DirectoryEntry(agent, new SignatureProfile().Set(ProfileFields.DisplayName, "Agent")),
            ],
            Today = new DateOnly(2027, 3, 1),
            TimeZone = TimeZoneInfo.Utc,
            InternalDomains = ["mairie.example"],
        });
        IReadOnlyDictionary<string, byte[]> files = PublicationCompiler.PackageFiles(result);
        return GatewayPolicy.FromFiles(files[PublicationCompiler.AssignmentsFile], files[PublicationCompiler.VariantsFile]);
    }

    private static string Raw(string from = "bruno@mairie.example", string extraHeaders = "", string contentType = "text/plain; charset=utf-8", string body = "Bonjour à tous\r\n") =>
        "From: Expéditeur <" + from + ">\r\nTo: Alice <alice@mairie.example>, Client <client@exterieur.example>\r\nCc: ecole@ecole.mairie.example\r\n"
        + "Subject: Réunion\r\nMessage-ID: <split-1@mairie.example>\r\n" + extraHeaders + "Content-Type: " + contentType + "\r\n\r\n" + body;

    private static readonly string[] Mixed = ["<alice@mairie.example>", "<client@exterieur.example>", "<ecole@ecole.mairie.example>"];

    private static SignatureApplier Applier(bool split = true) =>
        new(SharedPolicy.Value, new ProcessedStamp(TestPolicy.Secret), new SignatureApplierOptions { SplitMixedRecipients = split, SplitGuard = Guard });

    private static ApplyResult Deliver(string raw, IEnumerable<string> recipients, bool split = true)
    {
        var mail = new RawMail(raw);
        mail.Envelope.MailFrom = "<bruno@mairie.example>";
        mail.Envelope.Recipients.AddRange(recipients);
        return Applier(split).ApplyForDelivery(mail.Headers, mail.Body, mail.Envelope);
    }

    private static string TextOf(string raw, ApplyResult result) => new RawMail(raw).After(result).Parse().TextBody ?? string.Empty;

    [Fact]
    public void Destinataires_melanges_deux_copies_chacune_sa_signature()
    {
        string raw = Raw();
        ApplyResult result = Deliver(raw, Mixed);
        SplitDelivery split = result.Split!;
        Assert.Equal(["<alice@mairie.example>", "<ecole@ecole.mairie.example>"], split.InternalRecipients); // sous-domaine compris
        Assert.Equal(["<client@exterieur.example>"], split.ExternalRecipients);
        Assert.Equal("<bruno@mairie.example>", split.MailFrom);
        Assert.Contains(Internal, TextOf(raw, result), StringComparison.Ordinal);
        Assert.Contains(External, TextOf(raw, split.Fallback), StringComparison.Ordinal);

        // Copie extérieure : mêmes « À », « Cc » et Message-ID, signature vers l'extérieur, en-tête anti-boucle.
        (List<HeaderField> headers, byte[] body) = SignatureApplier.Split(split.ExternalMessage);
        Assert.Equal("Alice <alice@mairie.example>, Client <client@exterieur.example>", headers.Single(h => h.Name == "To").Value);
        Assert.Equal("ecole@ecole.mairie.example", headers.Single(h => h.Name == "Cc").Value);
        Assert.Equal("<split-1@mairie.example>", headers.Single(h => h.Name == "Message-ID").Value);
        Assert.Equal(Guard, headers.Single(h => h.Name == SignatureApplier.SplitHeader).Value);
        Assert.Single(headers, h => h.Name == ProcessedStamp.HeaderName);
        Assert.Contains(External, Encoding.UTF8.GetString(body), StringComparison.Ordinal);
        Assert.DoesNotContain(Internal, Encoding.UTF8.GetString(body), StringComparison.Ordinal);
    }

    [Fact]
    public void Pas_de_separation_quand_inutile_ou_interdite()
    {
        // Tous internes, ou tous extérieurs : une seule signature, pas de copie.
        Assert.Null(Deliver(Raw(), ["<alice@mairie.example>", "<ecole@ecole.mairie.example>"]).Split);
        Assert.Null(Deliver(Raw(), ["<client@exterieur.example>"]).Split);
        // Envoi séparé désactivé : signature vers l'extérieur pour tous (comportement d'avant).
        ApplyResult off = Deliver(Raw(), Mixed, split: false);
        Assert.Null(off.Split);
        Assert.Contains(External, TextOf(Raw(), off), StringComparison.Ordinal);
        // Expéditeur sans signature interne propre : même signature des deux côtés.
        Assert.Null(Deliver(Raw(from: "agent@mairie.example"), Mixed).Split);
        // Copie déjà séparée par cette installation : jamais séparée de nouveau.
        Assert.Null(Deliver(Raw(extraHeaders: SignatureApplier.SplitHeader + ": " + Guard + "\r\n"), Mixed).Split);
        // Message signé (S/MIME) : jamais modifié, jamais séparé.
        string smime = Raw(contentType: "multipart/signed; protocol=\"application/pkcs7-signature\"; micalg=sha-256; boundary=\"s\"",
            body: "--s\r\nContent-Type: text/plain\r\n\r\nTexte\r\n--s\r\nContent-Type: application/pkcs7-signature\r\n\r\nAAAA\r\n--s--\r\n");
        ApplyResult signed = Deliver(smime, Mixed);
        Assert.Null(signed.Split);
        Assert.Equal(ApplyOutcome.SkippedProtected, signed.Outcome);
    }

    private sealed class FakeReinjector(bool accept) : IReinjector
    {
        public List<(string From, IReadOnlyList<string> To, byte[] Message)> Sent { get; } = [];

        public Task<ReinjectResult> SubmitAsync(string mailFrom, IReadOnlyList<string> recipients, byte[] message, CancellationToken cancellationToken)
        {
            Sent.Add((mailFrom, recipients, message));
            return Task.FromResult(new ReinjectResult(accept, accept ? "copie acceptée" : "refusée (451)"));
        }
    }

    private static async Task<(MilterTests.EndOfMessage Result, List<GatewayEvent> Events)> ThroughMilterAsync(IReinjector? reinjector)
    {
        var processor = new PolicyMessageProcessor(() => SharedPolicy.Value, new ProcessedStamp(TestPolicy.Secret), new SignatureApplierOptions { SplitMixedRecipients = true, SplitGuard = Guard });
        var events = new List<GatewayEvent>();
        var server = new MilterServer(new IPEndPoint(IPAddress.Loopback, 0), processor, new MilterOptions { Reinjector = reinjector }, e => { lock (events) { events.Add(e); } });
        server.Start();
        await using (server)
        {
            using var mta = await MilterTests.FakeMta.ConnectAsync(server.LocalEndpoint);
            return (await mta.SendMessageAsync(Raw(), Mixed), events);
        }
    }

    [Fact]
    public async Task Copie_acceptee_destinataires_exterieurs_retires_du_message_d_origine()
    {
        var reinjector = new FakeReinjector(accept: true);
        (MilterTests.EndOfMessage result, List<GatewayEvent> events) = await ThroughMilterAsync(reinjector);
        (string from, IReadOnlyList<string> to, byte[] copy) = Assert.Single(reinjector.Sent);
        Assert.Equal("<alice@exemple.fr>", from); // expéditeur d'enveloppe d'origine
        Assert.Equal(["<client@exterieur.example>"], to);
        Assert.Contains(External, Encoding.UTF8.GetString(copy), StringComparison.Ordinal);

        Assert.Equal(["<client@exterieur.example>"], result.DeletedRecipients);
        Assert.Contains(Internal, Encoding.UTF8.GetString(result.ReplacedBody!), StringComparison.Ordinal);
        Assert.Equal((byte)'c', result.FinalReply);
        Assert.Contains(events, e => e.Outcome == "SplitInserted" && e.Detail!.Contains("envoi séparé", StringComparison.Ordinal) && !e.Detail.Contains('@'));
    }

    [Fact]
    public async Task Copie_refusee_ou_reinjection_absente_signature_exterieure_pour_tous()
    {
        foreach (IReinjector? reinjector in new IReinjector?[] { new FakeReinjector(accept: false), null })
        {
            (MilterTests.EndOfMessage result, List<GatewayEvent> events) = await ThroughMilterAsync(reinjector);
            Assert.Empty(result.DeletedRecipients);
            string body = Encoding.UTF8.GetString(result.ReplacedBody!);
            Assert.Contains(External, body, StringComparison.Ordinal);
            Assert.DoesNotContain(Internal, body, StringComparison.Ordinal);
            Assert.Contains(events, e => e.Level == "warning" && e.Detail!.Contains("envoi non séparé", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Retrait_de_destinataire_encode_selon_le_protocole_milter()
    {
        Assert.Equal((byte)'-', MilterProtocol.ReplyDeleteRecipient);
        Assert.Equal(0x08u, MilterProtocol.ActionDeleteRecipients);
        Assert.Equal("<client@exterieur.example>\0"u8.ToArray(), MilterProtocol.DeleteRecipient("<client@exterieur.example>"));
    }

    // ---------------------------------------------------------------- client SMTP de réinjection

    private sealed class FakeSmtpServer : IAsyncDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly Task loop;
        private readonly Func<string, string?> rcptReply;

        public FakeSmtpServer(Func<string, string?>? rcptReply = null)
        {
            this.rcptReply = rcptReply ?? (_ => null);
            listener.Start();
            loop = Task.Run(AcceptAsync);
        }

        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

        public List<string> Commands { get; } = [];

        public byte[]? Data { get; private set; }

        public async ValueTask DisposeAsync()
        {
            listener.Stop();
            try
            {
                await loop;
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or IOException)
            {
                // arrêt du faux serveur
            }
        }

        private async Task AcceptAsync()
        {
            using TcpClient client = await listener.AcceptTcpClientAsync();
            using NetworkStream stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            async Task Reply(string line) => await stream.WriteAsync(Encoding.ASCII.GetBytes(line + "\r\n"));
            await Reply("220 faux ESMTP");
            while (await reader.ReadLineAsync() is { } line)
            {
                Commands.Add(line);
                if (line.StartsWith("EHLO", StringComparison.Ordinal))
                {
                    await Reply("250-faux");
                    await Reply("250 8BITMIME");
                }
                else if (line.StartsWith("RCPT", StringComparison.Ordinal))
                {
                    await Reply(rcptReply(line) ?? "250 ok");
                }
                else if (line == "DATA")
                {
                    await Reply("354 go");
                    var data = new StringBuilder();
                    while (await reader.ReadLineAsync() is { } dataLine && dataLine != ".")
                    {
                        data.Append(dataLine).Append("\r\n");
                    }

                    Data = Encoding.ASCII.GetBytes(data.ToString());
                    await Reply("250 2.0.0 Ok: queued");
                }
                else if (line == "QUIT")
                {
                    await Reply("221 bye");
                    return;
                }
                else
                {
                    await Reply("250 ok");
                }
            }
        }
    }

    [Fact]
    public async Task Reinjection_smtp_acceptee_avec_points_doubles()
    {
        await using var smtp = new FakeSmtpServer();
        var reinjector = new SmtpReinjector("127.0.0.1", smtp.Port, TimeSpan.FromSeconds(5));
        byte[] message = Encoding.ASCII.GetBytes("Subject: s\r\n\r\nligne\r\n.ligne qui commence par un point\r\n.\r\nfin");
        ReinjectResult result = await reinjector.SubmitAsync("<bruno@mairie.example>", ["<client@exterieur.example>", "x@y.example"], message, CancellationToken.None);
        Assert.True(result.Accepted, result.Detail);
        Assert.Contains("MAIL FROM:<bruno@mairie.example>", smtp.Commands);
        Assert.Contains("RCPT TO:<client@exterieur.example>", smtp.Commands);
        Assert.Contains("RCPT TO:<x@y.example>", smtp.Commands);
        Assert.Equal("Subject: s\r\n\r\nligne\r\n..ligne qui commence par un point\r\n..\r\nfin\r\n", Encoding.ASCII.GetString(smtp.Data!));
    }

    [Fact]
    public async Task Reinjection_refusee_ou_impossible()
    {
        await using (var refusing = new FakeSmtpServer(line => line.Contains("refuse", StringComparison.Ordinal) ? "550 5.1.1 non" : null))
        {
            var reinjector = new SmtpReinjector("127.0.0.1", refusing.Port, TimeSpan.FromSeconds(5));
            ReinjectResult refused = await reinjector.SubmitAsync("<a@mairie.example>", ["<ok@x.example>", "<refuse@x.example>"], "Subject: s\r\n\r\nx\r\n"u8.ToArray(), CancellationToken.None);
            Assert.False(refused.Accepted);
            Assert.Null(refusing.Data); // rien n'est envoyé si un destinataire est refusé
        }

        // Port fermé : refus immédiat, sans exception.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int closed = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        ReinjectResult unreachable = await new SmtpReinjector("127.0.0.1", closed, TimeSpan.FromSeconds(2)).SubmitAsync("<a@b.example>", ["<c@d.example>"], "x\r\n"u8.ToArray(), CancellationToken.None);
        Assert.False(unreachable.Accepted);
        Assert.DoesNotContain("@", unreachable.Detail, StringComparison.Ordinal);
    }
}
