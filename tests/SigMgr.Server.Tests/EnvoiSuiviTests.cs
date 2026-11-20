using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace SigMgr.Server.Tests;

/// <summary>
/// Refonte, chantier R3 : suivi d'un envoi aux PC. Les personnes ciblées sont comptées à part des adresses et des PC ;
/// un PC qui a confirmé l'envoi (ou un plus récent) donne l'heure de sa confirmation, un PC en retard n'en donne pas.
/// </summary>
public sealed class EnvoiSuiviTests
{
    private static async Task<JsonNode> Json(HttpResponseMessage response)
    {
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, response.StatusCode + " : " + body);
        return JsonNode.Parse(body)!;
    }

    private static StringContent Body(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task Poste(HttpClient client, string id, string account, long applied)
    {
        string checkin = "{\"agentId\":\"" + id + "\",\"machine\":\"PC-" + id[..4] + "\",\"user\":\"u\",\"officeVersion\":\"16.0\",\"accounts\":[\"" + account + "\"],\"activeVersion\":" + applied + ",\"agentVersion\":\"0.1.0\"}";
        await Json(await client.PostAsync("/api/agent/checkin", Body(checkin)));
        string report = "{\"agentId\":\"" + id + "\",\"appliedVersion\":" + applied + ",\"corrections\":0,\"message\":\"\",\"agentVersion\":\"0.1.0\",\"strictMode\":false,"
            + "\"accounts\":[{\"account\":\"" + account + "\",\"appliedAddress\":\"" + account + "\",\"signatureName\":\"Signature Manager\",\"status\":\"Installed\",\"detail\":\"\"}]}";
        HttpResponseMessage reported = await client.PostAsync("/api/agent/report", Body(report));
        Assert.Equal(HttpStatusCode.OK, reported.StatusCode);
    }

    [Fact]
    public async Task Suivi_d_un_envoi_personnes_ciblees_et_confirmations_des_PC()
    {
        await using var server = new ServerFixture();
        await server.InitializeAsync();
        using HttpClient client = server.Client();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/publish", null)).StatusCode);

        string ajour = new('a', 32);
        string enRetard = new('b', 32);
        await Poste(client, ajour, "alice.martin@exemple.fr", 1);
        await Poste(client, enRetard, "bruno.leroy@exemple.fr", 0);

        JsonNode suivi = await Json(await client.GetAsync("/api/publications/1/suivi"));
        int persons = suivi["persons"]!.GetValue<int>();
        int withSignature = suivi["personsWithSignature"]!.GetValue<int>();
        Assert.Equal(1, suivi["version"]!.GetValue<long>());
        Assert.True(persons > 0 && withSignature > 0 && withSignature <= persons, suivi.ToJsonString());
        Assert.True(suivi["addresses"]!.GetValue<int>() >= persons);
        // Le compte technique (« aucune signature ») est ciblé mais ne reçoit rien.
        Assert.True(withSignature < persons);

        JsonObject confirmations = suivi["confirmations"]!.AsObject();
        Assert.True(confirmations.ContainsKey(ajour));
        Assert.False(confirmations.ContainsKey(enRetard));
        Assert.False(confirmations[ajour]!["atMost"]!.GetValue<bool>());
        Assert.NotNull(confirmations[ajour]!["atUtc"]);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/publications/99/suivi")).StatusCode);
    }
}
