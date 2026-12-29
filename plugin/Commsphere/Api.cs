using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Commsphere;

public class ApiException(string message, int status = 0) : Exception(message) { public int Status => status; }

/// <summary>Talks to the Commsphere server (Cloudflare Worker).</summary>
public sealed partial class Api : IDisposable
{
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly Configuration config;

    public Api(Configuration config)
    {
        this.config = config;
        http.DefaultRequestHeaders.UserAgent.ParseAdd("CommspherePlugin/0.1");
    }

    public void Dispose() => http.Dispose();

    private string Base => config.ServerUrl.TrimEnd('/');

    private async Task<T> Send<T>(HttpMethod method, string path, object? body = null, bool signedIn = true, bool allow404 = false)
    {
        if (string.IsNullOrWhiteSpace(config.ServerUrl))
            throw new ApiException("No server address yet. Add it in the Settings tab.");

        using var req = new HttpRequestMessage(method, Base + path);
        if (signedIn && !string.IsNullOrEmpty(config.Token))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.Token);
        if (body is byte[] raw)
        {
            req.Content = new ByteArrayContent(raw);
            req.Content.Headers.ContentType = new MediaTypeHeaderValue(raw.Length > 4 && raw[0] == 0x89 && raw[1] == 0x50 ? "image/png" : "image/jpeg");
        }
        else if (body != null)
            req.Content = new StringContent(JsonSerializer.Serialize(body, Json.Options), Encoding.UTF8, "application/json");

        HttpResponseMessage res;
        try
        {
            res = await http.SendAsync(req);
        }
        catch (Exception e)
        {
            throw new ApiException($"Couldn't reach the Commsphere server ({e.GetBaseException().Message}).");
        }

        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode && !(allow404 && res.StatusCode == HttpStatusCode.NotFound))
        {
            string message;
            try { message = JsonDocument.Parse(text).RootElement.GetProperty("error").GetString() ?? res.ReasonPhrase ?? "Error"; }
            catch { message = $"Server answered {(int)res.StatusCode}."; }
            // the server's day ends at midnight UTC, which is nobody's midnight: say it in their time
            if (message.Contains("midnight UTC"))
                message = $"The Commsphere server is out of saves for today. Saving works again at {DateTime.UtcNow.Date.AddDays(1).ToLocalTime():h:mm tt}.";
            throw new ApiException(message, (int)res.StatusCode);
        }

        Everyone.Read(text);
        return JsonSerializer.Deserialize<T>(text, Json.Options)!;
    }

    public Task<StartResponse> Start(string name, string world, string lodestone) =>
        Send<StartResponse>(HttpMethod.Post, "/auth/start", new { name, world, lodestoneId = lodestone }, signedIn: false);

    public Task<MeResponse> Verify(string lodestoneId) =>
        Send<MeResponse>(HttpMethod.Post, "/auth/verify", new { lodestoneId });

    /// <summary>What XIVAuth needs to know us by. No id: this server doesn't offer it.</summary>
    public Task<XivAuthInfo> XivAuthInfo() => Send<XivAuthInfo>(HttpMethod.Get, "/auth/xivauth", signedIn: false);
    public Task<MeResponse> XivAuthLink(string code, string verifier) => Send<MeResponse>(HttpMethod.Post, "/auth/xivauth", new { code, verifier });

    public Task<MeResponse> Me() => Send<MeResponse>(HttpMethod.Get, "/me");

    public Task<JsonElement> DeleteAccount() => Send<JsonElement>(HttpMethod.Delete, "/me");

    public Task<Card> CreateCard(Card c) =>
        Send<Card>(HttpMethod.Post, "/cards", new { label = c.Label, characteristics = c.Characteristics, about = c.About, misc = c.Misc });

    public Task<Card> SaveCard(Card c) =>
        Send<Card>(HttpMethod.Put, $"/cards/{c.Id}", new { label = c.Label, characteristics = c.Characteristics, about = c.About, misc = c.Misc });

    public Task<JsonElement> DeleteCard(string id) => Send<JsonElement>(HttpMethod.Delete, $"/cards/{id}");
    public Task<Pet> CreatePet(Pet p) => Send<Pet>(HttpMethod.Post, "/pets", new { characterId = p.CharacterId, kind = p.Kind, gameId = p.GameId, data = p.Data });
    public Task<Pet> SavePet(Pet p) => Send<Pet>(HttpMethod.Put, $"/pets/{p.Id}", new { kind = p.Kind, gameId = p.GameId, data = p.Data });
    public Task<JsonElement> DeletePet(string id) => Send<JsonElement>(HttpMethod.Delete, $"/pets/{id}");

    public Task<JsonElement> UpdateCharacter(long id, object changes) =>
        Send<JsonElement>(HttpMethod.Put, $"/characters/{id}", changes);

    public Task<JsonElement> RemoveCharacter(long id) => Send<JsonElement>(HttpMethod.Delete, $"/characters/{id}");

    public Task<JsonElement> RefreshPortrait(long id) => Send<JsonElement>(HttpMethod.Post, $"/characters/{id}/portrait");

    public Task<JsonElement> Report(string name, string world, string? cardId, string reason, string? postId = null, string? teamId = null, long? pfId = null) =>
        Send<JsonElement>(HttpMethod.Post, "/report", new { name, world, cardId, postId, teamId, pfId, reason });

    public Task<VersionResponse> Versions(IEnumerable<(string Name, string World)> chars) =>
        Send<VersionResponse>(HttpMethod.Post, "/versions", new { chars = chars.Select(c => new { name = c.Name, world = c.World }) }, signedIn: false);

    // Party Finder
    public Task<JsonElement> ShareMap(object where) => Send<JsonElement>(HttpMethod.Post, "/map", where);
    public Task<JsonElement> StopMap(long characterId) => Send<JsonElement>(HttpMethod.Delete, $"/map/{characterId}");
    public Task<MapList> Map(string world, uint territory) =>
        Send<MapList>(HttpMethod.Get, $"/map?world={Uri.EscapeDataString(world)}&territory={territory}");
    public Task<JsonElement> SharePartyFinder(List<object> listings) => Send<JsonElement>(HttpMethod.Post, "/pf", new { listings });
    public Task<PfList> PartyFinder(string dc, string kind, string section, string sub, string q) =>
        Send<PfList>(HttpMethod.Get, $"/pf?dc={Uri.EscapeDataString(dc)}&kind={kind}&section={section}&sub={sub}&q={Uri.EscapeDataString(q)}", signedIn: false);

    // uploaded portraits
    public Task<JsonElement> UploadPicture(long characterId, byte[] jpeg) => Send<JsonElement>(HttpMethod.Post, $"/characters/{characterId}/picture", jpeg);
    public Task<JsonElement> RemovePicture(long characterId) => Send<JsonElement>(HttpMethod.Delete, $"/characters/{characterId}/picture");
    public Task<JsonElement> UploadCardPicture(string cardId, byte[] jpeg) => Send<JsonElement>(HttpMethod.Post, $"/cards/{cardId}/picture", jpeg);
    public Task<JsonElement> RemoveCardPicture(string cardId) => Send<JsonElement>(HttpMethod.Delete, $"/cards/{cardId}/picture");
    public Task<JsonElement> UploadCardIcon(string cardId, byte[] png) => Send<JsonElement>(HttpMethod.Post, $"/cards/{cardId}/icon", png);
    public Task<JsonElement> RemoveCardIcon(string cardId) => Send<JsonElement>(HttpMethod.Delete, $"/cards/{cardId}/icon");

    // applications
    public Task<JsonElement> Apply(string postId, long characterId, string message) =>
        Send<JsonElement>(HttpMethod.Post, $"/board/{postId}/apply", new { characterId, message });
    public Task<JsonElement> Withdraw(string postId) => Send<JsonElement>(HttpMethod.Delete, $"/board/{postId}/apply");
    public Task<ApplicantList> Applicants(string postId) => Send<ApplicantList>(HttpMethod.Get, $"/board/{postId}/applications");
    public Task<JsonElement> Decide(string applicationId, string status, string position) =>
        Send<JsonElement>(HttpMethod.Post, $"/applications/{applicationId}", new { status, position });
    public Task<MyApplicationList> MyApplications() => Send<MyApplicationList>(HttpMethod.Get, "/me/applications");

    // teams
    public Task<TeamList> Teams(string q, string kind, bool recruiting, bool mine, int offset, string focus = "") =>
        Send<TeamList>(HttpMethod.Get, $"/teams?q={Uri.EscapeDataString(q)}&kind={kind}&recruiting={(recruiting ? 1 : 0)}&mine={(mine ? 1 : 0)}&offset={offset}&focus={focus}");
    public Task<Team> Team(string id) => Send<Team>(HttpMethod.Get, $"/teams/{id}");
    public Task<Team> CreateTeam(TeamDraft d) => Send<Team>(HttpMethod.Post, "/teams", d);
    public Task<Team> UpdateTeam(string id, TeamDraft d) => Send<Team>(HttpMethod.Put, $"/teams/{id}", d);
    public Task<JsonElement> DeleteTeam(string id) => Send<JsonElement>(HttpMethod.Delete, $"/teams/{id}");
    public Task<Team> SetMember(string id, long characterId, object change) => Send<Team>(HttpMethod.Put, $"/teams/{id}/members/{characterId}", change);
    public Task<Team> UploadTeamPicture(string id, bool banner, byte[] image) => Send<Team>(HttpMethod.Post, $"/teams/{id}/picture?kind={(banner ? "banner" : "logo")}", image);
    public Task<Team> RemoveTeamPicture(string id, bool banner) => Send<Team>(HttpMethod.Delete, $"/teams/{id}/picture?kind={(banner ? "banner" : "logo")}");
    public Task<Team> ReadCrest(string id) => Send<Team>(HttpMethod.Post, $"/teams/{id}/crest");
    public Task<Team> AskToJoin(string id, long characterId, string message) => Send<Team>(HttpMethod.Post, $"/teams/{id}/asks", new { characterId, message });
    public Task<Team> InviteToTeam(string id, string name, string world) => Send<Team>(HttpMethod.Post, $"/teams/{id}/invites", new { name, world });
    public Task<Team> InviteMany(string id, IEnumerable<(string Name, string World)> people) => Send<Team>(HttpMethod.Post, $"/teams/{id}/invites", new { people = people.Select(p => new { name = p.Name, world = p.World }) });
    public Task<Team> AnswerAsk(string id, long characterId, bool accept) => Send<Team>(HttpMethod.Post, $"/teams/{id}/asks/{characterId}", new { accept });
    public Task<Team> TakeBackAsk(string id, long characterId) => Send<Team>(HttpMethod.Delete, $"/teams/{id}/asks/{characterId}");
    public Task<Team> AddOwnCharacter(string id, long characterId) => Send<Team>(HttpMethod.Post, $"/teams/{id}/members/{characterId}");
    public Task<JsonElement> RemoveMember(string id, long characterId) => Send<JsonElement>(HttpMethod.Delete, $"/teams/{id}/members/{characterId}");

    // moderation
    public Task<AdminReportList> AdminReports(bool closed) => Send<AdminReportList>(HttpMethod.Get, $"/admin/reports?status={(closed ? "closed" : "open")}");
    public Task<JsonElement> AdminSetReport(long id, bool closed, string note) =>
        Send<JsonElement>(HttpMethod.Post, $"/admin/reports/{id}", new { status = closed ? "closed" : "open", note });
    public Task<JsonElement> AdminHide(string what, string id, bool hidden) => Send<JsonElement>(HttpMethod.Post, "/admin/hide", new { what, id, hidden });
    public Task<ModeratorList> AdminTeam() => Send<ModeratorList>(HttpMethod.Get, "/admin/team");
    public Task<ModeratorList> AdminTeam(string name, string world, bool on) => Send<ModeratorList>(HttpMethod.Post, "/admin/team", new { name, world, on });
    public Task<JsonElement> AdminBan(string account, bool banned) => Send<JsonElement>(HttpMethod.Post, "/admin/ban", new { account, banned });

    // LFRP board
    public Task<BoardResponse> Board(string kind, string section, string sub, string world, string q, int offset) =>
        Send<BoardResponse>(HttpMethod.Get,
            $"/board?kind={kind}&section={section}&sub={sub}&world={Uri.EscapeDataString(world)}&q={Uri.EscapeDataString(q)}&offset={offset}");

    public Task<BoardPost> CreatePost(PostDraft d) => Send<BoardPost>(HttpMethod.Post, "/board", d);
    public Task<BoardPost> UpdatePost(string id, PostDraft d) => Send<BoardPost>(HttpMethod.Put, $"/board/{id}", d);
    public Task<JsonElement> DeletePost(string id) => Send<JsonElement>(HttpMethod.Delete, $"/board/{id}");
    public Task<JsonElement> BumpPost(string id) => Send<JsonElement>(HttpMethod.Post, $"/board/{id}/bump");

    public Task<DirectoryResponse> Directory(string q, string world, bool onAirOnly, int offset) =>
        Send<DirectoryResponse>(HttpMethod.Get,
            $"/directory?q={Uri.EscapeDataString(q)}&world={Uri.EscapeDataString(world)}&ic={(onAirOnly ? 1 : 0)}&offset={offset}", signedIn: false);

    public Task<PublicProfile> Profile(string name, string world) =>
        Send<PublicProfile>(HttpMethod.Get, $"/p?name={Uri.EscapeDataString(name)}&world={Uri.EscapeDataString(world)}", signedIn: false, allow404: true);
}
