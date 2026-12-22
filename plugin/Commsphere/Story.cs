using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dalamud.Game.Text;

namespace Commsphere;

// ---------- what the server sends ----------

public class MemoryRoll
{
    public string Name { get; set; } = "";
    public string Label { get; set; } = "";
    public string Spec { get; set; } = "";
    public int Total { get; set; }
    public int Nat { get; set; }          // 20, 1, or 0 for anything else
}

public class MemoryData
{
    // a scene
    public int Rolls { get; set; }
    public List<MemoryRoll> Best { get; set; } = [];
    // a match
    public string Home { get; set; } = "";
    public string Away { get; set; } = "";
    public int HomeScore { get; set; }
    public int AwayScore { get; set; }
    public string Stage { get; set; } = "";
    public string Note { get; set; } = "";
}

public class MemoryPerson
{
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public string Display { get; set; } = "";
    public string Color { get; set; } = "";
    public bool Mine { get; set; }
    public bool Thanked { get; set; }
}

/// <summary>A page in the Journal: a scene (or a match) you were in, once it's over.</summary>
public class MemoryPage
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "scene";
    public string Title { get; set; } = "";
    public string World { get; set; } = "";
    public string Zone { get; set; } = "";
    public int Ward { get; set; }
    public long Started { get; set; }
    public long Ended { get; set; }
    public string Note { get; set; } = "";
    public MemoryData Data { get; set; } = new();
    public List<MemoryPerson> People { get; set; } = [];
}

public class MemoryList { public List<MemoryPage> Results { get; set; } = []; }

public class SphereLine
{
    public string Speaker { get; set; } = "";
    public string Text { get; set; } = "";
    public uint Icon { get; set; }
}

public class SphereReply
{
    public long Id { get; set; }
    public string Text { get; set; } = "";
    public long Created { get; set; }
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public string Display { get; set; } = "";
    public bool Mine { get; set; }
}

/// <summary>A memory sphere: a moment left at a spot in the world.</summary>
public class MemorySphere
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string World { get; set; } = "";
    public uint Territory { get; set; }
    public uint Map { get; set; }
    public string Zone { get; set; } = "";
    public int Ward { get; set; }
    public int Plot { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public string Owner { get; set; } = "";
    public string OwnerWorld { get; set; } = "";
    public string Display { get; set; } = "";
    public bool Mine { get; set; }
    public bool Mature { get; set; }
    public bool HiddenScan { get; set; }
    public string Audience { get; set; } = "anyone";     // anyone | team | bonds
    public string TeamId { get; set; } = "";
    public string TeamName { get; set; } = "";
    public string KeyItem { get; set; } = "";
    public string KeyName { get; set; } = "";
    public int Replies { get; set; }
    public int Plays { get; set; }
    public long Created { get; set; }
    public List<SphereLine> Lines { get; set; } = [];
    public List<SphereReply> Said { get; set; } = [];

    public Vector3 Pos => new(X, Y, Z);
    public MemorySphere Clone() => JsonSerializer.Deserialize<MemorySphere>(JsonSerializer.Serialize(this, Json.Options), Json.Options)!;
}

public class SphereList { public List<MemorySphere> Results { get; set; } = []; }

/// <summary>A bond as its owner sees it: what they are to you, and what you are to them.</summary>
public class Bond
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public string Display { get; set; } = "";
    public string Color { get; set; } = "";
    public string Status { get; set; } = "open";          // open | accepted
    public bool Incoming { get; set; }
    public string Label { get; set; } = "";
    public string Theirs { get; set; } = "";
    public bool Shown { get; set; } = true;
}

public class BondList { public List<Bond> Results { get; set; } = []; }
public class BondAsked { public bool Ok { get; set; } public bool Accepted { get; set; } }

public class BlitzMatch
{
    public string Id { get; set; } = "";
    public string HomeTeam { get; set; } = "";
    public string Home { get; set; } = "";
    public string HomeColor { get; set; } = "";
    public uint HomeIcon { get; set; }
    public string AwayTeam { get; set; } = "";
    public string Away { get; set; } = "";
    public string AwayColor { get; set; } = "";
    public uint AwayIcon { get; set; }
    public string Stage { get; set; } = "";
    public string Place { get; set; } = "";
    public string World { get; set; } = "";
    public long Starts { get; set; }
    public string Status { get; set; } = "planned";       // asked | planned | live | final | done
    public int HomeScore { get; set; }
    public int AwayScore { get; set; }
    public string Note { get; set; } = "";
    public string Side { get; set; } = "";                // home | away when you run that team, otherwise empty
    public string WaitingOn { get; set; } = "";           // whose answer it needs
}

public class MatchList { public List<BlitzMatch> Results { get; set; } = []; public bool Runs { get; set; } }

/// <summary>The next match on someone's profile.</summary>
public class NextMatch
{
    public string Id { get; set; } = "";
    public long Starts { get; set; }
    public string Place { get; set; } = "";
    public string Status { get; set; } = "";
    public string Home { get; set; } = "";
    public string Away { get; set; } = "";
}

public class TonightPerson
{
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public string Display { get; set; } = "";
    public string Color { get; set; } = "";
    public string Currently { get; set; } = "";
    public bool Ic { get; set; }
    public bool Adult { get; set; }
    public string Zone { get; set; } = "";
    public int Ward { get; set; }
    public string At { get; set; } = "";
}

public class TonightScene
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string World { get; set; } = "";
    public string Zone { get; set; } = "";
    public int Ward { get; set; }
    public string Owner { get; set; } = "";
    public int Count { get; set; }
}

public class TonightEvent
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string World { get; set; } = "";
    public string Location { get; set; } = "";
    public long Starts { get; set; }
    public string Host { get; set; } = "";
    public bool Mature { get; set; }
}

public class TonightData
{
    public string Dc { get; set; } = "";
    public List<TonightPerson> Lfrp { get; set; } = [];
    public List<TonightScene> Scenes { get; set; } = [];
    public List<TonightEvent> Events { get; set; } = [];
    public List<BlitzMatch> Matches { get; set; } = [];
}

public sealed partial class Api
{
    public Task<JsonElement> SceneRolled(string sceneId, long characterId, Dice.Roll r) =>
        Send<JsonElement>(HttpMethod.Post, $"/scenes/{sceneId}/rolled", new
        {
            characterId, spec = r.Expr, label = r.Label, total = r.Total,
            rolls = Regex.Matches(r.Dice, @"\d+").Select(m => int.Parse(m.Value)).Take(50).ToArray(),
        });

    public Task<MemoryList> Memories(long characterId) => Send<MemoryList>(HttpMethod.Get, $"/memories?characterId={characterId}");
    public Task<JsonElement> NoteMemory(string id, long characterId, string note) => Send<JsonElement>(HttpMethod.Put, $"/memories/{id}", new { characterId, note });
    public Task<JsonElement> ForgetMemory(string id, long characterId) => Send<JsonElement>(HttpMethod.Delete, $"/memories/{id}?characterId={characterId}");

    public Task<TonightData> Tonight(string world) => Send<TonightData>(HttpMethod.Get, $"/tonight?world={Uri.EscapeDataString(world)}");

    private static object SphereBody(MemorySphere s, long characterId, RpMap.Place p) => new
    {
        characterId, title = s.Title, lines = s.Lines, audience = s.Audience, teamId = s.TeamId, keyItem = s.KeyItem, hiddenScan = s.HiddenScan, mature = s.Mature,
        world = p.World, territory = p.Territory, map = p.Map, zone = p.Zone, ward = p.Ward, plot = p.Plot, x = p.Pos.X, y = p.Pos.Y, z = p.Pos.Z,
    };
    private static object Standing(RpMap.Place p, long characterId, string text = "") => new
    {
        characterId, text, world = p.World, territory = p.Territory, ward = p.Ward, x = p.Pos.X, y = p.Pos.Y, z = p.Pos.Z,
    };
    public Task<Created> LeaveSphere(MemorySphere s, long characterId, RpMap.Place p) => Send<Created>(HttpMethod.Post, "/spheres", SphereBody(s, characterId, p));
    public Task<JsonElement> EditSphere(MemorySphere s) => Send<JsonElement>(HttpMethod.Put, $"/spheres/{s.Id}", new
        { title = s.Title, lines = s.Lines, audience = s.Audience, teamId = s.TeamId, keyItem = s.KeyItem, hiddenScan = s.HiddenScan, mature = s.Mature });
    public Task<JsonElement> TakeBackSphere(string id) => Send<JsonElement>(HttpMethod.Delete, $"/spheres/{id}");
    public Task<SphereList> MySpheres() => Send<SphereList>(HttpMethod.Get, "/spheres/mine");
    public Task<SphereList> ZoneSpheres(string world, uint territory) => Send<SphereList>(HttpMethod.Get, $"/spheres?world={Uri.EscapeDataString(world)}&territory={territory}");
    public Task<SphereList> NearSpheres(RpMap.Place p) => Send<SphereList>(HttpMethod.Post, "/spheres/near", Standing(p, 0));
    public Task<MemorySphere> PlaySphere(string id, long characterId, RpMap.Place p) => Send<MemorySphere>(HttpMethod.Post, $"/spheres/{id}/play", Standing(p, characterId));
    public Task<MemorySphere> ReplySphere(string id, long characterId, RpMap.Place p, string text) => Send<MemorySphere>(HttpMethod.Post, $"/spheres/{id}/reply", Standing(p, characterId, text));
    public Task<JsonElement> RemoveReply(string id, long reply) => Send<JsonElement>(HttpMethod.Delete, $"/spheres/{id}/replies/{reply}");
    public Task<JsonElement> ReportSphere(MemorySphere s, string reason) => Send<JsonElement>(HttpMethod.Post, "/report", new { name = s.Owner, world = s.OwnerWorld, sphereId = s.Id, reason });

    public Task<BondList> Bonds(long characterId) => Send<BondList>(HttpMethod.Get, $"/bonds?characterId={characterId}");
    public Task<BondAsked> AskBond(long characterId, string toName, string toWorld, string label) => Send<BondAsked>(HttpMethod.Post, "/bonds", new { characterId, toName, toWorld, label });
    public Task<JsonElement> SaveBond(long id, long characterId, string label, bool shown, bool accept) => Send<JsonElement>(HttpMethod.Put, $"/bonds/{id}", new { characterId, label, shown, accept });
    public Task<JsonElement> EndBond(long id, long characterId) => Send<JsonElement>(HttpMethod.Delete, $"/bonds/{id}?characterId={characterId}");

    public Task<MatchList> Matches(string teamId) => Send<MatchList>(HttpMethod.Get, $"/matches?team={teamId}");
    public Task<BlitzMatch> Match(string id) => Send<BlitzMatch>(HttpMethod.Get, $"/matches/{id}");
    public Task<Created> NewMatch(string teamId, string awayTeamId, string awayName, long starts, string place, string stage) =>
        Send<Created>(HttpMethod.Post, "/matches", new { teamId, awayTeamId, awayName, starts, place, stage });
    public Task<BlitzMatch> MatchAction(string id, string action, int homeScore = 0, int awayScore = 0, string note = "", long starts = 0, string place = "", string stage = "") =>
        Send<BlitzMatch>(HttpMethod.Put, $"/matches/{id}", new { action, homeScore, awayScore, note, starts, place, stage });
    public Task<JsonElement> CancelMatch(string id) => Send<JsonElement>(HttpMethod.Delete, $"/matches/{id}");
}

/// <summary>
/// Memories, spheres, bonds and Tonight: keeps what the server sent, asks again when it's time, and says so in
/// chat when there's something new. Loads happen in the background and never block the buttons (Session.Act does those).
/// </summary>
public static class Story
{
    // ---------- background loads: one at a time for each kind ----------

    private static readonly HashSet<string> Running = [];

    private static void Load<T>(string key, Func<Task<T>> call, Action<T> done, Action<string>? failed = null)
    {
        lock (Running) if (!Running.Add(key)) return;
        Task.Run(async () =>
        {
            try
            {
                var r = await call();
                await Plugin.Framework.RunOnFrameworkThread(() => done(r));
            }
            catch (Exception e)
            {
                Plugin.Log.Debug($"Commsphere {key}: {e.Message}");
                if (failed != null) await Plugin.Framework.RunOnFrameworkThread(() => failed(e.Message));
            }
            finally { lock (Running) Running.Remove(key); }
        });
    }

    /// <summary>Send something that's fine to lose (nothing waits for it).</summary>
    public static void Quietly(Func<Task> call) => Task.Run(async () => { try { await call(); } catch (Exception e) { Plugin.Log.Debug("Commsphere: " + e.Message); } });

    private static bool Ready => Plugin.Session.Current != null && !string.IsNullOrEmpty(Plugin.Config.Token) && !string.IsNullOrEmpty(Plugin.Config.ServerUrl);

    public static void Init() { }

    public static void Reset()
    {
        Memories = null; memoriesFor = -1; known = null; nextMemories = DateTime.MinValue;
        Bonds = null; bondsFor = -1; bondsWaiting = -1;
        groupInvites = groupAsks = 0;
        Tonight = null; nextTonight = DateTime.MinValue; TonightFailed = false;
        ZoneSpheres = []; NearSpheres = []; MySpheres = null; zoneKey = "";
        Recording = null;
        Matches.Clear();
    }

    /// <summary>Once a second.</summary>
    public static void Tick()
    {
        if (!Ready) return;
        var c = Plugin.Session.Current!;
        if (memoriesFor != c.Id) { Memories = null; known = null; memoriesFor = c.Id; nextMemories = DateTime.MinValue; }
        if (DateTime.UtcNow >= nextMemories) LoadMemories();
        TickSpheres();
    }

    // ---------- memories ----------

    public static List<MemoryPage>? Memories;
    private static long memoriesFor = -1;
    private static HashSet<string>? known;       // ids we've already told you about
    private static DateTime nextMemories = DateTime.MinValue;

    /// <summary>Pages you haven't looked at yet.</summary>
    public static int NewMemories
    {
        get
        {
            if (Memories == null || Plugin.Session.Current is not { } c) return 0;
            var seen = Plugin.Config.MemorySeen.GetValueOrDefault(c.Id);
            return Memories.Count(m => m.Ended > seen);
        }
    }

    public static void MemoriesSeen()
    {
        if (Memories is not { Count: > 0 } || Plugin.Session.Current is not { } c) return;
        var newest = Memories.Max(m => m.Ended);
        if (Plugin.Config.MemorySeen.GetValueOrDefault(c.Id) >= newest) return;
        Plugin.Config.MemorySeen[c.Id] = newest;
        Plugin.Config.Save();
    }

    public static void LoadMemories()
    {
        if (!Ready) return;
        nextMemories = DateTime.UtcNow.AddMinutes(10);
        var cid = Plugin.Session.Current!.Id;
        Load("memories", () => Plugin.Api.Memories(cid), r =>
        {
            if (memoriesFor != cid) return;
            Memories = r.Results;
            if (known != null)
                foreach (var m in Memories.Where(m => !known.Contains(m.Id)).Take(3))
                {
                    Plugin.Chat.Print($"[Commsphere] {(m.Kind == "match" ? "The result of" : "A memory of")} \"{m.Title}\" is in your Journal.");
                    Sfx.Request(Sfx.Kind.Open);
                }
            known = Memories.Select(m => m.Id).ToHashSet();
        });
    }

    /// <summary>The scene you were in is over (or you left): its page may be there now.</summary>
    public static void SceneOver() => nextMemories = DateTime.UtcNow.AddSeconds(1);

    // ---------- bonds ----------

    public static List<Bond>? Bonds;
    private static long bondsFor = -1;
    private static int bondsWaiting = -1;
    public static int BondsWaiting => Math.Max(0, bondsWaiting);

    public static void LoadBonds()
    {
        if (!Ready) return;
        var cid = Plugin.Session.Current!.Id;
        bondsFor = cid;
        Load("bonds", () => Plugin.Api.Bonds(cid), r =>
        {
            if (bondsFor != cid) return;
            // someone you asked has said yes since last time
            foreach (var b in r.Results.Where(b => b.Status == "accepted" && Bonds?.Any(o => o.Id == b.Id && o.Status == "open" && !o.Incoming) == true))
                Plugin.Chat.Print($"[Commsphere] {b.Display} said yes to your bond. You're their {b.Theirs}, and it's on both your profiles.");
            Bonds = r.Results;
            bondsWaiting = Bonds.Count(b => b.Incoming && b.Status == "open");
        });
    }

    public static void EnsureBonds() { if (Plugin.Session.Current is { } c && bondsFor != c.Id) { Bonds = null; LoadBonds(); } }

    /// <summary>Your bond with someone, asked for or agreed. Null when there isn't one (or it hasn't loaded yet).</summary>
    public static Bond? BondWith(string name, string world)
    {
        EnsureBonds();
        return Bonds?.FirstOrDefault(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && b.World.Equals(world, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>What someone is to you in a word, whether it's shared or only yours. "" when nothing.</summary>
    public static string BondWord(string name, string world)
    {
        if (BondWith(name, world) is { Label: not "" } b) return b.Label;
        return Plugin.Config.PrivateBonds.GetValueOrDefault(Configuration.Key(name, world))?.Word ?? "";
    }

    public static void KeepPrivate(string name, string world, string display, string word)
    {
        var key = Configuration.Key(name, world);
        if (word == "") Plugin.Config.PrivateBonds.Remove(key);
        else Plugin.Config.PrivateBonds[key] = new PrivateBond { Name = name, World = world, Display = display, Word = word };
        Plugin.Config.Save();
    }

    private static string bondMark = "";
    private static long markFor = -1;

    /// <summary>From the check-in: one of your bonds changed (they said yes, or ended it), so look again.</summary>
    public static void BondsMarked(string mark)
    {
        if (mark == "" || Plugin.Session.Current is not { } c) return;   // an older server doesn't send it
        var changed = markFor == c.Id && mark != bondMark;
        (bondMark, markFor) = (mark, c.Id);
        if (!changed || bondsFor != c.Id) return;
        LoadBonds();
        Plugin.Cache.Forget();
    }

    /// <summary>The count that comes along with the regular check-in.</summary>
    public static void BondRequests(int n)
    {
        if (n > bondsWaiting && n > 0)
        {
            ChatLinks.Say($"{(n == 1 ? "Someone would like" : $"{n} people would like")} a bond with your character.", "Answer", "bonds");
            if (bondsFor >= 0) LoadBonds();
        }
        bondsWaiting = n;
    }

    private static int groupInvites, groupAsks;

    /// <summary>Also from the check-in: says it once in chat when a group invites you, or someone asks to join yours.</summary>
    public static void GroupNews(int invites, int asks)
    {
        if (invites > groupInvites) ChatLinks.Say("A group has invited your character.", "Answer", "groups");
        if (asks > groupAsks) ChatLinks.Say("Someone is asking to join your group.", "Answer", "groups");
        if (invites > groupInvites || asks > groupAsks) NewsFresh = true;
        (groupInvites, groupAsks) = (invites, asks);
    }

    public static bool NewsFresh;                 // the FC list should look again
    public static int GroupsWaiting => groupInvites + groupAsks;

    /// <summary>One was answered here: don't wait for the next check-in to take it off the count.</summary>
    public static void GroupAnswered(bool invite)
    {
        if (invite) groupInvites = Math.Max(0, groupInvites - 1); else groupAsks = Math.Max(0, groupAsks - 1);
        NewsFresh = true;
    }

    // ---------- tonight ----------

    public static TonightData? Tonight;
    public static bool TonightFailed;            // an older server doesn't have it
    private static DateTime nextTonight = DateTime.MinValue;

    public static void EnsureTonight(bool now = false)
    {
        if (!Ready || !now && DateTime.UtcNow < nextTonight || RpMap.Where() is not { } here) return;
        nextTonight = DateTime.UtcNow.AddMinutes(2);
        Load("tonight", () => Plugin.Api.Tonight(here.World), r => { Tonight = r; TonightFailed = false; }, _ => TonightFailed = Tonight == null);
    }

    // ---------- matches ----------

    public static readonly Dictionary<string, MatchList> Matches = [];

    public static void LoadMatches(string teamId) => Load("matches:" + teamId, () => Plugin.Api.Matches(teamId), r => Matches[teamId] = r);

    // ---------- spheres ----------

    public const float Reach = 15f;
    public static List<MemorySphere> ZoneSpheres = [];    // the ones that float in this zone
    public static List<MemorySphere> NearSpheres = [];    // within reach, hidden ones too (while the Spheres page is up)
    public static List<MemorySphere>? MySpheres;
    private static string zoneKey = "";
    private static DateTime nextZone = DateTime.MinValue, nextNear = DateTime.MinValue;

    private static void TickSpheres()
    {
        if (!Plugin.Config.ShowSpheres || RpMap.Where() is not { } w) return;
        var key = $"{w.World}|{w.Territory}";
        if (key != zoneKey) { zoneKey = key; ZoneSpheres = []; nextZone = DateTime.UtcNow.AddSeconds(3); }
        if (DateTime.UtcNow < nextZone) return;
        nextZone = DateTime.UtcNow.AddMinutes(15);
        Load("zone spheres", () => Plugin.Api.ZoneSpheres(w.World, w.Territory), r => { if (zoneKey == key) ZoneSpheres = r.Results; });
    }

    public static void LookForSpheres(bool now = false)
    {
        if (!Ready || !now && DateTime.UtcNow < nextNear || RpMap.Where() is not { } w) return;
        nextNear = DateTime.UtcNow.AddSeconds(8);
        Load("near spheres", () => Plugin.Api.NearSpheres(w), r => NearSpheres = r.Results);
    }

    private static DateTime nextMine = DateTime.MinValue;
    /// <summary>Safe to call every frame until they've arrived.</summary>
    public static void LoadMySpheres()
    {
        if (!Ready || MySpheres == null && DateTime.UtcNow < nextMine) return;
        nextMine = DateTime.UtcNow.AddSeconds(6);
        Load("my spheres", () => Plugin.Api.MySpheres(), r => MySpheres = r.Results);
    }

    /// <summary>One was left, changed or taken back: look again.</summary>
    public static void SpheresChanged() { nextZone = DateTime.UtcNow; LookForSpheres(true); LoadMySpheres(); }

    public static void Play(MemorySphere s)
    {
        if (Plugin.Session.Current is not { } c || RpMap.Where() is not { } p) return;
        Plugin.Session.Act(api => api.PlaySphere(s.Id, c.Id, p), full =>
        {
            if (Plugin.Config.SpheresPlayed.Add(full.Id)) Plugin.Config.Save();
            Plugin.Talk.PlayMemory(full.Title, full.Lines, () => Plugin.SphereWin.Show(full));
        });
    }

    // ---------- recording: what you say and do goes into the sphere you're making (only you, nobody else) ----------

    public static List<SphereLine>? Recording;
    public const int MaxLines = 24;
    private static readonly Regex NpcSaid = new(@"^\|\s*(.{1,40}?) (?:says|yells|whispers|asks|exclaims|shouts|murmurs): (.+)$", RegexOptions.Compiled);

    public static void Record(XivChatType kind, string sender, string text)
    {
        if (Recording == null || kind is not (XivChatType.Say or XivChatType.Yell or XivChatType.Shout or XivChatType.CustomEmote)) return;
        var me = Plugin.Ot.LocalPlayer?.Name.TextValue ?? "";
        if (me == "" || !sender.Contains(me)) return;
        text = text.Trim();
        if (text == "" || text.StartsWith("[Roll]") || text.StartsWith("((")) return;
        if (Recording.Count >= MaxLines) { Plugin.Session.Note("The sphere is full.", true); Recording = null; return; }
        var name = Plugin.Session.CardById(Plugin.Session.Current?.ActiveCard)?.DisplayName(me) ?? me;
        if (kind == XivChatType.CustomEmote && NpcSaid.Match(text) is { Success: true } n)
            Recording.Add(new SphereLine { Speaker = n.Groups[1].Value, Text = Cut(n.Groups[2].Value.Trim('"')) });
        else if (kind == XivChatType.CustomEmote)
            Recording.Add(new SphereLine { Text = Cut($"{name} {text.TrimStart('|', ' ')}") });
        else
            Recording.Add(new SphereLine { Speaker = Cut(name, 40), Text = Cut(text) });
    }

    private static string Cut(string s, int n = 400) => s.Length <= n ? s : s[..n];
}
