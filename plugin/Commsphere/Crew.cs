using System.Text.Json;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.UI.Info;

namespace Commsphere;

public class CrewPerson
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public string Display { get; set; } = "";
    public bool Lead { get; set; }
    public bool You { get; set; }
    public bool Asks { get; set; }               // waiting for the leader's yes
    public bool Here { get; set; }               // heard from lately
    public bool PartyLead { get; set; }          // marked by whoever leads the quest: their party's theirs to bring and to start battles for
    public long Team { get; set; }               // whose party they've been put in
    public string Says { get; set; } = "";       // somebody who's been asked: invite, yes or no
}

public class CrewState
{
    public string Id { get; set; } = "";
    public bool Waiting { get; set; }            // you've asked, and they haven't said
    public string Item { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Adult { get; set; }
    public string Code { get; set; } = "";
    public int Step { get; set; }
    public int Turn { get; set; }                // goes up every time the stage changes, even back to one there's been before
    public int Talk { get; set; }                // the turn the leader last spoke to somebody in
    public bool Done { get; set; }
    public bool Ended { get; set; }              // whoever leads it has given it up, and
    public bool Held { get; set; }               // put it down for now
    public long Made { get; set; }               // when they last started it from the beginning
    public List<int> Spots { get; set; } = [];
    public List<CrewPerson> People { get; set; } = [];
    public List<CrewPerson> Guests { get; set; } = [];
    public long Since { get; set; }              // how long this stage has been going
    public int Rested { get; set; }              // how often one of you has touched a save point, and saved at one, and who did last
    public int Saved { get; set; }
    public long RestBy { get; set; }
}

/// <summary>Somebody wants you along.</summary>
public class CrewInvite
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string From { get; set; } = "";
    public bool Adult { get; set; }
    public bool PartyLead { get; set; }
    public bool Coming { get; set; }
    public int Step { get; set; }
    public int Steps { get; set; }
    public int People { get; set; }
}

public class CrewInvites { public List<CrewInvite> Results { get; set; } = []; }

public class CrewFound { public long Made { get; set; } public string Id { get; set; } = ""; public string Name { get; set; } = ""; public bool Adult { get; set; } }
public class CrewSpot { public bool First { get; set; } }

public sealed partial class Api
{
    public Task<CrewState> CrewOpen(long me, string item, int step, object with) => Send<CrewState>(HttpMethod.Post, "/crews", new { characterId = me, item, step, with });
    public Task<CrewFound> CrewFind(long me, object? lead, object party, object all) => Send<CrewFound>(HttpMethod.Post, "/crews/find", new { characterId = me, lead, party, all });
    public Task<CrewInvites> CrewInvites(long me) => Send<CrewInvites>(HttpMethod.Post, "/crews/invites", new { characterId = me });
    public Task<CrewState> CrewByCode(long me, string code) => Send<CrewState>(HttpMethod.Post, "/crews/code", new { characterId = me, code });
    public Task<CrewState> CrewAsk(long me, string name, string world) => Send<CrewState>(HttpMethod.Post, "/crews/ask", new { characterId = me, name, world });
    public Task<CrewState> CrewDo(string id, string what, object how) => Send<CrewState>(HttpMethod.Post, $"/crews/{id}/{what}", how);
    public Task<CrewSpot> CrewClaim(string id, long me, int n, int turn) => Send<CrewSpot>(HttpMethod.Post, $"/crews/{id}/spot", new { characterId = me, n, turn });
}

/// <summary>
/// One quest between everybody. Your party's on whatever its leader's on; an alliance's parties each go by their own leader, and by
/// each other's when theirs has nothing on; and a party that's joined another group brings everyone in it along. The leader moves the
/// story on. Anyone can find what a stage hides, or win its battle, and it's done for all of them.
/// </summary>
public static class Crew
{
    private static Configuration Cfg => Plugin.Config;
    private static long Me => Plugin.Session.Current?.Id ?? 0;

    public static CrewState? Now { get; private set; }
    /// <summary>Your own copy of where it's up to.</summary>
    public static QuestProgress? Mine { get; private set; }
    public static bool On => Now != null && Mine != null;
    public static bool Lead => Now?.People.Any(p => p is { You: true, Lead: true }) == true;
    public static CrewPerson? Leader => Now?.People.FirstOrDefault(p => p.Lead);
    public static bool Shares(QuestProgress p) => On && p == Mine;
    /// <summary>You've asked to come along with somebody.</summary>
    public static string Asked { get; private set; } = "";
    /// <summary>Your party's on something you'd want to be asked about first.</summary>
    public static CrewFound? Offer { get; private set; }
    /// <summary>The next move on is one everybody's already made. Once only: anything a step's own rules do after that is the leader's to pass on.</summary>
    public static bool Taken() { var a = applying; applying = false; return a; }
    private static bool applying;

    /// <summary>What's kept for one group. Requests hold on to it, so one that's still on its way when you've left goes where it was meant to.</summary>
    private sealed class Link(string id) { public readonly string Id = id; public int Turn; public int Sending; public bool ByParty; public int Rested = -1, Saved = -1; }
    private static Link? link;
    private static readonly Dictionary<string, long> refused = [];   // groups you've left, and when they'd been started: you're not taken straight back, until it's started again
    private static string told = "";                              // who you last said was with you
    private static DateTime nextSync, nextLook, nextRule, alone = DateTime.MaxValue, held;
    private static int heard;                                     // the turn whose talk you've been played
    private static readonly HashSet<long> knocks = [];

    // ---------- who's with you ----------

    private sealed record Who(string Name, string World, bool Lead);

    /// <summary>The rest of your alliance, party by party, with who leads each where the game says.</summary>
    private static unsafe List<Who> Alliance()
    {
        var list = new List<Who>();
        try
        {
            var worlds = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.World>();
            var x = InfoProxyCrossRealm.Instance();
            if (x != null && InfoProxyCrossRealm.IsCrossRealmParty())
            {
                for (var g = 0; g < Math.Min((int)x->GroupCount, 6); g++)
                    for (uint i = 0; g != x->LocalPlayerGroupIndex && i < InfoProxyCrossRealm.GetGroupMemberCount(g); i++)
                        if (InfoProxyCrossRealm.GetGroupMember(i, g) is var m && m != null && m->NameString is { Length: > 0 } n && worlds.TryGetRow((uint)(ushort)m->HomeWorld, out var w)) list.Add(new(n, w.Name.ExtractText(), m->IsPartyLeader));
            }
            else if (Plugin.Party.IsAlliance)
                for (var i = 0; i < 40; i++)
                    if (Plugin.Party.GetAllianceMemberAddress(i) is not 0 and var a && Plugin.Party.CreateAllianceMemberReference(a) is { } m && m.Name.TextValue is { Length: > 0 } n && m.World.ValueNullable is { } w) list.Add(new(n, w.Name.ExtractText(), false));
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere: the alliance: " + e.Message); }
        return list.OrderByDescending(w => w.Lead).ToList();
    }

    private static object[] Named(IEnumerable<Who> who) => who.Select(w => (object)new { name = w.Name, world = w.World }).ToArray();
    private static List<Who> Party() => UI.MainWindow.Together().Skip(1).Select(m => new Who(m.Name, m.World, false)).ToList();
    private static bool In(string name, string world) => Now?.People.Any(p => !p.Asks && p.Name == name && p.World == world) == true;

    /// <summary>Those of your own party who are on it too: the ones you'd fight beside.</summary>
    internal static List<UI.MainWindow.Member> Mates() => On ? UI.MainWindow.Together().Skip(1).Where(m => In(m.Name, m.World)).ToList() : [];

    /// <summary>Whoever starts your party's battles: its leader, or if they aren't on this quest, whoever's been on it longest.</summary>
    public static CrewPerson? Starter()
    {
        if (Now is not { } n) return null;
        var mates = Mates();
        // whoever's been marked for it comes before whoever leads in the game
        if (n.People.FirstOrDefault(p => p.PartyLead && !p.Asks && (p.You || p.Here && mates.Any(m => m.Obj != null && m.Name == p.Name && m.World == p.World))) is { } marked) return marked;
        if (Wander.Leader() is { } l && n.People.FirstOrDefault(p => !p.Asks && p.Name == l.Name && p.World == l.World) is { } led) return led;
        return n.People.FirstOrDefault(p => !p.Asks && (p.You ? Wander.Leads : false)) ?? n.People.FirstOrDefault(p => !p.Asks && (p.You || p.Here && mates.Any(m => m.Name == p.Name && m.World == p.World)));
    }
    public static bool Starts => !On || Starter() is not { You: false };

    // ---------- one request after another ----------

    private static Task line = Task.CompletedTask;
    private static int waiting;

    private static void Go<T>(Func<Task<T>> ask, Action<T> then, Action<Exception>? failed = null)
    {
        waiting++;
        line = line.ContinueWith(async _ =>
        {
            Action after;
            try { var r = await ask(); after = () => then(r); }
            catch (Exception e) { after = () => { if (failed != null) failed(e); else Plugin.Log.Debug("Commsphere quest group: " + e.Message); }; }
            try { await Plugin.Framework.RunOnFrameworkThread(() => { waiting--; after(); }); } catch (Exception e) { Plugin.Log.Warning(e, "Commsphere quest group"); }
        }, TaskScheduler.Default).Unwrap();
    }

    private static string? shared;
    private static DateTime nextShare;
    /// <summary>A quest that's for your party is for whoever's in it at the time, so the server hears when that changes.</summary>
    private static void Sharing(DateTime t)
    {
        if (!Cfg.QuestParty || t < nextShare || Plugin.Cond[ConditionFlag.BetweenAreas]) return;
        nextShare = t.AddSeconds(3);
        var with = Party();
        var key = Key(with);
        if (key == shared) return;
        nextShare = t.AddSeconds(8);
        Go(() => Plugin.Api.QuestParty(Named(with)), _ => shared = key, _ => nextShare = DateTime.UtcNow.AddSeconds(60));
    }

    /// <summary>Your party, as it's sent with a quest that's for them.</summary>
    public static List<QuestPerson> PartyNow() => Party().Select(w => new QuestPerson { Kind = "char", Name = w.Name, World = w.World }).ToList();

    private static string cameTo = "";
    private static readonly HashSet<long> came = [];
    /// <summary>Somebody's joined you. Whoever was there when you got in isn't news.</summary>
    private static void Came()
    {
        if (link is not { } l || Now is not { } n || Mine?.Quest is not { } q) { cameTo = ""; return; }
        var fresh = cameTo != l.Id;
        if (fresh) { cameTo = l.Id; came.Clear(); }
        foreach (var p in n.People.Where(p => !p.You && !p.Asks))
            if (came.Add(p.Id) && (!fresh || Lead)) Say($"{p.Display} is on {q.Name} with you.");
    }

    /// <summary>Something's happened to your quest that you didn't do yourself: said the way the game says a quest's begun, and in chat.</summary>
    private static void Notice(string s)
    {
        try { Plugin.Toast.ShowQuest(Disguise.Of(s), new Dalamud.Game.Gui.Toast.QuestToastOptions { PlaySound = true }); } catch (Exception e) { Plugin.Log.Debug("Commsphere: the quest notice: " + e.Message); }
        Say(s);
        Plugin.Log.Information("Commsphere quest group: " + s);
    }

    private static void Say(string s) => Plugin.Chat.Print(Disguise.Of("[Commsphere] " + s));
    private static void Wrong(Exception e) => Say(e is ApiException ? e.Message : "The server didn't answer. Try again.");

    // ---------- getting into one ----------

    /// <summary>What you're on is what you're all on. With a party that happens by itself; on your own it's there for others to join.</summary>
    public static void Open(QuestProgress p, bool say = false)
    {
        if (Me == 0 || !p.ItemId.StartsWith("IT-") || p.Done || p.Test) return;
        var with = Party().Concat(Alliance()).ToList();
        var me = Me;
        told = Key(with);
        Go(() => Plugin.Api.CrewOpen(me, p.ItemId, p.Step, Named(with)), s =>
        {
            if (Following.Followed != p && Mine != p) return;
            var fresh = Now?.Id != s.Id;
            refused.Remove(s.Id);
            if (fresh) { link = new(s.Id); heard = 0; }
            (Now, Mine, link!.Turn) = (s, p, s.Turn);
            if (say) Say($"Others can join you with the code {s.Code}.");
        }, e => { nextLook = DateTime.UtcNow.AddSeconds(30); if (say) Wrong(e); else Plugin.Log.Debug("Commsphere quest group: " + e.Message); });
    }

    public static void ByCode(string code) { var me = Me; if (me != 0) Go(() => Plugin.Api.CrewByCode(me, code), s => { refused.Remove(s.Id); Enter(s, false); }, Wrong); }

    public static void Ask(string name, string world)
    {
        var me = Me;
        if (me == 0) return;
        Go(() => Plugin.Api.CrewAsk(me, name, world), s =>
        {
            refused.Remove(s.Id);
            if (!s.Waiting) { Enter(s, false); return; }
            Asked = s.Id;
            Say($"Asked {name} if you can join their quest.");
        }, Wrong);
    }

    public static void Accept() { if (Offer is { } o) { Offer = null; Join(o.Id); } }

    private static void Join(string id)
    {
        var me = Me;
        Go(() => Plugin.Api.CrewDo(id, "join", new { characterId = me }), s => Enter(s, true), e => { nextLook = DateTime.UtcNow.AddSeconds(20); Plugin.Log.Debug("Commsphere quest group: " + e.Message); });
    }

    /// <summary>You're in. The quest itself comes next, and then you're wherever everyone else is.</summary>
    private static void Enter(CrewState s, bool byParty)
    {
        Asked = ""; Offer = null;
        var (me, l) = (Me, new Link(s.Id) { ByParty = byParty, Turn = s.Turn });
        Go(() => Plugin.Api.StartQuest(s.Item, me, ""), it =>
        {
            if (Me != me) return;
            Following.StopTest();
            (Now, link, heard, alone, told) = (s, l, 0, DateTime.MaxValue, "");
            Mine = Start(it, s.Step);
            // it's the one you're on, so that's what it still is if this is loaded again
            if (Cfg.Quests.ContainsValue(Mine))
            {
                if (Following.Followed is { } was && was != Mine) was.PausedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                Mine.PausedAt = 0;
                Cfg.FollowQuest = Workshop.QuestKey(Mine.CharacterId, Mine.ItemId);
                Cfg.Save();
            }
            Following.Moved();
            nextSync = DateTime.MinValue;
            Notice($"You're on {it.Name}{(Leader is { You: false } led ? $" with {led.Display}" : "")}.");
            Workshop.Load();
            // it's started without you pressing anything, so it's said where you'll see it
            Subtitles.Title(it.Name, Leader is { You: false } by ? $"You're on this quest with {Disguise.Of(by.Display)}" : "Your party's quest");
            if (s.Step == 0) Cues.Fire(it, Mine, "started");
            Workshop.Arrive(Mine);
            Began(s);
        }, e => { Wrong(e); refused[s.Id] = s.Made; Go(() => Plugin.Api.CrewDo(s.Id, "leave", new { characterId = me }), _ => { }); });
    }

    /// <summary>Your progress, from the stage they're at. If you'd got further by yourself, that's left alone and this is kept apart from it.</summary>
    private static QuestProgress Start(WsItem it, int step)
    {
        var key = Workshop.QuestKey(Workshop.CharacterId, it.Id);
        Cfg.Quests.TryGetValue(key, out var had);
        if (had is not { Done: false }) { if (had != null) Cues.Restart(it); had = null; }
        var p = had != null && had.Step <= step ? had : new QuestProgress { CharacterId = Workshop.CharacterId, ItemId = it.Id, Started = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
        if (had == null) Cfg.Quests[key] = p;
        p.Quest = it.Clone();
        p.Step = Math.Clamp(step, 0, Math.Max(0, it.Data.Steps.Count - 1));
        p.Cleared = [.. Enumerable.Range(0, p.Step)];
        Cfg.Save();
        return p;
    }

    // ---------- getting out ----------

    /// <summary>You've picked something else to follow, or nothing.</summary>
    public static void Chose(QuestProgress? p)
    {
        if (!On && p != null) nextLook = DateTime.MinValue;
        if (!On || p == Mine) return;
        if (p != null && Lead) { Mine = p; Open(p); return; }        // everyone changes with you
        Leave(Mine!.Done);
    }

    public static void Leave(bool back = false)
    {
        if (Asked != "") { var (a, m) = (Asked, Me); Asked = ""; Go(() => Plugin.Api.CrewDo(a, "leave", new { characterId = m }), _ => { }); }
        if (link is not { } l) return;
        var me = Me;
        if (!back) refused[l.Id] = Now?.Made ?? 0;
        Drop();
        if (me != 0) Go(() => Plugin.Api.CrewDo(l.Id, "leave", new { characterId = me }), _ => { });
    }

    /// <summary>You lead it, so putting it down or giving it up is for everyone on it.</summary>
    public static void Stop(bool over)
    {
        if (!Lead || link is not { } l || Me is not (> 0 and var me)) return;
        Drop();
        Go(() => Plugin.Api.CrewDo(l.Id, "stop", new { characterId = me, over }), _ => { }, _ => Go(() => Plugin.Api.CrewDo(l.Id, "leave", new { characterId = me }), _ => { }));
    }

    /// <summary>And they have.</summary>
    private static void Stopped(CrewState s)
    {
        if (Mine is not { Quest: { } q } p || link is not { } l || Me is not (> 0 and var me)) return;
        var by = s.People.FirstOrDefault(x => x.Lead)?.Display ?? "The leader";
        Drop();
        Go(() => Plugin.Api.CrewDo(l.Id, "leave", new { characterId = me }), _ => { });
        // one of your own that had got further isn't theirs to take
        if (Cfg.Quests.ContainsValue(p)) { if (s.Ended) Workshop.Abandon(p); else if (Following.Followed == p) Following.Follow(null); }
        Notice(s.Ended ? $"{by} abandoned {q.Name}." : $"{by} paused {q.Name}.");
    }

    private static void Drop()
    {
        (Now, Mine, link, told, alone) = (null, null, null, "", DateTime.MaxValue);
        knocks.Clear();
        nextLook = DateTime.UtcNow.AddSeconds(4);
        Following.Moved();
    }

    // ---------- moving on ----------

    /// <summary>The leader takes everyone anywhere. Anybody else can only finish a search or a battle.</summary>
    public static bool May(QuestProgress p, int to) => Lead || to == p.Step + 1 && p.Quest?.Data.Steps.ElementAtOrDefault(p.Step)?.Goal?.Kind is "search" or "battle";

    /// <summary>You've finished this stage, or gone back to one: everyone hears of it. Yours has already moved.</summary>
    public static void Step(int from, int to)
    {
        if (link is not { } l || Me is not (> 0 and var me)) return;
        l.Sending++;
        Go(() => Plugin.Api.CrewDo(l.Id, "step", new { characterId = me, from, to, turn = l.Turn }), s =>
        {
            l.Sending--;
            var ours = s.Turn == l.Turn + 1 && (s.Done || s.Step == to);
            if (link != l) { l.Turn = s.Turn; return; }
            Now = s;
            if (ours) l.Turn = s.Turn;           // otherwise somebody got there first, and Apply sorts it out
        }, e => { l.Sending--; nextSync = DateTime.MinValue; if (link == l) l.Turn = -1; Plugin.Log.Debug("Commsphere quest group: " + e.Message); });
    }

    /// <summary>You've touched a save point, or saved at one: that's for all of you.</summary>
    public static void Rest(bool save)
    {
        if (!On || link is not { } l || Me is not (> 0 and var me)) return;
        Go(() => Plugin.Api.CrewDo(l.Id, "rest", new { characterId = me, save }), s => { if (link == l) Now = s; });
    }

    /// <summary>One of the others has. It waits for a battle to be over, and a save for you to have caught up with them.</summary>
    private static void Rested()
    {
        if (link is not { } l || Now is not { } s || Mine is not { Done: false, Quest: not null } p) return;
        if (l.Rested < 0) { (l.Rested, l.Saved) = (s.Rested, s.Saved); return; }
        if (s.Rested == l.Rested && s.Saved == l.Saved || CombatStage.Busy || Duel.Now != Duel.Stage.None) return;
        var who = s.People.FirstOrDefault(x => x.Id == s.RestBy);
        var mine = who == null || who.You;
        if (s.Rested != l.Rested)
        {
            l.Rested = s.Rested;
            if (!mine) { Vitals.Rest(); Subtitles.Say("", $"{who!.Display} touched a save point. HP and MP restored.", ""); }
        }
        if (s.Saved == l.Saved || l.Turn != s.Turn || l.Sending > 0) return;
        l.Saved = s.Saved;
        if (mine) return;
        Saves.Save(p, -1, false);
        Say($"{who!.Display} saved for everyone. It's with your saves for {p.Quest.Name}.");
    }

    /// <summary>The leader's walked up to someone. Everyone near enough hears it.</summary>
    public static void Talk()
    {
        if (!Lead || link is not { } l || Me is not (> 0 and var me)) return;
        heard = l.Turn;
        Go(() => Plugin.Api.CrewDo(l.Id, "talk", new { characterId = me, turn = l.Turn }), _ => { });
    }

    /// <summary>Somebody's set off what's waiting at a spot. Only the first of you to does.</summary>
    public static void Claim(int n, Action yes)
    {
        if (link is not { } l || Me is not (> 0 and var me)) { yes(); return; }
        Go(() => Plugin.Api.CrewClaim(l.Id, me, n, l.Turn), r => { if (r.First && link == l) yes(); }, _ => { if (link == l) yes(); });
    }

    public static void Admit(long who, bool yes) => Tell("admit", who, yes);
    public static void Remove(long who) => Tell("drop", who);
    public static void HandOver(long who) => Tell("lead", who);
    private static void Tell(string what, long who, bool yes = false)
    {
        if (link is not { } l || Me is not (> 0 and var me)) return;
        Go(() => Plugin.Api.CrewDo(l.Id, what, new { characterId = me, who, yes }), s => { if (link == l) Now = s; }, Wrong);
    }

    /// <summary>What's changed since you last looked. It waits for a talk or a battle you're in the middle of, but not for ever.</summary>
    private static void Apply()
    {
        if (link is not { Sending: 0 } l || Now is not { } s || Mine is not { Quest: { } q } p) return;
        if (s.Ended || s.Held) { if (!CombatStage.Busy && Duel.Now == Duel.Stage.None) Stopped(s); return; }
        if (s.Turn == l.Turn)
        {
            held = DateTime.MinValue;
            if (s.Talk == s.Turn && heard != s.Turn && !Lead && !Plugin.Talk.IsOpen && !CombatStage.Busy && q.Data.Steps.ElementAtOrDefault(p.Step) is { Goal: { Kind: "talk", Territory: > 0 } g } at && (Following.Host(at)?.Talk ?? at.Dialogue).Count > 0
                && RpMap.Where() is { } h && h.Territory == g.Territory && System.Numerics.Vector2.Distance(new(h.Pos.X, h.Pos.Z), new(g.X, g.Z)) < 40) { heard = s.Turn; if (Following.Host(at) is { } host) Plugin.Talk.With(p, q, host); else Plugin.Talk.Play(p, q, p.Step); }
            return;
        }
        var now = DateTime.UtcNow;
        if (held == DateTime.MinValue) held = now;
        if (CombatStage.Busy || Duel.Now != Duel.Stage.None || Plugin.Talk.IsOpen && (now - held).TotalSeconds < 25) return;
        held = DateTime.MinValue;
        l.Turn = s.Turn;
        if (s.Item != p.ItemId) { Enter(s, l.ByParty); return; }
        applying = true;
        try
        {
            if (s.Done) Workshop.Advance(p, q.Data.Steps.Count);
            else if (s.Step != p.Step) Workshop.Advance(p, s.Step);
            else Workshop.Arrive(p);
            if (!p.Done) Began(s);
        }
        finally { applying = false; }
    }

    /// <summary>However late you are to it, a stage has been going for as long as it has for everybody else.</summary>
    private static void Began(CrewState s) { if (Mine is { } p && s.Since > 0) { p.Arrived = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - s.Since; Cfg.Save(); } }

    // ---------- asking people along ----------

    public static List<CrewInvite> Invites { get; private set; } = [];
    /// <summary>The ones you haven't answered.</summary>
    public static int Unanswered => Invites.Count(i => !i.Coming);
    private static readonly HashSet<string> rung = [];
    private static DateTime askedFor;

    /// <summary>The check-in said how many there are.</summary>
    public static void Waiting(int n) { if (n != Unanswered) LoadInvites(true); }

    public static void LoadInvites(bool now = false)
    {
        if (Me is not (> 0 and var me) || !now && (DateTime.UtcNow - askedFor).TotalSeconds < 20) return;
        askedFor = DateTime.UtcNow;
        Go(() => Plugin.Api.CrewInvites(me), r =>
        {
            if (Me != me) return;
            Invites = r.Results;
            foreach (var i in Invites.Where(i => !i.Coming && rung.Add(i.Id)))
            {
                Sfx.Request(Sfx.Kind.Open);
                Say($"{i.From} {(i.PartyLead ? "wants you to bring a party to" : "invited you to")} {i.Name}. Answer in your Journal.");
            }
        });
    }

    /// <summary>In now, coming when it's time, or not this once.</summary>
    public static void Answer(CrewInvite i, string say)
    {
        if (Me is not (> 0 and var me)) return;
        Invites = [.. Invites.Where(x => x != i || say == "yes")];
        if (say == "yes") i.Coming = true;
        refused.Remove(i.Id);
        if (say == "join") Go(() => Plugin.Api.CrewDo(i.Id, "answer", new { characterId = me, say }), s => { if (link is { } l && l.Id != s.Id) Drop(); Enter(s, false); }, e => { Wrong(e); LoadInvites(true); });
        else Go(() => Plugin.Api.CrewDo(i.Id, "answer", new { characterId = me, say }), _ => { }, e => { Wrong(e); LoadInvites(true); });
    }

    public static void Invite(string name, string world, bool partyLead)
    {
        if (link is not { } l || Me is not (> 0 and var me)) return;
        Go(() => Plugin.Api.CrewDo(l.Id, "invite", new { characterId = me, name, world, partyLead }), s => { if (link == l) Now = s; Say($"Invited {name}{(partyLead ? " to bring a party" : "")}."); }, Wrong);
    }

    public static void Mark(long who, bool partyLead) => Marked(new { characterId = Me, who, partyLead });
    public static void Put(long who, long team) => Marked(new { characterId = Me, who, team });
    private static void Marked(object how) { if (link is { } l) Go(() => Plugin.Api.CrewDo(l.Id, "mark", how), s => { if (link == l) Now = s; }, Wrong); }

    // ---------- keeping up ----------

    private static string Key(IEnumerable<Who> who) => string.Join("|", who.Select(w => $"{w.Name}@{w.World}"));

    /// <summary>Ten times a second.</summary>
    public static void Tick()
    {
        var me = Me;
        if (me == 0 || !Plugin.Session.SignedIn || string.IsNullOrEmpty(Cfg.ServerUrl) || !Plugin.Cs.IsLoggedIn) { if (link != null) Drop(); Asked = ""; Offer = null; Invites = []; rung.Clear(); return; }
        if (Mine != null && Mine.CharacterId != Workshop.CharacterId && Workshop.CharacterId > 0) { Drop(); return; }
        var t = DateTime.UtcNow;
        if (Mine is { Done: true } && link is { Sending: 0 }) { Leave(true); return; }
        Sharing(t);
        Apply();
        Came();
        Rested();
        if (waiting == 0 && t >= nextSync && (link != null || Asked != ""))
        {
            nextSync = t.AddSeconds(Asked != "" && link == null ? 3 : CombatStage.Busy ? 12 : Lead ? 5 : 3.5);
            Sync(me);
        }
        if (t < nextRule) return;
        nextRule = t.AddSeconds(1);
        if (Plugin.Cond[ConditionFlag.BetweenAreas]) return;
        if (On) Rules(t); else Seek(t, me);
    }

    private static void Sync(long me)
    {
        var id = link?.Id ?? Asked;
        var with = Party().Concat(Alliance()).ToList();
        var key = Key(with);
        object how = key != told ? new { characterId = me, with = Named(with) } : new { characterId = me };
        Go(() => Plugin.Api.CrewDo(id, "sync", how), s =>
        {
            if (link == null) { if (Asked == id && !s.Waiting) Enter(s, false); return; }
            if (link.Id != id) return;
            told = key;
            var led = Leader;
            Now = s;
            if (led != null && Leader is { } l && l.Id != led.Id) Say(l.You ? "You're leading the quest now." : $"{l.Display} is leading the quest now.");
            foreach (var p in s.People.Where(p => p.Asks && knocks.Add(p.Id))) { Sfx.Request(Sfx.Kind.Open); Say($"{p.Display} wants to join your quest."); }
            knocks.RemoveWhere(k => s.People.All(p => p.Id != k || !p.Asks));
        }, e =>
        {
            if (e is not ApiException { Status: 404 }) return;
            if (link == null) { if (Asked == id) { Asked = ""; Say("They said not right now."); } return; }
            if (link.Id != id) return;
            // it's over, or everybody else has gone. Yours carries on from where it was
            var p = Mine;
            Drop();
            if (p is { Done: false } && Cfg.Quests.ContainsValue(p)) Following.Follow(p);
            Say("The group's gone, so you're on your own now.");
        });
    }

    /// <summary>In one: whoever leads the party leads this, and you're in it for as long as you're with them.</summary>
    private static void Rules(DateTime t)
    {
        var led = Wander.Leader();
        var organised = Now!.Guests.Count > 0 || Now.People.Any(p => p.PartyLead || !p.You && !p.Asks && UI.MainWindow.Together().All(m => m.Name != p.Name || m.World != p.World));
        if (Lead && !organised && led is { } l && Now!.People.FirstOrDefault(p => !p.Asks && p.Here && p.Name == l.Name && p.World == l.World) is { } next) { if (waiting == 0) HandOver(next.Id); return; }
        // your party's leader is on something else, or you were left with the lead when they went: you go where they do
        if (led is { } x && Cfg.QuestAlong && (!Lead || !organised) && !In(x.Name, x.World) && t >= nextLook && waiting == 0) { nextLook = t.AddSeconds(6); Find(new(x.Name, x.World, true), [], []); }
        if (Lead || link is not { } k) return;
        if (k.ByParty)
        {
            var with = Party().Concat(Alliance()).Any(w => In(w.Name, w.World));
            if (with) alone = DateTime.MaxValue; else if (alone == DateTime.MaxValue) alone = t;
            if (alone != DateTime.MaxValue && (t - alone).TotalSeconds > 30) { var p = Mine; Leave(true); if (p is { Done: false } && Cfg.Quests.ContainsValue(p)) Following.Follow(p); return; }
        }
    }

    /// <summary>Not in one: if you're leading, yours becomes everyone's. If not, theirs becomes yours.</summary>
    private static void Seek(DateTime t, long me)
    {
        if (t < nextLook || waiting > 0 || Asked != "") return;
        var party = Party();
        var led = Wander.Leader();
        var mine = Following.Followed;
        if (Following.Test == null && Cfg.QuestShare && mine is { Done: false } && mine.ItemId.StartsWith("IT-") && Wander.Leads) { nextLook = t.AddSeconds(10); Open(mine); return; }
        if (!Cfg.QuestAlong || Following.Test != null) { Offer = null; return; }
        var others = Alliance();
        if (party.Count == 0 && others.Count == 0 || led == null && mine != null) { Offer = null; return; }
        nextLook = t.AddSeconds(5);
        Find(led is { } l ? new(l.Name, l.World, true) : null, party, others);
    }

    private static void Find(Who? lead, List<Who> party, List<Who> all)
    {
        var me = Me;
        Go(() => Plugin.Api.CrewFind(me, lead == null ? null : new { name = lead.Name, world = lead.World }, Named(party), Named(all)), f =>
        {
            // you left that one. It's there to go back to, and it's yours again by itself once it's been started over
            if (f.Id != "" && f.Id != link?.Id && refused.TryGetValue(f.Id, out var made) && f.Made <= made) { Offer = f; return; }
            if (f.Id == "" || f.Id == link?.Id) { if (Offer != null && f.Id != Offer.Id) Offer = null; return; }
            if (f.Adult && Cfg.MatureFilter)
            {
                if (Offer?.Id != f.Id) Say($"Your party's on {f.Name}, which is marked 18+. You can join them in your Journal.");
                Offer = f;
                return;
            }
            Join(f.Id);
        });
    }
}
