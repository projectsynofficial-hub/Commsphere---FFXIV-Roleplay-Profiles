using System.Text.Json;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace Commsphere;

// ---------- what the server sends ----------

public class DuelPerson
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public string Display { get; set; } = "";
    public string Face { get; set; } = "";
    public int Side { get; set; }
    public string State { get; set; } = "";        // asked | in | out | gone | done
    public bool Lead { get; set; }
    public bool You { get; set; }
    public int[] Points { get; set; } = [];
    public uint Win { get; set; }                  // their victory pose
    public int Song { get; set; }                  // and theme
    public long Via { get; set; }                  // who they've asked to let them in
    public bool Late { get; set; }                 // they came in after it had begun
    /// <summary>They were there at the start. Every copy of the battle begins from those, and the rest come in when the moves say.</summary>
    public bool Began => !Late && State is not ("out" or "asked");
    public int[] Carried { get; set; } = [];       // how they come into it, from their last one
    public int[] Plus { get; set; } = [];          // what a moderator's added to their stats, as the server has it
    /// <summary>Which version of the battle they play by, and in the hundreds, their class. It goes as one number so it needs nothing new of the server.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("rules")] public int Sent { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public int Rules => Sent % 100;
    [System.Text.Json.Serialization.JsonIgnore] public uint Job => (uint)Math.Max(0, Sent / 100);
}

/// <summary>What a move did to one more of them.</summary>
public class DuelHit
{
    public int T { get; set; }
    public int O { get; set; }
    public int D { get; set; }
    public int Ra { get; set; }
    public int Rb { get; set; }
    public int Ok { get; set; }
    public int Dn { get; set; }
}

/// <summary>One move as it travels: enough for everyone else to play it out the same way.</summary>
public class DuelMove
{
    public int N { get; set; }
    public long By { get; set; }
    public int Left { get; set; }                  // 1: this isn't a move, they've gone. 2: they've come in, or back
    public int Cnt { get; set; }                   // coming in: how many turns had been taken,
    public int[] Car { get; set; } = [];           // how they are,
    public int[] Plu { get; set; } = [];           // what's been added to their stats,
    public int Rul { get; set; }                   // their version and class,
    public uint Vic { get; set; }                  // and their victory pose
    public int Sng { get; set; }                   // and theme
    public int B { get; set; }                     // who did it, by place in the list, when one player's playing everybody
    public int T { get; set; }                     // who it's on, by place in the list
    public int K { get; set; }
    public string M { get; set; } = "";
    public int C { get; set; }
    public int W { get; set; }
    public int H { get; set; }
    public int F { get; set; }
    public int S { get; set; }
    public int X { get; set; }
    public int Bo { get; set; }
    public uint V { get; set; }
    public uint Bs { get; set; }
    public uint A { get; set; }
    public int O { get; set; }
    public int D { get; set; }
    public int G { get; set; }
    public int Ra { get; set; }
    public int Rb { get; set; }
    public int Ok { get; set; }
    public int Dn { get; set; }
    public int Hp { get; set; }
    public int Mp { get; set; }
    public int Wk { get; set; }
    public int Hu { get; set; }
    public int Ar { get; set; }                    // for a whole side
    public List<DuelHit> Al { get; set; } = [];

    public Move Move => new(M, (MoveKind)Math.Clamp(K, 0, (int)MoveKind.Switch)) { Cost = C, Weight = Math.Clamp(W, 0, 2), Heals = H != 0, FromAfar = F != 0, Shields = S != 0, Boosts = Bo != 0, Hits = X, Action = A, Effects = V, Base = Bs, Hp = Hp, Mp = Mp, Wakes = Wk, Hurts = Hu, Area = Ar != 0 };

    public static object From(Blow b, Func<Fighter, int> at, int by = 0) => new
    {
        b = by, t = at(b.To), k = (int)b.Move.Kind, m = b.Move.Name, c = b.Move.Cost, w = b.Move.Weight, h = b.Move.Heals, f = b.Move.FromAfar, s = b.Move.Shields, bo = b.Move.Boosts, x = b.Move.Hits, a = b.Move.Action != 0 ? b.Move.Action : b.By.Me && b.Move.Kind == MoveKind.Attack ? CombatStage.PlainAttack : 0, v = b.Move.Effects, bs = b.Move.Base,
        o = (int)b.Outcome, d = b.Amount, g = b.Gain, ra = b.RollA, rb = b.RollB, ok = b.Overkill, dn = b.Down, hp = b.Move.Hp, mp = b.Move.Mp, wk = b.Move.Wakes, hu = b.Move.Hurts,
        ar = b.Move.Area, al = b.Also.Select(x => new { t = at(x.To), o = (int)x.Outcome, d = x.Amount, ra = x.RollA, rb = x.RollB, ok = x.Overkill, dn = x.Down }).ToList(),
    };
}

public class DuelState
{
    public string Id { get; set; } = "";
    public string Status { get; set; } = "";       // open | on | off | done
    public int Mine { get; set; }
    public int Theirs { get; set; }
    public int Left { get; set; }                  // seconds to answer
    public List<DuelPerson> People { get; set; } = [];
    public List<DuelMove> Moves { get; set; } = [];
    public List<DuelNpc> Npcs { get; set; } = [];
    public bool Wild { get; set; }                 // a random battle
    public int Posts { get; set; } = -1;           // whether moves need writing. An older server doesn't say
    public bool Party { get; set; }                // a party against NPCs
    public List<DuelAid> Aid { get; set; } = [];   // what's been done for you since you last looked
    public bool Wide { get; set; }                 // the server passes on moves for a whole side
}

/// <summary>Someone in your party, and whether they could come.</summary>
public class DuelMate
{
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public string Display { get; set; } = "";
    public bool Ready { get; set; }
    public string Why { get; set; } = "";
}

public class DuelMates { public List<DuelMate> Mates { get; set; } = []; }

/// <summary>Someone you might ask: whether they'd take it, and who's with them.</summary>
public class DuelLook
{
    public bool Can { get; set; }
    public string Why { get; set; } = "";
    public List<DuelPerson> Party { get; set; } = [];
    public int Size { get; set; } = 1;             // everyone in their party
    public int Near { get; set; }                  // on Commsphere and beside them
    public int Posts { get; set; } = 1;            // how they like their battles
    public List<DuelPerson> Ours { get; set; } = [];
}

public sealed partial class Api
{
    public Task<JsonElement> BattlePrefs(object what) => Send<JsonElement>(HttpMethod.Put, "/battles/me", what);
    public Task<DuelLook> BattleLook(long me, string name, string world) => Send<DuelLook>(HttpMethod.Get, $"/battles/look?characterId={me}&name={Uri.EscapeDataString(name)}&world={Uri.EscapeDataString(world)}");
    public Task<DuelState> BattleAsk(long me, string name, string world, int mine, int theirs, int posts, object sheet) => Send<DuelState>(HttpMethod.Post, "/battles", new { characterId = me, name, world, mine, theirs, posts, sheet, place = Spectate.Place(), open = Plugin.Config.Combat.Share });
    public Task<DuelState> BattleWaiting(long me) => Send<DuelState>(HttpMethod.Get, $"/battles/waiting?characterId={me}&v={Duel.Speaks}");
    public Task<DuelMates> BattleParty(long me, object party) => Send<DuelMates>(HttpMethod.Post, "/battles/party", new { characterId = me, party });
    public Task<DuelState> BattleTogether(long me, object party, object npcs, object sheet, bool wild, int? posts) => Send<DuelState>(HttpMethod.Post, "/battles", new { characterId = me, posts, party, npcs, sheet, place = Spectate.Place(), open = Plugin.Config.Combat.Share, wild });
    public Task<DuelState> BattleJoin(long me, string name, string world, object sheet) => Send<DuelState>(HttpMethod.Post, "/battles/join", new { characterId = me, name, world, sheet, place = Spectate.Place() });
    public Task<DuelState> BattleBack(string id, long me, object sheet) => Send<DuelState>(HttpMethod.Post, $"/battles/{id}/back", new { characterId = me, sheet });
    public Task<DuelState> BattleAdmit(string id, long me, long who, bool yes) => Send<DuelState>(HttpMethod.Post, $"/battles/{id}/admit", new { characterId = me, who, yes });
    public Task<DuelState> BattleStart(string id, long me) => Send<DuelState>(HttpMethod.Post, $"/battles/{id}/start", new { characterId = me });
    public Task<DuelState> Battle(string id, long me, int after) => Send<DuelState>(HttpMethod.Get, $"/battles/{id}?characterId={me}&after={after}");
    public Task<DuelState> BattleAnswer(string id, long me, bool yes, object? sheet) => Send<DuelState>(HttpMethod.Post, $"/battles/{id}/answer", new { characterId = me, yes, sheet });
    public Task<JsonElement> BattleMove(string id, long me, int n, object move) => Send<JsonElement>(HttpMethod.Post, $"/battles/{id}/moves", new { characterId = me, n, move });
    public Task<JsonElement> BattleLeave(string id, long me, bool done) => Send<JsonElement>(HttpMethod.Post, $"/battles/{id}/leave", new { characterId = me, done });
}

/// <summary>
/// Battles with other players. You ask, everyone it's for gets Battle or Flee, and once it's on each plugin plays the same
/// moves in the same order: your moves are rolled here and sent, theirs are fetched. Nobody's drawn into one without saying yes.
/// </summary>
public static class Duel
{
    public enum Stage { None, Asking, Asked, Joined, Joining, Fighting }

    public static Stage Now { get; private set; }
    public static DuelState? State { get; private set; }
    /// <summary>What this version can take part in: 2 has parties against NPCs. The server doesn't ask anyone who hasn't got it.</summary>
    public const int Speaks = 2;
    public static string Note = "";                       // why the last one didn't happen
    public static double Left => Math.Max(0, (until - DateTime.UtcNow).TotalSeconds);
    public static bool Fighting => Now == Stage.Fighting;

    private static CombatConfig Cfg => Plugin.Config.Combat;
    private static long Me => Plugin.Session.Current?.Id ?? 0;
    private static DateTime until, nextPoll, nextLook, nextPrefs;
    private static string prefsSent = "";
    private static long prefsFor;
    private static int applied;                            // the last numbered move we know of
    private static readonly Queue<object> unsent = [];
    private static volatile bool busy, telling;
    private static int fails;
    private static readonly Queue<DuelMove> moves = [];
    private static readonly List<Fighter> order = [];
    private static readonly HashSet<string> turnedDown = [];

    private static bool Ready => Cfg.On && Me != 0 && Plugin.Session.SignedIn && !string.IsNullOrEmpty(Plugin.Config.ServerUrl) && Plugin.Cs.IsLoggedIn;

    // ---------- asking ----------

    public static void Look(string name, string world, Action<DuelLook> then)
    {
        SendPrefs(true, () => Go(() => Plugin.Api.BattleLook(Me, name, world), then, e => then(new DuelLook { Why = e })));
    }

    public static void Ask(string name, string world, int mine, int theirs, int posts)
    {
        if (Now != Stage.None) return;
        Note = "";
        Go(() => Plugin.Api.BattleAsk(Me, name, world, mine, theirs, posts, UI.BattleSetupWindow.Sheet()), s => { Take(s, Stage.Asking); }, e => Note = e);
    }

    /// <summary>Everyone in your party, as the server needs to know them.</summary>
    private static List<object> Mates(float within = 1000, HashSet<(string, string)>? only = null) => UI.MainWindow.Together().Skip(1).Where(m => only == null || only.Contains((m.Name, m.World))).Select(m => (object)new { name = m.Name, world = m.World, near = Here(m.Name, m.World) is { } p && Plugin.Ot.LocalPlayer is { } me && System.Numerics.Vector3.Distance(p.Position, me.Position) < within }).ToList();

    public static void LookParty(Action<List<DuelMate>> then, Action<string> failed)
    {
        if (!Ready || Mates() is not { Count: > 0 } mates) { then([]); return; }
        Go(() => Plugin.Api.BattleParty(Me, mates), r => then(r.Mates), failed);
    }

    /// <summary>You and your party against NPCs: everyone who could come is asked.</summary>
    /// <param name="only">Just these of them: whoever's on the quest it belongs to.</param>
    /// <param name="look">What each looks like, when the others have to bring them in themselves.</param>
    public static void AskParty(List<Fighter> npcs, bool wild = false, HashSet<(string, string)>? only = null, Func<Fighter, (QuestFoe Look, string Scene)>? look = null)
    {
        if (Now != Stage.None) return;
        Note = "";
        var sent = npcs.Select(f => new { id = f.ObjectId.ToString("X"), name = look?.Invoke(f).Look.Name ?? f.Name, side = f.Ours ? 0 : 1, boss = f.Boss, kind = f.Kind, points = f.Points, look = look?.Invoke(f).Look, scene = look?.Invoke(f).Scene }).ToList();
        // looking at them is how the others' plugins know to check for a battle
        if (look == null && npcs.FirstOrDefault(f => !f.Ours) is { } first && Plugin.Ot.FirstOrDefault(o => o.GameObjectId == first.ObjectId) is { } it) Plugin.Tm.Target = it;
        (alone, aloneWild, aloneQuest, aloneRule) = (npcs, wild, look != null, CombatStage.Rule);
        since = DateTime.UtcNow;
        Go(() => Plugin.Api.BattleTogether(Me, Mates(only == null ? 1000 : 60, only), sent, UI.BattleSetupWindow.Sheet(), wild, aloneRule < 0 ? null : aloneRule), s =>
        {
            Plugin.Log.Information($"Commsphere battle: asked {s.People.Count(p => !p.You)} of your party of {UI.MainWindow.Together().Count}{(wild ? ", for a random battle" : "")}");
            Take(s, Stage.Asking);
        }, e =>
        {
            // nobody who could come: it's still a battle, just yours
            Plugin.Log.Information($"Commsphere battle: none of your party were asked: {e}");
            if (!wild && look == null) Plugin.Chat.Print("[Commsphere] " + e);
            Alone();
        });
    }

    private static List<Fighter>? alone;                   // who it's against, if it comes down to just you
    private static bool aloneWild, aloneQuest;
    private static int aloneRule = -1;
    private static DateTime since;

    private static void Alone()
    {
        if (alone is not { } foes) return;
        alone = null;
        if (Now != Stage.None || CombatStage.Fight != null || foes.Any(f => Plugin.Ot.All(o => o.GameObjectId != f.ObjectId))) return;
        (CombatStage.Wild, CombatStage.Rule) = (aloneWild, aloneRule);
        var many = foes.Count(f => !f.Ours);
        foreach (var f in foes.Where(f => !f.Ours))
        {
            f.HpTimes = Fight.FoeHp(1, many, f.Boss) * (aloneWild ? Wander.Lighter(many) : 1);
            if (aloneQuest) f.HitTimes = Fight.FoeHit(1, many, f.Boss, aloneWild);
        }
        if (aloneQuest) Cast.Alone();
        if (!CombatStage.Start([UI.BattleSetupWindow.Mine(), .. foes], private_: aloneQuest)) { CombatStage.Wild = false; if (aloneQuest) Cast.Clear(); }
    }

    // ---------- coming in later ----------

    /// <summary>Somebody who's asked you to let them in.</summary>
    public static DuelPerson? Knock { get; private set; }
    private static string knockAt = "";
    private static Action? todo;                           // waiting for the last request to come back
    private static readonly List<DuelMove> past = [];      // everything that happened before you got there
    private static DateTime knocked;

    /// <summary>Is anyone at the door?</summary>
    public static void Heard(DuelState s)
    {
        var was = Knock?.Id;
        Knock = s.Status == "on" ? s.People.FirstOrDefault(p => p.State == "knock" && p.Via == Me) : null;
        knockAt = s.Id;
        if (Knock != null && Knock.Id != was) Sfx.Request(Sfx.Kind.Open);
    }

    public static void Admit(bool yes)
    {
        if (Knock is not { } k) return;
        var id = knockAt;
        Knock = null;
        void Send() => todo = () => Go(() => Plugin.Api.BattleAdmit(id, Me, k.Id, yes), _ => nextPoll = DateTime.MinValue, e => Plugin.Chat.Print("[Commsphere] " + e));
        // one that was only yours is played together from here on, before they're in it
        if (!yes || Fighting || !Spectate.HandOver(Send)) Send();
    }

    /// <summary>A battle of yours that others were only watching, now that somebody's joining it. It carries on from where it is.</summary>
    public static void Adopt(DuelState s, List<Fighter> cast, int sent, List<object> left)
    {
        Clear();
        State = s;
        order.AddRange(cast);
        ids.Clear();
        var me = cast.First(f => f.Me);
        me.Player = true;
        ids[me] = Me;
        applied = sent;
        foreach (var x in left) unsent.Enqueue(x);
        Now = Stage.Fighting;
        CombatStage.GoOnline();
    }

    /// <summary>Asks somebody to let you into the battle they're in.</summary>
    public static void Join(string name, string world)
    {
        if (Now != Stage.None || busy) return;
        if (CombatStage.CantStart() is { Length: > 0 } why) { Plugin.Chat.Print("[Commsphere] " + why); return; }
        Go(() => Plugin.Api.BattleJoin(Me, name, world, UI.BattleSetupWindow.Sheet()), Wait, e => Plugin.Chat.Print("[Commsphere] " + e));
    }

    /// <summary>Back into one you fled, if it's still going on.</summary>
    public static void Back(string id)
    {
        if (Now != Stage.None || busy) return;
        Go(() => Plugin.Api.BattleBack(id, Me, UI.BattleSetupWindow.Sheet()), Wait, e => Plugin.Chat.Print("[Commsphere] " + e));
    }

    private static void Wait(DuelState s)
    {
        if (CombatStage.Watching) CombatStage.Stop();
        Clear();
        knocked = DateTime.UtcNow;
        Take(s, Stage.Joining);
    }

    /// <summary>At the door, reading up on what's happened so far. Once you're in, it all plays out at once and you're there.</summary>
    private static void Gather(DuelState s)
    {
        foreach (var m in s.Moves.Where(m => m.N > applied).OrderBy(m => m.N)) { applied = m.N; past.Add(m); }
        var me = s.People.FirstOrDefault(p => p.You);
        var over = s.Status != "on";
        if (over || me?.State is not ("knock" or "in") || (DateTime.UtcNow - knocked).TotalSeconds > 50)
        {
            Plugin.Chat.Print(over ? "[Commsphere] That battle's over." : "[Commsphere] You weren't let in.");
            Leave();
            return;
        }
        if (me.State != "in" || s.Moves.Count >= 100 || past.LastOrDefault(m => m.By == Me && m.Left != 0) is not { Left: 2 }) return;
        Begin(s, true);
    }

    /// <summary>Brings somebody into the battle here, as the moves say.</summary>
    private static void Arrive(DuelMove m, bool quiet = false)
    {
        if (State?.People.FirstOrDefault(p => p.Id == m.By) is not { } p || CombatStage.Fight is not { } fight) return;
        var f = ids.FirstOrDefault(x => x.Value == p.Id).Key;
        if (f is { Player: false }) return;            // their part's gone back to playing itself
        if (f == null)
        {
            var o = p.You ? Plugin.Ot.LocalPlayer : Here(p.Name, p.World);
            f = p.You ? UI.BattleSetupWindow.Mine(true) : new Fighter { Name = p.Display, ObjectId = o?.GameObjectId ?? 0, Picture = o == null ? "" : UI.BattleSetupWindow.PictureOf(o.GameObjectId), Win = m.Vic, Song = m.Sng };
            (f.Ours, f.Player, f.Job) = (p.Side == State.People.FirstOrDefault(x => x.You)?.Side, true, (uint)Math.Max(0, m.Rul / 100));
            f.Plus = m.Plu;
            order.Add(f);
            ids[f] = p.Id;
        }
        fight.Arrive(f, m.Car, m.Cnt);
        if (!f.Me && !quiet) Plugin.Chat.Print(Disguise.Of($"[Commsphere] {f.Name} is on their way in."));
    }

    /// <summary>Anyone who's next in line to come in. It doesn't matter whose turn it is: they wait out the same number of turns everywhere.</summary>
    public static void Arrivals() { while (moves.TryPeek(out var m) && m.Left == 2) { moves.Dequeue(); Arrive(m); } }

    /// <summary>Everything you've done has reached the others. Until it has, somebody may have come in that you haven't heard about.</summary>
    public static bool Settled => unsent.Count == 0;

    private static Fighter? Who(DuelMove m) => ids.FirstOrDefault(x => x.Value == m.By).Key is not { } f ? null : m.Left == 0 && m.B >= 0 && m.B < order.Count && !order[m.B].Player ? order[m.B] : f;

    /// <summary>What happened before you were there, in order. False if it doesn't add up or it's finished.</summary>
    private static bool Replay()
    {
        foreach (var m in past)
        {
            if (m.Left == 2) Arrive(m, true);
            else if (!CombatStage.CatchUp(Who(m), m)) return false;
        }
        return CombatStage.Fight is { Over: false };
    }

    /// <summary>Enough people have said yes: go without the ones still deciding.</summary>
    public static void StartNow()
    {
        if (Now != Stage.Asking || State is not { Party: true } s || busy) return;
        Go(() => Plugin.Api.BattleStart(s.Id, Me), r => { if (State?.Id == r.Id) Take(r, Now); });
    }

    public static void Answer(bool yes, bool block)
    {
        if (Now != Stage.Asked || State is not { } s) return;
        if (block && s.People.FirstOrDefault(p => p.Lead && p.Side == 0) is { } who) Block(who.Name, who.World);
        turnedDown.Add(s.Id);
        if (yes && CombatStage.CantStart() is { Length: > 0 } why) { Plugin.Chat.Print("[Commsphere] " + why); yes = false; }
        var id = s.Id;
        if (!yes) { Clear(); Go(() => Plugin.Api.BattleAnswer(id, Me, false, null), _ => { }); return; }
        Now = Stage.Joined;
        Go(() => Plugin.Api.BattleAnswer(id, Me, true, UI.BattleSetupWindow.Sheet()), r => { if (Now == Stage.Joined && State?.Id == r.Id) Take(r, Stage.Joined); }, e => { Note = e; Clear(); });
    }

    /// <summary>Calls off a request, turns one down, or walks out of a battle (done: it finished, nobody's leaving).</summary>
    public static void Leave(bool done = false)
    {
        if (Now == Stage.None || State is not { } s) { Clear(); return; }
        var id = s.Id;
        turnedDown.Add(id);
        Clear();
        alone = null;
        var me = Me;
        if (me != 0) Task.Run(async () => { try { await Plugin.Api.BattleLeave(id, me, done); } catch (Exception e) { Plugin.Log.Debug("Commsphere battle: leaving: " + e.Message); } });
    }

    private static void Clear()
    {
        Now = Stage.None; State = null; unsent.Clear(); applied = 0; fails = 0;
        moves.Clear(); order.Clear();
        past.Clear(); Knock = null; todo = null;
    }

    public static void Block(string name, string world)
    {
        var k = Configuration.Key(name, world);
        if (Cfg.Blocked.Contains(k)) return;
        Cfg.Blocked.Add(k);
        Plugin.Config.Save();
        nextPrefs = DateTime.MinValue;
    }

    // ---------- requests to the server, one at a time ----------

    private static void Go<T>(Func<Task<T>> ask, Action<T> then, Action<string>? failed = null)
    {
        busy = true;
        // the question is put together here, on the game's thread: who and where you are can't be read from another
        Task<T> asked;
        try { asked = ask(); }
        catch (Exception e) { asked = Task.FromException<T>(e); }
        Task.Run(async () =>
        {
            Action after;
            try { var r = await asked; after = () => then(r); }
            catch (ApiException e) { after = () => failed?.Invoke(e.Message); }
            catch (Exception e) { Plugin.Log.Warning(e, "Commsphere battle: a request failed"); after = () => failed?.Invoke("The server didn't answer. Try again."); }
            // free again only once what came back has been dealt with, or the next look would ask for the same thing twice
            await Plugin.Framework.RunOnFrameworkThread(() => { busy = false; after(); });
        });
    }

    /// <summary>Tells the server who may ask you and who's with you, when that changes.</summary>
    private static void SendPrefs(bool now = false, Action? then = null)
    {
        var party = new List<object>();
        var key = $"{Cfg.On}|{Cfg.Requests}|{string.Join(",", Cfg.Blocked)}|{string.Join(",", Plugin.Config.Ignored)}|{string.Join(",", Vitals.Need)}|{Cfg.PostVs}";
        if (Cfg.ShowParty)
            foreach (var m in UI.MainWindow.Together().Skip(1))
            {
                var near = Here(m.Name, m.World) != null;
                party.Add(new { name = m.Name, world = m.World, near });
                key += $"|{m.Name}@{m.World}:{near}";
            }
        if (key == prefsSent && prefsFor == Me || telling) { then?.Invoke(); return; }
        if (!now && DateTime.UtcNow < nextPrefs) return;
        nextPrefs = DateTime.UtcNow.AddSeconds(15);
        telling = true;
        var me = Me;
        var what = new { characterId = me, on = Cfg.On, invites = Cfg.Requests switch { 1 => "bonds", 2 => "nobody", _ => "anyone" }, v = Speaks, posts = Cfg.PostVs, vit = Vitals.Need, blocked = Cfg.Blocked.Concat(Plugin.Config.Ignored).Distinct().ToList(), party };
        Task.Run(async () =>
        {
            try { await Plugin.Api.BattlePrefs(what); prefsSent = key; prefsFor = me; }
            catch (Exception e) { Plugin.Log.Debug("Commsphere battle settings: " + e.Message); }
            telling = false;
            if (then != null) await Plugin.Framework.RunOnFrameworkThread(then);
        });
    }

    public static IPlayerCharacter? Here(string name, string world) =>
        Plugin.Ot.OfType<IPlayerCharacter>().FirstOrDefault(p => p.Name.TextValue.Equals(name, StringComparison.OrdinalIgnoreCase) && p.HomeWorld.Value.Name.ExtractText().Equals(world, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Asking someone means having them targeted, so the plugin only looks for a request while another player is looking at you or
    /// your party, or one of your party is looking at a stranger.
    /// </summary>
    private static bool Watched()
    {
        var ours = UI.MainWindow.Together().Select(m => m.Obj?.GameObjectId ?? 0).Where(x => x != 0).ToHashSet();
        if (Plugin.Ot.LocalPlayer is not { } me) return false;
        ours.Add(me.GameObjectId);
        foreach (var p in Plugin.Ot.OfType<IPlayerCharacter>())
        {
            if (p.GameObjectId == me.GameObjectId || p.TargetObjectId is 0 or 0xE0000000) continue;
            var mine = ours.Contains(p.GameObjectId);
            if (!mine && ours.Contains(p.TargetObjectId)) return true;
            if (mine && !ours.Contains(p.TargetObjectId) && p.TargetObject is IPlayerCharacter) return true;
        }
        return false;
    }

    /// <summary>The check-in said there's one waiting.</summary>
    public static void Hint() => nextLook = DateTime.MinValue;

    public static void Tick()
    {
        if (!Ready)
        {
            if (Now != Stage.None) Leave();
            // turning battles off is worth saying once
            if (!Cfg.On && prefsFor != 0 && prefsFor == Me && Plugin.Cs.IsLoggedIn) SendPrefs();
            return;
        }
        SendPrefs();
        var t = DateTime.UtcNow;
        if (todo != null && !busy && unsent.Count == 0) { var go = todo; todo = null; go(); return; }
        // a random battle doesn't wait long for anyone: it starts with whoever's in by then, even if that's only you. The server
        // decides who that is, so nobody who's just said yes is left in it without you
        if (Now == Stage.Asking && alone != null && (aloneWild || aloneQuest) && !busy && (t - since).TotalSeconds > 9) { since = t; StartNow(); return; }
        if (Now == Stage.None)
        {
            // somebody in your party has just turned to something: worth a closer look for a few seconds
            if (t >= nextTurned) { nextTurned = t.AddSeconds(0.4); if (Turned()) eager = t.AddSeconds(6); }
            // your party's looking at something that isn't a player: that could be them asking you along
            if (t >= nextGlance) { nextGlance = t.AddSeconds(5); if (PartyLooking()) hinted = true; }
            if (busy || t < nextLook || CombatStage.Busy || Cfg.Requests == 2 && !Vitals.Hurt || Plugin.Cond[ConditionFlag.InCombat] || Plugin.Cond[ConditionFlag.BoundByDuty]) return;
            // whatever your leader gets into, you're in too. There's nothing to see on them when that happens, so it's asked for
            var follows = Following();
            nextLook = t.AddSeconds(t < eager ? 1.6 : follows > 0 ? follows : 3);
            if (t >= eager && !hinted && follows == 0 && !Watched()) return;
            hinted = false;
            Go(() => Plugin.Api.BattleWaiting(Me), s =>
            {
                Vitals.Got(s.Aid);
                if (s.Id == "" || Now != Stage.None || turnedDown.Contains(s.Id)) return;
                // only your own party can ask you along
                if (s.Party && s.People.FirstOrDefault(p => p.Lead) is var who && !UI.MainWindow.Together().Any(m => m.Name == who?.Name && m.World == who.World)) { turnedDown.Add(s.Id); return; }
                Take(s, Stage.Asked);
                // your party leader's battles take you along without asking. Another player's a different matter: that's yours to say
                var led = s.Party && Wander.Leader() is { } l && s.People.Any(p => p.Lead && p.Name == l.Name && p.World == l.World);
                var why = CombatStage.CantStart();
                Plugin.Log.Information($"Commsphere battle: asked into {(s.Wild ? "a random battle" : s.Party ? "a party battle" : "a battle")}{(led ? " by your leader" : "")}{(why != "" ? ", but: " + why : "")}");
                // the quest you're on together
                if (s.Npcs.FirstOrDefault()?.Scene is { Length: > 0 } sc && Crew.On && sc.StartsWith(Crew.Now!.Item + ":")) { Answer(why == "", false); return; }
                if (s.Wild || led && Cfg.JoinRandom) { Answer(Cfg.JoinRandom && why == "", false); return; }
                Sfx.Request(Sfx.Kind.Open);
            });
            return;
        }
        if (busy || t < nextPoll || State is not { } st) return;
        if (unsent.TryPeek(out var mv))
        {
            nextPoll = t.AddSeconds(0.5);
            var n = applied + 1;
            Go(() => Plugin.Api.BattleMove(st.Id, Me, n, mv), _ =>
            {
                if (unsent.TryPeek(out var x) && x == mv) unsent.Dequeue();
                applied = Math.Max(applied, n); fails = 0;
                if (mv is Word w) moves.Enqueue(new DuelMove { N = n, By = Me, B = w.B, T = w.T, K = w.K, M = w.M, O = w.O });
            }, _ => Poll(st));   // someone left just before: catch up, then send it again
            return;
        }
        nextPoll = t.AddSeconds(Now == Stage.Fighting ? CombatStage.Fight?.Now?.Me == true && CombatStage.Calling == null ? 5 : 1.5 : 1.5);
        Poll(st);
    }

    private static DateTime nextGlance, nextTurned, eager;
    private static readonly Dictionary<ulong, ulong> turnedTo = [];

    private static bool Turned()
    {
        var any = false;
        foreach (var m in UI.MainWindow.Together().Skip(1))
        {
            if (m.Obj is not { } p) continue;
            var to = p.TargetObjectId;
            if (turnedTo.GetValueOrDefault(p.GameObjectId) == to) continue;
            turnedTo[p.GameObjectId] = to;
            any |= to is not (0 or 0xE0000000) && p.TargetObject is not IPlayerCharacter;
        }
        return any;
    }

    private static System.Numerics.Vector3 ledFrom;
    private static DateTime ledAt;

    /// <summary>
    /// You're with your party's leader, they're on Commsphere, and they're up and about. Nothing can start while either of you is
    /// mounted. Says how many seconds to leave between looks, longer when they haven't stirred in a while, or 0 for none.
    /// </summary>
    private static unsafe double Following()
    {
        if (Crew.On && !Plugin.Cond[ConditionFlag.Mounted] && !Plugin.Cond[ConditionFlag.BetweenAreas] && Crew.Mates().Any(m => m.Obj != null)) return 1.8;
        if (Plugin.Cond[ConditionFlag.Mounted] || Plugin.Cond[ConditionFlag.BetweenAreas] || Wander.Leader() is not { Obj: { } o } l || o.Address == 0) return 0;
        if (((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)o.Address)->IsMounted()) return 0;
        if (Plugin.Cache.Get(l.Name, l.World) is not { Found: true }) return 0;
        var t = DateTime.UtcNow;
        if (System.Numerics.Vector3.DistanceSquared(o.Position, ledFrom) > 1) (ledFrom, ledAt) = (o.Position, t);
        return (t - ledAt).TotalSeconds < 90 ? 2.2 : 5;
    }

    private static bool PartyLooking()
    {
        if (Plugin.Ot.LocalPlayer is not { } me) return false;
        foreach (var m in UI.MainWindow.Together().Skip(1))
            if (m.Obj is { } p && p.GameObjectId != me.GameObjectId && p.TargetObjectId is not (0 or 0xE0000000) && p.TargetObject is not IPlayerCharacter) return true;
        return false;
    }

    private static bool hinted;
    /// <summary>Somebody's just healed you in the game: it may count here too, once it's got to the server.</summary>
    public static void Healed() { if (!hinted && Vitals.Hurt) { hinted = true; nextLook = DateTime.UtcNow.AddSeconds(2); } }
    public static void Waiting(int n) { if (n > 0) { hinted = true; Hint(); } }

    private static void Poll(DuelState st)
    {
        var after = applied;
        Go(() => Plugin.Api.Battle(st.Id, Me, after), s => { fails = 0; if (State?.Id == s.Id) Take(s, Now); }, _ =>
        {
            if (++fails < 12) return;
            Plugin.Chat.Print("[Commsphere] Lost touch with the battle.");
            if (Fighting) CombatStage.Stop(); else Clear();
        });
    }

    private static void Take(DuelState s, Stage as_)
    {
        State = s;
        Now = as_;
        until = DateTime.UtcNow.AddSeconds(s.Left);
        if (as_ == Stage.Joining) { Gather(s); return; }
        if (as_ == Stage.Fighting) Heard(s);
        if (s.Status == "off")
        {
            if (Now == Stage.Asking) Note = s.People.FirstOrDefault(p => p.Lead && p.Side == 1) is { State: "out" } o ? s.People.Count(p => p.Side == 1) > 1 ? "Nobody on their side is in." : $"{o.Display} fled." : "No answer.";
            Clear();
            if (s.Wild || s.Party && as_ == Stage.Asking) { Note = ""; Alone(); }
            return;
        }
        if (s.Status == "on" && Now != Stage.Fighting) { Begin(s); if (Now == Stage.None) return; }
        foreach (var m in s.Moves.Where(m => m.N > applied).OrderBy(m => m.N))
        {
            applied = m.N;
            if (m.By == Me && m.Left == 0) unsent.TryDequeue(out _);      // it did get there
            // somebody else's word came first: whatever we were about to say about switching no longer fits
            if (m.K == (int)MoveKind.Switch && m.By != Me && unsent.TryPeek(out var x) && x is Word) unsent.Dequeue();
            if (m.By != Me || m.Left != 0 || m.K == (int)MoveKind.Switch) moves.Enqueue(m);
        }
    }

    // ---------- the battle ----------

    private static void Begin(DuelState s, bool late = false)
    {
        alone = null;
        var me = s.People.FirstOrDefault(p => p.You);
        if (me?.State != "in") { Clear(); return; }
        if (CombatStage.CantStart() is { Length: > 0 } why) { Note = why; Plugin.Chat.Print("[Commsphere] " + why); Leave(); return; }
        // everyone works the battle out for themselves, so it only comes out the same if they all have the same rules
        if (s.People.FirstOrDefault(p => !p.You && p.Began && p.Rules != Fight.Rules) is { } odd)
        {
            Note = odd.Rules < Fight.Rules ? $"{odd.Display} needs to update Commsphere before you can battle." : $"Update Commsphere to battle {odd.Display}.";
            Plugin.Chat.Print(Disguise.Of("[Commsphere] " + Note));
            Leave();
            return;
        }
        order.Clear();
        ids.Clear();
        // somebody who's in the quest as one of its enemies, and is here to play it: they're that one, and not themselves
        DuelNpc? Part(DuelPerson p) => s.Npcs.FirstOrDefault(n => n.By == p.Id && n.By != 0 && p.Side == n.Side);
        var players = s.People.Count(p => p.Began && Part(p) == null);
        var parts = new Fighter?[s.Npcs.Count];
        foreach (var p in s.People.Where(p => p.Began))     // in the same order for everyone
        {
            if (Part(p) is { } part)
            {
                var b = part.Fighter(players, s.Npcs.Count(x => x.Side != 0), s.Wild);
                (b.Player, b.Stands, b.Me, b.Ours) = (true, true, p.You, p.Side == me.Side);
                parts[s.Npcs.IndexOf(part)] = b;
                order.Add(b);
                ids[b] = p.Id;
                continue;
            }
            var o = p.You ? Plugin.Ot.LocalPlayer : Here(p.Name, p.World);
            var f = p.You ? UI.BattleSetupWindow.Mine(true) : new Fighter { Name = p.Display, ObjectId = o?.GameObjectId ?? 0, Picture = o == null ? "" : UI.BattleSetupWindow.PictureOf(o.GameObjectId) };
            f.Ours = p.Side == me.Side;
            f.Player = true;
            f.Job = p.Job;
            f.Plus = p.Plus;
            f.From = p.Carried;          // as the server has it, yours too, so everyone starts from the same
            if (!p.You) (f.Win, f.Song) = (p.Win, p.Song);
            order.Add(f);
            ids[f] = p.Id;
        }
        for (var i = 0; i < s.Npcs.Count; i++)
        {
            if (parts[i] != null) continue;
            var f = s.Npcs[i].Fighter(players, s.Npcs.Count(x => x.Side != 0), s.Wild);
            f.Ours = s.Npcs[i].Side == me.Side;
            order.Add(f);
            parts[i] = f;
        }
        var npcs = parts.Select(f => f!).ToList();
        // a quest's own have to be brought in before there's anything to look at
        if (Quests(s)) Cast.Enter(s.Npcs, npcs, s.Wild);
        foreach (var f in npcs)
        {
            f.Moves.AddRange(FoeMoves.For(f));
            f.Picture = UI.BattleSetupWindow.PictureOf(f.ObjectId);
        }
        // an older server would lose track of who else was hit
        if (!s.Wide) foreach (var f in order) f.Moves = f.Moves.Select(m => m with { Area = false }).ToList();
        if (!late) applied = 0;
        moves.Clear();
        if (s.Party && players == 1 && !late && !s.Wild && !Quests(s)) Plugin.Chat.Print("[Commsphere] Nobody's joining, so it's just you.");
        Now = Stage.Fighting;
        if (!CombatStage.Start([.. order], true, late ? Replay : null)) { if (Quests(s)) Cast.Clear(); if (late) Plugin.Chat.Print("[Commsphere] That battle's over."); Leave(); return; }
        // on the way somewhere it's each person's own choice, unless it's a quest's
        (CombatStage.Wild, CombatStage.Rule) = (s.Wild, s.Wild && !Quests(s) ? -1 : s.Posts);
        past.Clear();
        if (order.FirstOrDefault(f => f is { Me: true, Stands: true }) is { } boss) Plugin.Chat.Print($"[Commsphere] You're playing {boss.Name}. Give them a good fight.");
    }

    /// <summary>One of a quest's battles, with enemies only the people in it can see.</summary>
    public static bool Quests(DuelState? s) => s is { Npcs.Count: > 0 } && s.Npcs.All(n => n.Look != null);

    private static readonly Dictionary<Fighter, long> ids = [];

    /// <summary>The same order on everybody's screen.</summary>
    public static List<Fighter> InOrder(IEnumerable<Fighter> who) => [.. who.OrderBy(f => ids.GetValueOrDefault(f))];

    /// <summary>Your move, already rolled: off to the others.</summary>
    public static void Sent(Blow b) { unsent.Enqueue(DuelMove.From(b, order.IndexOf, order.IndexOf(b.By))); nextPoll = DateTime.MinValue; }

    /// <summary>Something about switching. It's acted on when the server has it in order, here as everywhere else.</summary>
    public static void Speak(Fighter by, Fighter to, CombatStage.Say what)
    {
        if (unsent.Any(x => x is Word)) return;
        unsent.Enqueue(new Word(order.IndexOf(by), order.IndexOf(to), (int)what));
        nextPoll = DateTime.MinValue;
    }

    /// <summary>Kept apart from a move, which has already happened here by the time it's sent.</summary>
    private sealed record Word(int B, int T, int O) { public int K => (int)MoveKind.Switch; public string M => "Switch"; }

    /// <summary>NPCs are played by whoever's first of those still in it: the one who started it, until they leave.</summary>
    public static bool Runs(Fighter? f) => Fighting && f is { Player: false } && order.FirstOrDefault(x => x.Player && !x.Gone)?.Me == true;

    /// <summary>The next thing somebody else did, if it's arrived.</summary>
    public static (Fighter By, DuelMove Move)? Next()
    {
        while (moves.TryDequeue(out var m))
            if (ids.FirstOrDefault(x => x.Value == m.By).Key is { } f)
                return (m.Left == 0 && m.B >= 0 && m.B < order.Count && !order[m.B].Player ? order[m.B] : f, m);
        return null;
    }

    /// <summary>Only somebody going, if that's what's next: that's dealt with at any time, moves only when it's their turn.</summary>
    public static Fighter? Gone() => moves.TryPeek(out var m) && m.Left == 1 && Next() is { } n ? n.By : null;

    public static Fighter? At(int i) => i >= 0 && i < order.Count ? order[i] : null;
    public static Fighter? Target(DuelMove m) => m.T >= 0 && m.T < order.Count ? order[m.T] : null;
}
