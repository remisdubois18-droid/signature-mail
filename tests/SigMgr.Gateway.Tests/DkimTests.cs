using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using MimeKit.Cryptography;
using SigMgr.Gateway;
using Xunit;

namespace SigMgr.Gateway.Tests;

/// <summary>
/// Signature DKIM de la passerelle (RFC 6376), contrôlée par le vérificateur indépendant de MimeKit.
/// Le test de bout en bout (tools/gateway-e2e.sh) la contrôle aussi avec dkimpy, après passage par Postfix.
/// </summary>
public sealed class DkimTests : IDisposable
{
    private readonly string store = Path.Combine(Path.GetTempPath(), "sigmgr-dkim-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string> dns = new(StringComparer.OrdinalIgnoreCase);
    private readonly DkimSigningService service;

    public DkimTests()
    {
        (DkimKey key, string txt) = DkimKeyStore.Generate(store, "exemple.fr", "sigmgr-gw1");
        dns[key.DnsName] = txt;
        service = new DkimSigningService(DkimKeyStore.LoadAll(store));
    }

    public void Dispose()
    {
        service.Dispose();
        try
        {
            Directory.Delete(store, recursive: true);
        }
        catch (IOException)
        {
            // best effort
        }
    }

    /// <summary>Résolveur DNS simulé : renvoie l'enregistrement TXT publié pour le sélecteur.</summary>
    private sealed class FakeDns(Dictionary<string, string> records) : IDnsResolver
    {
        public DnsTxtResponse QueryTxt(string domain, CancellationToken cancellationToken = default) =>
            records.TryGetValue(domain, out string? value) ? new DnsTxtResponse([value]) : throw new InvalidOperationException("NXDOMAIN " + domain);

        public Task<DnsTxtResponse> QueryTxtAsync(string domain, CancellationToken cancellationToken = default) => Task.FromResult(QueryTxt(domain, cancellationToken));
    }

    private SignatureApplier Applier(DkimSigningService? dkim = null) =>
        new(TestPolicy.Policy, new ProcessedStamp(TestPolicy.Secret), new SignatureApplierOptions(), dkim ?? service);

    private static MimeMessage Final(RawMail mail, ApplyResult result) => mail.After(result).Parse();

    /// <summary>Valeur d'une balise DKIM, replis et espaces retirés.</summary>
    private static string Tag(string value, string name)
    {
        string compact = new(value.Where(c => !char.IsWhiteSpace(c)).ToArray());
        string? tag = compact.Split(';').FirstOrDefault(t => t.StartsWith(name + "=", StringComparison.Ordinal));
        return tag is null ? string.Empty : tag[(name.Length + 1)..];
    }

    /// <summary>Vérifie la première signature DKIM du message (celle que nous insérons en tête).</summary>
    private bool Verify(MimeMessage message)
    {
        var verifier = new DkimVerifier(new FakeDns(dns));
        Header header = message.Headers.First(h => h.Id == HeaderId.DkimSignature);
        return verifier.Verify(message, header).Status == DkimSignatureStatus.Pass;
    }

    /// <summary>Signe un message brut tel quel (sans la logique de signature de mail) puis le vérifie.</summary>
    private bool SignAndVerifyRaw(string raw, DkimSigningService? with = null)
    {
        var mail = new RawMail(raw);
        string? value = (with ?? service).Sign(mail.Headers, mail.Body);
        Assert.NotNull(value);
        string signed = "DKIM-Signature: " + value!.Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\n" + raw;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(signed));
        return Verify(MimeMessage.Load(stream));
    }

    [Fact]
    public void Message_modifie_signe_et_signature_valide()
    {
        var mail = new RawMail("From: Alice Martin <alice@exemple.fr>\nTo: client@externe.example\nSubject: Devis\nMessage-ID: <d1@exemple.fr>\nDate: Tue, 17 Nov 2026 10:00:00 +0100\nMIME-Version: 1.0\nContent-Type: text/html; charset=utf-8\n\n<p>Bonjour</p>\n");
        ApplyResult result = Applier().Apply(mail.Headers, mail.Body, mail.Envelope);

        Assert.Equal(ApplyOutcome.Inserted, result.Outcome);
        HeaderChange dkim = Assert.Single(result.HeaderChanges, c => c.Name == "DKIM-Signature");
        Assert.True(dkim.Prepend);
        Assert.Equal("exemple.fr", Tag(dkim.Value!, "d"));
        Assert.Equal("sigmgr-gw1", Tag(dkim.Value!, "s"));
        Assert.Equal("relaxed/relaxed", Tag(dkim.Value!, "c"));
        Assert.Equal("from:subject:date:to:message-id:mime-version:content-type:content-transfer-encoding:from", Tag(dkim.Value!, "h"));
        Assert.DoesNotContain("x-sigmgr-processed", dkim.Value, StringComparison.OrdinalIgnoreCase);
        Assert.All(dkim.Value!.Split('\n'), line => Assert.True(line.Length <= 78, line));
        Assert.True(Verify(Final(mail, result)));
    }

    [Fact]
    public void Message_non_modifie_aussi_signe()
    {
        var mail = new RawMail("From: Robot <noreply@exemple.fr>\nTo: x@externe.example\nSubject: Notification\nMessage-ID: <d2@exemple.fr>\nContent-Type: text/plain\n\nBonjour\n");
        ApplyResult result = Applier().Apply(mail.Headers, mail.Body, mail.Envelope);
        Assert.Equal(ApplyOutcome.SkippedNoSignatureRule, result.Outcome);
        Assert.True(Verify(Final(mail, result)));
    }

    [Fact]
    public void Corps_altere_apres_signature_detecte()
    {
        var mail = new RawMail("From: Alice Martin <alice@exemple.fr>\nTo: client@externe.example\nSubject: Devis\nMessage-ID: <d3@exemple.fr>\nContent-Type: text/plain; charset=utf-8\n\nBonjour\n");
        ApplyResult result = Applier().Apply(mail.Headers, mail.Body, mail.Envelope);
        MimeMessage message = Final(mail, result);
        ((TextPart)message.Body!).Text = "Corps falsifié";
        Assert.False(Verify(message));
    }

    [Fact]
    public void Ajout_d_un_second_from_detecte_par_la_sur_signature()
    {
        var mail = new RawMail("From: Alice Martin <alice@exemple.fr>\nTo: client@externe.example\nSubject: Devis\nMessage-ID: <d4@exemple.fr>\nContent-Type: text/plain\n\nBonjour\n");
        ApplyResult result = Applier().Apply(mail.Headers, mail.Body, mail.Envelope);
        MimeMessage message = Final(mail, result);
        message.Headers.Add("From", "Usurpateur <pdg@exemple.fr>");
        Assert.False(Verify(message));
    }

    [Fact]
    public void Signature_amont_conservee_et_la_notre_placee_avant()
    {
        var mail = new RawMail("DKIM-Signature: v=1; a=rsa-sha256; d=exemple.fr; s=amont; h=from; bh=AAAA; b=BBBB\nFrom: Alice Martin <alice@exemple.fr>\nTo: client@externe.example\nSubject: Devis\nMessage-ID: <d5@exemple.fr>\nContent-Type: text/html; charset=utf-8\n\n<p>Bonjour</p>\n");
        ApplyResult result = Applier().Apply(mail.Headers, mail.Body, mail.Envelope);
        MimeMessage message = Final(mail, result);
        Header[] signatures = message.Headers.Where(h => h.Id == HeaderId.DkimSignature).ToArray();
        Assert.Equal(2, signatures.Length);
        Assert.Contains("s=sigmgr-gw1", signatures[0].Value, StringComparison.Ordinal);
        Assert.True(Verify(message));
    }

    [Theory]
    [InlineData("Bonjour   tout \t le monde  \r\nligne 2\t\r\n\r\n\r\n")] // espaces internes et finaux, lignes vides finales
    [InlineData("Sans fin de ligne")]
    [InlineData("\r\n\r\n")] // corps vide une fois canonicalisé
    [InlineData("")]
    [InlineData("  indentée\r\n\r\n  \r\nfin\r\n")] // ligne blanche faite d'espaces au milieu
    public void Canonicalisation_du_corps_conforme(string body)
    {
        Assert.True(SignAndVerifyRaw("From: alice@exemple.fr\r\nTo: x@externe.example\r\nSubject: s\r\n\r\n" + body));
    }

    [Fact]
    public void En_tetes_replies_et_occurrences_multiples_signes()
    {
        string raw = "From: \"Alice\r\n Martin\" <alice@exemple.fr>\r\nTo: a@externe.example\r\nTo: b@externe.example\r\nSubject:   Un   sujet\r\n\t sur deux lignes   \r\nContent-Type: text/plain;\r\n charset=utf-8\r\n\r\nBonjour\r\n";
        var mail = new RawMail(raw);
        string value = service.Sign(mail.Headers, mail.Body)!;
        Assert.Equal("from:subject:to:to:content-type:from", Tag(value, "h"));
        Assert.True(SignAndVerifyRaw(raw));
    }

    [Theory]
    [InlineData(997, new[] { 997 })]
    [InlineData(998, new[] { 998 })]
    [InlineData(999, new[] { 998, 2 })]
    [InlineData(1995, new[] { 998, 998 })]
    [InlineData(1996, new[] { 998, 998, 2 })]
    [InlineData(5000, new[] { 998, 998, 998, 998, 998, 15 })]
    public void Lignes_longues_coupees_comme_postfix(int length, int[] expected)
    {
        byte[] body = Encoding.ASCII.GetBytes(new string('a', length) + "\r\nfin\r\n");
        string[] lines = Encoding.ASCII.GetString(DkimSigningService.AsEmitted(body, 998)).Split("\r\n");
        Assert.Equal([.. expected, 3, 0], lines.Select(l => l.Length));
        Assert.All(lines.Skip(1).Take(expected.Length - 1), l => Assert.StartsWith(" a", l, StringComparison.Ordinal));
        byte[] shortBody = Encoding.ASCII.GetBytes("court\r\n");
        Assert.Same(shortBody, DkimSigningService.AsEmitted(shortBody, 998));
    }

    [Fact]
    public void Signature_calculee_sur_le_message_tel_que_postfix_l_emet()
    {
        string head = "From: alice@exemple.fr\r\nTo: x@externe.example\r\nSubject: s\r\n\r\n";
        string body = "Debut\r\n" + new string('x', 2500) + "\r\nFin\r\n";
        var mail = new RawMail(head + body);
        string value = service.Sign(mail.Headers, mail.Body)!;
        string header = "DKIM-Signature: " + value.Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\n";
        byte[] emitted = DkimSigningService.AsEmitted(Encoding.ASCII.GetBytes(body), 998);
        using var wrapped = new MemoryStream(Encoding.ASCII.GetBytes(header + head).Concat(emitted).ToArray());
        using var original = new MemoryStream(Encoding.ASCII.GetBytes(header + head + body));
        Assert.True(Verify(MimeMessage.Load(wrapped)));
        Assert.False(Verify(MimeMessage.Load(original)));
        Assert.Same(mail.Body, DkimSigningService.AsEmitted(mail.Body, 0));
    }

    [Fact]
    public void En_tete_trop_long_exclu_et_from_trop_long_refuse()
    {
        var longSubject = new RawMail("From: alice@exemple.fr\r\nSubject: " + new string('s', 1200) + "\r\nTo: x@externe.example\r\n\r\nBonjour\r\n");
        Assert.Equal("from:to:from", Tag(service.Sign(longSubject.Headers, longSubject.Body)!, "h"));
        var longFrom = new RawMail("From: \"" + new string('n', 1200) + "\" <alice@exemple.fr>\r\nSubject: s\r\n\r\nBonjour\r\n");
        Assert.Throws<InvalidOperationException>(() => service.Sign(longFrom.Headers, longFrom.Body));
    }

    [Fact]
    public void Sous_domaine_signe_par_le_domaine_parent()
    {
        string raw = "From: alice@paris.exemple.fr\r\nSubject: s\r\n\r\nBonjour\r\n";
        Assert.Equal("exemple.fr", Tag(service.Sign(new RawMail(raw).Headers, new RawMail(raw).Body)!, "d"));
        Assert.True(SignAndVerifyRaw(raw));
    }

    [Fact]
    public void Domaine_sans_cle_ou_from_multiple_non_signe()
    {
        var mail = new RawMail("From: Inconnu <x@ailleurs.example>\nTo: y@externe.example\nSubject: s\nContent-Type: text/plain\n\nBonjour\n");
        ApplyResult result = Applier().Apply(mail.Headers, mail.Body, mail.Envelope);
        Assert.DoesNotContain(result.HeaderChanges, c => c.Name == "DKIM-Signature");

        var twoFrom = new RawMail("From: a@exemple.fr\nFrom: b@exemple.fr\nSubject: s\n\nBonjour\n");
        Assert.Null(service.Sign(twoFrom.Headers, twoFrom.Body));
        var tld = new RawMail("From: a@fr\nSubject: s\n\nBonjour\n");
        Assert.Null(service.Sign(tld.Headers, tld.Body));
    }

    [Fact]
    public void Domaine_expediteur_sans_cle_message_modifie_laisse_intact()
    {
        // DKIM activé mais aucune clé pour exemple.fr : la signature d'Alice serait ajoutée sans DKIM valide (échec DMARC
        // probable) ; le message part donc intact, comme pour une clé inutilisable.
        string empty = Path.Combine(store, "vide");
        Directory.CreateDirectory(empty);
        using var dkim = new DkimSigningService(DkimKeyStore.LoadAll(empty));
        Assert.DoesNotContain("exemple.fr", dkim.Domains);
        var mail = new RawMail("From: Alice Martin <alice@exemple.fr>\nTo: client@externe.example\nSubject: s\nMessage-ID: <d8@exemple.fr>\nContent-Type: text/html; charset=utf-8\n\n<p>Bonjour</p>\n");
        ApplyResult result = Applier(dkim).Apply(mail.Headers, mail.Body, mail.Envelope);
        Assert.Equal(ApplyOutcome.SkippedDkimFailure, result.Outcome);
        Assert.Null(result.NewBody);
        Assert.Contains("aucune clé DKIM", result.Detail, StringComparison.Ordinal);
        Assert.Equal(ProcessedStamp.HeaderName, Assert.Single(result.HeaderChanges).Name);
    }

    [Fact]
    public void Cle_inutilisable_message_laisse_intact()
    {
        string broken = Path.Combine(store, "dkim", "casse.example");
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken, "s1.pem"), "-----BEGIN PRIVATE KEY-----\nAAAA\n-----END PRIVATE KEY-----\n");
        using RSA small = RSA.Create(1024);
        string weak = Path.Combine(store, "dkim", "faible.example");
        Directory.CreateDirectory(weak);
        File.WriteAllText(Path.Combine(weak, "s1.pem"), small.ExportPkcs8PrivateKeyPem());

        using var dkim = new DkimSigningService(DkimKeyStore.LoadAll(store));
        Assert.Contains("casse.example", dkim.UnusableKeys.Keys);
        Assert.Contains("faible.example", dkim.UnusableKeys.Keys);
        Assert.Contains("exemple.fr", dkim.Domains);

        // Alice (exemple.fr) reçoit sa signature ; un expéditeur d'un domaine à clé inutilisable : rien n'est modifié.
        var ok = new RawMail("From: Alice Martin <alice@exemple.fr>\nTo: client@externe.example\nSubject: s\nMessage-ID: <d6@exemple.fr>\nContent-Type: text/html; charset=utf-8\n\n<p>Bonjour</p>\n");
        Assert.Equal(ApplyOutcome.Inserted, Applier(dkim).Apply(ok.Headers, ok.Body, ok.Envelope).Outcome);
        var mail = new RawMail("From: x@casse.example\nTo: client@externe.example\nSubject: s\nMessage-ID: <d7@casse.example>\nContent-Type: text/plain\n\nBonjour\n");
        ApplyResult result = Applier(dkim).Apply(mail.Headers, mail.Body, mail.Envelope);
        Assert.Equal(ApplyOutcome.SkippedDkimFailure, result.Outcome);
        Assert.Null(result.NewBody);
        Assert.Equal(ProcessedStamp.HeaderName, Assert.Single(result.HeaderChanges).Name);
    }

    [Fact]
    public void Cle_pkcs1_reprise_d_un_autre_outil_acceptee()
    {
        using RSA rsa = RSA.Create(2048);
        string directory = Path.Combine(store, "dkim", "repris.example");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "ancien.pem"), rsa.ExportRSAPrivateKeyPem());
        using var dkim = new DkimSigningService(DkimKeyStore.LoadAll(store));
        Assert.Contains("repris.example", dkim.Domains);
        Assert.Equal(DkimKeyStore.DnsTxtValue(new DkimKey("repris.example", "ancien", Path.Combine(directory, "ancien.pem"))), "v=DKIM1; k=rsa; p=" + Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()));
    }

    [Fact]
    public void Rotation_cle_en_attente_puis_activation_rechargee_a_chaud()
    {
        var events = new List<SigMgr.Gateway.Milter.GatewayEvent>();
        using var provider = new DkimProvider(store, events.Add);
        Assert.True(provider.Reload());
        Assert.False(provider.Reload());
        Assert.Equal("sigmgr-gw1", Tag(SignWith(provider.Current!), "s"));

        // Deuxième clé : refusée sans --rotate, créée « en attente » avec, sans effet sur la signature.
        Assert.Throws<InvalidOperationException>(() => DkimKeyStore.Generate(store, "exemple.fr", "sigmgr-gw2"));
        (DkimKey next, string txt) = DkimKeyStore.Generate(store, "exemple.fr", "sigmgr-gw2", rotate: true);
        Assert.True(next.IsPending);
        Assert.Throws<InvalidOperationException>(() => DkimKeyStore.Generate(store, "exemple.fr", "sigmgr-gw3", rotate: true));
        Assert.Equal(["sigmgr-gw1", "sigmgr-gw2"], DkimKeyStore.ListWithPending(store).Select(k => k.Selector));
        Assert.False(provider.Reload());

        // Activation (après publication DNS) : la nouvelle clé signe, l'ancienne est rangée.
        dns[next.DnsName] = txt;
        (DkimKey activated, DkimKey? retired) = DkimKeyStore.Activate(store, "exemple.fr");
        Assert.Equal("sigmgr-gw2", activated.Selector);
        Assert.Equal("sigmgr-gw1", retired!.Selector);
        Assert.True(File.Exists(retired.PrivateKeyPath));
        Assert.True(provider.Reload());
        Assert.Equal("sigmgr-gw2", Tag(SignWith(provider.Current!), "s"));
        Assert.True(SignAndVerifyRaw("From: alice@exemple.fr\r\nSubject: s\r\n\r\nBonjour\r\n", provider.Current));

        // Un sélecteur ne se réutilise jamais ; pas d'activation sans clé en attente.
        Assert.Throws<InvalidOperationException>(() => DkimKeyStore.Generate(store, "exemple.fr", "sigmgr-gw1", rotate: true));
        Assert.Throws<InvalidOperationException>(() => DkimKeyStore.Activate(store, "exemple.fr"));
        Assert.Contains(events, e => e.Event == "dkim" && e.Detail!.Contains("exemple.fr (sigmgr-gw2)", StringComparison.Ordinal));
    }

    [Fact]
    public void Selecteur_par_defaut_unique_et_valide()
    {
        string a = DkimKeyStore.DefaultSelector(new DateTimeOffset(2026, 11, 17, 0, 0, 0, TimeSpan.Zero));
        Assert.Matches("^sigmgr-202611-[0-9a-f]{4}$", a);
        DkimKeyStore.Generate(store, "autre.example", a);
    }

    private static string SignWith(DkimSigningService dkim)
    {
        var mail = new RawMail("From: alice@exemple.fr\r\nSubject: s\r\n\r\nBonjour\r\n");
        return dkim.Sign(mail.Headers, mail.Body)!;
    }

    [Fact]
    public void Generation_de_cle_et_enregistrement_dns()
    {
        IReadOnlyList<DkimKey> keys = DkimKeyStore.LoadAll(store);
        DkimKey key = Assert.Single(keys);
        Assert.Equal("sigmgr-gw1._domainkey.exemple.fr", key.DnsName);
        Assert.StartsWith("v=DKIM1; k=rsa; p=", DkimKeyStore.DnsTxtValue(key), StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => DkimKeyStore.Generate(store, "exemple.fr", "sigmgr-gw1"));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(key.PrivateKeyPath));
        }
    }

    [Theory]
    [InlineData("exemple..fr", "s1")]
    [InlineData("exemple.fr", "Avec Espace")]
    [InlineData("../evasion", "s1")]
    [InlineData("exemple.fr", "../s")]
    public void Domaine_ou_selecteur_invalide_refuse(string domain, string selector)
    {
        Assert.ThrowsAny<ArgumentException>(() => DkimKeyStore.Generate(store, domain, selector));
    }
}
