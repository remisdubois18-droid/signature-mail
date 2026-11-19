using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Server.DirectoryImport;
using SigMgr.Server.DirectoryImport.ActiveDirectory;
using SigMgr.Server.Workspace;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>Annuaire : validation, export, aperçu des imports, lecture d'un Active Directory simulé, synchronisation.</summary>
public sealed class DirectoryTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 8, 0, 0, TimeSpan.Zero);

    private static DirectoryRecord Person(string email, string name, DirectorySource source = DirectorySource.Manual, params string[] groups)
    {
        var record = new DirectoryRecord { Id = email, Email = email, Source = source, Groups = [.. groups] };
        record.Fields[ProfileFields.DisplayName] = name;
        return record;
    }

    private static AdSettings Settings() => new()
    {
        Enabled = true,
        Server = "dc1.exemple.fr",
        BindUser = "lecture-signatures@exemple.fr",
        BaseDn = "DC=exemple,DC=fr",
    };

    private static FakeLdapDirectory SampleAd()
    {
        var ad = new FakeLdapDirectory()
            .User("alice.martin", "Alice", "Martin", "Chargée de communication", "Communication", guid: "11111111-1111-1111-1111-111111111111",
                proxyAddresses: ["SMTP:alice.martin@exemple.fr", "smtp:a.martin@exemple.fr", "X500:/o=Exemple/cn=alice", "sip:alice@exemple.fr"])
            .User("bruno.leroy", "Bruno", "Leroy", "Commercial", "Ventes", guid: "22222222-2222-2222-2222-222222222222")
            .User("chloe.dubois", "Chloé", "Dubois", "Directrice", "Direction", guid: "33333333-3333-3333-3333-333333333333")
            .User("ancien.compte", "Ancien", "Compte", userAccountControl: 514, guid: "44444444-4444-4444-4444-444444444444")
            .User("sans.adresse", "Sans", "Adresse", mail: "", guid: "55555555-5555-5555-5555-555555555555")
            .User("farid.benali", "Farid", "Benali", ou: "OU=Prestataires,DC=exemple,DC=fr", guid: "66666666-6666-6666-6666-666666666666");
        ad.Group("Ventes", ad.Dn("Bruno", "Leroy"))
          .Group("Direction", ad.Dn("Chloé", "Dubois"), "CN=Comité,OU=Groupes,DC=exemple,DC=fr")
          .Group("Comité", "CN=Direction,OU=Groupes,DC=exemple,DC=fr") // cycle Direction ↔ Comité
          .Group("Siège", ad.Dn("Alice", "Martin"), "CN=Direction,OU=Groupes,DC=exemple,DC=fr")
          .Group("Signatures", "CN=Siège,OU=Groupes,DC=exemple,DC=fr", "CN=Ventes,OU=Groupes,DC=exemple,DC=fr");
        return ad;
    }

    // ---------- validation et export ----------

    [Fact]
    public void Fiche_valide_nettoyee_et_nom_affiche_compose()
    {
        DirectoryRecord record = DirectoryValidation.Build(new PersonEditRequest(" Marie.Durand@Exemple.FR ", PersonKind.User, true,
            ["m.durand@exemple.fr", "marie.durand@exemple.fr", ""], ["Finance", "finance", " Siège "],
            new Dictionary<string, string?> { ["givenName"] = "Marie", ["surname"] = "  Durand ", ["jobTitle"] = "Comptable", ["mobile"] = "", ["ext.matricule"] = "A12" }));
        Assert.Equal("marie.durand@exemple.fr", record.Email);
        Assert.Equal(["m.durand@exemple.fr"], record.Aliases);
        Assert.Equal(["Finance", "Siège"], record.Groups);
        Assert.Equal("Marie Durand", record.Fields[ProfileFields.DisplayName]);
        Assert.False(record.Fields.ContainsKey(ProfileFields.Mobile));
        Assert.Equal("A12", record.Fields["ext.matricule"]);
    }

    [Theory]
    [InlineData("pas-une-adresse", null, null, "Adresse e-mail invalide")]
    [InlineData("a@exemple.fr", "champInconnu", "x", "Champ inconnu")]
    [InlineData("a@exemple.fr", "email", "b@exemple.fr", "Champ inconnu")]
    [InlineData("a@exemple.fr", "ext.pas bien", "x", "Champ inconnu")]
    [InlineData("a@exemple.fr", "jobTitle", "ligne\u0007bip", "caractères non autorisés")]
    public void Fiche_invalide_refusee_avec_message(string email, string? field, string? value, string expected)
    {
        var fields = new Dictionary<string, string?>();
        if (field is not null)
        {
            fields[field] = value;
        }

        ArgumentException error = Assert.Throws<ArgumentException>(() => DirectoryValidation.Build(new PersonEditRequest(email, null, null, null, null, fields)));
        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Valeur_trop_longue_et_alias_invalide_refuses()
    {
        Assert.Throws<ArgumentException>(() => DirectoryValidation.Build(new PersonEditRequest("a@exemple.fr", null, null, null, null,
            new Dictionary<string, string?> { ["jobTitle"] = new string('x', 257) })));
        Assert.Throws<ArgumentException>(() => DirectoryValidation.Build(new PersonEditRequest("a@exemple.fr", null, null, ["pas une adresse"], null, null)));
    }

    [Fact]
    public void Conflit_d_adresse_detecte_sur_alias_et_adresse_principale()
    {
        List<DirectoryRecord> directory = [Person("alice@exemple.fr", "Alice")];
        directory[0].Aliases.Add("contact@exemple.fr");
        DirectoryRecord candidate = DirectoryValidation.Build(new PersonEditRequest("bruno@exemple.fr", null, null, ["contact@exemple.fr"], null, null));
        Assert.Contains("Alice", DirectoryValidation.FindAddressConflict(directory, candidate, null), StringComparison.Ordinal);
        Assert.Null(DirectoryValidation.FindAddressConflict(directory, candidate, "alice@exemple.fr"));
    }

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("@SOMME(A1)", "'@SOMME(A1)")]
    [InlineData("-2+3", "-2+3")]
    [InlineData("+33 1 23 45 67 89", "+33 1 23 45 67 89")]
    [InlineData("+cmd|' /C calc'!A0", "'+cmd|' /C calc'!A0")]
    [InlineData("Normal", "Normal")]
    public void Export_neutralise_les_formules_mais_pas_les_telephones(string value, string expected)
    {
        Assert.Equal(expected, DirectoryCsv.EscapeCell(value));
        Assert.Equal(value, DirectoryCsv.UnescapeCell(DirectoryCsv.EscapeCell(value)));
    }

    [Fact]
    public void Export_puis_import_sans_perte()
    {
        DirectoryRecord alice = Person("alice@exemple.fr", "Alice Martin", DirectorySource.Manual, "Siège", "Communication");
        alice.Fields[ProfileFields.JobTitle] = "Chargée; de \"communication\"";
        alice.Fields[ProfileFields.Telephone] = "+33 1 23 45 67 89";
        alice.Fields["ext.matricule"] = "=A12";
        alice.Aliases.Add("a.martin@exemple.fr");
        DirectoryRecord shared = Person("contact@exemple.fr", "Contact");
        shared.Kind = PersonKind.SharedMailbox;
        shared.Enabled = false;

        byte[] csv = DirectoryCsv.Export([alice, shared]);
        Assert.Equal(0xEF, csv[0]);
        Assert.Contains("'=A12", Encoding.UTF8.GetString(csv), StringComparison.Ordinal);

        ImportResult back = CsvDirectoryImporter.Import(csv);
        Assert.Empty(back.Errors);
        DirectoryRecord a = back.Records.Single(r => r.Email == "alice@exemple.fr");
        Assert.Equal("Chargée; de \"communication\"", a.Fields[ProfileFields.JobTitle]);
        Assert.Equal("+33 1 23 45 67 89", a.Fields[ProfileFields.Telephone]);
        Assert.Equal("=A12", a.Fields["ext.matricule"]);
        Assert.Equal(["Siège", "Communication"], a.Groups);
        Assert.Equal(["a.martin@exemple.fr"], a.Aliases);
        DirectoryRecord c = back.Records.Single(r => r.Email == "contact@exemple.fr");
        Assert.Equal(PersonKind.SharedMailbox, c.Kind);
        Assert.False(c.Enabled);
    }

    // ---------- aperçu d'un import de fichier ----------

    private static ImportResult Csv(string text) => CsvDirectoryImporter.Import(Encoding.UTF8.GetBytes(text));

    [Fact]
    public void Fusion_ne_modifie_que_les_colonnes_du_fichier()
    {
        DirectoryRecord alice = Person("alice@exemple.fr", "Alice Martin", DirectorySource.Manual, "Siège");
        alice.Fields[ProfileFields.Mobile] = "+33 6 00 00 00 00";
        alice.Fields[ProfileFields.JobTitle] = "Ancienne fonction";
        List<DirectoryRecord> current = [alice, Person("bruno@exemple.fr", "Bruno")];

        DirectoryChangeSet set = DirectoryMerge.FromFile(current, Csv("email;Fonction\r\nalice@exemple.fr;Nouvelle fonction\r\nnouveau@exemple.fr;Stagiaire\r\n"), replace: false);
        Assert.Equal(1, set.Added);
        Assert.Equal(1, set.Updated);
        Assert.Equal(0, set.Removed);
        PersonChange change = set.Changes.Single(c => c.Kind == DirectoryChangeKind.Updated);
        FieldChange title = Assert.Single(change.Fields);
        Assert.Equal(("Ancienne fonction", "Nouvelle fonction"), (title.Before, title.After));

        DirectoryRecord after = set.Result.Single(r => r.Email == "alice@exemple.fr");
        Assert.Equal("+33 6 00 00 00 00", after.Fields[ProfileFields.Mobile]); // colonne absente : inchangée
        Assert.Equal(["Siège"], after.Groups);
        Assert.Equal(3, set.Result.Count);
        Assert.Equal("Ancienne fonction", alice.Fields[ProfileFields.JobTitle]); // l'annuaire actuel n'est pas touché
    }

    [Fact]
    public void Remplacement_retire_les_absents_mais_jamais_les_personnes_de_l_AD()
    {
        List<DirectoryRecord> current = [Person("alice@exemple.fr", "Alice"), Person("bruno@exemple.fr", "Bruno"), Person("ad@exemple.fr", "Venue de l'AD", DirectorySource.ActiveDirectory)];
        DirectoryChangeSet set = DirectoryMerge.FromFile(current, Csv("email;Fonction\r\nalice@exemple.fr;X\r\nad@exemple.fr;Pirate\r\n"), replace: true);
        Assert.Equal(["bruno@exemple.fr"], set.Changes.Where(c => c.Kind == DirectoryChangeKind.Removed).Select(c => c.Email));
        Assert.Contains(set.Warnings, w => w.Subject == "ad@exemple.fr" && w.Message.Contains("Active Directory", StringComparison.Ordinal));
        Assert.DoesNotContain("jobTitle", set.Result.Single(r => r.Email == "ad@exemple.fr").Fields.Keys);
        Assert.False(set.RequiresConfirmation);
    }

    [Fact]
    public void Remplacement_massif_demande_confirmation()
    {
        List<DirectoryRecord> current = [.. Enumerable.Range(1, 30).Select(i => Person("p" + i + "@exemple.fr", "P" + i))];
        DirectoryChangeSet set = DirectoryMerge.FromFile(current, Csv("email\r\np1@exemple.fr\r\n"), replace: true);
        Assert.Equal(29, set.Removed);
        Assert.True(set.RequiresConfirmation);
        Assert.Contains("29", set.ConfirmationMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Alias_deja_utilise_ignore_avec_avertissement()
    {
        DirectoryRecord alice = Person("alice@exemple.fr", "Alice");
        alice.Aliases.Add("contact@exemple.fr");
        DirectoryChangeSet set = DirectoryMerge.FromFile([alice], Csv("email;alias\r\nbruno@exemple.fr;contact@exemple.fr|b@exemple.fr\r\ncontact@exemple.fr;\r\n"), replace: false);
        Assert.Equal(["b@exemple.fr"], set.Result.Single(r => r.Email == "bruno@exemple.fr").Aliases);
        Assert.Equal(2, set.Warnings.Count);
        Assert.Equal(1, set.Added);
    }

    // ---------- Active Directory simulé ----------

    [Fact]
    public async Task Lecture_AD_groupes_imbriques_alias_et_comptes_desactives()
    {
        using FakeLdapDirectory ad = SampleAd();
        AdReadResult read = await AdDirectoryReader.ReadAsync(ad, Settings(), CancellationToken.None);

        Assert.Equal(6, read.Entries);
        Assert.Equal(1, read.SkippedDisabled);
        Assert.Contains(read.Warnings, w => w.Message.Contains("Pas d'adresse", StringComparison.Ordinal));
        Assert.Equal(4, read.People.Count);

        DirectoryRecord alice = read.People.Single(p => p.Email == "alice.martin@exemple.fr");
        Assert.Equal(["a.martin@exemple.fr"], alice.Aliases); // X500 et SIP ignorés, SMTP principal retiré
        Assert.Equal(["Siège", "Signatures"], alice.Groups);
        Assert.Equal("Chargée de communication", alice.Fields[ProfileFields.JobTitle]);
        Assert.Equal("Exemple SA", alice.Fields[ProfileFields.Company]);
        Assert.Equal("11111111-1111-1111-1111-111111111111", alice.ExternalId);
        Assert.Contains(ProfileFields.JobTitle, alice.ManagedFields);
        Assert.Contains(DirectoryValidation.GroupsKey, alice.ManagedFields);

        // Direction → Comité → Direction (cycle) ; Direction ∈ Siège ∈ Signatures.
        DirectoryRecord chloe = read.People.Single(p => p.Email == "chloe.dubois@exemple.fr");
        Assert.Equal(["Comité", "Direction", "Siège", "Signatures"], chloe.Groups);
        Assert.Equal(["Signatures", "Ventes"], read.People.Single(p => p.Email == "bruno.leroy@exemple.fr").Groups);
    }

    [Fact]
    public async Task Lecture_AD_filtree_par_groupe_et_unite_d_organisation()
    {
        using FakeLdapDirectory ad = SampleAd();
        AdSettings byGroup = Settings();
        byGroup.RequiredGroup = "signatures";
        AdReadResult read = await AdDirectoryReader.ReadAsync(ad, byGroup, CancellationToken.None);
        Assert.Equal(["alice.martin@exemple.fr", "bruno.leroy@exemple.fr", "chloe.dubois@exemple.fr"], read.People.Select(p => p.Email).Order());
        Assert.True(read.SkippedNotInGroup >= 1);

        AdSettings byOu = Settings();
        byOu.UserOus = ["OU=Prestataires,DC=exemple,DC=fr"];
        AdReadResult prestataires = await AdDirectoryReader.ReadAsync(ad, byOu, CancellationToken.None);
        Assert.Equal(["farid.benali@exemple.fr"], prestataires.People.Select(p => p.Email));
        Assert.Contains(ad.Searches, s => s.BaseDn == "OU=Prestataires,DC=exemple,DC=fr" && s.Filter == "(&(objectCategory=person)(objectClass=user))");

        AdSettings unknown = Settings();
        unknown.RequiredGroup = "Groupe inexistant";
        await Assert.ThrowsAsync<AdSyncException>(() => AdDirectoryReader.ReadAsync(ad, unknown, CancellationToken.None));
    }

    [Fact]
    public async Task Boite_partagee_Exchange_reprise_meme_si_le_compte_est_desactive()
    {
        using FakeLdapDirectory ad = new FakeLdapDirectory()
            .User("contact", "Exemple SA", "Contact", userAccountControl: 514, recipientType: "4", guid: "77777777-7777-7777-7777-777777777777")
            .User("salle", "Salle", "Réunion", userAccountControl: 514, recipientType: "16");
        AdReadResult read = await AdDirectoryReader.ReadAsync(ad, Settings(), CancellationToken.None);
        DirectoryRecord contact = Assert.Single(read.People);
        Assert.Equal(PersonKind.SharedMailbox, contact.Kind);
        Assert.True(contact.Enabled);

        DirectoryRecord existing = Person("contact@exemple.fr", "Contact");
        DirectoryChangeSet set = DirectoryMerge.FromActiveDirectory([existing], read.People, Now);
        Assert.Equal(PersonKind.SharedMailbox, set.Result.Single().Kind);
    }

    [Fact]
    public async Task Comptes_desactives_repris_comme_inactifs_si_demande()
    {
        using FakeLdapDirectory ad = SampleAd();
        AdSettings settings = Settings();
        settings.IgnoreDisabledAccounts = false;
        AdReadResult read = await AdDirectoryReader.ReadAsync(ad, settings, CancellationToken.None);
        Assert.False(read.People.Single(p => p.Email == "ancien.compte@exemple.fr").Enabled);
    }

    [Fact]
    public async Task Synchronisation_ajoute_met_a_jour_reprend_et_desactive()
    {
        using FakeLdapDirectory ad = SampleAd();
        AdReadResult read = await AdDirectoryReader.ReadAsync(ad, Settings(), CancellationToken.None);

        // Bruno existait déjà (saisi dans la console) : il passe sous la gestion de l'AD ; Zoé (AD) a quitté l'entreprise.
        DirectoryRecord bruno = Person("bruno.leroy@exemple.fr", "B. Leroy", DirectorySource.Manual, "Ancien groupe");
        bruno.Fields["ext.badge"] = "42";
        bruno.Kind = PersonKind.User;
        DirectoryRecord zoe = Person("zoe@exemple.fr", "Zoé", DirectorySource.ActiveDirectory);
        zoe.ExternalId = "99999999-9999-9999-9999-999999999999";
        DirectoryRecord manual = Person("contact@exemple.fr", "Contact");

        DirectoryChangeSet set = DirectoryMerge.FromActiveDirectory([bruno, zoe, manual], read.People, Now);
        Assert.Equal(3, set.Added);
        Assert.Equal(1, set.Updated);
        Assert.Equal(1, set.Disabled);
        Assert.False(set.RequiresConfirmation);

        DirectoryRecord b = set.Result.Single(r => r.Email == "bruno.leroy@exemple.fr");
        Assert.Equal(DirectorySource.ActiveDirectory, b.Source);
        Assert.Equal("Bruno Leroy", b.Fields[ProfileFields.DisplayName]);
        Assert.Equal("42", b.Fields["ext.badge"]); // champ non géré par l'AD conservé
        Assert.Equal(["Signatures", "Ventes"], b.Groups);
        Assert.Equal("bruno.leroy@exemple.fr", b.Id);
        Assert.False(set.Result.Single(r => r.Email == "zoe@exemple.fr").Enabled);
        Assert.True(set.Result.Single(r => r.Email == "contact@exemple.fr").Enabled);

        // Deuxième passage identique : aucun changement. Puis changement de nom d'adresse : rapproché par objectGUID.
        DirectoryChangeSet again = DirectoryMerge.FromActiveDirectory(set.Result, read.People, Now.AddHours(1));
        Assert.Empty(again.Changes);
        Assert.Equal(4, again.Unchanged);

        DirectoryRecord renamed = DirectoryMerge.Clone(read.People.Single(p => p.Email == "alice.martin@exemple.fr"));
        renamed.Email = "alice.durand@exemple.fr";
        renamed.Fields[ProfileFields.Surname] = "Durand";
        List<DirectoryRecord> incoming = [.. read.People.Where(p => p.Email != "alice.martin@exemple.fr"), renamed];
        DirectoryChangeSet third = DirectoryMerge.FromActiveDirectory(set.Result, incoming, Now.AddHours(2));
        PersonChange change = Assert.Single(third.Changes);
        Assert.Equal(DirectoryChangeKind.Updated, change.Kind);
        Assert.Equal("alice.martin@exemple.fr", change.Id);
        Assert.Contains(change.Fields, f => f.Field == "email" && f.After == "alice.durand@exemple.fr");
    }

    [Fact]
    public void Synchronisation_vide_ou_massive_demande_confirmation()
    {
        List<DirectoryRecord> current = [.. Enumerable.Range(1, 20).Select(i =>
        {
            DirectoryRecord r = Person("p" + i + "@exemple.fr", "P" + i, DirectorySource.ActiveDirectory);
            r.ExternalId = "id-" + i;
            return r;
        })];
        DirectoryChangeSet empty = DirectoryMerge.FromActiveDirectory(current, [], Now);
        Assert.True(empty.RequiresConfirmation);
        Assert.Contains("n'a renvoyé personne", empty.ConfirmationMessage, StringComparison.Ordinal);

        DirectoryChangeSet half = DirectoryMerge.FromActiveDirectory(current, [.. current.Take(10).Select(DirectoryMerge.Clone)], Now);
        Assert.Equal(10, half.Disabled);
        Assert.True(half.RequiresConfirmation);

        DirectoryChangeSet few = DirectoryMerge.FromActiveDirectory(current, [.. current.Take(17).Select(DirectoryMerge.Clone)], Now);
        Assert.Equal(3, few.Disabled);
        Assert.False(few.RequiresConfirmation);
    }

    [Fact]
    public void Synchronisation_ne_vole_pas_l_alias_d_une_fiche_locale()
    {
        DirectoryRecord local = Person("accueil@exemple.fr", "Accueil");
        local.Aliases.Add("info@exemple.fr");
        DirectoryRecord incoming = Person("alice@exemple.fr", "Alice", DirectorySource.ActiveDirectory);
        incoming.ExternalId = "g1";
        incoming.Aliases.Add("info@exemple.fr");
        DirectoryRecord thief = Person("info@exemple.fr", "Usurpation", DirectorySource.ActiveDirectory);
        thief.ExternalId = "g2";

        DirectoryChangeSet set = DirectoryMerge.FromActiveDirectory([local], [incoming, thief], Now);
        Assert.Empty(set.Result.Single(r => r.Email == "alice@exemple.fr").Aliases);
        Assert.DoesNotContain(set.Result, r => r.Email == "info@exemple.fr");
        Assert.Equal(2, set.Warnings.Count);
    }

    // ---------- réglages ----------

    [Fact]
    public void Reglages_valides_acceptes_et_nettoyes()
    {
        AdSettings s = Settings();
        s.UserOus = [" OU=Personnel,DC=exemple,DC=fr ", "", "ou=personnel,dc=exemple,dc=fr"];
        s.TrustedCertificateSha256 = string.Concat(Enumerable.Repeat("ab:", 32));
        s.ExtraFilter = "(company=Exemple SA)";
        Assert.Empty(AdSettingsValidator.Validate(s));
        Assert.Single(s.UserOus);
        Assert.Equal(64, s.TrustedCertificateSha256.Length);
        Assert.Equal("(&(&(objectCategory=person)(objectClass=user))(company=Exemple SA))", s.UserFilter());
    }

    [Theory]
    [InlineData("ldap://dc1.exemple.fr", "Nom de serveur invalide")]
    [InlineData("dc1.exemple.fr:636", "Nom de serveur invalide")]
    [InlineData("", "Indiquez le nom du serveur")]
    public void Serveur_invalide_refuse(string server, string expected)
    {
        AdSettings s = Settings();
        s.Server = server;
        Assert.Contains(AdSettingsValidator.Validate(s), p => p.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void Autres_reglages_invalides_refuses()
    {
        AdSettings s = Settings();
        s.BaseDn = "exemple.fr";
        s.ExtraFilter = "(a=b))(";
        s.Mapping["jobTitle"] = "title;binary";
        s.Mapping["inconnu"] = "x";
        s.SyncIntervalHours = 3;
        s.Port = 0;
        s.BindUser = string.Empty;
        List<string> problems = AdSettingsValidator.Validate(s);
        Assert.Equal(7, problems.Count);
    }

    [Fact]
    public void Synchronisation_due_selon_l_intervalle()
    {
        AdSettings s = Settings();
        Assert.False(AdSyncService.IsDue(s, [], Now));
        s.SyncIntervalHours = 4;
        Assert.True(AdSyncService.IsDue(s, [], Now));
        List<AdSyncReport> history = [new AdSyncReport { AtUtc = Now.AddHours(-3), Trigger = "planifiée", Outcome = "erreur" }];
        Assert.False(AdSyncService.IsDue(s, history, Now));
        Assert.True(AdSyncService.IsDue(s, history, Now.AddHours(1)));
    }

    [Fact]
    public async Task Mot_de_passe_protege_sur_disque_et_jamais_dans_les_reglages()
    {
        string dir = Path.Combine(Path.GetTempPath(), "sigmgr-secret-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var store = new WorkspaceStore(dir);
            await store.SaveAdSettingsAsync(Settings(), "Mot-De-Passe-Fictif-1", clearPassword: false);
            Assert.True(store.AdPasswordSet);
            Assert.Equal("Mot-De-Passe-Fictif-1", store.LoadAdPassword());
            foreach (string file in Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories))
            {
                Assert.DoesNotContain("Mot-De-Passe-Fictif-1", File.ReadAllText(file), StringComparison.Ordinal);
            }

            string secret = Directory.GetFiles(Path.Combine(dir, "secrets")).Single();
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(secret));
            }

            // Même serveur, pas de nouveau mot de passe : conservé. Autre serveur : effacé.
            await store.SaveAdSettingsAsync(Settings(), null, clearPassword: false);
            Assert.True(store.AdPasswordSet);
            AdSettings other = Settings();
            other.Server = "serveur-pirate.exemple.org";
            await store.SaveAdSettingsAsync(other, null, clearPassword: false);
            Assert.False(store.AdPasswordSet);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Messages_d_erreur_LDAP_compréhensibles()
    {
        Assert.Contains("mot de passe", LdapErrors.Describe(new System.DirectoryServices.Protocols.LdapException(49, "x", "80090308: LdapErr: DSID-0C09044E, comment: AcceptSecurityContext error, data 52e, v4563")), StringComparison.Ordinal);
        Assert.Contains("verrouillé", LdapErrors.Describe(new System.DirectoryServices.Protocols.LdapException(49, "x", "AcceptSecurityContext error, data 775, v4563")), StringComparison.Ordinal);
        Assert.Contains("injoignable", LdapErrors.Describe(new System.DirectoryServices.Protocols.LdapException(81)), StringComparison.Ordinal);
    }
}
