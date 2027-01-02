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

    public void Tidy()
    {
        Moves ??= [];
        Jobs ??= [];
    }
}

public sealed class CombatConfig
{
    public bool On { get; set; } = true;
    public bool Offered { get; set; }             // they've been switched on for everyone once; off after that is their own choice
    public bool WaitForPost { get; set; } = true;
    public int PostWild { get; set; }             // posts in your random battles: 0 none, 1 welcome, 2 required
    public int PostVs { get; set; } = 1;          // and how you like battles with other players
    public static readonly string[] Posting = ["No posts", "Posts welcome", "Posts required"];
    public bool Camera { get; set; } = true;
    public bool Glass { get; set; } = true;
    public bool ClearScreen { get; set; } = true;  // hotbars, map and the rest step aside
    public bool Music { get; set; } = true;
    public bool WithParty { get; set; } = true;   // against NPCs, your party's asked along
    public bool TheirsAuto { get; set; } = true;  // the other side picks its own moves
    public bool FullOverdrive { get; set; }       // for testing: you start with it full, except against other players
    public bool Random { get; set; }              // battles find you as you travel
    public int RandomOften { get; set; } = 1;     // Wander.Often
    public bool JoinRandom { get; set; } = true;  // your party leader's random battles are yours too
    public bool HideFoes { get; set; }            // enemies out in the world aren't drawn, on this screen only
    public bool HideName { get; set; }            // for recording: your names are drawn as something else, on your screen only
    public string HideNameAs { get; set; } = "Hero";
    public bool HideEveryone { get; set; }        // the same for every other player, with their worlds and Free Companies
    public Dictionary<string, float> Lunges { get; set; } = [];   // how far each of your animations carries you forward by itself
    public Dictionary<string, StrikeTiming> Swings { get; set; } = [];   // what's been learned about your own animations
    public List<int> BattleSongs { get; set; } = [];
    public int VictorySong { get; set; }          // yours. In a party it's one of everybody's, at random, and the same for all of you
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
    public Dictionary<string, Vital> Vitals { get; set; } = [];     // how each of your characters is between battles
}

public enum MoveKind { Attack, Skill, Special, White, Black, Item, Defend, Overdrive, Switch, Summon }     // Summon is only a menu to keep things under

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
    /// <summary>What the action behind it does, whatever it's been named or made to look like. Items and plain attacks have nothing.</summary>
    public Fx? Fx => Kind is MoveKind.Item or MoveKind.Attack or MoveKind.Defend or MoveKind.Switch ? null : Arts.For(Base) ?? (Friendly ? null : Arts.Named(Base));
    /// <summary>It only leaves something on an enemy, without hurting them.</summary>
    public bool Afflicts => Fx is { Kind: 'e' };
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
    /// <summary>An enemy's that's magic whatever it's called, even when it's their biggest.</summary>
    public bool Casts { get; init; }
    /// <summary>What Silence stops: anything that's a spell, and anything kept under White Magic, Black Magic or Summon. As in FFX, an Overdrive isn't.</summary>
    public bool Voiced => Casts || Kind != MoveKind.Overdrive && (Spell || Shown is MoveKind.White or MoveKind.Black or MoveKind.Summon);
    /// <summary>What a medicine gives, in a word or two.</summary>
    public string Gives => Cures is [var c] ? $"Cures {c}" : Hp >= BattleItems.All ? Mp > 0 ? "All HP and MP" : "All HP" : string.Join(", ", new[] { Hp > 0 ? $"{Hp} HP" : "", Mp > 0 ? $"{Mp} MP" : "", Wakes > 0 ? "Revives" : "" }.Where(x => x != ""));
    /// <summary>Which of the lasting ailments it takes away: Esuna all of them, each medicine its own.</summary>
    public Ail[] Cures => Kind == MoveKind.Item ? Base switch { BattleItems.CuresPoison => [Ail.Poison], BattleItems.CuresDarkness => [Ail.Darkness], BattleItems.CuresSilence => [Ail.Silence], _ => [] } : Fx?.Has("esu") == true ? Vitals.Lasting : [];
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
            if (Fx is { } fx)
            {
                var who = Area ? Friendly ? "all allies" : "all enemies" : Friendly ? SelfOnly ? "you" : "an ally" : "an enemy";
                var also = Arts.Say(fx);
                var od = Kind == MoveKind.Overdrive ? "Overdrive. " : "";
                var does = Evades ? "Reflex: much harder to hit until your next turn. Spells still land."
                    : Wakes > 0 ? $"Revives an ally with {Wakes}% of their HP."
                    : Heals ? $"Restores {(Kind == MoveKind.Overdrive ? "a great deal of" : Weight switch { 0 => "a little", 2 => "a lot of", _ => "some" })} HP to {who}." + (also != "" ? $" {Up(also)}." : "")
                    : Friendly || Afflicts ? $"{Up(also)}{(SelfOnly || fx.Has("grd") || fx.Has("avl") ? "" : ", on " + who)}."
                    : $"{(Kind == MoveKind.Overdrive ? "Very heavy" : Up(size))} damage to {who}." + (also != "" ? $" {Up(also)}." : "") + (Spell || Kind == MoveKind.Overdrive ? " It can't be dodged." : "");
                return od + does + soon + Gems.Says(Base);
                static string Up(string s) => s == "" ? s : char.ToUpperInvariant(s[0]) + s[1..];
            }
            if (Area && Kind != MoveKind.Item)
            {
                var all = Evades ? "All allies dodge far better until their next turns." : Shields ? "Protect and Shell on all allies." : Boosts ? "Cheer on all allies."
                    : Heals ? $"Restores {(Kind == MoveKind.Overdrive ? "a lot of" : Weight == 2 ? "some" : "a little")} HP to all allies."
                    : Kind == MoveKind.Overdrive ? "Heavy damage to all enemies. It can't be dodged." : $"{(Weight switch { 0 => "Slight", 2 => "Medium", _ => "Light" })} damage to all enemies.{(Spell ? " It can't be dodged." : "")}";
                return (Kind == MoveKind.Overdrive ? "Overdrive. " : "") + all + soon;
            }
            return Kind switch
            {
                MoveKind.Attack => "Medium damage to an enemy.",
                MoveKind.Switch => "Swap places with someone who's waiting. They take your turn.",
                MoveKind.Defend => "Halves physical damage to you until your next turn." + soon,
                MoveKind.Overdrive when Evades => $"Overdrive. Makes {(SelfOnly ? "you" : "an ally")} much harder to hit until {(SelfOnly ? "your" : "their")} next turn. Spells still land.",
                MoveKind.Overdrive when Shields => $"Overdrive. Protect and Shell on {(SelfOnly ? "you" : "an ally")}.",
                MoveKind.Overdrive when Boosts => $"Overdrive. Cheer on {(SelfOnly ? "you" : "an ally")}.",
                MoveKind.Overdrive when Heals => $"Overdrive. Restores a great deal of HP to {(SelfOnly ? "you" : "an ally")}.",
                MoveKind.Overdrive => "Overdrive. Very heavy damage to an enemy. It can't be dodged." + soon,
                MoveKind.Item when Hurts > 0 => $"{Hurts} damage to an enemy." + soon,
                MoveKind.Item when Cures is [var c] => $"Cures {c}." + soon,
                MoveKind.Item when Hp >= BattleItems.All => $"Fully restores {(Mp > 0 ? "HP and MP" : "HP")}{(Area ? " to all allies" : "")}." + soon,
                MoveKind.Item when Area => $"Restores {Hp} HP to all allies." + soon,
                MoveKind.Item when Wakes > 0 => $"Revives an ally with {Wakes}% of their HP." + soon,
                MoveKind.Item => $"Restores {(Hp > 0 ? Hp + " HP" : "")}{(Hp > 0 && Mp > 0 ? " and " : "")}{(Mp > 0 ? Mp + " MP" : "")}." + soon,
                _ when Evades => $"Makes {(SelfOnly ? "you" : "an ally")} much harder to hit until {(SelfOnly ? "your" : "their")} next turn. Spells still land." + soon,
                _ when Shields => $"Protect and Shell on {(SelfOnly ? "you" : "an ally")}." + soon,
                _ when Boosts => $"Cheer on {(SelfOnly ? "you" : "an ally")}." + soon,
                _ when Heals => $"Restores {(Weight switch { 0 => "a little", 2 => "a lot of", _ => "some" })} HP to {(SelfOnly ? "you" : "an ally")}." + soon,
                _ => $"{char.ToUpperInvariant(size[0])}{size[1..]} damage to an enemy.{(Spell ? " It can't be dodged." : "")}" + soon,
            };
        }
    }

    private static MoveKind Under(MoveSetup? set, MoveKind usual) => set?.Group switch { 0 => MoveKind.Skill, 1 => MoveKind.Special, 2 => MoveKind.White, 3 => MoveKind.Black, 4 => MoveKind.Overdrive, 5 => MoveKind.Summon, _ => usual };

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
            Wakes = Arts.For(j.Id) is { Kind: 'r' } ? 25 : 0, FromAfar = j.Default.FromAfar, Shown = Under(set, Guests.Summons(j.Id) ? MoveKind.Summon : j.Kind), Hits = set.Hits, Action = set.Action != 0 ? set.Action : j.Id, Effects = set.Effects, Base = j.Id,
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
    public bool Stands;           // one of a quest's own, and the player it was made from is playing it
    public string Role = "";      // whose part it is, if it's a player's
    public bool Benched;          // waiting to be switched in
    public int Place;             // where in their side's line, the same on every screen: 0 the middle, then left, right and further out
    public bool Gone;             // fled or dropped out
    public int Due;               // on their way in: how many turns will have been taken when they are
    public float HpTimes = 1;     // a whole party's enemies can take more
    public float HitTimes = 1;    // and hit harder, where one person's go easier when there are several of them
    public ulong ObjectId;
    public int Song;                  // the victory theme they picked, 0 if they haven't
    public uint Win;              // how they celebrate: 0 as their class does, otherwise see WinPoses
    public float[]? Frame;           // your own framing of it, if you set one
    public string Picture = "";    // their profile picture, for the turn order
    public bool Boss;
    public int Kind;              // what sort of creature, which says what doesn't work on it (Kin). Only NPCs have one
    /// <summary>An NPC's: vitality, strength, magic, defense, agility, reflex. Everyone else's come from their class.</summary>
    public int[] Points = [5, 5, 5, 5, 5, 5];
    /// <summary>What a moderator has added: HP, MP, then the eight in Nums' order. After those, the points they've moved around themselves.</summary>
    public int[] Plus = [];
    private int More(int i) => i < Plus.Length ? Plus[i] : 0;
    public Nums Stats => Job != 0 ? Arts.Of(Job, Plus) : new(Points[1], Points[3], Points[2], Points[3], Points[4], 5, Points[5], Points[5]);
    public List<Move> Moves = [];
    public Dictionary<string, int> Bag = [];   // how many of each item are left
    public Dictionary<string, int> Packed = [];   // and how many there were

    public int Hp, Mp;
    public float Overdrive;       // 0 to 1
    public bool Defending;
    public bool Evasive;          // a dash has them on their toes until their next turn
    public uint Dash;             // what they did it with, which is how they get out of the way
    /// <summary>What Evasive adds to their roll: between equals about three swings in five miss outright.</summary>
    public const int Nimble = 12;
    /// <summary>Their turn's come round: what held until then is over.</summary>
    public void Fresh()
    {
        Defending = Evasive = Covers = false;
        Covering = null;
        Loud = 0;
        On.Remove(Ail.Unhurt);
        On.Remove(Ail.Holdfast);
    }

    public uint Job;              // their class, which decides how quick and how heavy they are
    /// <summary>What's on them, and for how many more of their own turns.</summary>
    public readonly SortedDictionary<Ail, int> On = [];
    public bool Has(Ail s) => On.ContainsKey(s);
    public Fighter? Provoker;     // who they can't help going for
    public Fighter? Covering;     // who they're taking physical hits for
    public bool Covers;           // that, for everyone on their side
    public int Loud;              // how much they've drawn attention since their last turn: 1 healed, 2 made a point of it
    public bool Spent;            // it cost them everything they had
    public uint Pet;              // what called whoever's at their side: Carbuncle or a faerie
    public int Gems;              // the gems that are ready, a bit each
    public int Tuned, Stacks;     // the one that came last, and how many more Ruins it changes
    private readonly Dictionary<Ail, int> worn = [];

    private static bool Tires(Ail s) => s is Ail.Sleep or Ail.Threaten or Ail.Silence or Ail.Slow;

    /// <summary>What it can't be given at all, going by FFX's families and its bosses. People have nothing of the kind.</summary>
    public bool Proof(string code) => Job == 0 && !Player && Kin.Left(Kind, Boss, code) == 0;

    /// <summary>The chance of something taking, less each time it has: 90, 45, 23...</summary>
    public int Odds(Part p)
    {
        var chance = Job != 0 || Player ? p.Chance : p.Chance * Kin.Left(Kind, Boss, p.Code) / 100;
        return Arts.Of(p.Code) is { } s && Tires(s) ? chance >> worn.GetValueOrDefault(s) : chance;
    }

    public void Put(Ail s, int turns)
    {
        // stopped, nothing makes them quicker or slower; and being stopped or provoked takes over from what they were caught up in
        if (Has(Ail.Threaten) && s is Ail.Haste or Ail.Slow) return;
        if (s == Ail.Threaten) { foreach (var x in (Ail[])[Ail.Berserk, Ail.Provoke, Ail.Haste, Ail.Slow]) On.Remove(x); Provoker = null; }
        if (s == Ail.Provoke) On.Remove(Ail.Berserk);
        if (s == Ail.Haste) On.Remove(Ail.Slow);
        if (s == Ail.Slow) On.Remove(Ail.Haste);
        if (Tires(s)) worn[s] = Math.Min(5, worn.GetValueOrDefault(s) + 1);
        turns = Arts.Lasts(s, turns);
        // the same again never cuts it short, and a count that's running down isn't put back up
        On[s] = On.TryGetValue(s, out var had) ? s == Ail.Doom ? Math.Min(had, turns) : Math.Max(had, turns) : turns;
    }

    /// <summary>Down: nothing stays on them but a stance.</summary>
    public void Fall()
    {
        On.Clear();
        Provoker = Covering = null;
        Covers = Defending = Evasive = Spent = false;
        Loud = Gems = Tuned = Stacks = 0;
        Pet = 0;
    }

    /// <summary>Asleep or stopped: their turn goes by.</summary>
    public bool Helpless => Has(Ail.Sleep) || Has(Ail.Threaten);
    public float Clock;           // lower goes sooner
    public int Turns;

    public int MaxHp => Math.Max(1, (int)MathF.Round((180 + 36 * (Job != 0 ? 5 : Points[0])) * HpTimes * Arts.Build(Job).Hp * (Job != 0 ? Arts.Body(Stats.Strength) : 1)) + More(0));
    public int MaxMp => Math.Max(1, 20 + 6 * Stats.Magic + More(1));
    public bool Up => Hp > 0;
    public bool Low => Up && Hp * 4 <= MaxHp;
    /// <summary>One tick of waiting: 13 at agility 1 down to 8.5 at 10, so quick people come up sooner.</summary>
    public float Tick => Arts.Pace(Stats.Agility) * Arts.Build(Job).Wait * (Has(Ail.Haste) ? 0.5f : Has(Ail.Slow) ? 2 : 1);

    /// <summary>How they come into it, as Vitals sends it; none at all is fresh.</summary>
    public int[]? From;
    public int Left;              // the HP they had when they left

    public void Ready()
    {
        Hp = MaxHp; Mp = MaxMp; Clock = Tick * 3;
        Gems = Tuned = Stacks = 0;
        Pet = 0;
        Carry();
    }

    /// <summary>Takes on how they were left, without touching whose turn it is.</summary>
    public void Carry()
    {
        if (From is not { Length: 7 } was) return;
        Hp = Math.Max(1, Vitals.Of(was[0], MaxHp));
        Mp = Vitals.Of(was[1], MaxMp);
        Overdrive = Math.Clamp(was[2], 0, 1000) / 1000f;
        for (var i = 0; i < Vitals.Lasting.Length; i++) { On.Remove(Vitals.Lasting[i]); if (was[3 + i] > 0) On[Vitals.Lasting[i]] = Vitals.Lasting[i] == Ail.Poison ? Arts.Always : was[3 + i]; }
    }
}

public enum Outcome { Hit, Graze, Miss, Critical, Heal, Defend }

/// <summary>Something that happened between turns: poison, a wound closing, a turn slept through.</summary>
public sealed record Tick(Fighter Who, Ail What, int Amount, bool Down);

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
        Outcome.Defend => Move.Kind == MoveKind.Defend ? "Defending" : Move.Evades ? "Reflex" : Move.Fx is { } fx ? fx.Has("grd") || fx.Has("sen") ? "Guarding" : Arts.Say(fx) is { Length: > 0 } s ? char.ToUpperInvariant(s[0]) + s[1..] : "Done" : Move.Boosts ? "Cheer" : "Protect, Shell",
        Outcome.Heal => Move.Wakes > 0 ? "Revived" : Move is { Kind: MoveKind.Item, Cures: [var c] } ? $"{c} cured" : Amount > 0 && Gain > 0 ? $"{Amount} HP, {Gain} MP" : Gain > 0 ? $"{Gain} MP back" : $"Healed {Amount}",
        Outcome.Graze => $"Grazed, {Amount}",
        Outcome.Critical => $"Critical, {Amount}",
        _ => $"Hit, {Amount}",
    };
}

public sealed class Fight(Func<int, int>? roll = null)
{
    /// <summary>Goes up whenever a change here would make the same battle come out differently. Only the same ones can play together.</summary>
    public const int Rules = 17;

    /// <summary>How many players a side has on the field at once, as in FFX. The others wait and are switched in.</summary>
    public const int Front = 3;

    /// <summary>
    /// How much more or less HP an NPC on the other side has: more against several players, and less for each when there are
    /// several of them, so a pack is about as long a fight as one on its own. A boss is a boss whoever it's with.
    /// </summary>
    public static float FoeHp(int players, int foes, bool boss) =>
        (1 + 0.6f * (Math.Clamp(players, 1, Front) - 1)) * (boss || foes <= 1 ? 1 : Math.Max(0.28f, 1.4f / foes))
        * (players < 2 ? 1 : boss ? 1.7f : 1.35f);      // a party that heals, guards and breaks between them gets far more out of each turn

    // how hard each of them hits: one player against three can't take what a party of four can. Worked out by playing thousands of
    // each, so an even match leaves you standing with a bit over half your HP. Down: 1, 2, 3, 4, 6 and 8 players. Across: 1 to 6 of them
    private static readonly float[][] LightHit = [[1, .74f, .57f, .48f, .42f, .35f], [1.5f, 1.2f, .97f, .83f, .72f, .58f], [2, 1.8f, 1.35f, 1.15f, 1, .82f], [2.4f, 2.3f, 1.9f, 1.65f, 1.4f, 1.15f], [2.8f, 2.8f, 2.6f, 2.2f, 2, 1.55f], [3, 3, 3, 2.8f, 2.5f, 1.9f]];
    private static readonly float[][] FullHit = [[.7f, .43f, .35f, .29f, .25f, .21f], [1.15f, .72f, .56f, .47f, .4f, .34f], [1.7f, 1.1f, .83f, .67f, .58f, .5f], [2.2f, 1.5f, 1.2f, .96f, .83f, .72f], [2.6f, 2, 1.5f, 1.25f, 1, .87f], [3, 2.5f, 2.1f, 1.8f, 1.55f, 1.3f]];
    /// <summary>For a quest's enemies and the ones met on the way. A boss is as it's always been.</summary>
    public static float FoeHit(int players, int foes, bool boss, bool light)
    {
        if (boss) return 1;
        var t = light ? LightHit : FullHit;
        var f = Math.Clamp(foes, 1, 6) - 1;
        var p = Math.Clamp(players, 1, 8);
        return p <= 4 ? t[p - 1][f] : p == 5 ? (t[3][f] + t[4][f]) / 2 : p == 6 ? t[4][f] : p == 7 ? (t[4][f] + t[5][f]) / 2 : t[5][f];
    }

    private readonly Func<int, int> roll = roll ?? (n => Random.Shared.Next(1, n + 1));   // 1 to n
    public readonly List<Fighter> All = [];
    public readonly List<Blow> Log = [];
    private Fighter? last;
    private int row;              // how many turns running they've had
    public Fighter? Now { get; private set; }
    /// <summary>Everyone has their own copy of this fight, so nothing may depend on which side is yours.</summary>
    public bool Shared;

    /// <summary>Everyone who isn't waiting and hasn't gone.</summary>
    public IEnumerable<Fighter> Field => All.Where(f => !f.Benched && !f.Gone);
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
        Up();
    }

    /// <summary>How many turns have been taken, which is the same for everyone at the same point.</summary>
    public int Taken { get; private set; }

    /// <summary>Who's come in since this was last emptied.</summary>
    public readonly List<Fighter> Entered = [];

    /// <summary>
    /// Somebody's joining, or coming back. They come in two turns after the one they were let in on: whoever was in the middle of
    /// a move hadn't heard yet, and everyone has to bring them in at the same moment. Until then they're nowhere.
    /// </summary>
    public void Arrive(Fighter f, int[] from, int taken)
    {
        if (!All.Contains(f)) All.Add(f);
        (f.Benched, f.Gone, f.Due, f.From) = (true, true, Math.Max(1, taken + 2), from);
        f.Hp = 0;
    }

    private void Enter()
    {
        foreach (var f in All.Where(f => f.Due > 0 && f.Due <= Taken).ToList())
        {
            f.Due = 0;
            if (Over) continue;
            var about = Field.Where(x => x.Up).Min(x => x.Clock);
            f.On.Clear();
            f.Fresh();
            f.Provoker = null;
            f.Spent = false;
            f.Ready();
            (f.Gone, f.Turns, f.Clock) = (false, 0, about + f.Tick * 3);
            // three at a time, so with a full line they wait to be called in
            f.Benched = All.Count(x => x != f && x.Player && x.Ours == f.Ours && !x.Benched && !x.Gone) >= Front;
            var held = Field.Where(x => x != f && x.Ours == f.Ours && !x.Gone).Select(x => x.Place).ToHashSet();
            for (f.Place = 0; held.Contains(f.Place);) f.Place++;
            Entered.Add(f);
        }
    }

    /// <summary>What happened between the last move and this turn.</summary>
    public readonly List<Tick> Ticks = [];

    /// <summary>Whoever's next. Anyone who can't do anything has their turn go by.</summary>
    private void Up()
    {
        for (var i = 0; i < 60; i++)
        {
            Now = Over ? null : Pick(All, last, row);
            if (Now is not { } f) return;
            f.Fresh();                       // what held until their turn is over
            if (!f.Helpless) return;
            Ticks.Add(new Tick(f, f.Has(Ail.Sleep) ? Ail.Sleep : Ail.Threaten, 0, false));
            f.Clock += f.Tick * 3;
            row = f == last ? row + 1 : 1;
            last = f;
            Wear(f);
        }
    }

    /// <summary>The end of somebody's turn: poison bites, regen closes, a count comes down, and what's run out goes.</summary>
    private void Wear(Fighter f)
    {
        if (f.Up && f.Has(Ail.Poison)) Hurt(f, Ail.Poison, Math.Max(1, f.MaxHp / (f.Boss ? 25 : 12)));
        if (f.Up && f.Has(Ail.Regen) && f.Hp < f.MaxHp)
        {
            var n = Math.Min(f.MaxHp - f.Hp, Math.Max(1, f.MaxHp / 12));
            f.Hp += n;
            Ticks.Add(new Tick(f, Ail.Regen, n, false));
        }
        foreach (var s in f.On.Keys.ToList())
        {
            if (s is Ail.Nul or Ail.AutoLife or Ail.Unhurt or Ail.Holdfast || f.On[s] >= Arts.Always) continue;      // these end some other way
            if (--f.On[s] > 0) continue;
            f.On.Remove(s);
            if (s == Ail.Provoke) f.Provoker = null;
            if (s == Ail.Doom) { Hurt(f, Ail.Doom, f.Hp); if (!f.Up) return; }
        }
    }

    private void Hurt(Fighter f, Ail by, int n)
    {
        f.Hp = Math.Max(0, f.Hp - n);
        var down = f.Hp == 0;
        if (down && f.On.Remove(Ail.AutoLife)) { f.Hp = Math.Max(1, f.MaxHp / 4); down = false; }
        if (down) { f.Fall(); f.Overdrive = 0; }
        Ticks.Add(new Tick(f, by, n, down));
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
        m.Kind == MoveKind.Switch ? Bench(by.Ours) : m.Kind == MoveKind.Defend || m.SelfOnly && m.Friendly ? [by] : Drawn(by, m) is { Count: > 0 } held ? held : m.Wakes > 0 ? Field.Where(f => !f.Gone && !f.Up && f.Ours == by.Ours) : Field.Where(f => f.Up && f.Ours == (m.Friendly ? by.Ours : !by.Ours)).OrderByDescending(f => f == by);

    /// <summary>
    /// Who they've no choice but to go for: whoever provoked them, or else anyone on the other side in a tank's stance. It's the
    /// same for people as it is for enemies. Only what's for everyone at once gets past.
    /// </summary>
    private List<Fighter> Drawn(Fighter by, Move m)
    {
        if (m.Friendly || m.Area || m.Kind is MoveKind.Defend or MoveKind.Switch || m.Wakes > 0 || m.Kind == MoveKind.Item && m.Hurts == 0) return [];
        if (by.Has(Ail.Provoke) && by.Provoker is { Up: true, Benched: false, Gone: false } him && him.Ours != by.Ours) return [him];
        return Field.Where(f => f.Up && f.Ours != by.Ours && f.Has(Ail.Stance)).ToList();
    }

    /// <summary>Somebody who'll take a physical hit meant for them: Guard and Sentinel, as in FFX. Spells and blows for everyone go past.</summary>
    private Fighter Shielded(Move m, Fighter to) => m.Friendly || m.Afflicts || m.Area || m.Spell || m.Kind == MoveKind.Item ? to
        : Field.FirstOrDefault(f => f.Up && f != to && f.Ours == to.Ours && !f.Helpless && f.Covering == to) ?? Field.FirstOrDefault(f => f.Up && f != to && f.Ours == to.Ours && !f.Helpless && f.Covers && !to.Covers) ?? to;

    public bool Can(Fighter f, Move m) => !(f.Has(Ail.Silence) && m.Voiced) && !(f.Has(Ail.Berserk) && m.Kind != MoveKind.Attack) && Gems.Needs(f, m) == "" && Able(f, m);

    private bool Able(Fighter f, Move m) => m.Kind == MoveKind.Switch ? Bench(f.Ours).Any() : m.Kind == MoveKind.Item ? f.Bag.GetValueOrDefault(m.Name) > 0 && Targets(f, m).Any() : m.Kind == MoveKind.Overdrive ? f.Overdrive >= 1 : f.Mp >= m.Cost && (m.Wakes == 0 || Targets(f, m).Any());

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
        if (m.Kind == MoveKind.Item) by.Bag[m.Name] = Math.Max(0, by.Bag.GetValueOrDefault(m.Name) - 1);
        Ticks.Clear();
        to = Shielded(m, to);
        var others = m.Area ? Targets(by, m).Where(f => f != to).ToList() : [];
        var first = One(by, m, to, post);
        return others.Count == 0 ? first : first with { Also = others.Select(f => One(by, m, f, "") with { Part = true }).ToList() };
    }

    private Blow One(Fighter by, Move m, Fighter to, string post)
    {
        var n = Log.Count + 1;
        if (m.Kind == MoveKind.Item)
        {
            if (m.Hurts > 0) return new Blow(n, by, to, m, Outcome.Hit, m.Hurts, 0, 0, m.Hurts - to.Hp >= to.MaxHp / 4, m.Hurts >= to.Hp, post);
            var back = m.Wakes > 0 ? Math.Max(1, to.MaxHp * m.Wakes / 100) : Math.Min(m.Hp, to.MaxHp - to.Hp);
            return new Blow(n, by, to, m, Outcome.Heal, back, 0, 0, false, false, post, Math.Min(m.Mp, to.MaxMp - to.Mp));
        }
        if (m.Wakes > 0) return new Blow(n, by, to, m, Outcome.Heal, Math.Max(1, to.MaxHp * m.Wakes / 100), 0, 0, false, false, post);
        if (m.Afflicts)
        {
            int x = roll(20), y = roll(20);
            var took = m.Fx!.Parts.Select((p, i) => (p, Lands: Lands(p, i, by, to, x, y))).Where(t => t.Lands).Select(t => t.p.Code).ToList();
            if (took.Count == 0) return new Blow(n, by, to, m, Outcome.Miss, 0, x, y, false, false, post);
            // these don't leave anything behind: it's over
            if (took.Contains("pet") || took.Contains("die")) return new Blow(n, by, to, m, Outcome.Hit, to.Hp, x, y, false, !to.Has(Ail.AutoLife), post);
            return new Blow(n, by, to, m, Outcome.Defend, 0, x, y, false, false, post);
        }
        if (m.Shields || m.Boosts) return new Blow(n, by, to, m, Outcome.Defend, 0, 0, 0, false, false, post);
        if (m.Kind == MoveKind.Defend) return new Blow(n, by, by, m, Outcome.Defend, 0, 0, 0, false, false, post);

        var magic = m.Spell || m.Heals;
        // someone who fights with magic does with all but a plain swing of their staff
        var might = magic || Arts.Casts(by.Job) && m.Kind != MoveKind.Attack ? by.Stats.Magic : by.Stats.Strength;
        double power = m.Power * Gems.Power(by, m) * Arts.Might(might) * (0.9 + roll(21) * 0.01 - 0.01) * Arts.Build(by.Job).Hit * by.HitTimes;
        if (by.Has(Ail.Cheer)) power *= 1.2;
        if (by.Has(Ail.Focus) && magic) power *= 1.3;
        if (by.Has(magic ? Ail.MagicBreak : Ail.PowerBreak) && !m.Heals) power *= 0.7;
        if (m.Heals) return new Blow(n, by, to, m, Outcome.Heal, Math.Min(to.MaxHp - to.Hp, (int)Math.Round(power)), 0, 0, false, false, post);

        int a = roll(20), b = roll(20);
        var sure = m.Spell || m.Kind == MoveKind.Overdrive;
        var margin = a + Arts.Edge(by.Stats.Accuracy) + 6 - (b + Arts.Dodge(to.Stats.Evasion) + (to.Evasive ? Fighter.Nimble : 0)) + (by.Has(Ail.Aim) ? 5 : 0);
        // a share of what they have left, whoever throws it
        if (m.Fx?.Parts.FirstOrDefault(p => p.Code == "dem") is { } share && !to.Proof("dem"))
        {
            if (!Lands(share, 0, by, to, a, b)) return new Blow(n, by, to, m, Outcome.Miss, 0, a, b, false, false, post);
            return new Blow(n, by, to, m, Outcome.Hit, to.Has(Ail.Unhurt) ? 0 : Math.Max(1, to.Hp * share.Turns / 100 - (to.Has(Ail.Nul) ? to.MaxHp / 4 : 0)), a, b, false, false, post);
        }
        // asleep, there's no dodging; in the dark, one swing in ten finds them
        if (to.Has(Ail.Sleep)) sure = true;
        if (by.Has(Ail.Darkness) && !m.Spell && m.Kind != MoveKind.Overdrive) { sure = false; margin = a >= 19 ? 0 : -9; }
        // your luck against theirs, as in FFX: one in twenty between equals, and one in forty more or less for each point between them
        var lucky = a * 2 - (b & 1) >= 39 - (by.Has(Ail.Luck) ? 8 : 0) - (Arts.Edge(by.Stats.Luck) - Arts.Edge(to.Stats.Luck));
        // a spell always reaches them, but somebody quick enough takes only the edge of it. Jumping aside doesn't help with those
        var edge = m.Spell && !to.Has(Ail.Sleep) && a + Arts.Edge(by.Stats.Accuracy) + 6 - (b + Arts.Dodge(to.Stats.Evasion)) < -4;
        var how = lucky && margin > -9 ? Outcome.Critical : edge ? Outcome.Graze : sure || margin >= 0 ? Outcome.Hit : margin >= -3 ? Outcome.Graze : Outcome.Miss;
        if (how == Outcome.Miss) return new Blow(n, by, to, m, how, 0, a, b, false, false, post);
        power *= Arts.Aim(by.Stats.Accuracy);
        power *= Arts.Guard(m.Spell ? to.Stats.MagicDefense : to.Stats.Defense);
        if (by.Has(Ail.Berserk)) power *= 1.5;
        if (to.Has(Ail.Sleep)) power *= 1.5;
        if (to.Has(m.Spell ? Ail.MentalBreak : Ail.ArmorBreak)) power *= 1.3;
        if (to.Has(m.Spell ? Ail.Shell : Ail.Protect)) power *= 0.5;
        if (how == Outcome.Critical) power *= 2;
        if (how == Outcome.Graze) power *= 0.5;
        if ((to.Defending || to.Covers) && !m.Spell) power *= 0.5;      // only what's physical, as in FFX
        var dmg = Math.Max(1, (int)Math.Round(power));
        if (to.Has(Ail.Nul)) dmg = Math.Max(0, dmg - to.MaxHp / 4);
        if (to.Has(Ail.Unhurt)) dmg = 0;
        if (to.Has(Ail.Holdfast)) dmg = Math.Min(dmg, to.Hp - 1);
        // Overkill: the last blow takes at least a quarter of their full HP more than they had left
        return new Blow(n, by, to, m, how, dmg, a, b, dmg - to.Hp >= to.MaxHp / 4, dmg >= to.Hp && !to.Has(Ail.AutoLife), post);
    }

    /// <summary>A move somebody else rolled: paid for here, and landed as they rolled it.</summary>
    public Blow Receive(DuelMove d, Fighter to, Func<int, Fighter?>? who = null)
    {
        var by = Now ?? throw new InvalidOperationException("nobody's turn");
        var m = d.Move;
        Ticks.Clear();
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
        if (!f.Gone) f.Left = f.Hp;
        f.Hp = 0; f.Overdrive = 0; f.Gone = true;
        f.Fall();
        Ticks.Clear();
        if (Over) { Now = null; return true; }
        if (Now == f) { Up(); if (Over) { Now = null; return true; } }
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
        var fx = b.Move.Fx;
        // what it does for whoever used it: once, however many it was for
        if (!b.Part && fx != null) foreach (var p in fx.Parts.Where(p => p.Self)) Mine(b, p);
        if (!b.Part && (b.Outcome == Outcome.Heal && b.Move.Kind != MoveKind.Item)) b.By.Loud = Math.Max(b.By.Loud, 1);
        switch (b.Outcome)
        {
            case Outcome.Defend: if (b.Move.Evades) (b.To.Evasive, b.To.Dash) = (true, b.Move.Action);
                else if (b.Move.Kind == MoveKind.Defend) b.To.Defending = true;
                else if (fx != null) Leaves(b, fx);
                else if (b.Move.Boosts) Give(b, Ail.Cheer, 3);
                else { Give(b, Ail.Protect, 3); Give(b, Ail.Shell, 3); }
                break;
            case Outcome.Heal:
                // back on their feet, and ready about when someone who'd just attacked would be
                if (!b.To.Up) b.To.Clock = Math.Max(b.To.Clock, b.By.Clock + b.To.Tick * 3);
                b.To.Hp = Math.Min(b.To.MaxHp, b.To.Hp + b.Amount); b.To.Mp = Math.Min(b.To.MaxMp, b.To.Mp + b.Gain);
                if (fx != null) Leaves(b, fx);
                if (b.Move.Kind == MoveKind.Item) foreach (var a in b.Move.Cures) b.To.On.Remove(a);
                break;
            case Outcome.Miss: break;
            default:
                var physical = !b.Move.Spell && b.Move.Kind != MoveKind.Item;
                b.To.Hp = Math.Max(0, b.To.Hp - b.Amount);
                b.To.On.Remove(Ail.Nul);
                if (physical) b.To.On.Remove(Ail.Sleep);          // a knock wakes them, a spell doesn't
                if (!b.To.Up && b.To.On.Remove(Ail.AutoLife)) b.To.Hp = Math.Max(1, b.To.MaxHp / 4);
                if (!b.To.Up) b.To.Fall();
                else if (fx != null && !b.Move.Afflicts) Leaves(b, fx);
                if (physical && b.To.Up && b.To.Has(Ail.Counter) && !b.To.Helpless && b.By.Hp > 1)
                {
                    var back = Math.Min(b.By.Hp - 1, Math.Max(1, b.Amount / 4));
                    b.By.Hp -= back;
                    Ticks.Add(new Tick(b.By, Ail.Counter, back, false));
                }
                if (physical && b.To.Up && b.To.Has(Ail.Spikes) && b.By.Up && Lands(Cold, 0, b.To, b.By, b.RollA, b.RollB)) b.By.Put(Ail.Slow, 3);
                if (fx?.Has("drn") == true) Close(b.By, b.Amount / 2);
                b.To.Overdrive = b.To.Up ? Math.Min(1, b.To.Overdrive + 0.9f * b.Amount / b.To.MaxHp) : 0;
                if (b.Move.Kind != MoveKind.Overdrive && !b.Part) b.By.Overdrive = Math.Min(1, b.By.Overdrive + 0.05f);
                break;
        }
    }

    /// <summary>
    /// Whether it takes, from the dice that were already rolled, so everyone comes to the same answer without being told. On your
    /// own side it always does.
    /// </summary>
    private static readonly Part Cold = new("slw", 2, 80, false);
    /// <summary>Whether an ailment takes: its own chance, a little better for a good aim and a little worse against somebody who dodges well.</summary>
    private static bool Lands(Part p, int i, Fighter by, Fighter to, int a, int b)
    {
        var odds = to.Odds(p);
        if (odds is > 0 and < 100 && by != to) odds = Math.Clamp(odds + (int)MathF.Round(5 * (Arts.Edge(by.Stats.Accuracy) - Arts.Dodge(to.Stats.Evasion))), 5, 95);
        return (a * 7 + b * 3 + i * 7) % 20 * 5 < odds;
    }

    private void Leaves(Blow b, Fx fx)
    {
        var i = -1;
        foreach (var p in fx.Parts)
        {
            i++;
            if (p.Self || !b.Move.Friendly && !Lands(p, i, b.By, b.To, b.RollA, b.RollB)) continue;
            if (Arts.Of(p.Code) is { } s)
            {
                if (s == Ail.Provoke) b.To.Provoker = b.By;
                Give(b, s, p.Turns > 0 ? p.Turns : 3);
                continue;
            }
            switch (p.Code)
            {
                case "dly": if (!b.To.Has(Ail.Tough) && !b.To.Has(Ail.Threaten)) b.To.Clock += b.To.Tick * 1.5f; break;
                case "dsp": foreach (var x in b.To.On.Keys.Where(x => !Arts.Bad(x) && x != Ail.Stance).ToList()) b.To.On.Remove(x); b.To.Evasive = b.To.Defending = false; break;
                case "esu": foreach (var x in b.To.On.Keys.Where(x => x is Ail.Slow or Ail.Berserk or >= Ail.Silence and <= Ail.Poison).ToList()) b.To.On.Remove(x); break;
                case "shk": b.To.Loud = 2; b.By.Loud = 0; break;
                case "grd": if (b.To != b.By) b.By.Covering = b.To; break;
                case "avl": if (b.To != b.By) b.To.Covering = b.By; break;
                case "sen": b.By.Covers = true; break;
                case "mpr": b.To.Mp = Math.Min(b.To.MaxMp, b.To.Mp + b.To.MaxMp / 3); break;
                case "odg": b.To.Overdrive = Math.Min(1, b.To.Overdrive + 0.25f); break;
            }
        }
    }

    // on yourself, this turn's own end doesn't count
    private void Give(Blow b, Ail s, int turns) => b.To.Put(s, turns + (b.To == b.By ? 1 : 0));

    private void Close(Fighter f, int n)
    {
        n = Math.Min(n, f.MaxHp - f.Hp);
        if (n <= 0 || !f.Up) return;
        f.Hp += n;
        Ticks.Add(new Tick(f, Ail.Regen, n, false));
    }

    private void Mine(Blow b, Part p)
    {
        var f = b.By;
        if (p.Code == "kos") { f.Spent = true; return; }
        if (p.Code == "att") { f.Loud = 2; return; }
        if (b.Every.All(x => x.Outcome == Outcome.Miss)) return;
        if (Arts.Of(p.Code) is { } s) { f.Put(s, 4); return; }
        if (p.Code == "mpr") f.Mp = Math.Min(f.MaxMp, f.Mp + Math.Max(4, f.MaxMp / 8));
        if (p.Code == "hel") foreach (var x in Side(f.Ours).Where(x => x.Up).ToList()) Close(x, x.MaxHp / 16);
    }

    /// <summary>The whole of it at once.</summary>
    public void LandAll(Blow b) { foreach (var x in b.Every.ToList()) Land(x); }

    /// <summary>The turn is over; who's next.</summary>
    public void Next(Move used)
    {
        if (Now is { } f)
        {
            f.Turns++;
            f.Clock += f.Tick * Gems.Rank(f, used);
            Gems.Used(f, used);
            row = f == last ? row + 1 : 1;
            last = f;
            if (f.Spent) { f.Spent = false; Hurt(f, Ail.Doom, f.Hp); }
            Wear(f);
        }
        Taken++;
        Enter();
        Up();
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
        // whoever's drawn its attention is likelier: a tank in stance most of all, then somebody who's made a point of it, then a healer
        Fighter Someone(Move m)
        {
            var t = Targets(f, m).ToList();
            int Pull(Fighter x) => m.Friendly ? 1 : x.Has(Ail.Stance) ? 8 : x.Loud == 2 ? 4 : x.Loud == 1 ? 3 : 2;
            var n = roll(t.Sum(Pull));
            foreach (var x in t) if ((n -= Pull(x)) <= 0) return x;
            return t[^1];
        }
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
