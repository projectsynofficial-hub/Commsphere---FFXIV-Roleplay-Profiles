using System.Globalization;
using System.Text.RegularExpressions;

namespace Commsphere;

// RP combat, first test. Everything here runs on this PC only: nothing goes to the Commsphere server or the game.
// This file is the rules (no game calls); CombatStage.cs moves the characters, UI/Battle*.cs draws it.

/// <summary>What one of your abilities does in a fight. Kept on this PC, by ability name.</summary>
public sealed class MoveSetup
{
    public string Called { get; set; } = "";  // your own name for it; what it does stays the same
    public bool Heals { get; set; }
    public int Weight { get; set; } = 1;      // 0 quick, 1 normal, 2 heavy
    public bool FromAfar { get; set; }
    public int Group { get; set; } = -1;      // the menu it's under: 0 Skill, 1 Special, 2 White Magic, 3 Black Magic, 4 Overdrive; -1 = the usual one
    public bool Boosts { get; set; }          // whoever it's used on hits half as hard again with their next attack
    public int Ver { get; set; }
    public bool Shields { get; set; }         // halves damage to whoever it's used on, until their next turn
    public int Hits { get; set; }             // how many times it strikes; 0 = watch the animation and see
    public bool Use { get; set; } = true;     // in your battle menu (your job's own actions can be left out)
    public uint Effects { get; set; }         // another action whose effects and sounds it borrows; 0 = the animation's own
    public uint Action { get; set; }          // the game action whose animation it uses; 0 = the usual one for its kind
}

/// <summary>A character's six fight numbers, 1 to 10, sharing a pool.</summary>
public sealed class FightSheet
{
    public const int Pool = 30, Min = 1, Max = 10;
    public static readonly string[] Names = ["Vitality", "Strength", "Magic", "Defense", "Agility", "Reflex"];
    public static readonly string[] About = ["How much HP you have.", "How hard physical moves hit.", "How strong spells and heals are, and how much MP you have.", "How much of each hit you shrug off.", "How soon your turns come up.", "How well you aim and dodge."];
    public int[] Points { get; set; } = [5, 5, 5, 5, 5, 5];
    public Dictionary<string, MoveSetup> Moves { get; set; } = [];   // from before each job had its own
    public Dictionary<string, Dictionary<string, MoveSetup>> Jobs { get; set; } = [];

    /// <summary>How you've set up one job's moves. Changing job changes to that job's.</summary>
    public Dictionary<string, MoveSetup> For(string job)
    {
        if (Jobs.TryGetValue(job, out var set)) return set;
        set = Moves;                    // what was set up before goes to the job you're on
        Moves = [];
        return Jobs[job] = set;
    }

    public int Spent => Points.Sum();

    public void Tidy()
    {
        if (Points is not { Length: 6 }) Points = [5, 5, 5, 5, 5, 5];
        for (var i = 0; i < 6; i++) Points[i] = Math.Clamp(Points[i], Min, Max);
        while (Spent > Pool) Points[Array.IndexOf(Points, Points.Max())]--;
        Moves ??= [];
        Jobs ??= [];
    }
}

public sealed class CombatConfig
{
    public bool On { get; set; }                  // off until switched on in Settings
    public bool WaitForPost { get; set; } = true;
    public bool Camera { get; set; } = true;
    public bool Glass { get; set; } = true;
    public bool ClearScreen { get; set; } = true;  // hotbars, map and the rest step aside
    public bool Music { get; set; } = true;
    public bool WithParty { get; set; } = true;   // against NPCs, your party's asked along
    public bool TheirsAuto { get; set; } = true;  // the other side picks its own moves
    public bool FullOverdrive { get; set; }       // for testing: you start with it full, except against other players
    public bool HideName { get; set; }            // for recording: your names are drawn as something else, on your screen only
    public string HideNameAs { get; set; } = "Hero";
    public Dictionary<string, float> Lunges { get; set; } = [];   // how far each of your animations carries you forward by itself
    public Dictionary<string, StrikeTiming> Swings { get; set; } = [];   // what's been learned about your own animations
    public List<int> BattleSongs { get; set; } = [];
    public int VictorySong { get; set; }
    public int DefeatSong { get; set; }
    public int Requests { get; set; }             // who may ask you to battle: 0 anyone, 1 your bonds, 2 nobody
    public bool Share { get; set; } = true;       // people near you see your battles
    public bool Watch { get; set; } = true;       // and you see theirs
    public bool ShowParty { get; set; } = true;   // someone asking sees who's with you, and can ask them along
    public List<string> Blocked { get; set; } = [];   // name@world
    public float MenuX { get; set; } = -1;        // -1 = placed for you
    public float MenuY { get; set; } = -1;
    public Dictionary<string, float[]> Frames { get; set; } = [];   // picture address -> middle across, middle down, width (parts of the picture)
    public Dictionary<string, FightSheet> Sheets { get; set; } = [];
}

public enum MoveKind { Attack, Skill, Special, White, Black, Item, Defend, Overdrive, Switch }

public sealed record Move(string Name, MoveKind Kind)
{
    public int Cost { get; init; }
    public int Weight { get; init; } = 1;
    public bool Heals { get; init; }
    public bool FromAfar { get; init; }
    public bool Shields { get; init; }
    public bool Boosts { get; init; }
    public bool SelfOnly { get; init; }
    /// <summary>It's for everyone on a side at once, a bit less on each than something aimed at one.</summary>
    public bool Area { get; init; }
    /// <summary>The menu it's kept under and the mark beside it. Only for show: what it does goes by its kind.</summary>
    public MoveKind Shown { get => shown ?? Kind; init => shown = value; }
    private readonly MoveKind? shown;
    /// <summary>Harder to hit until their next turn. It goes between players as both of the others at once, which nothing else is.</summary>
    public bool Evades => Shields && Boosts;
    /// <summary>For your own side: healing, protecting, powering up.</summary>
    public bool Friendly => Heals || Shields || Boosts;
    public int Hits { get; init; }
    public uint Action { get; init; }
    public uint Effects { get; init; }
    public uint Base { get; init; }           // the action it really is, whatever it looks like: how far it reaches
    /// <summary>An emote in place of an action, for looks: its number, after this.</summary>
    public const uint Emote = 1_000_000;
    // items: fixed amounts, whoever uses them
    public int Hp { get; init; }
    public int Mp { get; init; }
    public int Wakes { get; init; }           // brings someone round with this much of their HP, in hundredths
    public int Hurts { get; init; }
    public string Text { get; init; } = "";

    public bool Spell => Kind is MoveKind.White or MoveKind.Black;
    /// <summary>How long until your next turn, FFX's ranks: item/Defend 2, attack 3, the big ones more.</summary>
    public int Rank => Kind switch { MoveKind.Defend or MoveKind.Item => 2, MoveKind.Overdrive => Friendly ? 3 : 5, _ => Weight switch { 0 => 2, 2 => 4, _ => 3 } };
    public int Power => (int)((Kind == MoveKind.Overdrive ? 120 : Weight switch { 0 => 42, 2 => 84, _ => 60 }) * (Area ? 0.65f : 1));

    public static readonly Move Attack = new("Attack", MoveKind.Attack);
    public static readonly Move Defend = new("Defend", MoveKind.Defend);
    public static readonly Move Switch = new("Switch", MoveKind.Switch);

    /// <summary>What it does, in the battle's own words. Always the same whatever it's been named or made to look like.</summary>
    public string Does
    {
        get
        {
            var soon = Rank < 3 ? " Your next turn comes sooner." : Rank > 3 ? " Your next turn comes later." : "";
            var size = Weight switch { 0 => "light", 2 => "heavy", _ => "medium" };
            if (Area)
            {
                var all = Evades ? "All allies dodge far better until their next turns." : Shields ? "Halves damage to all allies until their next turns." : Boosts ? "All allies' next attacks hit half as hard again."
                    : Heals ? $"Restores {(Kind == MoveKind.Overdrive ? "a lot of" : Weight == 2 ? "some" : "a little")} HP to all allies."
                    : Kind == MoveKind.Overdrive ? "Heavy damage to all enemies. It can't be dodged." : $"{(Weight switch { 0 => "Slight", 2 => "Medium", _ => "Light" })} damage to all enemies.{(Spell ? " It can't be dodged." : "")}";
                return (Kind == MoveKind.Overdrive ? "Overdrive. " : "") + all + soon;
            }
            return Kind switch
            {
                MoveKind.Attack => "Medium damage to an enemy.",
                MoveKind.Switch => "Swap places with someone who's waiting. They take your turn.",
                MoveKind.Defend => "Halves damage to you until your next turn." + soon,
                MoveKind.Overdrive when Evades => $"Overdrive. Makes {(SelfOnly ? "you" : "an ally")} much harder to hit until {(SelfOnly ? "your" : "their")} next turn. Spells still land.",
                MoveKind.Overdrive when Shields => $"Overdrive. Halves damage to {(SelfOnly ? "you" : "an ally")} until {(SelfOnly ? "your" : "their")} next turn.",
                MoveKind.Overdrive when Boosts => $"Overdrive. {(SelfOnly ? "Your" : "An ally's")} next attack hits half as hard again.",
                MoveKind.Overdrive when Heals => $"Overdrive. Restores a great deal of HP to {(SelfOnly ? "you" : "an ally")}.",
                MoveKind.Overdrive => "Overdrive. Very heavy damage to an enemy. It can't be dodged." + soon,
                MoveKind.Item when Hurts > 0 => $"{Hurts} damage to an enemy." + soon,
                MoveKind.Item when Wakes > 0 => $"Revives an ally with {Wakes}% of their HP." + soon,
                MoveKind.Item => $"Restores {(Hp > 0 ? Hp + " HP" : "")}{(Hp > 0 && Mp > 0 ? " and " : "")}{(Mp > 0 ? Mp + " MP" : "")}." + soon,
                _ when Evades => $"Makes {(SelfOnly ? "you" : "an ally")} much harder to hit until {(SelfOnly ? "your" : "their")} next turn. Spells still land." + soon,
                _ when Shields => $"Halves damage to {(SelfOnly ? "you" : "an ally")} until {(SelfOnly ? "your" : "their")} next turn." + soon,
                _ when Boosts => $"{(SelfOnly ? "Your" : "An ally's")} next attack hits half as hard again." + soon,
                _ when Heals => $"Restores {(Weight switch { 0 => "a little", 2 => "a lot of", _ => "some" })} HP to {(SelfOnly ? "you" : "an ally")}." + soon,
                _ => $"{char.ToUpperInvariant(size[0])}{size[1..]} damage to an enemy.{(Spell ? " It can't be dodged." : "")}" + soon,
            };
        }
    }

    private static MoveKind Under(MoveSetup? set, MoveKind usual) => set?.Group switch { 0 => MoveKind.Skill, 1 => MoveKind.Special, 2 => MoveKind.White, 3 => MoveKind.Black, 4 => MoveKind.Overdrive, _ => usual };

    private static string Named(string own, MoveSetup? set) => set?.Called.Trim() is { Length: > 0 } c ? c : own;

    /// <summary>The number in an ability's Cost ("12", "12 MP"); 0 if it hasn't got one.</summary>
    public static int CostOf(string s) =>
        Regex.Match(s, @"\d{1,4}") is { Success: true } m ? int.Parse(m.Value, CultureInfo.InvariantCulture) : 0;

    /// <summary>One of your job's actions with your own name, menu and looks on it. What it does comes from the action, never from you.</summary>
    public static Move From(JobMove j, MoveSetup set)
    {
        var od = set.Group == 4;       // as an Overdrive it waits for the gauge instead of costing MP
        return new(Named(j.Name, set), od ? MoveKind.Overdrive : j.Kind)
        {
            Cost = od ? 0 : j.Cost, Weight = j.Default.Weight, Heals = j.Default.Heals, Shields = j.Default.Shields, Boosts = j.Default.Boosts, SelfOnly = j.SelfOnly, Area = j.Area,
            FromAfar = j.Default.FromAfar, Shown = Under(set, j.Kind), Hits = set.Hits, Action = set.Action != 0 ? set.Action : j.Id, Effects = set.Effects, Base = j.Id,
        };
    }
}

public sealed class Fighter
{
    public string Name = "";
    public bool Ours;             // your side

    /// <summary>What the battle screen calls them: your side go by first name, with a title if they have one ("Lady Ashe").</summary>
    public string Short
    {
        get
        {
            var w = Name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (!Ours || w.Length < 2) return Name;
            return Titles.Contains(w[0].TrimEnd('.').ToLowerInvariant()) ? w[0] + " " + w[1] : w[0];
        }
    }

    private static readonly HashSet<string> Titles = ["the", "a", "an", "dr", "mr", "mrs", "ms", "miss", "sir", "ser", "dame", "lady", "lord", "king", "queen", "prince", "princess", "captain", "commander", "father", "mother", "brother", "sister", "master", "mistress", "professor", "old", "young", "big", "little"];
    public bool Me;
    public bool Player;           // somebody's playing them, here or elsewhere
    public bool Benched;          // waiting to be switched in
    public int Place;             // where in their side's line, the same on every screen: 0 the middle, then left, right and further out
    public bool Gone;             // fled or dropped out
    public float HpTimes = 1;     // a whole party's enemies can take more
    public ulong ObjectId;
    public uint Win;              // how they celebrate: 0 as their class does, otherwise see WinPoses
    public float[]? Frame;           // your own framing of it, if you set one
    public string Picture = "";    // their profile picture, for the turn order
    public bool Boss;
    public int[] Points = [5, 5, 5, 5, 5, 5];
    public List<Move> Moves = [];
    public Dictionary<string, int> Bag = [];   // how many of each item are left

    public int Hp, Mp;
    public float Overdrive;       // 0 to 1
    public bool Defending;
    public bool Evasive;          // a dash has them on their toes until their next turn
    public uint Dash;             // what they did it with, which is how they get out of the way
    /// <summary>What Evasive adds to their roll: between equals about three swings in five miss outright.</summary>
    public const int Nimble = 12;
    /// <summary>Their turn's come round: what held until then is over.</summary>
    public void Fresh() { Defending = false; Evasive = false; }
    public bool Boosted;          // their next attack hits half as hard again
    public float Clock;           // lower goes sooner
    public int Turns;

    public int MaxHp => (int)MathF.Round((180 + 36 * Points[0]) * HpTimes);
    public int MaxMp => 20 + 6 * Points[2];
    public bool Up => Hp > 0;
    public bool Low => Up && Hp * 4 <= MaxHp;
    /// <summary>One tick of waiting: 13 at agility 1 down to 8.5 at 10, so quick people come up sooner.</summary>
    public float Tick => 13.5f - 0.5f * Points[4];

    public void Ready() { Hp = MaxHp; Mp = MaxMp; Clock = Tick * 3; }
}

public enum Outcome { Hit, Graze, Miss, Critical, Heal, Defend }

/// <summary>One finished move.</summary>
public sealed record Blow(int Number, Fighter By, Fighter To, Move Move, Outcome Outcome, int Amount, int RollA, int RollB, bool Overkill, bool Down, string Post, int Gain = 0)
{
    /// <summary>What it did to the others, when it's for a whole side.</summary>
    public List<Blow> Also { get; init; } = [];
    public IEnumerable<Blow> Every => Also.Prepend(this);
    /// <summary>One of those, rather than the move itself.</summary>
    public bool Part { get; init; }

    public string Result => Outcome switch
    {
        Outcome.Miss => "Miss",
        Outcome.Defend => Move.Evades ? "Evasive" : Move.Boosts ? "Powered up" : Move.Shields ? "Protected" : "Defending",
        Outcome.Heal => Move.Wakes > 0 ? "Revived" : Amount > 0 && Gain > 0 ? $"{Amount} HP, {Gain} MP" : Gain > 0 ? $"{Gain} MP back" : $"Healed {Amount}",
        Outcome.Graze => $"Grazed, {Amount}",
        Outcome.Critical => $"Critical, {Amount}",
        _ => $"Hit, {Amount}",
    };
}

public sealed class Fight(Func<int, int>? roll = null)
{
    /// <summary>Goes up whenever a change here would make the same battle come out differently. Only the same ones can play together.</summary>
    public const int Rules = 4;

    /// <summary>How many players a side has on the field at once, as in FFX. The others wait and are switched in.</summary>
    public const int Front = 3;

    /// <summary>
    /// How much more or less HP an NPC on the other side has: more against several players, and less for each when there are
    /// several of them, so a pack is about as long a fight as one on its own. A boss is a boss whoever it's with.
    /// </summary>
    public static float FoeHp(int players, int foes, bool boss) =>
        (1 + 0.6f * (Math.Clamp(players, 1, Front) - 1)) * (boss || foes <= 1 ? 1 : Math.Max(0.28f, 1.4f / foes));

    private readonly Func<int, int> roll = roll ?? (n => Random.Shared.Next(1, n + 1));   // 1 to n
    public readonly List<Fighter> All = [];
    public readonly List<Blow> Log = [];
    private Fighter? last;
    private int row;              // how many turns running they've had
    public Fighter? Now { get; private set; }
    /// <summary>Everyone has their own copy of this fight, so nothing may depend on which side is yours.</summary>
    public bool Shared;

    /// <summary>Everyone who isn't waiting.</summary>
    public IEnumerable<Fighter> Field => All.Where(f => !f.Benched);
    public IEnumerable<Fighter> Side(bool ours) => Field.Where(f => f.Ours == ours);
    /// <summary>Those waiting who could come in.</summary>
    public IEnumerable<Fighter> Bench(bool ours) => All.Where(f => f.Benched && f.Up && !f.Gone && f.Ours == ours);
    // as in FFX, it's lost when everyone on the field is down, whoever's still waiting
    public bool Over => !Side(true).Any(f => f.Up) || !Side(false).Any(f => f.Up);
    public bool Won => Side(true).Any(f => f.Up) && !Side(false).Any(f => f.Up);

    public void Begin()
    {
        foreach (var f in All) f.Ready();
        if (Shared) foreach (var side in new[] { true, false }) foreach (var f in All.Where(f => f.Ours == side && f.Player).Skip(Front)) f.Benched = true;
        foreach (var side in new[] { true, false }) { var n = 0; foreach (var f in Side(side)) f.Place = n++; }
        Now = Pick(All, last, row);
        if (Now != null) Now.Fresh();
    }

    /// <summary>
    /// Whose turn is next: whoever's waited longest, by their agility and by how long their last move takes to recover from, as in
    /// FFX. A quick one really can get you round again before a slow one is ready, but never more than twice running, so nobody's
    /// left watching.
    /// </summary>
    private Fighter? Pick(IEnumerable<Fighter> all, Fighter? prev, int row)
    {
        var up = all.Where(f => f.Up && !f.Benched).ToList();
        if (row >= 2 && up.Count > 1) up.Remove(prev!);
        return up.OrderBy(f => f.Clock).ThenBy(f => f == prev).ThenByDescending(f => !Shared && f.Ours).ThenBy(All.IndexOf).FirstOrDefault();
    }

    /// <summary>The next few turns, as they'd run if the current one used a move of this rank.</summary>
    public List<Fighter> Coming(int count, int rank = 3) => ComingAt(count, rank).Select(x => x.Who).ToList();

    /// <summary>The same, with how long from now each one is.</summary>
    public List<(Fighter Who, float Wait)> ComingAt(int count, int rank = 3)
    {
        var list = new List<(Fighter Who, float Wait)>();
        var start = Now?.Clock ?? 0;
        var wait = 0f;
        if (Now == null) return list;
        var clocks = All.ToDictionary(f => f, f => f.Clock);
        Fighter? cur = Now, prev = last;
        var again = row;
        try
        {
            while (cur != null && list.Count < count)
            {
                wait = Math.Max(wait, cur.Clock - start);
                list.Add((cur, wait));
                cur.Clock += cur.Tick * (list.Count == 1 ? rank : 3);
                again = cur == prev ? again + 1 : 1;
                prev = cur;
                cur = Pick(All, prev, again);
            }
        }
        finally { foreach (var (f, c) in clocks) f.Clock = c; }
        return list;
    }

    /// <summary>Who it can be used on: the other side, or for anything kind, your own with yourself first.</summary>
    public IEnumerable<Fighter> Targets(Fighter by, Move m) =>
        m.Kind == MoveKind.Switch ? Bench(by.Ours) : m.Kind == MoveKind.Defend || m.SelfOnly && m.Friendly ? [by] : m.Wakes > 0 ? Field.Where(f => !f.Gone && !f.Up && f.Ours == by.Ours) : Field.Where(f => f.Up && f.Ours == (m.Friendly ? by.Ours : !by.Ours)).OrderByDescending(f => f == by);

    public bool Can(Fighter f, Move m) => m.Kind == MoveKind.Switch ? Bench(f.Ours).Any() : m.Kind == MoveKind.Item ? f.Bag.GetValueOrDefault(m.Name) > 0 && Targets(f, m).Any() : m.Kind == MoveKind.Overdrive ? f.Overdrive >= 1 : f.Mp >= m.Cost;

    /// <summary>
    /// Rolls the move and pays for it; nothing lands until <see cref="Land"/>, so the numbers change as the blow connects.
    /// d20 + reflex each, with 6 on the attacker's side: between equals that hits about 77 in 100, and just short is a graze.
    /// Spells and overdrives aren't dodged.
    /// </summary>
    public Blow Roll(Move m, Fighter to, string post = "")
    {
        var by = Now ?? throw new InvalidOperationException("nobody's turn");
        by.Mp = Math.Max(0, by.Mp - m.Cost);        // once, however many it's for
        if (m.Kind == MoveKind.Overdrive) by.Overdrive = 0;
        var others = m.Area ? Targets(by, m).Where(f => f != to).ToList() : [];
        var first = One(by, m, to, post);
        return others.Count == 0 ? first : first with { Also = others.Select(f => One(by, m, f, "") with { Part = true }).ToList() };
    }

    private Blow One(Fighter by, Move m, Fighter to, string post)
    {
        var n = Log.Count + 1;
        if (m.Kind == MoveKind.Item)
        {
            by.Bag[m.Name] = Math.Max(0, by.Bag.GetValueOrDefault(m.Name) - 1);
            if (m.Hurts > 0) return new Blow(n, by, to, m, Outcome.Hit, m.Hurts, 0, 0, m.Hurts - to.Hp >= to.MaxHp / 4, m.Hurts >= to.Hp, post);
            var back = m.Wakes > 0 ? Math.Max(1, to.MaxHp * m.Wakes / 100) : Math.Min(m.Hp, to.MaxHp - to.Hp);
            return new Blow(n, by, to, m, Outcome.Heal, back, 0, 0, false, false, post, Math.Min(m.Mp, to.MaxMp - to.Mp));
        }
        if (m.Shields || m.Boosts) return new Blow(n, by, to, m, Outcome.Defend, 0, 0, 0, false, false, post);
        if (m.Kind == MoveKind.Defend) return new Blow(n, by, by, m, Outcome.Defend, 0, 0, 0, false, false, post);

        var might = by.Points[m.Spell || m.Heals ? 2 : 1];
        double power = m.Power * (1 + 0.1 * (might - 5)) * (0.9 + roll(21) * 0.01 - 0.01);
        if (m.Heals) return new Blow(n, by, to, m, Outcome.Heal, Math.Min(to.MaxHp - to.Hp, (int)Math.Round(power)), 0, 0, false, false, post);

        int a = roll(20), b = roll(20);
        var sure = m.Spell || m.Kind == MoveKind.Overdrive;
        var margin = a + by.Points[5] + 6 - (b + to.Points[5] + (to.Evasive ? Fighter.Nimble : 0));
        var how = a == 20 ? Outcome.Critical : sure || margin >= 0 ? Outcome.Hit : margin >= -3 ? Outcome.Graze : Outcome.Miss;
        if (how == Outcome.Miss) return new Blow(n, by, to, m, how, 0, a, b, false, false, post);
        power *= 1 - 0.05 * (to.Points[3] - 5);
        if (by.Boosted) power *= 1.5;
        if (how == Outcome.Critical) power *= 2;
        if (how == Outcome.Graze) power *= 0.5;
        if (to.Defending) power *= 0.5;
        var dmg = Math.Max(1, (int)Math.Round(power));
        // Overkill: the last blow takes at least a quarter of their full HP more than they had left
        return new Blow(n, by, to, m, how, dmg, a, b, dmg - to.Hp >= to.MaxHp / 4, dmg >= to.Hp, post);
    }

    /// <summary>A move somebody else rolled: paid for here, and landed as they rolled it.</summary>
    public Blow Receive(DuelMove d, Fighter to, Func<int, Fighter?>? who = null)
    {
        var by = Now ?? throw new InvalidOperationException("nobody's turn");
        var m = d.Move;
        by.Mp = Math.Max(0, by.Mp - m.Cost);
        if (m.Kind == MoveKind.Overdrive) by.Overdrive = 0;
        return new Blow(Log.Count + 1, by, to, m, (Outcome)Math.Clamp(d.O, 0, (int)Outcome.Defend), Math.Max(0, d.D), d.Ra, d.Rb, d.Ok != 0, d.Dn != 0, "", Math.Max(0, d.G))
        {
            Also = d.Al.Select(x => (x, To: who?.Invoke(x.T))).Where(x => x.To != null && x.To != to).Select(x => new Blow(Log.Count + 1, by, x.To!, m, (Outcome)Math.Clamp(x.x.O, 0, (int)Outcome.Defend), Math.Max(0, x.x.D), x.x.Ra, x.x.Rb, x.x.Ok != 0, x.x.Dn != 0, "") { Part = true }).ToList(),
        };
    }

    /// <summary>Somebody's gone. If it was their turn it's the next one's. True if that ends it.</summary>
    public bool Leave(Fighter f)
    {
        f.Hp = 0; f.Overdrive = 0; f.Gone = true;
        if (Over) { Now = null; return true; }
        if (Now == f) { Now = Pick(All, last, row); if (Now != null) Now.Fresh(); }
        return false;
    }

    /// <summary>
    /// FFX's Switch: the one whose turn it is steps back, and somebody who's waiting takes the turn instead, there and then. It
    /// costs nothing. Whoever's down gets no turn, so they can't be switched out, and nobody fills the place of someone who's left.
    /// </summary>
    public bool Switch(Fighter who)
    {
        if (Now is not { } f || !who.Benched || !who.Up || who.Gone || who.Ours != f.Ours) return false;
        who.Benched = false;
        who.Fresh();
        who.Clock = f.Clock;
        who.Place = f.Place;
        f.Benched = true;
        Now = who;
        return true;
    }

    /// <summary>The blow connects.</summary>
    public void Land(Blow b)
    {
        if (!b.Part) Log.Add(b);
        if (b.Outcome is (Outcome.Hit or Outcome.Graze or Outcome.Miss or Outcome.Critical) && b.Move.Kind != MoveKind.Item) b.By.Boosted = false;
        switch (b.Outcome)
        {
            case Outcome.Defend: if (b.Move.Evades) (b.To.Evasive, b.To.Dash) = (true, b.Move.Action); else if (b.Move.Boosts) b.To.Boosted = true; else b.To.Defending = true; break;
            case Outcome.Heal:
                // back on their feet, and ready about when someone who'd just attacked would be
                if (!b.To.Up) b.To.Clock = Math.Max(b.To.Clock, b.By.Clock + b.To.Tick * 3);
                b.To.Hp = Math.Min(b.To.MaxHp, b.To.Hp + b.Amount); b.To.Mp = Math.Min(b.To.MaxMp, b.To.Mp + b.Gain); break;
            case Outcome.Miss: break;
            default:
                b.To.Hp = Math.Max(0, b.To.Hp - b.Amount);
                b.To.Overdrive = b.To.Up ? Math.Min(1, b.To.Overdrive + 0.9f * b.Amount / b.To.MaxHp) : 0;
                if (b.Move.Kind != MoveKind.Overdrive && !b.Part) b.By.Overdrive = Math.Min(1, b.By.Overdrive + 0.05f);
                break;
        }
    }

    /// <summary>The whole of it at once.</summary>
    public void LandAll(Blow b) { foreach (var x in b.Every.ToList()) Land(x); }

    /// <summary>The turn is over; who's next.</summary>
    public void Next(Move used)
    {
        if (Now is { } f)
        {
            f.Turns++;
            f.Clock += f.Tick * used.Rank;
            row = f == last ? row + 1 : 1;
            last = f;
        }
        Now = Over ? null : Pick(All, last, row);
        if (Now != null) Now.Fresh();   // Defend holds until your next turn
    }

    /// <summary>What happened to or around someone since they last went, and how their own last move went.</summary>
    public (Blow? Mine, List<Blow> Since) SinceTurn(Fighter f)
    {
        var i = Log.FindLastIndex(b => b.By == f);
        return (i < 0 ? null : Log[i], Log.Skip(i + 1).ToList());
    }

    /// <summary>A plain pick for a side that runs itself: attacks and its own moves about evenly, and a heal when it's hurt.</summary>
    public (Move Move, Fighter To) Choose()
    {
        var f = Now!;
        var moves = f.Moves.Where(m => Can(f, m)).ToList();
        if (f.Overdrive >= 1 && moves.FirstOrDefault(m => m.Kind == MoveKind.Overdrive) is { } od) return (od, Someone(od));
        var hurt = Side(f.Ours).Where(x => x.Up && x.Hp * 3 < x.MaxHp).OrderBy(x => x.Hp).FirstOrDefault();
        if (hurt != null && roll(2) == 1 && moves.FirstOrDefault(m => m.Heals && m.Kind != MoveKind.Item) is { } h) return (h, hurt);
        var hits = moves.Where(m => !m.Friendly && m.Kind is not (MoveKind.Item or MoveKind.Defend or MoveKind.Overdrive)).ToList();
        // its plain attack about half the time, however many moves it has
        if (hits.Count > 2 && roll(2) == 1) hits.RemoveAll(m => m.Kind != MoveKind.Attack);
        var pick = hits.Count == 0 ? Move.Attack : hits[roll(hits.Count) - 1];
        return (pick, Someone(pick));
        Fighter Someone(Move m) { var t = Targets(f, m).ToList(); return t[roll(t.Count) - 1]; }
    }

    // ---------- posts ----------

    /// <summary>True if a post says there's more coming: "(1/2)", a trailing "+", ">", "->" or "(cont)".</summary>
    public static bool MoreComing(string text)
    {
        var t = text.TrimEnd();
        if (Regex.Match(t, @"[\(\[]\s*(\d{1,2})\s*/\s*(\d{1,2})\s*[\)\]]") is { Success: true } m)
            return int.Parse(m.Groups[1].Value) < int.Parse(m.Groups[2].Value);
        return Regex.IsMatch(t, @"(\+|>|»|\((c|cont\.?|continued|more)\))$", RegexOptions.IgnoreCase);
    }
}

/// <summary>When an animation's blows land, in seconds from its start, how strong each swing was, and when it's over.</summary>
public sealed class StrikeTiming
{
    public float[] At { get; set; } = [];
    public float[] Power { get; set; } = [];
    public float End { get; set; } = 1;
    public float Back { get; set; }           // a flourish back into stance that isn't a blow, if there was one

    /// <summary>The blows to show: all of them, or a set number (the first ones, or spread out if there aren't enough).</summary>
    public float[] Take(int hits)
    {
        if (hits <= 0 || hits == At.Length) return At.Length > 0 ? At : [0.32f];
        if (hits < At.Length)
            return At[..hits];
        float first = At.Length > 0 ? At[0] : 0.3f, last = Math.Max(At.Length > 1 ? At[^1] : 0, first + 0.16f * (hits - 1));
        return Enumerable.Range(0, hits).Select(i => first + (last - first) * i / (hits - 1)).ToArray();
    }
}

/// <summary>
/// Works out how many times an animation strikes by watching the hands. A blow is a burst of speed that then drops off as it
/// lands. It sees the animation as it's really drawn, so replaced ones are read as they are.
/// </summary>
public sealed class StrikeFinder
{
    private readonly List<(float T, float V)> speeds = [];
    private readonly List<float> away = [];      // how far the hands are from where they rest, for each of those
    private float longest;
    private System.Numerics.Vector3 right, left;

    /// <summary>Where the hands were in their ordinary stance, before any of it. Coming back to that isn't a blow.</summary>
    public (System.Numerics.Vector3 R, System.Numerics.Vector3 L)? Rest;
    private float last = -1, smooth;
    private float peak, valley = float.MaxValue, struck = -1;
    private const float Blend = 0.09f;     // the jump from standing into the first pose isn't a swing
    private const float Apart = 0.13f;     // no two blows closer than this

    public int Samples => speeds.Count;

    /// <summary>Another look at the hands. True when a blow has just landed.</summary>
    public bool Add(float t, System.Numerics.Vector3 r, System.Numerics.Vector3 l)
    {
        if (last < 0) { (last, right, left) = (t, r, l); return false; }
        var dt = t - last;
        if (dt < 0.004f) return false;
        if (dt > 0.12f) { (last, right, left) = (t, r, l); return false; }      // the game hitched: no telling what happened between
        var v = Math.Max(System.Numerics.Vector3.Distance(r, right), System.Numerics.Vector3.Distance(l, left)) / dt;
        (last, right, left) = (t, r, l);
        if (t < Blend) return false;
        smooth = speeds.Count == 0 ? v : smooth * 0.4f + v * 0.6f;
        speeds.Add((t, smooth));
        away.Add(Rest is { } rest ? Math.Max(System.Numerics.Vector3.Distance(r, rest.R), System.Numerics.Vector3.Distance(l, rest.L)) : float.NaN);

        if (smooth > peak) peak = smooth;
        if (smooth < valley) valley = smooth;
        if (peak >= 3.2f && smooth < peak * 0.6f && peak > valley * 1.25f && t - struck >= Apart)
        {
            var gap = struck < 0 ? 0 : t - struck;
            peak = smooth;
            valley = float.MaxValue;
            if (Late(gap, longest)) return false;
            // home again after being out: it's going back to stance
            if (gap >= 0.25f && away[^1] < 0.3f && away.Where((_, i) => speeds[i].T > struck).Max() > 0.3f) return false;
            longest = Math.Max(longest, gap);
            struck = t;
            return true;
        }
        if (smooth < peak * 0.6f) peak = smooth;     // it slowed without being fast enough to count
        return false;
    }

    /// <summary>The bursts of speed that stand out, up to a point.</summary>
    private List<(float T, float V)> Peaks(float until)
    {
        var most = speeds.Where(s => s.T < until).Select(s => s.V).DefaultIfEmpty(0).Max();
        var floor = Math.Max(2.4f, most * 0.42f);
        var peaks = new List<(float T, float V)>();
        for (var i = 0; i < speeds.Count && speeds[i].T < until; i++)
        {
            var (t, v) = speeds[i];
            if (v < floor || i > 0 && speeds[i - 1].V > v || i + 1 < speeds.Count && speeds[i + 1].V >= v) continue;
            if (peaks.Count > 0)
            {
                // the same swing unless it slowed down in between
                var dip = speeds.Where(s => s.T >= peaks[^1].T && s.T <= t).Min(s => s.V);
                if (t - peaks[^1].T < Apart || dip > 0.72f * Math.Min(v, peaks[^1].V)) { if (v > peaks[^1].V) peaks[^1] = (t, v); continue; }
            }
            peaks.Add((t, v));
        }
        return peaks;
    }

    /// <summary>A long pause after the others, then one more: that's the weapon being brought back, not a blow.</summary>
    private static bool Late(float gap, float before) => before > 0 ? gap >= 0.45f && gap > before * 1.55f : gap >= 0.6f;

    /// <summary>With the whole animation seen, the swings that stand out in it.</summary>
    public StrikeTiming Result()
    {
        var res = new StrikeTiming();
        if (speeds.Count < 8) return res;
        var most = speeds.Max(s => s.V);
        var peaks = Peaks(float.MaxValue);
        if (peaks.Count > 10) peaks = peaks.OrderByDescending(p => p.V).Take(10).OrderBy(p => p.T).ToList();
        var over = peaks.Count > 0 ? peaks[^1].T + 0.35f : 1;
        if (peaks.Count > 1)
        {
            float t = peaks[^1].T, gap = t - peaks[^2].T, before = 0;
            for (var i = 1; i < peaks.Count - 1; i++) before = Math.Max(before, peaks[i].T - peaks[i - 1].T);
            // out before it, home after it, and still home: a move back into stance, however quick
            var from = away.Where((_, i) => speeds[i].T >= peaks[^2].T + 0.05f && speeds[i].T <= t - 0.05f).DefaultIfEmpty(0).Max();
            var after = away.Where((_, i) => speeds[i].T >= t + 0.14f && speeds[i].T <= t + 0.45f).DefaultIfEmpty(float.NaN).Max();
            if (Late(gap, before) || gap >= 0.25f && from > 0.3f && after < 0.3f && after < from * 0.6f)
            {
                res.Back = t;
                peaks = Peaks(t - 0.1f);       // without it, quieter blows it drowned out count again
            }
        }
        res.At = peaks.Select(p => p.T + 0.03f).ToArray();
        res.Power = peaks.Select(p => p.V).ToArray();
        var busy = speeds.Where(s => s.V > most * 0.12f).Select(s => s.T).DefaultIfEmpty(1).Max();
        res.End = Math.Clamp(Math.Min(busy, over), 0.7f, 3.2f);
        return res;
    }

    /// <summary>Shares a blow's damage across its strikes, a little unevenly, adding up exactly.</summary>
    public static int[] Split(int total, int hits)
    {
        if (hits <= 1 || total < hits) return [.. Enumerable.Repeat(0, Math.Max(0, hits - 1)), total];
        var parts = new int[hits];
        var left = total;
        for (var i = 0; i < hits - 1; i++) { parts[i] = Math.Clamp((int)Math.Round(total / (double)hits * (0.88 + (i * 37 % 5) * 0.06)), 1, left - (hits - 1 - i)); left -= parts[i]; }
        parts[^1] = left;
        return parts;
    }
}
