using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using SigMgr.Gateway;
using SigMgr.Gateway.Milter;
using Xunit;

namespace SigMgr.Gateway.Tests;

/// <summary>Jeton de soumission (T-33) : seuls les messages portant le secret de la plateforme du client sont relayés.</summary>
public sealed class SubmissionTokenTests
{
    private static readonly SubmissionToken Token = new("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");

    private const string Message =
        "From: Alice Martin <alice@exemple.fr>\r\nTo: client@externe.example\r\nSubject: Devis\r\nMessage-ID: <t1@exemple.fr>\r\nContent-Type: text/html; charset=utf-8\r\n\r\n<p>Bonjour</p>\r\n";

    private static string WithToken(string message, string value) => SubmissionToken.HeaderName + ": " + value + "\r\n" + message;

    private static PolicyMessageProcessor Processor(Func<GatewayPolicy?>? policy = null) =>
        new(policy ?? (() => TestPolicy.Policy), new ProcessedStamp(TestPolicy.Secret), new SignatureApplierOptions { SubmissionToken = Token });

    private static async Task<MilterTests.EndOfMessage> SendAsync(IMessageProcessor processor, string message, MilterOptions? options = null)
    {
        await using var server = new MilterServer(new IPEndPoint(IPAddress.Loopback, 0), processor, options ?? new MilterOptions(), _ => { });
        server.Start();
        using var mta = await MilterTests.FakeMta.ConnectAsync(server.LocalEndpoint);
        return await mta.SendMessageAsync(message);
    }

    [Fact]
    public void Jeton_valide_reconnu_en_temps_constant()
    {
        Assert.True(Token.IsValid(new RawMail(WithToken(Message, Token.Value)).Headers));
        Assert.True(Token.IsValid(new RawMail("x-sigmgr-token:   " + Token.Value + "  \r\n" + Message).Headers));
        Assert.True(Token.IsValid(new RawMail(WithToken(WithToken(Message, Token.Value), "faux")).Headers));
        Assert.False(Token.IsValid(new RawMail(Message).Headers));
        Assert.False(Token.IsValid(new RawMail(WithToken(Message, Token.Value[..^1])).Headers));
        Assert.False(Token.IsValid(new RawMail(WithToken(Message, Token.Value + "0")).Headers));
    }

    [Theory]
    [InlineData("trop-court")]
    [InlineData("0123456789abcdef 0123456789abcdef0123456789abcdef")]
    [InlineData("0123456789abcdef0123456789abcdéf0123456789abcdef")]
    public void Jeton_faible_ou_invalide_refuse(string value)
    {
        Assert.Throws<ArgumentException>(() => new SubmissionToken(value));
    }

    [Fact]
    public void Jeton_cree_une_fois_puis_relu()
    {
        string file = Path.Combine(Path.GetTempPath(), "sigmgr-token-" + Guid.NewGuid().ToString("N"), "submission.token");
        try
        {
            SubmissionToken created = SubmissionToken.LoadOrCreate(file);
            Assert.Matches("^[0-9a-f]{64}$", created.Value);
            Assert.Equal(created.Value, SubmissionToken.LoadOrCreate(file).Value);
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
            }
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        }
    }

    [Fact]
    public void Jeton_retire_du_message_signe()
    {
        var mail = new RawMail(WithToken(Message, Token.Value));
        ApplyResult result = new SignatureApplier(TestPolicy.Policy, new ProcessedStamp(TestPolicy.Secret), new SignatureApplierOptions { SubmissionToken = Token })
            .Apply(mail.Headers, mail.Body, mail.Envelope);
        Assert.Equal(ApplyOutcome.Inserted, result.Outcome);
        Assert.Contains(result.HeaderChanges, c => c.Name == SubmissionToken.HeaderName && c.Index == 1 && c.Value is null);
        Assert.DoesNotContain(mail.After(result).Headers, h => h.Name == SubmissionToken.HeaderName);
    }

    [Fact]
    public void Jeton_retire_meme_sans_politique_active()
    {
        var mail = new RawMail(WithToken(WithToken(Message, Token.Value), Token.Value));
        ApplyResult result = Processor(() => null).Process(mail.Headers, mail.Body, mail.Envelope);
        Assert.Equal(ApplyOutcome.SkippedNoAssignment, result.Outcome);
        Assert.Equal([2, 1], result.HeaderChanges.Where(c => c.Name == SubmissionToken.HeaderName).Select(c => c.Index));
        Assert.DoesNotContain(mail.After(result).Headers, h => h.Name == SubmissionToken.HeaderName);
    }

    [Fact]
    public async Task Milter_message_sans_jeton_refuse_et_jamais_modifie()
    {
        MilterTests.EndOfMessage result = await SendAsync(Processor(), Message);
        Assert.Equal((byte)'y', result.FinalReply);
        Assert.Null(result.ReplacedBody);
        Assert.Empty(result.AddedHeaders);
        Assert.Empty(result.InsertedHeaders);
    }

    [Fact]
    public async Task Milter_message_trop_volumineux_sans_jeton_refuse_aussi()
    {
        MilterTests.EndOfMessage result = await SendAsync(Processor(), Message.Replace("<p>Bonjour</p>", new string('x', 500), StringComparison.Ordinal), new MilterOptions { MaxMessageBytes = 100 });
        Assert.Equal((byte)'y', result.FinalReply);
    }

    [Fact]
    public async Task Milter_message_avec_jeton_signe_et_jeton_retire()
    {
        MilterTests.EndOfMessage result = await SendAsync(Processor(), WithToken(Message, Token.Value));
        Assert.Equal((byte)'c', result.FinalReply);
        Assert.NotNull(result.ReplacedBody);
        Assert.Contains(result.ChangedHeaders, c => c.Index == 1 && c.Name == SubmissionToken.HeaderName && c.Value.Length == 0);
    }

    [Fact]
    public async Task Milter_sans_jeton_configure_relais_inchange()
    {
        var open = new PolicyMessageProcessor(() => TestPolicy.Policy, new ProcessedStamp(TestPolicy.Secret), new SignatureApplierOptions());
        MilterTests.EndOfMessage result = await SendAsync(open, Message);
        Assert.Equal((byte)'c', result.FinalReply);
        Assert.NotNull(result.ReplacedBody);
    }
}
