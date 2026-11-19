using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SigMgr.Rendering;
using SigMgr.Server.DirectoryImport.ActiveDirectory;
using SigMgr.Server.Workspace;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// Synchronisation contre un vrai serveur LDAP (OpenLDAP de test, données fictives : <c>tools/ldap-test-server.sh start</c>).
/// Lancés seulement si <c>SIGMGR_LDAP_TEST=hôte:port</c> (LDAP / StartTLS) est défini ; LDAPS sur le port 6636 du même hôte.
/// Les tests TLS demandent en plus <c>LDAPTLS_CACERT</c> (certificat auto-signé du serveur de test).
/// </summary>
public sealed class LdapIntegrationTests
{
    private const string Reader = "cn=lecture-signatures,ou=Comptes,dc=exemple,dc=fr";
    private const string Password = "Lecture-Test-2026!";

    private static string? Target => Environment.GetEnvironmentVariable("SIGMGR_LDAP_TEST");

    private static AdSettings Settings(LdapSecurity security = LdapSecurity.None, int? port = null)
    {
        string target = Target!;
        int colon = target.LastIndexOf(':');
        return new AdSettings
        {
            Enabled = true,
            Flavor = LdapFlavor.OpenLdap,
            Server = target[..colon],
            Port = port ?? int.Parse(target[(colon + 1)..], System.Globalization.CultureInfo.InvariantCulture),
            Security = security,
            BindUser = Reader,
            BaseDn = "dc=exemple,dc=fr",
            UserOus = ["ou=Personnel,dc=exemple,dc=fr", "ou=Prestataires,dc=exemple,dc=fr"],
            Mapping = AdSettings.DefaultMapping(LdapFlavor.OpenLdap),
            AliasAttribute = string.Empty,
            IdAttribute = "entryUUID",
        };
    }

    private static void RequireServer() => Assert.SkipUnless(Target is not null, "SIGMGR_LDAP_TEST non défini (serveur OpenLDAP de test absent).");

    private static void RequireTls() => Assert.SkipUnless(Target is not null && Environment.GetEnvironmentVariable("LDAPTLS_CACERT") is not null,
        "SIGMGR_LDAP_TEST ou LDAPTLS_CACERT non défini.");

    [Fact]
    public async Task Lecture_reelle_personnes_groupes_imbriques_et_cycle()
    {
        RequireServer();
        AdSettings settings = Settings();
        Assert.Empty(AdSettingsValidator.Validate(settings));
        using LdapDirectoryClient ldap = LdapDirectoryClient.Connect(settings, Password);
        AdReadResult read = await AdDirectoryReader.ReadAsync(ldap, settings, CancellationToken.None);

        Assert.Equal(7, read.People.Count);
        Assert.Equal(6, read.Groups);
        var chloe = read.People.Single(p => p.Email == "chloe.dubois@exemple.fr");
        Assert.Equal("Chloé Dubois", chloe.Fields[ProfileFields.DisplayName]);
        Assert.Equal("Directrice générale", chloe.Fields[ProfileFields.JobTitle]);
        Assert.Equal("Direction", chloe.Fields[ProfileFields.Department]);
        Assert.Equal("Exemple SA", chloe.Fields[ProfileFields.Company]);
        Assert.Equal("+33 1 23 45 67 00", chloe.Fields[ProfileFields.Telephone]);
        Assert.Equal(["Comité", "Direction", "Siège", "Signatures"], chloe.Groups);
        Assert.True(Guid.TryParse(chloe.ExternalId, out _));
        Assert.Equal(["Comité", "Direction", "Siège", "Signatures"], read.People.Single(p => p.Email == "gaelle.roux@exemple.fr").Groups);
        Assert.Equal(["Informatique"], read.People.Single(p => p.Email == "farid.benali@exemple.fr").Groups);
    }

    [Fact]
    public async Task Recherche_paginee_au_dela_d_une_page()
    {
        RequireServer();
        AdSettings settings = Settings();
        settings.UserOus = ["ou=Volume,dc=exemple,dc=fr"];
        using LdapDirectoryClient ldap = LdapDirectoryClient.Connect(settings, Password);
        AdReadResult read = await AdDirectoryReader.ReadAsync(ldap, settings, CancellationToken.None);
        Assert.True(620 > LdapDirectoryClient.PageSize);
        Assert.Equal(620, read.People.Count);
        Assert.Equal(620, read.People.Select(p => p.ExternalId).Distinct().Count());
    }

    [Fact]
    public async Task Filtre_par_groupe_et_filtre_supplementaire()
    {
        RequireServer();
        AdSettings settings = Settings();
        settings.RequiredGroup = "Signatures";
        settings.ExtraFilter = "(!(uid=bruno.leroy))";
        using LdapDirectoryClient ldap = LdapDirectoryClient.Connect(settings, Password);
        AdReadResult read = await AdDirectoryReader.ReadAsync(ldap, settings, CancellationToken.None);
        Assert.Equal(["alice.martin@exemple.fr", "chloe.dubois@exemple.fr", "david.nguyen@exemple.fr", "emma.petit@exemple.fr", "gaelle.roux@exemple.fr"],
            read.People.Select(p => p.Email).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Mauvais_mot_de_passe_message_clair()
    {
        RequireServer();
        AdSyncException error = Assert.Throws<AdSyncException>(() => LdapDirectoryClient.Connect(Settings(), "mauvais"));
        Assert.Contains("mot de passe", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Emplacement_inexistant_message_clair()
    {
        RequireServer();
        AdSettings settings = Settings();
        settings.UserOus = ["ou=Inexistante,dc=exemple,dc=fr"];
        using LdapDirectoryClient ldap = LdapDirectoryClient.Connect(settings, Password);
        AdSyncException error = await Assert.ThrowsAsync<AdSyncException>(() => AdDirectoryReader.ReadAsync(ldap, settings, CancellationToken.None));
        Assert.Contains("introuvable", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Serveur_injoignable_message_clair()
    {
        RequireServer();
        AdSettings settings = Settings();
        settings.Port = 1; // rien n'écoute
        settings.TimeoutSeconds = 5;
        AdSyncException error = Assert.Throws<AdSyncException>(() => LdapDirectoryClient.Connect(settings, Password));
        Assert.Contains("injoignable", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartTls_et_Ldaps()
    {
        RequireTls();
        AdSettings startTls = Settings(LdapSecurity.StartTls);
        using (LdapDirectoryClient ldap = LdapDirectoryClient.Connect(startTls, Password))
        {
            Assert.Equal(7, (await AdDirectoryReader.ReadAsync(ldap, startTls, CancellationToken.None)).People.Count);
        }

        AdSettings ldaps = Settings(LdapSecurity.Ldaps, 6636);
        using (LdapDirectoryClient ldap = LdapDirectoryClient.Connect(ldaps, Password))
        {
            Assert.Equal(7, (await AdDirectoryReader.ReadAsync(ldap, ldaps, CancellationToken.None)).People.Count);
        }
    }

    [Fact]
    public async Task Synchronisation_complete_par_le_magasin_puis_desactivation()
    {
        RequireServer();
        string dir = Path.Combine(Path.GetTempPath(), "sigmgr-ldap-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var store = new WorkspaceStore(dir);
            AdSettings settings = Settings();
            await store.SaveAdSettingsAsync(settings, Password, clearPassword: false);

            AdPreview preview = await AdSyncService.PreviewAsync(store, "manuelle", CancellationToken.None);
            Assert.NotNull(preview.Token);
            Assert.Equal(2, preview.Changes!.Added); // 7 personnes, dont 5 déjà présentes (données de démonstration) : reprises par l'AD
            Assert.Equal(5, preview.Changes.Updated);
            Assert.True((await store.ApplyChangesAsync(preview.Token, confirmed: false)).Ok);
            Assert.Equal(7, store.GetDirectory().Count(p => p.Source == DirectorySource.ActiveDirectory && p.Enabled));

            // Restriction au groupe « Ventes » : 5 personnes désactivées → confirmation exigée, la planification n'applique pas.
            settings.RequiredGroup = "Ventes";
            await store.SaveAdSettingsAsync(settings, null, clearPassword: false);
            AdSyncReport scheduled = await AdSyncService.RunScheduledAsync(store, CancellationToken.None);
            Assert.Equal("non appliquée", scheduled.Outcome);
            Assert.Equal(7, store.GetDirectory().Count(p => p.Source == DirectorySource.ActiveDirectory && p.Enabled));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
