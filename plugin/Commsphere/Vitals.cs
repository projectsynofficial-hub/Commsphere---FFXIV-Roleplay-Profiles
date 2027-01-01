using System.Text.Json;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace Commsphere;

/// <summary>
/// How one of your characters is between battles. HP, MP and overdrive are in thousandths, so they mean the same whichever class
/// you change to.
/// </summary>
public sealed class Vital
{
    public int Hp { get; set; } = 1000;
    public int Mp { get; set; } = 1000;
    public int Od { get; set; }
    public Dictionary<string, DateTime> Ails { get; set; } = [];    // what's still on you, and when it wears off
    public DateTime Bitten { get; set; }                            // when poison last took something
    public Dictionary<string, int> Used { get; set; } = [];         // the game's medicines: how many of those you carry have been used in battles
    public Dictionary<string, int> Found { get; set; } = [];        // left behind by enemies in random battles
    public List<string> Started { get; set; } = [];                 // the kind of class they were given something to begin with for. Anything in here, and they've had it
    public int[] Plus { get; set; } = [];                           // what a moderator's added to your battle stats
    public Dictionary<string, int[]> Built { get; set; } = [];     // for each class, how you've spent your points on its stats
    public long Granted { get; set; }                               // the last thing a moderator gave you that's been put in
    public Dictionary<string, int> Given { get; set; } = [];        // for testing: ones you don't really carry
}

public class DuelAid
{
    public string From { get; set; } = "";
    public string Label { get; set; } = "";
    public int Hp { get; set; }
    public int Mp { get; set; }
    public bool Cure { get; set; }
}

public class DuelTook { public List<DuelPerson> Took { get; set; } = []; }

public sealed partial class Api
{
    public Task<DuelTook> BattleAid(long me, object to, string label, int hp, int mp, bool cure) => Send<DuelTook>(HttpMethod.Post, "/battles/aid", new { characterId = me, to, label, hp, mp, cure });
}

/// <summary>
/// Nothing resets when a battle ends: HP, MP, overdrive, what you've used up and what ails you all stay as they were, as in FFX.
/// HP and MP come back slowly in between. Whoever was KO'd comes round with 1 HP. Healing works outside a battle too: the action itself, your ability list, or an item.
/// Ailments wear off a minute for each turn they had left, and an aetheryte does what a save sphere does.
/// </summary>
public static class Vitals
{
    /// <summary>The ones that outlast a battle, in the order they're sent.</summary>
    public static readonly Ail[] Lasting = [Ail.Poison, Ail.Silence, Ail.Darkness, Ail.Slow];

    private static CombatConfig Cfg => Plugin.Config.Combat;

    public static Vital Mine
    {
        get
        {
            var me = Plugin.Ot.LocalPlayer;
            var key = me == null ? "" : Configuration.Key(me.Name.TextValue, me.HomeWorld.Value.Name.ExtractText());
            if (key == "") return new Vital();
            if (!Cfg.Vitals.TryGetValue(key, out var v)) Cfg.Vitals[key] = v = new Vital();
            return v;
        }
    }

    // ---------- into a battle and out again ----------

    /// <summary>As it's sent: HP, MP, overdrive, then how many turns of each ailment are left.</summary>
    public static int[] Now(Vital v) => [v.Hp, v.Mp, v.Od, .. Lasting.Select(a => v.Ails.TryGetValue(a.ToString(), out var until) ? Math.Clamp((int)Math.Ceiling((until - DateTime.UtcNow).TotalMinutes), 0, 9) : 0)];

    /// <summary>What a battle leaves you with.</summary>
    public static void Keep(Vital v, Fighter f)
    {
        var hp = f.Up ? f.Hp : f.Gone ? f.Left : 0;
        v.Hp = Part(Math.Max(1, hp), f.MaxHp);
        v.Mp = Part(f.Mp, f.MaxMp);
        v.Od = Math.Clamp((int)MathF.Round(f.Overdrive * 1000), 0, 1000);
        v.Ails.Clear();
        var now = DateTime.UtcNow;
        foreach (var a in Lasting) if (f.Up && f.On.TryGetValue(a, out var turns) && turns > 0) v.Ails[a.ToString()] = now.AddMinutes(Math.Min(turns, 5));
        v.Bitten = now;
    }

    /// <summary>Called as a battle you were in ends, however it ended.</summary>
    public static void After(Fight fight, bool online)
    {
        if (fight.All.FirstOrDefault(f => f.Me) is not { } me) return;
        Keep(Mine, me);
        foreach (var (name, had) in me.Packed)
            if (had - me.Bag.GetValueOrDefault(name) is > 0 and var n) BattleItems.Took(name, n, !online);
        Plugin.Config.Save();
    }

    /// <summary>HP and MP full and nothing wrong with you: a quest's battle was lost, or a test's beginning.</summary>
    public static void Rest()
    {
        var v = Mine;
        (v.Hp, v.Mp) = (1000, 1000);
        v.Ails.Clear();
        Plugin.Config.Save();
    }

    private static int Part(int n, int of) => Math.Clamp((int)Math.Round(1000.0 * n / of), n > 0 ? 1 : 0, 1000);
    /// <summary>The number behind so many thousandths.</summary>
    public static int Of(int part, int max) => part <= 0 ? 0 : Math.Clamp((int)Math.Round(max * part / 1000.0), 1, max);

    private static Fighter Self => new() { Job = BattleStats.Job, Plus = Points.Plus(BattleStats.Job) };

    /// <summary>What a profile shows: HP, MP and overdrive. Your own is as it is now, anyone else's as it was last sent.</summary>
    public static int[] Shown(Characteristics c, bool mine)
    {
        if (!mine) return c.Vital.Length == 3 ? c.Vital : [1000, 1000, 0];
        var v = Mine;
        return [v.Hp, v.Mp, v.Od];
    }

    // ---------- healing between battles ----------

    /// <summary>What FFX lets you use from its menu: what gives HP back, and Esuna. Not the ones for in the thick of it.</summary>
    public static bool Outside(Move m) => m.Kind == MoveKind.Item ? m.Hurts == 0 && m.Wakes == 0 && (m.Hp > 0 || m.Mp > 0 || m.Cures.Length > 0)
        : m.Kind != MoveKind.Overdrive && m.Wakes == 0 && (m.Heals || m.Cures.Length > 0) && m.Fx?.Has("kos") != true;

    /// <summary>What it gives, rolled: as much as it would in a battle.</summary>
    public static (int Hp, int Mp, Ail[] Cure) Gives(Move m, Fighter by, Func<int, int>? roll = null)
    {
        if (m.Kind == MoveKind.Item) return (m.Hp, m.Mp, m.Cures);
        var r = roll?.Invoke(21) ?? Random.Shared.Next(1, 22);
        var hp = m.Heals ? m.Power * Arts.Might(by.Stats.Magic) * (0.89 + r * 0.01) * Arts.Build(by.Job).Hit : 0;
        // what would have come back over the next few turns comes now
        if (m.Heals && m.Fx?.Has("rgn") == true) hp += by.MaxHp / 12 * 3;
        return ((int)Math.Round(hp), 0, m.Cures);
    }

    /// <summary>Why nothing can be used right now, or "".</summary>
    public static string WhyNot(Move? m = null) =>
        BattleStats.WhyNot is { Length: > 0 } off ? off
        : Plugin.Ot.LocalPlayer == null || BattleStats.Job == 0 ? "Log in on a combat class first."
        : CombatStage.Busy ? "Not during a battle. Use the battle menu."
        : Duel.Now != Duel.Stage.None ? "Not while a battle's being arranged."
        : Plugin.Cond[ConditionFlag.InCombat] || Plugin.Cond[ConditionFlag.BoundByDuty] || Plugin.Cond[ConditionFlag.BoundByDuty56] || Plugin.Cond[ConditionFlag.BoundByDuty95] ? "Not in a real fight or a duty."
        : m is { Voiced: true } && Ailing(Mine, Ail.Silence) ? "You're silenced."
        : m != null && Of(Mine.Mp, Self.MaxMp) < m.Cost ? $"Not enough MP. It costs {m.Cost}."
        : "";

    private static bool Ailing(Vital v, Ail a) => v.Ails.TryGetValue(a.ToString(), out var until) && until > DateTime.UtcNow;

    public static bool Needs(Vital v, int hp, int mp, Ail[] cure) => hp > 0 && v.Hp < 1000 || mp > 0 && v.Mp < 1000 || cure.Any(a => v.Ails.ContainsKey(a.ToString()));

    /// <summary>Gives it to somebody. What it did, in words.</summary>
    public static string Give(Vital v, Fighter who, int hp, int mp, Ail[] cure)
    {
        int h0 = Of(v.Hp, who.MaxHp), m0 = Of(v.Mp, who.MaxMp), h = Math.Min(who.MaxHp, h0 + hp), m = Math.Min(who.MaxMp, m0 + mp);
        if (h > h0) v.Hp = Part(h, who.MaxHp);
        if (m > m0) v.Mp = Part(m, who.MaxMp);
        var said = new List<string>();
        if (h > h0) said.Add($"{h - h0} HP");
        if (m > m0) said.Add($"{m - m0} MP");
        var gone = cure.Select(a => a.ToString()).Where(v.Ails.Remove).ToList();
        if (gone.Count > 0) said.Add(string.Join(" and ", gone) + " cured");
        return said.Count == 0 ? "" : string.Join(", ", said);
    }

    public static string State()
    {
        var (v, f) = (Mine, Self);
        return $"{Of(v.Hp, f.MaxHp)}/{f.MaxHp} HP, {Of(v.Mp, f.MaxMp)}/{f.MaxMp} MP";
    }

    private static void Pay(Move m)
    {
        var v = Mine;
        if (m.Cost <= 0) return;
        var f = Self;
        v.Mp = Part(Math.Max(0, Of(v.Mp, f.MaxMp) - m.Cost), f.MaxMp);
    }

    private static bool paying;

    /// <summary>Uses it on yourself, on others, or both. It's paid for once, and only if it did something for somebody.</summary>
    public static void Use(Move m, bool me, List<(string Name, string World)> others, bool quiet = false, bool free = false)
    {
        if (!Outside(m)) return;
        if (WhyNot(m) is { Length: > 0 } why) { if (!quiet || (Needs(Mine, m.Hp + (m.Heals && m.Kind != MoveKind.Item ? 1 : 0), m.Mp, m.Cures) && me) || others.Count > 0) Say(why, quiet); return; }
        if (m.Kind == MoveKind.Item && !free && !BattleItems.Have().Any(s => s.Move.Name == m.Name && s.Count > 0)) { Say($"You've no {m.Name} left.", quiet); return; }
        var (hp, mp, cure) = Gives(m, Self);
        var paid = false;
        void Once()
        {
            if (paid) return;
            paid = true;
            if (m.Kind != MoveKind.Item) Pay(m); else if (!free) BattleItems.Took(m.Name, 1);
        }
        if (me && Needs(Mine, hp, mp, cure))
        {
            Once();
            var did = Give(Mine, Self, hp, mp, cure);
            Plugin.Chat.Print($"[Commsphere] {m.Name}: {did}. You're at {State()}.");
            Plugin.Config.Save();
        }
        else if (me && others.Count == 0) { if (!quiet) Say("It wouldn't do anything for you right now."); return; }
        if (others.Count == 0 || paying || Plugin.Session.Current is not { } c) return;
        paying = true;
        var to = others.Select(o => (object)new { name = o.Name, world = o.World }).ToList();
        var ask = Plugin.Api.BattleAid(c.Id, to, m.Name, Math.Min(Full, hp), Math.Min(100, mp), cure.Length > 0);
        Task.Run(async () =>
        {
            List<DuelPerson> took = [];
            var error = "";
            try { took = (await ask).Took; }
            catch (ApiException e) { error = e.Message; }
            catch (Exception e) { Plugin.Log.Debug("Commsphere battle: healing: " + e.Message); error = "The server didn't answer."; }
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                paying = false;
                if (took.Count > 0)
                {
                    Once();
                    Plugin.Config.Save();
                    Plugin.Chat.Print(Disguise.Of($"[Commsphere] {m.Name} on {string.Join(", ", took.Select(t => t.Name))}."));
                    // their profile says so by itself in a while; until it does, it's worked out here
                    foreach (var t in took)
                        if (Plugin.Cache.Get(t.Name, t.World)?.Card?.Characteristics is { Kit: Kit.Battle, Vital.Length: 3 } k && BattleStats.Pools(k) is { Hp: > 0 } full)
                            k.Vital = [Part(Math.Min(full.Hp, Of(k.Vital[0], full.Hp) + hp), full.Hp), Part(Math.Min(full.Mp, Of(k.Vital[1], full.Mp) + mp), full.Mp), k.Vital[2]];
                }
                else if (!quiet) Say(error != "" ? error : $"It wouldn't do anything for {others[0].Name} right now.");
            });
        });
    }

    private static DateTime keep, nextSay;
    private static void Say(string what, bool quiet = false)
    {
        // the action itself gets pressed over and over
        if (quiet && DateTime.UtcNow < nextSay) return;
        nextSay = DateTime.UtcNow.AddSeconds(20);
        Plugin.Chat.Print(Disguise.Of("[Commsphere] " + what));
    }

    /// <summary>As much as is ever sent, which means all of it: nothing but an X-Potion or an Elixir gives that much.</summary>
    private const int Full = 400;

    /// <summary>Somebody healed you.</summary>
    public static void Got(List<DuelAid> aid)
    {
        foreach (var a in aid)
            if (Give(Mine, Self, a.Hp >= Full ? BattleItems.All : Math.Max(0, a.Hp), Math.Clamp(a.Mp, 0, 100), a.Cure ? BattleItems.CuresOf(a.Label) : []) is { Length: > 0 } did)
                Plugin.Chat.Print(Disguise.Of($"[Commsphere] {a.From} used {a.Label} on you: {did}. You're at {State()}."));
        if (aid.Count > 0) Plugin.Config.Save();
    }

    public static bool Hurt => Mine is var v && (v.Hp < 1000 || v.Mp < 1000 || v.Ails.Count > 0);

    /// <summary>Everyone sees whether a heal would do anything for you: HP, MP, and whether anything ails you.</summary>
    public static int[] Need => Mine is var v ? [v.Hp, v.Mp, v.Ails.Count] : [];

    // ---------- the real thing ----------

    private static readonly Queue<(uint Id, bool Item, List<ulong> On)> done = [];

    /// <summary>
    /// You've used something in the game itself: if it's one that heals here, it does. From the game's own report of what happened,
    /// so it's noted and dealt with a moment later.
    /// </summary>
    public static void Did(uint id, bool item, List<ulong> on) { if (done.Count < 10) done.Enqueue((id, item, on)); }

    private static void Act(uint id, bool item, List<ulong> on)
    {
        if (Plugin.Ot.LocalPlayer is not { } me || Plugin.Cond[ConditionFlag.InCombat] || Plugin.Cond[ConditionFlag.BoundByDuty] || CombatStage.Fight != null || Duel.Now != Duel.Stage.None) return;
        // the game has already taken the item out of your bag
        var m = item ? BattleItems.Known(id % 1_000_000) : UI.BattleSetupWindow.OwnMove(id);
        if (m == null || !Outside(m)) return;
        var others = Plugin.Ot.OfType<IPlayerCharacter>().Where(p => p.GameObjectId != me.GameObjectId && on.Contains(p.GameObjectId)).Select(p => (p.Name.TextValue, p.HomeWorld.Value.Name.ExtractText())).Take(8).ToList();
        Use(m, on.Contains(me.GameObjectId) || item, item ? [] : others, true, item);
    }

    // ---------- time passing ----------

    private static DateTime next;

    public static void Tick()
    {
        while (done.TryDequeue(out var d)) Act(d.Id, d.Item, d.On);
        var now = DateTime.UtcNow;
        if (now < next || Plugin.Ot.LocalPlayer is not { } me || CombatStage.Busy) return;
        next = now.AddSeconds(1);
        var v = Mine;
        if (Cfg.On && BattleItems.Begin(v, me.ClassJob.RowId) is { Length: > 0 } kit)
        {
            Plugin.Config.Save();
            Plugin.Chat.Print($"[Commsphere] Battle items to start you off: {kit}. They're in your Inventory.");
        }
        if (Pass(v, now) is { Count: > 0 } gone)
        {
            Plugin.Config.Save();
            Plugin.Chat.Print($"[Commsphere] {string.Join(" and ", gone)} wore off.");
        }
        // you get your breath back between battles, from next to nothing to full in about two and a half minutes
        if ((v.Hp < 1000 || v.Mp < 1000) && Cfg.On && Duel.Now == Duel.Stage.None && !Plugin.Cond[ConditionFlag.InCombat])
        {
            (v.Hp, v.Mp) = (Math.Min(1000, v.Hp + 7), Math.Min(1000, v.Mp + 7));
            if (v.Hp >= 1000 && v.Mp >= 1000 || now > keep) { keep = now.AddSeconds(30); Plugin.Config.Save(); }
        }
        // touching an aetheryte
        if (Hurt && Cfg.On && Duel.Now == Duel.Stage.None && Plugin.Tm.Target is { ObjectKind: Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Aetheryte } a
            && System.Numerics.Vector3.Distance(a.Position, me.Position) - a.HitboxRadius < 8)
        {
            Restore(v);
            Plugin.Config.Save();
            Plugin.Chat.Print($"[Commsphere] The aetheryte restores your battle HP and MP. You're at {State()}.");
        }
    }

    public static void Restore(Vital v) { (v.Hp, v.Mp) = (1000, 1000); v.Ails.Clear(); }

    /// <summary>Poison takes the same bite each minute as it does each turn, but never the last of you. Then whatever's run out goes.</summary>
    public static List<string> Pass(Vital v, DateTime now)
    {
        if (v.Ails.Count == 0) return [];
        if (v.Ails.TryGetValue(nameof(Ail.Poison), out var until))
            while (v.Bitten.AddMinutes(1) <= (now < until ? now : until))
            {
                v.Bitten = v.Bitten.AddMinutes(1);
                v.Hp = Math.Max(1, v.Hp - 1000 / 12);
            }
        var gone = v.Ails.Where(a => a.Value <= now).Select(a => a.Key).ToList();
        foreach (var g in gone) v.Ails.Remove(g);
        return gone;
    }
}
