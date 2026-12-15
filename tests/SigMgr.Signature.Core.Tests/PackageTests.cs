using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using SigMgr.Signature.Core.Packaging;
using Xunit;

namespace SigMgr.Signature.Core.Tests;

public sealed class PackageTests : IDisposable
{
    private const string Installation = "inst-test-01";
    private readonly string workDir = Path.Combine(Path.GetTempPath(), "sigmgr-tests-" + Guid.NewGuid().ToString("N"));
    private readonly ECDsa signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly PackagePolicy policy;

    public PackageTests()
    {
        Directory.CreateDirectory(workDir);
        policy = new PackagePolicy(Installation, new[] { PackageWriter.ExportTrustedKey(signingKey, "k1") });
    }

    public void Dispose()
    {
        signingKey.Dispose();
        try
        {
            Directory.Delete(workDir, recursive: true);
        }
        catch (IOException)
        {
            // Nettoyage best effort.
        }
    }

    private static Dictionary<string, byte[]> SampleFiles() => new()
    {
        ["data/assignments.json"] = Encoding.UTF8.GetBytes("{\"alice@exemple.fr\":\"v1\"}"),
        ["data/variants/v1.html"] = Encoding.UTF8.GetBytes("<p>Alice</p>"),
    };

    private string Build(long version, string? installation = null, ECDsa? key = null, string keyId = "k1")
    {
        string dir = Path.Combine(workDir, "pkg-" + Guid.NewGuid().ToString("N"));
        PackageWriter.Write(dir, installation ?? Installation, version, SampleFiles(), key ?? signingKey, keyId, DateTimeOffset.UtcNow);
        return dir;
    }

    private static void ReplaceManifestByte(string dir)
    {
        string path = Path.Combine(dir, "manifest.json");
        string text = File.ReadAllText(path);
        File.WriteAllText(path, text.Replace("\"version\": 5", "\"version\": 6", StringComparison.Ordinal));
    }

    [Fact]
    public void Paquet_valide_accepte()
    {
        PackageVerificationResult result = PackageVerifier.Verify(Build(5), policy, activeVersion: null);
        Assert.True(result.IsValid, result.Detail);
        Assert.Equal(5, result.Manifest!.Version);
        Assert.Equal(2, result.Manifest.Files.Count);
    }

    [Fact]
    public void Manifeste_modifie_rejete()
    {
        string dir = Build(5);
        ReplaceManifestByte(dir);
        Assert.Equal(PackageRejectionReason.InvalidSignature, PackageVerifier.Verify(dir, policy, null).Reason);
    }

    [Fact]
    public void Fichier_de_donnees_modifie_rejete()
    {
        string dir = Build(5);
        File.WriteAllText(Path.Combine(dir, "data", "variants", "v1.html"), "<p>Pirate</p>");
        PackageVerificationResult result = PackageVerifier.Verify(dir, policy, null);
        Assert.False(result.IsValid);
        Assert.Contains(result.Reason, new[] { PackageRejectionReason.SizeMismatch, PackageRejectionReason.HashMismatch });
    }

    [Fact]
    public void Fichier_meme_taille_contenu_different_rejete()
    {
        string dir = Build(5);
        File.WriteAllText(Path.Combine(dir, "data", "variants", "v1.html"), "<p>Alicx</p>");
        Assert.Equal(PackageRejectionReason.HashMismatch, PackageVerifier.Verify(dir, policy, null).Reason);
    }

    [Fact]
    public void Fichier_manquant_rejete()
    {
        string dir = Build(5);
        File.Delete(Path.Combine(dir, "data", "assignments.json"));
        Assert.Equal(PackageRejectionReason.MissingFile, PackageVerifier.Verify(dir, policy, null).Reason);
    }

    [Fact]
    public void Fichier_non_declare_rejete()
    {
        string dir = Build(5);
        File.WriteAllText(Path.Combine(dir, "data", "intrus.json"), "{}");
        Assert.Equal(PackageRejectionReason.UnexpectedFile, PackageVerifier.Verify(dir, policy, null).Reason);
    }

    [Fact]
    public void Signature_absente_rejetee()
    {
        string dir = Build(5);
        File.Delete(Path.Combine(dir, "manifest.sig"));
        Assert.Equal(PackageRejectionReason.MissingSignature, PackageVerifier.Verify(dir, policy, null).Reason);
    }

    [Fact]
    public void Signature_illisible_rejetee()
    {
        string dir = Build(5);
        File.WriteAllText(Path.Combine(dir, "manifest.sig"), "pas du base64 !");
        Assert.Equal(PackageRejectionReason.InvalidSignature, PackageVerifier.Verify(dir, policy, null).Reason);
    }

    [Fact]
    public void Manifeste_absent_rejete()
    {
        string dir = Build(5);
        File.Delete(Path.Combine(dir, "manifest.json"));
        Assert.Equal(PackageRejectionReason.MissingManifest, PackageVerifier.Verify(dir, policy, null).Reason);
    }

    [Fact]
    public void Cle_inconnue_rejetee()
    {
        using ECDsa other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Equal(PackageRejectionReason.UnknownKey, PackageVerifier.Verify(Build(5, key: other, keyId: "k-inconnue"), policy, null).Reason);
    }

    [Fact]
    public void Cle_connue_mais_mauvaise_cle_privee_rejetee()
    {
        // Un attaquant réutilise l'identifiant d'une clé de confiance avec sa propre clé privée.
        using ECDsa attacker = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Equal(PackageRejectionReason.InvalidSignature, PackageVerifier.Verify(Build(5, key: attacker, keyId: "k1"), policy, null).Reason);
    }

    [Fact]
    public void Autre_installation_rejetee()
    {
        Assert.Equal(PackageRejectionReason.WrongInstallation, PackageVerifier.Verify(Build(5, installation: "autre"), policy, null).Reason);
    }

    [Theory]
    [InlineData(5L)]
    [InlineData(9L)]
    public void Version_non_superieure_rejetee(long active)
    {
        Assert.Equal(PackageRejectionReason.NotNewerThanActive, PackageVerifier.Verify(Build(5), policy, active).Reason);
    }

    [Theory]
    [InlineData("../evasion.json")]
    [InlineData("/etc/passwd")]
    [InlineData("data/../../x")]
    [InlineData(".cache")]
    [InlineData("manifest.json")]
    [InlineData("data\\win.json")]
    [InlineData("")]
    public void Chemin_dangereux_refuse_a_l_ecriture(string path)
    {
        var files = new Dictionary<string, byte[]> { [path] = new byte[] { 1 } };
        Assert.Throws<ArgumentException>(() =>
            PackageWriter.Write(Path.Combine(workDir, "w"), Installation, 1, files, signingKey, "k1", DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Chemin_dangereux_dans_un_manifeste_signe_rejete()
    {
        // Même signé avec une clé de confiance, un chemin d'évasion est refusé à la vérification.
        string dir = Path.Combine(workDir, "manual");
        Directory.CreateDirectory(dir);
        string manifest = "{\"formatVersion\":1,\"installationId\":\"" + Installation + "\",\"version\":3,"
            + "\"issuedAtUtc\":\"2026-11-17T00:00:00+00:00\",\"keyId\":\"k1\","
            + "\"files\":[{\"path\":\"../evasion\",\"sha256\":\"00\",\"size\":1}]}";
        byte[] bytes = Encoding.UTF8.GetBytes(manifest);
        File.WriteAllBytes(Path.Combine(dir, "manifest.json"), bytes);
        File.WriteAllText(Path.Combine(dir, "manifest.sig"), Convert.ToBase64String(signingKey.SignData(bytes, HashAlgorithmName.SHA256)));

        Assert.Equal(PackageRejectionReason.InvalidFilePath, PackageVerifier.Verify(dir, policy, null).Reason);
    }

    [Fact]
    public void Limite_de_taille_appliquee()
    {
        var small = new PackagePolicy(Installation, new[] { PackageWriter.ExportTrustedKey(signingKey, "k1") }) { MaxTotalBytes = 10 };
        Assert.Equal(PackageRejectionReason.TooLarge, PackageVerifier.Verify(Build(5), small, null).Reason);
    }

    [Fact]
    public void Store_active_et_conserve_la_derniere_version_valide()
    {
        var store = new PackageStore(Path.Combine(workDir, "store"));

        string staging1 = store.CreateStagingDirectory();
        PackageWriter.Write(staging1, Installation, 1, SampleFiles(), signingKey, "k1", DateTimeOffset.UtcNow);
        Assert.True(store.Activate(staging1, policy).IsValid);
        Assert.Equal(1, store.ReadActiveVersion());

        // Paquet corrompu : rejeté, la version 1 reste active.
        string staging2 = store.CreateStagingDirectory();
        PackageWriter.Write(staging2, Installation, 2, SampleFiles(), signingKey, "k1", DateTimeOffset.UtcNow);
        File.WriteAllText(Path.Combine(staging2, "data", "assignments.json"), "{}");
        Assert.False(store.Activate(staging2, policy).IsValid);
        Assert.Equal(1, store.ReadActiveVersion());

        // Rejeu d'une version ancienne : rejeté.
        string staging3 = store.CreateStagingDirectory();
        PackageWriter.Write(staging3, Installation, 1, SampleFiles(), signingKey, "k1", DateTimeOffset.UtcNow);
        Assert.Equal(PackageRejectionReason.NotNewerThanActive, store.Activate(staging3, policy).Reason);

        // Version 3 valide : activée.
        string staging4 = store.CreateStagingDirectory();
        PackageWriter.Write(staging4, Installation, 3, SampleFiles(), signingKey, "k1", DateTimeOffset.UtcNow);
        Assert.True(store.Activate(staging4, policy).IsValid);
        Assert.Equal(3, store.ReadActiveVersion());

        Assert.True(store.LoadActive(policy, out string? active).IsValid);
        Assert.NotNull(active);
    }

    [Fact]
    public void Store_remplace_la_version_active_par_un_paquet_de_meme_version_seulement()
    {
        var store = new PackageStore(Path.Combine(workDir, "store-remplacement"));
        string first = store.CreateStagingDirectory();
        PackageWriter.Write(first, Installation, 4, SampleFiles(), signingKey, "k1", DateTimeOffset.UtcNow);
        Assert.True(store.Activate(first, policy).IsValid);

        // Même version, autre contenu (paquet d'un poste dont les comptes ont changé) : remplace la version active.
        var other = new Dictionary<string, byte[]>(SampleFiles()) { ["data/scope.json"] = Encoding.UTF8.GetBytes("{\"scope\":\"ab\"}") };
        string same = store.CreateStagingDirectory();
        PackageWriter.Write(same, Installation, 4, other, signingKey, "k1", DateTimeOffset.UtcNow);
        Assert.True(store.ReplaceActive(same, policy).IsValid);
        Assert.Equal(4, store.ReadActiveVersion());
        Assert.True(store.LoadActive(policy, out string? active).IsValid);
        Assert.True(File.Exists(Path.Combine(active!, "data", "scope.json")));

        // Version plus ancienne ou plus récente : refusée par ce chemin (l'ancienne ne revient jamais).
        string older = store.CreateStagingDirectory();
        PackageWriter.Write(older, Installation, 3, SampleFiles(), signingKey, "k1", DateTimeOffset.UtcNow);
        Assert.Equal(PackageRejectionReason.NotNewerThanActive, store.ReplaceActive(older, policy).Reason);
        string newer = store.CreateStagingDirectory();
        PackageWriter.Write(newer, Installation, 5, SampleFiles(), signingKey, "k1", DateTimeOffset.UtcNow);
        Assert.Equal(PackageRejectionReason.NotNewerThanActive, store.ReplaceActive(newer, policy).Reason);

        // Même version mais altérée ou signée par une clé inconnue : refusée, l'actif reste intact.
        string tampered = store.CreateStagingDirectory();
        PackageWriter.Write(tampered, Installation, 4, SampleFiles(), signingKey, "k1", DateTimeOffset.UtcNow);
        File.WriteAllText(Path.Combine(tampered, "data", "assignments.json"), "{}");
        Assert.False(store.ReplaceActive(tampered, policy).IsValid);
        using ECDsa intruder = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string foreign = store.CreateStagingDirectory();
        PackageWriter.Write(foreign, Installation, 4, SampleFiles(), intruder, "k1", DateTimeOffset.UtcNow);
        Assert.False(store.ReplaceActive(foreign, policy).IsValid);
        Assert.True(store.LoadActive(policy, out active).IsValid);
        Assert.True(File.Exists(Path.Combine(active!, "data", "scope.json")));
        Assert.Single(Directory.GetDirectories(Path.Combine(workDir, "store-remplacement", "packages")));
    }

    [Fact]
    public void Store_purge_garde_seulement_la_version_active()
    {
        string root = Path.Combine(workDir, "store-purge");
        var store = new PackageStore(root);
        for (long version = 1; version <= 2; version++)
        {
            string staging = store.CreateStagingDirectory();
            PackageWriter.Write(staging, Installation, version, SampleFiles(), signingKey, "k1", DateTimeOffset.UtcNow);
            Assert.True(store.Activate(staging, policy).IsValid);
        }

        // Restes possibles : téléchargement interrompu, ancien dossier d'un remplacement.
        store.CreateStagingDirectory();
        Directory.CreateDirectory(Path.Combine(root, "packages", "2.remplace-abc"));

        // Un poste en console partagée ne garde aucune copie d'un paquet plus large que le sien.
        store.PurgeInactive();
        Assert.Equal("2", Path.GetFileName(Assert.Single(Directory.GetDirectories(Path.Combine(root, "packages")))));
        Assert.Empty(Directory.GetDirectories(Path.Combine(root, "staging")));
        Assert.True(store.LoadActive(policy, out _).IsValid);
    }

    [Fact]
    public void Store_detecte_une_alteration_apres_activation()
    {
        var store = new PackageStore(Path.Combine(workDir, "store2"));
        string staging = store.CreateStagingDirectory();
        PackageWriter.Write(staging, Installation, 1, SampleFiles(), signingKey, "k1", DateTimeOffset.UtcNow);
        Assert.True(store.Activate(staging, policy).IsValid);

        Assert.True(store.LoadActive(policy, out string? dir).IsValid);
        File.WriteAllText(Path.Combine(dir!, "data", "variants", "v1.html"), "<p>Pirate</p>");

        PackageVerificationResult reloaded = store.LoadActive(policy, out string? none);
        Assert.False(reloaded.IsValid);
        Assert.Null(none);
    }

    [Fact]
    public void Store_sans_version_active()
    {
        var store = new PackageStore(Path.Combine(workDir, "store3"));
        Assert.Null(store.ReadActiveVersion());
        Assert.False(store.LoadActive(policy, out _).IsValid);
    }

    [Fact]
    public void Store_pointeur_corrompu_considere_comme_absent()
    {
        string root = Path.Combine(workDir, "store4");
        var store = new PackageStore(root);
        File.WriteAllText(Path.Combine(root, "current"), "pas-un-nombre");
        Assert.Null(store.ReadActiveVersion());
    }

    [Fact]
    public void Store_purge_les_anciennes_versions()
    {
        var store = new PackageStore(Path.Combine(workDir, "store5")) { RetainedVersions = 2 };
        for (long v = 1; v <= 5; v++)
        {
            string staging = store.CreateStagingDirectory();
            PackageWriter.Write(staging, Installation, v, SampleFiles(), signingKey, "k1", DateTimeOffset.UtcNow);
            Assert.True(store.Activate(staging, policy).IsValid);
        }

        string[] remaining = Directory.GetDirectories(Path.Combine(workDir, "store5", "packages"));
        Assert.Equal(2, remaining.Length);
        Assert.Equal(5, store.ReadActiveVersion());
    }
}
