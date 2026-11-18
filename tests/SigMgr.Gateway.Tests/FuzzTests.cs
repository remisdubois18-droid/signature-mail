using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SigMgr.Gateway;
using Xunit;

namespace SigMgr.Gateway.Tests;

/// <summary>
/// Robustesse du moteur face à des messages malformés ou malveillants (THREAT_MODEL T-32) : aucun message ne doit
/// bloquer ni faire tomber le module. Une exception est tolérée (le milter la convertit en « transmis inchangé »),
/// un blocage ou un plantage du processus ne l'est pas. Graine fixe : les cas sont rejouables.
/// </summary>
public sealed class FuzzTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(2);

    private static readonly string[] Seeds =
    [
        "From: Alice Martin <alice@exemple.fr>\r\nTo: x@externe.example\r\nSubject: s\r\nContent-Type: text/html; charset=utf-8\r\n\r\n<html><body><p>Bonjour</p></body></html>\r\n",
        "From: alice@exemple.fr\r\nSubject: s\r\nMIME-Version: 1.0\r\nContent-Type: multipart/alternative; boundary=\"b1\"\r\n\r\n--b1\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nBonjour\r\n--b1\r\nContent-Type: text/html; charset=utf-8\r\nContent-Transfer-Encoding: quoted-printable\r\n\r\n<p>Bonjour =C3=A9t=C3=A9</p>\r\n--b1--\r\n",
        "From: alice@exemple.fr\r\nSubject: s\r\nMIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=\"m\"\r\n\r\n--m\r\nContent-Type: text/html\r\n\r\n<div id=\"divRplyFwdMsg\"><p>Hist</p></div>\r\n--m\r\nContent-Type: application/pdf\r\nContent-Transfer-Encoding: base64\r\n\r\nJVBERi0xLjQKJcfsj6IK\r\n--m\r\nContent-Type: message/rfc822\r\n\r\nFrom: b@c.d\r\nSubject: joint\r\n\r\nCorps joint\r\n--m--\r\n",
        "From: alice@exemple.fr\r\nSubject: s\r\nContent-Type: text/plain; charset=iso-8859-1\r\nContent-Transfer-Encoding: base64\r\n\r\nQm9uam91ciDp6Q0KLS0gDQpBbGljZQ0K\r\n",
        "From: alice@exemple.fr\r\nSubject: s\r\nMIME-Version: 1.0\r\nContent-Type: multipart/signed; protocol=\"application/pkcs7-signature\"; boundary=\"s\"\r\n\r\n--s\r\nContent-Type: text/plain\r\n\r\nSigné\r\n--s\r\nContent-Type: application/pkcs7-signature\r\n\r\nMIAG\r\n--s--\r\n",
    ];

    private static SignatureApplier Applier() => new(TestPolicy.Policy, new ProcessedStamp(TestPolicy.Secret), new SignatureApplierOptions());

    /// <summary>Exécute le moteur avec un budget de temps ; renvoie la durée, ou lève si le budget est dépassé.</summary>
    private static TimeSpan Run(byte[] raw, TimeSpan budget)
    {
        (List<HeaderField> headers, byte[] body) = SignatureApplier.Split(raw);
        var envelope = new MessageEnvelope { MailFrom = "alice@exemple.fr" };
        envelope.Recipients.Add("x@externe.example");
        var watch = Stopwatch.StartNew();
        Task work = Task.Run(() =>
        {
            try
            {
                ApplyResult result = Applier().Apply(headers, body, envelope);
                if (result.NewBody is not null)
                {
                    // Un message modifié doit rester un message MIME lisible.
                    using var stream = new System.IO.MemoryStream(SignatureApplier.Rewrite(headers, body, result));
                    _ = MimeKit.MimeMessage.Load(stream);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not InsufficientExecutionStackException)
            {
                // toléré : le milter transmet alors le message inchangé (fail-open)
            }
        });
        Assert.True(work.Wait(budget), "Budget dépassé (" + budget.TotalSeconds + " s) : le module bloquerait le message.");
        return watch.Elapsed;
    }

    private static byte[] Mutate(byte[] seed, Random random)
    {
        var data = new List<byte>(seed);
        int operations = random.Next(1, 6);
        for (int i = 0; i < operations && data.Count > 0; i++)
        {
            int at = random.Next(data.Count);
            switch (random.Next(9))
            {
                case 0: data[at] = (byte)random.Next(256); break;                                   // octet aléatoire
                case 1: data.RemoveRange(at, Math.Min(random.Next(1, 40), data.Count - at)); break;   // suppression
                case 2: data.InsertRange(at, data.Skip(at).Take(random.Next(1, 200)).ToList()); break; // duplication
                case 3: data.InsertRange(at, Encoding.ASCII.GetBytes("\r\n--b1\r\n")); break;          // frontière parasite
                case 4: data.InsertRange(at, Encoding.ASCII.GetBytes("\r\nContent-Type: multipart/mixed; boundary=\"\"\r\n")); break;
                case 5: data.RemoveRange(at, data.Count - at); break;                                  // troncature
                case 6: data.InsertRange(at, Enumerable.Repeat((byte)'x', random.Next(1000, 5000))); break; // ligne très longue
                case 7: data.InsertRange(at, new byte[] { 0, 0xC3, 0x28, 0xFF, 0xFE }); break;          // NUL, UTF-8 invalide
                default: data.InsertRange(at, Encoding.ASCII.GetBytes("=?utf-8?B?" + new string('A', random.Next(1, 300)) + "?=")); break;
            }
        }

        return [.. data];
    }

    [Fact]
    public void Deux_mille_messages_malformes_sans_blocage()
    {
        var random = new Random(20261118);
        TimeSpan slowest = TimeSpan.Zero;
        for (int i = 0; i < 2000; i++)
        {
            byte[] seed = Encoding.UTF8.GetBytes(Seeds[i % Seeds.Length]);
            TimeSpan elapsed = Run(Mutate(seed, random), Budget);
            slowest = elapsed > slowest ? elapsed : slowest;
        }

        Assert.True(slowest < Budget, "Cas le plus lent : " + slowest.TotalMilliseconds + " ms");
    }

    [Theory]
    [InlineData(50)]
    [InlineData(1000)]
    [InlineData(5000)]
    public void Imbrication_extreme_sans_plantage(int depth)
    {
        var body = new StringBuilder();
        for (int i = 0; i < depth; i++)
        {
            body.Append("--n").Append(i).Append("\r\nContent-Type: multipart/mixed; boundary=\"n").Append(i + 1).Append("\"\r\n\r\n");
        }

        body.Append("--n").Append(depth).Append("\r\nContent-Type: text/html\r\n\r\n<p>Fond</p>\r\n");
        for (int i = depth; i >= 0; i--)
        {
            body.Append("--n").Append(i).Append("--\r\n");
        }

        string raw = "From: alice@exemple.fr\r\nSubject: s\r\nMIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=\"n0\"\r\n\r\n" + body;
        Run(Encoding.ASCII.GetBytes(raw), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Milliers_de_parties_et_d_en_tetes_sans_blocage()
    {
        var parts = new StringBuilder();
        for (int i = 0; i < 5000; i++)
        {
            parts.Append("--p\r\nContent-Type: text/plain\r\n\r\nPartie ").Append(i).Append("\r\n");
        }

        string many = "From: alice@exemple.fr\r\nSubject: s\r\nMIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=\"p\"\r\n\r\n" + parts + "--p--\r\n";
        Run(Encoding.ASCII.GetBytes(many), TimeSpan.FromSeconds(10));

        string headers = "From: alice@exemple.fr\r\n" + string.Concat(Enumerable.Range(0, 20000).Select(i => "X-H" + i + ": v\r\n")) + "Content-Type: text/html\r\n\r\n<p>Bonjour</p>\r\n";
        Run(Encoding.ASCII.GetBytes(headers), TimeSpan.FromSeconds(10));
    }
}
