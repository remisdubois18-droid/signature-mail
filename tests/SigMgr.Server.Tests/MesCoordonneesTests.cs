using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using SigMgr.Rendering;
using SigMgr.Server.DirectoryImport;
using SigMgr.Server.Workspace;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// « Mes coordonnées » : chacun complète ou corrige depuis son PC les informations de sa signature ; ce qui vient de
/// l'Active Directory ne fait que pré-remplir et reste modifiable (gardé aux synchronisations suivantes).
/// </summary>
public sealed class MesCoordonneesTests
{
    private const string Alice = "alice.martin@exemple.fr";
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 9, 0, 0, TimeSpan.Zero);

    private static WorkspaceStore Store(ServerFixture server) => server.App.Services.GetRequiredService<WorkspaceStore>();

    private static StringContent Body(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonNode> Json(HttpResponseMessage response)
    {
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, text);
        return JsonNode.Parse(text)!;
    }

    /// <summary>Un PC (mode poste) qui déclare ces comptes Outlook ; renvoie son client (en-tête du PC) et la configuration reçue.</summary>
    private static async Task<(HttpClient Client, JsonNode Config)> Pc(ServerFixture server, string id, params string[] accounts)
    {
        HttpClient client = server.Client();
        string list = string.Join(",", accounts.Select(a => "\"" + a + "\""));
        JsonNode config = await Json(await client.PostAsync("/api/agent/checkin", Body(
            "{\"agentId\":\"" + id + "\",\"machine\":\"PC-ACCUEIL-02\",\"user\":\"camille\",\"accounts\":[" + list + "],\"activeVersion\":0}")));
        client.DefaultRequestHeaders.Add(ServerApp.AgentHeader, id);
        return (client, config);
    }

    [Fact]
    public async Task La_personne_corrige_ses_coordonnees_mises_en_forme_et_masque_son_portable()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using (HttpClient admin = server.Client())
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/api/publish", null)).StatusCode);
        }

        (HttpClient pc, _) = await Pc(server, new string('a', 32), Alice);
        using (pc)
        {
            JsonNode view = await Json(await pc.GetAsync("/api/agent/coordonnees"));
            JsonNode person = view["people"]!.AsArray().Single()!;
            Assert.True(person["known"]!.GetValue<bool>());
            Assert.Equal(Alice, person["account"]!.GetValue<string>());
            Assert.Equal("organisation", person["preview"]!["kind"]!.GetValue<string>());
            Assert.Contains(ProfileFields.InternalPhone, view["fields"]!.AsArray().Select(f => f!.GetValue<string>()));

            // Aperçu sans enregistrer : le nouveau numéro apparaît, rien n'est écrit.
            JsonNode preview = await Json(await pc.PostAsync("/api/agent/coordonnees/apercu", Body(
                "{\"account\":\"" + Alice + "\",\"fields\":{\"telephone\":\"0470123456\"}}")));
            Assert.Contains("04 70 12 34 56", preview["html"]!.GetValue<string>(), StringComparison.Ordinal);
            Assert.DoesNotContain("04 70 12 34 56", await server.Client().GetStringAsync("/api/directory"), StringComparison.Ordinal);

            JsonNode saved = await Json(await pc.PutAsync("/api/agent/coordonnees", Body(
                "{\"account\":\"" + Alice + "\",\"fields\":{\"telephone\":\"0470123456\",\"internalPhone\":\"1234\",\"mobile\":\"+33612345678\",\"jobTitle\":\"Chargée de mission\"},\"hidden\":[\"mobile\"]}")));
            Assert.Equal("personne", saved["person"]!["origins"]!["telephone"]!["from"]!.GetValue<string>());
        }

        WorkspaceStore store = Store(server);
        DirectoryRecord alice = store.GetDirectory().Single(p => p.Email == Alice);
        Assert.Equal("04 70 12 34 56", alice.Fields[ProfileFields.Telephone]);
        Assert.Equal("1234", alice.Fields[ProfileFields.InternalPhone]);
        Assert.Equal("+33 6 12 34 56 78", alice.Fields[ProfileFields.Mobile]);
        Assert.Equal(LocalFieldEdit.ByPerson, alice.LocalFields![ProfileFields.Telephone].By);
        // Portable gardé dans la fiche, mais absent de la signature.
        Assert.Equal(string.Empty, alice.ToEntry().Profile.Get(ProfileFields.Mobile));
        // Rien n'est parti : la modification compte parmi les changements prêts ; l'auteur est la personne, depuis son PC.
        JsonNode status = await Json(await server.Client().GetAsync("/api/status"));
        Assert.True(status["pendingCount"]!.GetValue<int>() > 0);
        Assert.Contains("depuis son PC PC-ACCUEIL-02", store.GetStamps()["person:" + alice.Id].By, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Personne_hors_annuaire_cree_sa_fiche_et_un_compte_d_un_autre_pc_est_refuse()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        const string Elu = "elu.conseil@mairie-voisine.fr";
        (HttpClient pc, JsonNode config) = await Pc(server, new string('b', 32), Elu);
        using (pc)
        {
            // Fiche absente : la personne est invitée à compléter ses coordonnées.
            Assert.Contains(Elu, config["completeDetails"]!.AsArray().Select(a => a!.GetValue<string>()));
            JsonNode person = (await Json(await pc.GetAsync("/api/agent/coordonnees")))["people"]!.AsArray().Single()!;
            Assert.False(person["known"]!.GetValue<bool>());

            await Json(await pc.PutAsync("/api/agent/coordonnees", Body(
                "{\"account\":\"" + Elu + "\",\"fields\":{\"givenName\":\"Paul\",\"surname\":\"Durand\",\"jobTitle\":\"Conseiller municipal\",\"telephone\":\"04 70 00 00 01\"},\"email\":\"paul.durand@mairie-voisine.fr\"}")));

            // Un compte que ce PC n'a pas déclaré : refusé.
            HttpResponseMessage other = await pc.PutAsync("/api/agent/coordonnees", Body("{\"account\":\"" + Alice + "\",\"fields\":{\"telephone\":\"0600000000\"}}"));
            Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);

            // Numéro invalide : refusé, le champ est indiqué.
            HttpResponseMessage invalid = await pc.PutAsync("/api/agent/coordonnees", Body("{\"account\":\"" + Elu + "\",\"fields\":{\"mobile\":\"appelez-moi\"}}"));
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Equal("mobile", JsonNode.Parse(await invalid.Content.ReadAsStringAsync())!["field"]!.GetValue<string>());
        }

        DirectoryRecord created = Store(server).GetDirectory().Single(p => p.Email == Elu);
        Assert.Equal(DirectorySource.Manual, created.Source);
        Assert.Equal("Paul Durand", created.DisplayName);
        Assert.Equal("paul.durand@mairie-voisine.fr", created.ToEntry().Profile.Get(ProfileFields.Email));
        Assert.Equal(Elu, created.ToEntry().Person.PrimaryAddress);

        // Fiche complète : plus d'invitation.
        (HttpClient again, JsonNode next) = await Pc(server, new string('b', 32), Elu);
        again.Dispose();
        Assert.Null(next["completeDetails"]);
    }

    [Fact]
    public async Task Sans_pc_identifie_la_fenetre_est_refusee_et_l_invitation_peut_etre_coupee()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient anonymous = server.Client();
        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.GetAsync("/api/agent/coordonnees")).StatusCode);

        Assert.True((await anonymous.PutAsync("/api/agents/settings", Body("{\"inviteOwnDetails\":false}"))).IsSuccessStatusCode);
        (HttpClient pc, JsonNode config) = await Pc(server, new string('c', 32), "inconnu@exemple.fr");
        pc.Dispose();
        Assert.Null(config["completeDetails"]);
    }

    [Fact]
    public void Synchronisation_AD_garde_la_correction_et_note_la_valeur_de_l_AD()
    {
        DirectoryRecord current = new()
        {
            Id = "bruno", Email = "bruno.leroy@exemple.fr", Source = DirectorySource.ActiveDirectory, ExternalId = "g-1",
            ManagedFields = ["email", "groups", "enabled", ProfileFields.Telephone, ProfileFields.JobTitle],
            Fields = new(StringComparer.OrdinalIgnoreCase) { [ProfileFields.Telephone] = "04 70 99 99 99", [ProfileFields.JobTitle] = "Technicien" },
        };
        WorkspaceStore.TrackLocalEdit(current, ProfileFields.Telephone, "04 70 11 11 11", "04 70 99 99 99", LocalFieldEdit.ByPerson, sourced: true);
        DirectoryRecord Ad(string phone, string title) => new()
        {
            Email = "bruno.leroy@exemple.fr", Source = DirectorySource.ActiveDirectory, ExternalId = "g-1",
            ManagedFields = ["email", "groups", "enabled", ProfileFields.Telephone, ProfileFields.JobTitle],
            Fields = new(StringComparer.OrdinalIgnoreCase) { [ProfileFields.Telephone] = phone, [ProfileFields.JobTitle] = title },
        };

        // L'AD change encore : la correction de la personne reste, la nouvelle valeur de l'AD est notée ; la fonction suit l'AD.
        DirectoryRecord synced = DirectoryMerge.FromActiveDirectory([current], [Ad("04 70 22 22 22", "Responsable")], Now).Result.Single();
        Assert.Equal("04 70 99 99 99", synced.Fields[ProfileFields.Telephone]);
        Assert.Equal("04 70 22 22 22", synced.LocalFields![ProfileFields.Telephone].SourceValue);
        Assert.Equal("Responsable", synced.Fields[ProfileFields.JobTitle]);

        // L'AD a été corrigé avec la même valeur : la correction n'a plus lieu d'être.
        DirectoryRecord aligned = DirectoryMerge.FromActiveDirectory([synced], [Ad("04 70 99 99 99", "Responsable")], Now).Result.Single();
        Assert.Null(aligned.LocalFields);
        Assert.Equal("04 70 99 99 99", aligned.Fields[ProfileFields.Telephone]);
    }

    [Fact]
    public async Task Dans_la_console_les_coordonnees_de_l_AD_se_corrigent_et_se_reprennent_l_identite_reste_a_l_AD()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        WorkspaceStore store = Store(server);
        var ad = new DirectoryRecord
        {
            Email = "chloe.ad@exemple.fr", Source = DirectorySource.ActiveDirectory, ExternalId = "g-2", Groups = ["Ventes"],
            ManagedFields = ["email", "groups", "enabled", ProfileFields.Telephone, ProfileFields.GivenName, ProfileFields.Surname],
            Fields = new(StringComparer.OrdinalIgnoreCase) { [ProfileFields.GivenName] = "Chloé", [ProfileFields.Surname] = "Ad", [ProfileFields.Telephone] = "04 70 00 00 09" },
        };
        DirectoryChangeSet set = DirectoryMerge.FromActiveDirectory(store.GetDirectory(), [ad], Now);
        Assert.True((await store.ApplyChangesAsync(store.StageChanges(set, "test", store.DirectoryHash()), confirmed: true)).Ok);
        DirectoryRecord chloe = store.GetDirectory().Single(p => p.Email == ad.Email);
        using HttpClient client = server.Client();

        string Edit(string phone, string groups) => "{\"email\":\"" + ad.Email + "\",\"kind\":\"User\",\"enabled\":true,\"aliases\":[],\"groups\":[" + groups
            + "],\"fields\":{\"givenName\":\"Chloé\",\"surname\":\"Ad\",\"displayName\":\"Chloé Ad\",\"telephone\":\"" + phone + "\"}}";
        HttpResponseMessage corrected = await client.PutAsync("/api/directory/people/" + Uri.EscapeDataString(chloe.Id), Body(Edit("04 70 00 00 10", "\"Ventes\"")));
        Assert.True(corrected.IsSuccessStatusCode, await corrected.Content.ReadAsStringAsync());
        DirectoryRecord after = store.GetDirectory().Single(p => p.Email == ad.Email);
        Assert.Equal("04 70 00 00 10", after.Fields[ProfileFields.Telephone]);
        Assert.Equal("04 70 00 00 09", after.LocalFields![ProfileFields.Telephone].SourceValue);
        Assert.Equal(LocalFieldEdit.ByConsole, after.LocalFields[ProfileFields.Telephone].By);

        // « Reprendre la valeur de l'AD » : la correction disparaît.
        Assert.True((await client.PutAsync("/api/directory/people/" + Uri.EscapeDataString(chloe.Id), Body(Edit("04 70 00 00 09", "\"Ventes\"")))).IsSuccessStatusCode);
        Assert.Null(store.GetDirectory().Single(p => p.Email == ad.Email).LocalFields);

        // Les groupes (qui décident des règles) restent tenus par l'AD.
        HttpResponseMessage groups = await client.PutAsync("/api/directory/people/" + Uri.EscapeDataString(chloe.Id), Body(Edit("04 70 00 00 09", "\"Direction\"")));
        Assert.Equal(HttpStatusCode.Conflict, groups.StatusCode);
    }

    [Theory]
    [InlineData("0470123456", "04 70 12 34 56")]
    [InlineData("04.70.12.34.56", "04 70 12 34 56")]
    [InlineData("+33470123456", "+33 4 70 12 34 56")]
    [InlineData("1234", "1234")]
    [InlineData("+41  22 123 45 67", "+41 22 123 45 67")]
    public void Numeros_mis_en_forme(string raw, string expected) => Assert.Equal(expected, WorkspaceStore.FormatPhone(raw));
}
