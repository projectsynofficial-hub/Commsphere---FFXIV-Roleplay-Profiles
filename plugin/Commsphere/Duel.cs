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
    public int Rules { get; set; }                 // which version of the battle they play by
}

/// <summary>One move as it travels: enough for everyone else to play it out the same way.</summary>
public class DuelMove
{
    public int N { get; set; }
    public long By { get; set; }
    public int Left { get; set; }                  // 1: this isn't a move, they've gone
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

    public Move Move => new(M, (MoveKind)Math.Clamp(K, 0, (int)MoveKind.Overdrive)) { Cost = C, Weight = Math.Clamp(W, 0, 2), Heals = H != 0, FromAfar = F != 0, Shields = S != 0, Boosts = Bo != 0, Hits = X, Action = A, Effects = V, Base = Bs, Hp = Hp, Mp = Mp, Wakes = Wk, Hurts = Hu };

    public static object From(Blow b, int target, int by = 0) => new
    {
        b = by, t = target, k = (int)b.Move.Kind, m = b.Move.Name, c = b.Move.Cost, w = b.Move.Weight, h = b.Move.Heals, f = b.Move.FromAfar, s = b.Move.Shields, bo = b.Move.Boosts, x = b.Move.Hits, a = b.Move.Action != 0 ? b.Move.Action : b.By.Me && b.Move.Kind == MoveKind.Attack ? CombatStage.PlainAttack : 0, v = b.Move.Effects, bs = b.Move.Base,
        o = (int)b.Outcome, d = b.Amount, g = b.Gain, ra = b.RollA, rb = b.RollB, ok = b.Overkill, dn = b.Down, hp = b.Move.Hp, mp = b.Move.Mp, wk = b.Move.Wakes, hu = b.Move.Hurts,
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
}

/// <summary>Someone you might ask: whether they'd take it, and who's with them.</summary>
public class DuelLook
{
    public bool Can { get; set; }
    public string Why { get; set; } = "";
    public List<DuelPerson> Party { get; set; } = [];
    public int Size { get; set; } = 1;             // everyone in their party
    public int Near { get; set; }                  // on Commsphere and beside them
    public List<DuelPerson> Ours { get; set; } = [];
}

public sealed partial class Api
{
    public Task<JsonElement> BattlePrefs(object what) => Send<JsonElement>(HttpMethod.Put, "/battles/me", what);
    public Task<DuelLook> BattleLook(long me, string name, string world) => Send<DuelLook>(HttpMethod.Get, $"/battles/look?characterId={me}&name={Uri.EscapeDataString(name)}&world={Uri.EscapeDataString(world)}");
    public Task<DuelState> BattleAsk(long me, string name, string world, int mine, int theirs, object sheet) => Send<DuelState>(HttpMethod.Post, "/battles", new { characterId = me, name, world, mine, theirs, sheet, place = Spectate.Place(), open = Plugin.Config.Combat.Share });
    public Task<DuelState> BattleWaiting(long me) => Send<DuelState>(HttpMethod.Get, $"/battles/waiting?characterId={me}");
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
    public enum Stage { None, Asking, Asked, Joined, Fighting }

    public static Stage Now { get; private set; }
    public static DuelState? State { get; private set; }
    public static string Note = "";                       // why the last one didn't happen
    public static double Left => Math.Max(0, (until - DateTime.UtcNow).TotalSeconds);
    public static bool Fighting => Now == Stage.Fighting;

    private static CombatConfig Cfg => Plugin.Config.Combat;
    private static long Me => Plugin.Session.Current?.Id ?? 0;
    private static DateTime until, nextPoll, nextLook, nextPrefs;
    private static string prefsSent = "";
    private static long prefsFor;
    private static int applied;                            // the last numbered move we know of
    private static object? unsent;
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

    public static void Ask(string name, string world, int mine, int theirs)
    {
        if (Now != Stage.None) return;
        Note = "";
        Go(() => Plugin.Api.BattleAsk(Me, name, world, mine, theirs, UI.BattleSetupWindow.Sheet()), s => { Take(s, Stage.Asking); }, e => Note = e);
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
        var me = Me;
        if (me != 0) Task.Run(async () => { try { await Plugin.Api.BattleLeave(id, me, done); } catch (Exception e) { Plugin.Log.Debug("Commsphere battle: leaving: " + e.Message); } });
    }

    private static void Clear()
    {
        Now = Stage.None; State = null; unsent = null; applied = 0; fails = 0;
        moves.Clear(); order.Clear();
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
            busy = false;
            await Plugin.Framework.RunOnFrameworkThread(after);
        });
    }

    /// <summary>Tells the server who may ask you and who's with you, when that changes.</summary>
    private static void SendPrefs(bool now = false, Action? then = null)
    {
        var party = new List<object>();
        var key = $"{Cfg.On}|{Cfg.Requests}|{string.Join(",", Cfg.Blocked)}|{string.Join(",", Plugin.Config.Ignored)}";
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
        var what = new { characterId = me, on = Cfg.On, invites = Cfg.Requests switch { 1 => "bonds", 2 => "nobody", _ => "anyone" }, blocked = Cfg.Blocked.Concat(Plugin.Config.Ignored).Distinct().ToList(), party };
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
        if (Now == Stage.None)
        {
            if (busy || t < nextLook || CombatStage.Busy || Cfg.Requests == 2 || Plugin.Cond[ConditionFlag.InCombat] || Plugin.Cond[ConditionFlag.BoundByDuty]) return;
            nextLook = t.AddSeconds(3);
            if (!Watched() && !hinted) return;
            hinted = false;
            Go(() => Plugin.Api.BattleWaiting(Me), s =>
            {
                if (s.Id == "" || Now != Stage.None || turnedDown.Contains(s.Id)) return;
                Take(s, Stage.Asked);
                Sfx.Request(Sfx.Kind.Open);
            });
            return;
        }
        if (busy || t < nextPoll || State is not { } st) return;
        if (unsent is { } mv)
        {
            nextPoll = t.AddSeconds(0.5);
            var n = applied + 1;
            Go(() => Plugin.Api.BattleMove(st.Id, Me, n, mv), _ => { unsent = null; applied = Math.Max(applied, n); fails = 0; }, _ => Poll(st));   // someone left just before: catch up, then send it again
            return;
        }
        nextPoll = t.AddSeconds(Now == Stage.Fighting ? CombatStage.Fight?.Now?.Me == true ? 5 : 1.5 : 1.5);
        Poll(st);
    }

    private static bool hinted;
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
        if (s.Status == "off")
        {
            if (Now == Stage.Asking) Note = s.People.FirstOrDefault(p => p.Lead && p.Side == 1) is { State: "out" } o ? $"{o.Display} fled." : "No answer.";
            Clear();
            return;
        }
        if (s.Status == "on" && Now != Stage.Fighting) { Begin(s); if (Now == Stage.None) return; }
        foreach (var m in s.Moves.Where(m => m.N > applied).OrderBy(m => m.N))
        {
            applied = m.N;
            if (m.By == Me && m.Left == 0) unsent = null;      // it did get there
            if (m.By != Me || m.Left != 0) moves.Enqueue(m);
        }
    }

    // ---------- the battle ----------

    private static void Begin(DuelState s)
    {
        var me = s.People.FirstOrDefault(p => p.You);
        if (me?.State != "in") { Clear(); return; }
        if (CombatStage.CantStart() is { Length: > 0 } why) { Note = why; Plugin.Chat.Print("[Commsphere] " + why); Leave(); return; }
        // everyone works the battle out for themselves, so it only comes out the same if they all have the same rules
        if (s.People.FirstOrDefault(p => !p.You && p.State is not ("out" or "asked") && p.Rules != Fight.Rules) is { } odd)
        {
            Note = odd.Rules < Fight.Rules ? $"{odd.Display} needs to update Commsphere before you can battle." : $"Update Commsphere to battle {odd.Display}.";
            Plugin.Chat.Print(Disguise.Of("[Commsphere] " + Note));
            Leave();
            return;
        }
        order.Clear();
        ids.Clear();
        foreach (var p in s.People.Where(p => p.State is not ("out" or "asked")))     // in the same order for everyone
        {
            var o = p.You ? Plugin.Ot.LocalPlayer : Here(p.Name, p.World);
            var f = p.You ? UI.BattleSetupWindow.Mine() : new Fighter { Name = p.Display, ObjectId = o?.GameObjectId ?? 0, Picture = o == null ? "" : UI.BattleSetupWindow.PictureOf(o.GameObjectId) };
            f.Ours = p.Side == me.Side;
            if (p.Points.Length == 6) f.Points = [.. p.Points];
            order.Add(f);
            ids[f] = p.Id;
        }
        applied = 0;
        moves.Clear();
        Now = Stage.Fighting;
        if (!CombatStage.Start(order, true)) Leave();
    }

    private static readonly Dictionary<Fighter, long> ids = [];

    /// <summary>Your move, already rolled: off to the others.</summary>
    public static void Sent(Blow b) { unsent = DuelMove.From(b, order.IndexOf(b.To)); nextPoll = DateTime.MinValue; }

    /// <summary>The next thing somebody else did, if it's arrived.</summary>
    public static (Fighter By, DuelMove Move)? Next()
    {
        while (moves.TryDequeue(out var m))
            if (ids.FirstOrDefault(x => x.Value == m.By).Key is { } f) return (f, m);
        return null;
    }

    /// <summary>Only somebody going, if that's what's next: that's dealt with at any time, moves only when it's their turn.</summary>
    public static Fighter? Gone() => moves.TryPeek(out var m) && m.Left != 0 && Next() is { } n ? n.By : null;

    public static Fighter? Target(DuelMove m) => m.T >= 0 && m.T < order.Count ? order[m.T] : null;
}
