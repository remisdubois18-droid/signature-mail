using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using SigMgr.Server.Security;
using SigMgr.Server.Workspace;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>Briques de sécurité du mode serveur, testées seules.</summary>
public sealed class SecurityUnitTests
{
    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 19, 8, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void Mot_de_passe_hache_pbkdf2_600000_iterations_et_verifie()
    {
        string hash = PasswordHasher.Hash("ma phrase de passe");
        string[] parts = hash.Split('$');
        Assert.Equal("pbkdf2-sha256", parts[0]);
        Assert.Equal("600000", parts[1]);
        Assert.Equal(16, Convert.FromBase64String(parts[2]).Length);
        Assert.Equal(32, Convert.FromBase64String(parts[3]).Length);
        Assert.True(PasswordHasher.Verify("ma phrase de passe", hash));
        Assert.False(PasswordHasher.Verify("ma phrase de pass", hash));
        Assert.NotEqual(hash, PasswordHasher.Hash("ma phrase de passe"));

        Assert.False(PasswordHasher.Verify("x", null));
        Assert.False(PasswordHasher.Verify("x", "md5$1$a$b"));
        Assert.False(PasswordHasher.Verify("ma phrase de passe", string.Join('$', parts[0], "1000", parts[2], parts[3])));
        Assert.False(PasswordHasher.Verify("ma phrase de passe", string.Join('$', parts[0], parts[1], parts[2], "AAAA")));
    }

    [Theory]
    [InlineData("court", "admin", true)]
    [InlineData("aaaaaaaaaaaaaa", "admin", true)]
    [InlineData("admin-admin-2026", "admin", true)]
    [InlineData("le chat dort au soleil", "admin", false)]
    public void Regle_de_mot_de_passe(string password, string login, bool refused) =>
        Assert.Equal(refused, PasswordHasher.Problem(password, login) is not null);

    [Fact]
    public void Session_expire_apres_inactivite_et_au_plus_tard_apres_douze_heures()
    {
        var clock = new ManualClock();
        var sessions = new SessionManager(clock);
        (string token, AdminSession session) = sessions.Create("id1", "admin", "Admin");
        Assert.Same(session, sessions.Find(token));
        Assert.Null(sessions.Find(token + "x"));
        Assert.Null(sessions.Find(null));

        clock.Now += TimeSpan.FromMinutes(59);
        Assert.NotNull(sessions.Find(token));
        clock.Now += TimeSpan.FromMinutes(61);
        Assert.Null(sessions.Find(token));

        (string active, _) = sessions.Create("id1", "admin", "Admin");
        for (int i = 0; i < 13; i++)
        {
            clock.Now += TimeSpan.FromMinutes(55);
            Assert.NotNull(sessions.Find(active));
        }

        clock.Now += TimeSpan.FromMinutes(55);
        Assert.Null(sessions.Find(active));

        (string a, AdminSession keep) = sessions.Create("id2", "b", "B");
        (string b, _) = sessions.Create("id2", "b", "B");
        sessions.RemoveAdmin("id2", keep);
        Assert.NotNull(sessions.Find(a));
        Assert.Null(sessions.Find(b));
        Assert.NotEqual(keep.Csrf, sessions.Create("id2", "b", "B").Session.Csrf);
    }

    [Fact]
    public void Trop_d_essais_depuis_une_adresse_bloques_quinze_minutes()
    {
        var clock = new ManualClock();
        var limiter = new AttemptLimiter(clock);
        IPAddress ip = IPAddress.Parse("10.0.0.5");
        for (int i = 0; i < AttemptLimiter.MaxFailures; i++)
        {
            Assert.False(limiter.IsBlocked(ip));
            limiter.Failure(ip);
        }

        Assert.True(limiter.IsBlocked(ip));
        Assert.True(limiter.IsBlocked(ip.MapToIPv6()));
        Assert.False(limiter.IsBlocked(IPAddress.Parse("10.0.0.6")));
        clock.Now += AttemptLimiter.Window;
        Assert.False(limiter.IsBlocked(ip));
    }

    [Fact]
    public void Certificat_auto_signe_utilisable_pour_un_serveur()
    {
        using X509Certificate2 created = ConsoleCertificate.CreateSelfSigned(["srv01", "srv01.exemple.local", "localhost"], [IPAddress.Parse("192.0.2.10")], DateTimeOffset.UtcNow);
        using X509Certificate2 certificate = ConsoleCertificate.Load(ConsoleCertificate.Export(created), null, DateTimeOffset.UtcNow);
        Assert.True(certificate.HasPrivateKey);
        Assert.True(ConsoleCertificate.IsSelfSigned(certificate));
        Assert.Contains("CN=srv01.exemple.local", certificate.Subject, StringComparison.Ordinal);
        X509SubjectAlternativeNameExtension san = certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single();
        Assert.Equal(["srv01", "srv01.exemple.local", "localhost"], san.EnumerateDnsNames().ToArray());
        Assert.Contains(IPAddress.Parse("192.0.2.10"), san.EnumerateIPAddresses());
        Assert.Contains(certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single().EnhancedKeyUsages.Cast<Oid>(), o => o.Value == "1.3.6.1.5.5.7.3.1");
        Assert.True(certificate.NotAfter > DateTime.UtcNow.AddYears(9));

        string thumbprint = ConsoleCertificate.Thumbprint(certificate);
        Assert.Matches("^([0-9A-F]{2}:){31}[0-9A-F]{2}$", thumbprint);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(certificate.RawData)), thumbprint.Replace(":", string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void Certificat_importe_verifie_et_conserve()
    {
        string root = Path.Combine(Path.GetTempPath(), "sigmgr-cert-" + Guid.NewGuid().ToString("N"));
        var layout = new ServerLayout(root);
        using X509Certificate2 source = ConsoleCertificate.CreateSelfSigned(["console.exemple.local"], [], DateTimeOffset.UtcNow);
        byte[] withPassword = source.Export(X509ContentType.Pkcs12, "secret-pfx");
        Assert.Throws<ArgumentException>(() => ConsoleCertificate.Import(layout, withPassword, "mauvais"));
        Assert.Throws<ArgumentException>(() => ConsoleCertificate.Import(layout, source.Export(X509ContentType.Cert), null));
        string thumbprint = ConsoleCertificate.Import(layout, withPassword, "secret-pfx");
        Assert.Equal(ConsoleCertificate.Thumbprint(source), thumbprint);

        using X509Certificate2 loaded = ConsoleCertificate.LoadOrCreate(layout, new ServerSettings(), _ => { });
        Assert.Equal(thumbprint, ConsoleCertificate.Thumbprint(loaded));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(layout.CertificateFile));
        }

        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void Sauvegarde_dangereuse_refusee_a_la_restauration()
    {
        string root = Path.Combine(Path.GetTempPath(), "sigmgr-restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string Zip(string name, params string[] entries)
        {
            string path = Path.Combine(root, name);
            using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (string entry in entries)
            {
                using StreamWriter writer = new(zip.CreateEntry(entry).Open());
                writer.Write("{}");
            }

            return path;
        }

        string data = Path.Combine(root, "donnees");
        Assert.Throws<InvalidDataException>(() => BackupManager.Restore(Zip("evasion.zip", "workspace.json", "../../evasion.txt"), data));
        Assert.Throws<InvalidDataException>(() => BackupManager.Restore(Zip("absolu.zip", "workspace.json", "/etc/evasion"), data));
        Assert.Throws<InvalidDataException>(() => BackupManager.Restore(Zip("autre.zip", "autre.json"), data));
        Assert.False(Directory.Exists(data));
        Assert.False(File.Exists(Path.Combine(Path.GetTempPath(), "evasion.txt")));
        Assert.Null(BackupManager.Restore(Zip("bonne.zip", "workspace.json", "securite/administrateurs.json"), data));
        Assert.True(File.Exists(Path.Combine(data, "securite", "administrateurs.json")));
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void Restauration_interrompue_remet_les_donnees_d_origine()
    {
        string root = Path.Combine(Path.GetTempPath(), "sigmgr-swap-" + Guid.NewGuid().ToString("N"));
        string data = Path.Combine(root, "donnees");
        string staging = Path.Combine(root, "donnees-restauration");
        Directory.CreateDirectory(data);
        Directory.CreateDirectory(staging);
        File.WriteAllText(Path.Combine(data, "workspace.json"), "actuel");
        File.WriteAllText(Path.Combine(staging, "workspace.json"), "restaure");

        // La mise de côté réussit, la bascule de la copie restaurée échoue (disque, antivirus, fichier verrouillé…).
        int calls = 0;
        void FailingMove(string from, string to)
        {
            if (++calls == 2)
            {
                throw new IOException("échec simulé");
            }

            Directory.Move(from, to);
        }

        IOException error = Assert.Throws<IOException>(() => BackupManager.Swap(staging, data, "t", FailingMove));
        Assert.Contains("remises en place", error.Message, StringComparison.Ordinal);
        Assert.Equal("actuel", File.ReadAllText(Path.Combine(data, "workspace.json")));
        Assert.Equal("restaure", File.ReadAllText(Path.Combine(staging, "workspace.json")));
        Assert.False(Directory.Exists(data + "-avant-restauration-t"));

        // Remise en place impossible elle aussi : le message dit où sont les données d'origine.
        int calls2 = 0;
        void BothFail(string from, string to)
        {
            if (++calls2 >= 2)
            {
                throw new IOException("échec simulé " + calls2);
            }

            Directory.Move(from, to);
        }

        IOException stuck = Assert.Throws<IOException>(() => BackupManager.Swap(staging, data, "v", BothFail));
        Assert.Contains(data + "-avant-restauration-v", stuck.Message, StringComparison.Ordinal);
        Directory.Move(data + "-avant-restauration-v", data);

        // Bascule normale : données d'origine mises de côté, copie restaurée en place.
        Assert.Equal(data + "-avant-restauration-u", BackupManager.Swap(staging, data, "u", Directory.Move));
        Assert.Equal("restaure", File.ReadAllText(Path.Combine(data, "workspace.json")));
        Assert.Equal("actuel", File.ReadAllText(Path.Combine(data + "-avant-restauration-u", "workspace.json")));
        Directory.Delete(root, recursive: true);
    }

    [Theory]
    [InlineData("console", true)]
    [InlineData("console.exemple.local", true)]
    [InlineData("192.168.1.20", true)]
    [InlineData("[::1]", true)]
    [InlineData("-console", false)]
    [InlineData("console exemple", false)]
    [InlineData("console/x", false)]
    [InlineData("", false)]
    public void Noms_de_serveur(string name, bool valid) => Assert.Equal(valid, ServerLayout.IsValidHostName(name));

    [Fact]
    public void Codes_aleatoires_lisibles()
    {
        string key = WorkspaceStore.RandomCode(6);
        Assert.Matches("^([A-HJ-NP-Z2-9]{4}-){5}[A-HJ-NP-Z2-9]{4}$", key);
        Assert.NotEqual(key, WorkspaceStore.RandomCode(6));
        Assert.Equal("ABCD2345", WorkspaceStore.NormalizeCode(" abcd-2345 "));
    }

    [Fact]
    public void Arguments_du_mode_serveur()
    {
        ServerOptions run = Program.ParseArguments(["--serveur", "--donnees", "x"]);
        Assert.Equal(ConsoleMode.Serveur, run.Mode);
        Assert.Equal(ServerSettings.DefaultPort, run.Port);
        Assert.Equal(Path.GetFullPath("x"), run.ServerRoot);

        ServerOptions install = Program.ParseArguments(["--installer-service", "--port", "443", "--nom", "signatures.exemple.local", "--nom", "srv01", "--certificat", "c.pfx"]);
        Assert.Equal(ServerCommand.InstallService, install.Command);
        Assert.Equal(443, install.Port);
        Assert.Equal(["signatures.exemple.local", "srv01"], install.Names);
        Assert.Equal("c.pfx", install.CertificateFile);

        Assert.Equal(ServerCommand.UninstallService, Program.ParseArguments(["--desinstaller-service", "--supprimer-donnees"]).Command);
        Assert.Equal(ServerCommand.Restore, Program.ParseArguments(["--restaurer", "s.zip"]).Command);
        Assert.Equal(ServerCommand.ImportCertificate, Program.ParseArguments(["--importer-certificat", "c.pfx"]).Command);
        Assert.Equal(ConsoleMode.Poste, Program.ParseArguments([]).Mode);
        Assert.Equal(5080, Program.ParseArguments([]).Port);
        Assert.Throws<ArgumentException>(() => Program.ParseArguments(["--nom", "mauvais nom"]));
        Assert.Throws<ArgumentException>(() => Program.ParseArguments(["--donnees"]));
    }
}
