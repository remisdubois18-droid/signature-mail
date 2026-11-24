using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using SigMgr.Agent;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// « Retirer la signature Outlook » ne doit jamais faire perdre sa signature personnelle (signalé le 2026-11-24) : Outlook
/// recopie dans chaque compte la signature imposée par l'agent ; à la désinstallation, chaque compte retrouve la sienne,
/// et les fichiers de la personne ne sont jamais touchés.
/// </summary>
public sealed class DesinstallationTests
{
    private const string Account = "alice.martin@exemple.fr";
    private const string AccountKey = @"Outlook\9375CFF0413111d3B88A00104B2A6676\00000002";

    private sealed class FakeOutlook : IOutlookHost
    {
        public Dictionary<string, string> Settings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, (string? New, string? Reply)> Accounts { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string? OfficeVersion => "16.0";

        public string SignaturesDirectory { get; } = Path.Combine(Path.GetTempPath(), "sigmgr-desinstall-" + Guid.NewGuid().ToString("N"), "Signatures");

        public IReadOnlyList<string> AccountAddresses() => [Account];

        public string? GetMailSetting(string name) => Settings.GetValueOrDefault(name);

        public void SetMailSetting(string name, string value) => Settings[name] = value;

        public void DeleteMailSetting(string name) => Settings.Remove(name);

        public IReadOnlyList<AccountSignatureChoice> AccountSignatureChoices() =>
            [.. Accounts.Select(a => new AccountSignatureChoice(a.Key, a.Value.New, a.Value.Reply))];

        public void SetAccountSignatureChoice(string accountKey, string valueName, string? signature)
        {
            (string? New, string? Reply) now = Accounts[accountKey];
            Accounts[accountKey] = valueName == AccountSignatureChoice.NewValue ? (signature, now.Reply) : (now.New, signature);
        }

        public void WritePersonal(string name)
        {
            Directory.CreateDirectory(SignaturesDirectory);
            File.WriteAllText(Path.Combine(SignaturesDirectory, name + ".htm"), "<html><body><p>" + name + "<br>Mairie</p></body></html>");
            File.WriteAllText(Path.Combine(SignaturesDirectory, name + ".txt"), name);
        }

        public bool Exists(string name) => File.Exists(Path.Combine(SignaturesDirectory, name + ".htm"));
    }

    private static string StateDirectory() => Path.Combine(Path.GetTempPath(), "sigmgr-agent-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Desinstaller_rend_a_chaque_compte_sa_signature_personnelle()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using (HttpClient client = server.Client())
        {
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);
        }

        var outlook = new FakeOutlook();
        outlook.WritePersonal("Alice perso");
        outlook.Accounts[AccountKey] = ("Alice perso", "Alice perso");
        string state = StateDirectory();
        using var http = new HttpAgentServer(server.BaseAddress, TimeSpan.FromSeconds(10));
        var log = new List<string>();
        var runner = new AgentRunner(outlook, http, state, log.Add);
        runner.RunCycle();
        Assert.Equal(SignatureInstaller.BaseName, outlook.Settings[AgentRunner.NewSignatureSetting]);
        Assert.True(outlook.Exists(SignatureInstaller.BaseName));
        // Outlook recopie la signature imposée dans le compte.
        outlook.Accounts[AccountKey] = (SignatureInstaller.BaseName, SignatureInstaller.BaseName);

        runner.Uninstall();

        Assert.Equal(("Alice perso", "Alice perso"), outlook.Accounts[AccountKey]);
        Assert.False(outlook.Settings.ContainsKey(AgentRunner.NewSignatureSetting));
        Assert.False(outlook.Settings.ContainsKey(AgentRunner.ReplySignatureSetting));
        Assert.True(outlook.Exists("Alice perso"));
        Assert.False(outlook.Exists(SignatureInstaller.BaseName));
        Assert.Contains(log, l => l.Contains("« Alice perso »", StringComparison.Ordinal));
    }

    [Fact]
    public void Agent_deja_retire_les_comptes_restes_sur_l_ancienne_signature_retrouvent_la_signature_personnelle()
    {
        // Situation laissée par une version précédente : agent retiré, comptes et réglage commun encore sur sa signature.
        var outlook = new FakeOutlook();
        outlook.WritePersonal("Rémi");
        outlook.Accounts[AccountKey] = (SignatureInstaller.BaseName, SignatureInstaller.BaseName);
        outlook.Settings[AgentRunner.NewSignatureSetting] = SignatureInstaller.BaseName;
        using var http = new HttpAgentServer(new Uri("http://127.0.0.1:9/"), TimeSpan.FromSeconds(1));
        var runner = new AgentRunner(outlook, http, StateDirectory(), _ => { });

        runner.Uninstall();

        Assert.Equal("Rémi", outlook.Accounts[AccountKey].New);
        Assert.Null(outlook.Accounts[AccountKey].Reply);
        Assert.False(outlook.Settings.ContainsKey(AgentRunner.NewSignatureSetting));
        Assert.True(outlook.Exists("Rémi"));
    }

    [Fact]
    public void Le_choix_de_la_personne_n_est_jamais_modifie()
    {
        var outlook = new FakeOutlook();
        outlook.WritePersonal("Perso");
        outlook.WritePersonal("Autre");
        outlook.Accounts[AccountKey] = ("Autre", null);
        using var http = new HttpAgentServer(new Uri("http://127.0.0.1:9/"), TimeSpan.FromSeconds(1));
        var runner = new AgentRunner(outlook, http, StateDirectory(), _ => { });

        runner.Uninstall();

        Assert.Equal(("Autre", (string?)null), outlook.Accounts[AccountKey]);
        Assert.True(outlook.Exists("Perso") && outlook.Exists("Autre"));
    }
}
