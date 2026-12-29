namespace Commsphere;

/// <summary>What can be on somebody in a battle: FFX's own, and the few it needed to fit everything the game's classes do.</summary>
public enum Ail { Haste, Slow, Protect, Shell, Nul, AutoLife, Unhurt, Holdfast, Cheer, Focus, Luck, Aim, Regen, Counter, Tough, Berserk, Silence, Sleep, Darkness, Poison, Doom, Threaten, Provoke, PowerBreak, MagicBreak, ArmorBreak, MentalBreak, Stance, Spikes }

/// <summary>One thing a move does besides its damage or healing.</summary>
public sealed record Part(string Code, int Turns, int Chance, bool Self);

/// <summary>FFX's eight, 1 to 10 with 5 in the middle. They add up to 40 for every class.</summary>
public readonly record struct Nums(int Strength, int Defense, int Magic, int MagicDefense, int Agility, int Luck, int Evasion, int Accuracy)
{
    public int[] InOrder => [Strength, Defense, Magic, MagicDefense, Agility, Luck, Evasion, Accuracy];      // as in Labels.StatPresets

    /// <summary>With HP and MP first and then these eight added on. Never under 1, nor so high that turns stop meaning anything.</summary>
    public Nums With(int[] plus)
    {
        var n = InOrder;
        int At(int i) => Math.Clamp(n[i] + plus[i + 2], 1, 20);
        return new(At(0), At(1), At(2), At(3), At(4), At(5), At(6), At(7));
    }
}

/// <summary>What an action does in a battle, by its number in the game.</summary>
public sealed record Fx(char Kind, bool All, List<Part> Parts)
{
    public bool Has(string code) => Parts.Any(p => p.Code == code);
}

/// <summary>
/// Every class action's effect, from Data/moves.txt. Everyone works an effect out from the action's number and the dice that were
/// rolled for it, so a shared battle needs nothing more sent than it already was.
/// </summary>
public static class Arts
{
    private static Dictionary<uint, Fx>? known;

    public static Fx? For(uint action)
    {
        if (action == 0) return null;
        known ??= Read(Lines());
        return known.GetValueOrDefault(action);
    }

    private static IEnumerable<string> Lines()
    {
        try { return File.ReadAllLines(Path.Combine(Plugin.Pi.AssemblyLocation.DirectoryName ?? "", "Data", "moves.txt")); }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere battle: Data/moves.txt couldn't be read"); return []; }
    }

    private static readonly Dictionary<uint, Fx?> named = [];

    private static readonly (System.Text.RegularExpressions.Regex In, string Code)[] Hints =
    [
        (new(@"\b(poison|venom|toxi|miasma|plague|spore|pollen)"), "psn3:50"), (new(@"\b(sticky|webs?\b|cobweb|mud|tar\b|slime|gravity|entangle)"), "slw2:50"), (new(@"\b(sleep|lullab|hypno|slumber|drows)"), "slp2:40"), (new(@"\b(silence|mute\b|hush)"), "sil2:60"),
        (new(@"\b(blind|ink\b|smoke|sands?\b|sandstorm|flash$|glare|gloom)"), "drk2:40"), (new(@"\b(stun|paraly|stagger|shriek|howl|roar\b)"), "thr1:25"), (new(@"\b(curse|hex\b|malediction)"), "mbr3:50"), (new(@"\b(crush|sunder|corro|acid|rust(ing|y)?\b)"), "abr3:40"), (new(@"\b(drain|leech|siphon)"), "+drn"),
    ];

    /// <summary>
    /// An enemy's action isn't described anywhere in the game, but its name often says it: Sticky Web, Poison Breath. In English
    /// whatever the game's language, so everyone reads the same.
    /// </summary>
    public static Fx? Named(uint action)
    {
        if (action == 0) return null;
        if (named.TryGetValue(action, out var had)) return had;
        Fx? fx = null;
        try
        {
            if (Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.Action>(Dalamud.Game.ClientLanguage.English).TryGetRow(action, out var a) && !a.IsPlayerAction && a.Name.ExtractText().ToLowerInvariant() is { Length: > 0 } n)
                foreach (var (hint, code) in Hints) if (hint.IsMatch(n)) { fx = Read([$"{action}|a|0|{code}"])[action]; break; }
        }
        catch { }
        return named[action] = fx;
    }

    public static void Use(IEnumerable<string> lines) => known = Read(lines);

    private static Dictionary<uint, Fx> Read(IEnumerable<string> lines)
    {
        var all = new Dictionary<uint, Fx>();
        foreach (var line in lines)
        {
            var c = line.Split('|');
            if (line.StartsWith('#') || c.Length != 4 || !uint.TryParse(c[0], out var id) || c[1].Length != 1) continue;
            var parts = new List<Part>();
            foreach (var word in c[3].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var self = word[0] == '+';
                var w = self ? word[1..] : word;
                var at = w.IndexOf(':');
                parts.Add(at < 0 ? new Part(w, 0, 100, self) : new Part(w[..3], int.Parse(w[3..at]), int.Parse(w[(at + 1)..]), self));
            }
            all[id] = new Fx(c[1][0], c[2] == "1", parts);
        }
        return all;
    }

    public static Ail? Of(string code) => code switch
    {
        "hst" => Ail.Haste, "slw" => Ail.Slow, "pro" => Ail.Protect, "she" => Ail.Shell, "nul" => Ail.Nul, "aut" => Ail.AutoLife, "inv" => Ail.Unhurt, "hol" => Ail.Holdfast,
        "chr" => Ail.Cheer, "foc" => Ail.Focus, "lck" => Ail.Luck, "aim" => Ail.Aim, "rgn" => Ail.Regen, "ctr" => Ail.Counter, "tgh" => Ail.Tough, "bsk" => Ail.Berserk,
        "sil" => Ail.Silence, "slp" => Ail.Sleep, "drk" => Ail.Darkness, "psn" => Ail.Poison, "doo" => Ail.Doom, "thr" => Ail.Threaten, "prv" => Ail.Provoke,
        "pbr" => Ail.PowerBreak, "mbr" => Ail.MagicBreak, "abr" => Ail.ArmorBreak, "tbr" => Ail.MentalBreak, "stn" => Ail.Stance, "spk" => Ail.Spikes, _ => null,
    };

    /// <summary>For the rest of the battle.</summary>
    public const int Always = 99;

    /// <summary>
    /// How long something stays, in turns of whoever has it. Most of FFX's stay until they're cured, dispelled or KO'd; Regen is ten
    /// turns; and what takes somebody's turns or choices away runs out.
    /// </summary>
    public static int Lasts(Ail s, int turns) => s switch
    {
        Ail.Haste or Ail.Protect or Ail.Shell or Ail.Cheer or Ail.Focus or Ail.Luck or Ail.Aim or Ail.Counter or Ail.Tough or Ail.Spikes
            or Ail.Poison or Ail.PowerBreak or Ail.MagicBreak or Ail.ArmorBreak or Ail.MentalBreak => Always,
        Ail.Regen => 10,
        _ => turns,
    };

    public static bool Bad(Ail s) => s is Ail.Slow or >= Ail.Silence and <= Ail.MentalBreak;

    public static string Name(Ail s) => s switch
    {
        Ail.AutoLife => "Auto-Life", Ail.Unhurt => "Unhurt", Ail.Holdfast => "Holdfast", Ail.Counter => "Counterattack", Ail.Threaten => "Stopped", Ail.Provoke => "Provoked", Ail.Stance => "Tank stance",
        Ail.PowerBreak => "Power Break", Ail.MagicBreak => "Magic Break", Ail.ArmorBreak => "Armor Break", Ail.MentalBreak => "Mental Break", _ => s.ToString(),
    };

    /// <summary>Three letters, beside somebody's name.</summary>
    public static string Tag(Ail s) => s switch
    {
        Ail.Haste => "HST", Ail.Slow => "SLW", Ail.Protect => "PRO", Ail.Shell => "SHL", Ail.Nul => "NUL", Ail.AutoLife => "LIF", Ail.Unhurt => "INV", Ail.Holdfast => "1HP", Ail.Cheer => "CHR", Ail.Focus => "FOC",
        Ail.Luck => "LCK", Ail.Aim => "AIM", Ail.Regen => "RGN", Ail.Counter => "CTR", Ail.Tough => "TGH", Ail.Berserk => "BSK", Ail.Silence => "SIL", Ail.Sleep => "SLP", Ail.Darkness => "DRK", Ail.Poison => "PSN",
        Ail.Doom => "DOM", Ail.Threaten => "STP", Ail.Provoke => "PRV", Ail.PowerBreak => "PWR", Ail.MagicBreak => "MAG", Ail.ArmorBreak => "ARM", Ail.MentalBreak => "MEN", Ail.Spikes => "SPK", _ => "TNK",
    };

    private static string Word(Part p) => Of(p.Code) is { } s ? s switch
    {
        Ail.Unhurt => "no damage until your next turn", Ail.Holdfast => "can't fall below 1 HP until your next turn", Ail.Stance => "single attacks can only go for you, for 3 turns",
        Ail.Provoke => "can only go for you on their next 2 turns", Ail.Threaten => "loses a turn", Ail.Doom => "KO in 5 turns", Ail.Spikes => "slows whoever hits you", _ => Name(s),
    } : p.Code switch
    {
        "dly" => "Delay", "dem" => $"takes {p.Turns}% of its HP", "pet" => "Petrify", "die" => "instant KO", "dsp" => "Dispel", "esu" => "Esuna", "shk" => "passes the enemies' attention on", "grd" => "takes physical hits for them until your next turn",
        "avl" => "they take physical hits for you until their next turn", "sen" => "takes physical hits for everyone, halved, until your next turn", "mpr" => "restores MP", "odg" => "fills some of your Overdrive gauge",
        "drn" => "drains HP", "hel" => "heals your side a little", "kos" => "KOs you", "att" => "draws attention", "rfx" => "Reflex", "scn" => "shows its HP and MP", _ => "",
    };

    /// <summary>What a move carries, in a few words: "Protect, Shell", "Poison (80%)".</summary>
    public static string Say(Fx fx) => string.Join(", ", fx.Parts.Select(p => Word(p) + (p.Chance < 100 ? $" ({p.Chance}%)" : "")).Where(x => x != ""));

    /// <summary>
    /// How a class carries itself, against a gunbreaker: how long it waits between turns, how hard each blow is, and its HP. For
    /// those who fight with a weapon it's how fast that weapon really swings and what they're strong in, from the game's own
    /// numbers. That says nothing about spells, songs or shots, so the rest go by how they play. A few are then nudged so none falls
    /// behind: a dark knight, who has little to mend himself with, takes more felling and hits harder for it.
    /// </summary>
    public static (float Wait, float Hit, float Hp) Build(uint job) => builds.TryGetValue(job, out var b) ? b : builds[job] = Built(job);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, (float, float, float)> builds = [];

    private static (float Wait, float Hit, float Hp) Built(uint job)
    {
        var (wait, hit, hp) = Carriage(job);
        // Its eight stats say what a class is good at, not how strong it is altogether: what they add is taken back off here, so
        // every class stays as strong as it was tested to be
        if (!Fights(job)) return (wait, hit, hp);       // an NPC, or somebody who only crafts
        var n = Of(job);
        hit *= 1.03f / Might(Casts(job) ? n.Magic : n.Strength) / Aim(n.Accuracy);
        wait *= 11 / Pace(n.Agility);
        hp *= 1.03f * (Guard(n.Defense) * 0.8f + Guard(n.MagicDefense) * 0.2f) / Body(n.Strength);      // most of what comes at them is weapons and claws
        return (wait, hit * (job switch
        {
            0 => 1, 1 or 3 or 19 or 21 or 32 or 37 => 0.9f,         // tanks last, and make themselves the ones to hit
            28 or 33 => 0.88f, 6 or 24 => 0.92f, 40 => 0.95f,       // healers keep everyone going, more so now that what they put on you stays
            27 or 35 => 1.27f, 20 or 42 => 1.21f,                   // and these get the least out of that
            _ => 1.15f,                                             // and the rest are there to do damage
        }), hp);
    }

    /// <summary>They fight with magic, whatever the move.</summary>
    public static bool Casts(uint job) => job is 6 or 7 or 24 or 25 or 26 or 27 or 28 or 33 or 35 or 36 or 40 or 42;

    /// <summary>It's a class that fights, rather than one that makes or gathers things.</summary>
    public static bool Fights(uint job) => Of(job) != new Nums(5, 5, 5, 5, 5, 5, 5, 5);

    /// <summary>What everyone has to spend on their eight stats, and what each can be.</summary>
    public const int Points = 40, Least = 1, Highest = 10;

    /// <summary>Eight stats somebody's chosen: each within what it can be, and no more spent than anyone has. Anything else counts for nothing, on every screen.</summary>
    public static bool Fair(uint job, ReadOnlySpan<int> built)
    {
        if (built.Length != 8 || !Fights(job)) return false;
        var sum = 0;
        foreach (var n in built)
        {
            if (n is < Least or > Highest) return false;
            sum += n;
        }
        return sum <= Points;
    }

    /// <summary>
    /// Somebody's stats: their class's, or the eight they've chosen themselves if there are any after the first ten, and what a
    /// moderator's added (HP, MP and the eight) on top.
    /// </summary>
    public static Nums Of(uint job, int[] plus)
    {
        var own = Of(job);
        if (plus.Length < 10) return own;
        if (plus.Length == 18 && Fair(job, plus.AsSpan(10))) own = new(plus[10], plus[11], plus[12], plus[13], plus[14], plus[15], plus[16], plus[17]);
        return own.With(plus[..10]);
    }

    // ---------- what each one's worth ----------
    // Everybody can spend their points as they like, so what keeps it even is here: the first points in anything are worth the most and
    // the last the least, and going without costs more than having plenty gains.

    /// <summary>How hard they hit or heal, by strength or magic: 1 at 5.</summary>
    public static float Might(int n) => Along(n, 0.13f, [0.055f, 0.10f, 0.135f, 0.16f, 0.18f], 0.03f);

    /// <summary>How much of a hit gets through, by defense or magic defense: 1 at 5.</summary>
    public static float Guard(int n) => 2 - Along(n, 0.10f, [0.065f, 0.125f, 0.18f, 0.23f, 0.27f], 0.02f);

    /// <summary>How soon their turns come round, by agility: 11 at 5, and less is sooner.</summary>
    public static float Pace(int n) => 11 * (2 - Along(n, 0.08f, [0.03f, 0.055f, 0.075f, 0.09f, 0.10f], 0.015f));

    /// <summary>A strong body has more HP, whatever it fights with: 1 at 5.</summary>
    public static float Body(int n) => Along(n, 0.035f, [0.03f, 0.055f, 0.08f, 0.10f, 0.12f], 0.015f);

    /// <summary>Luck, evasion and accuracy, which are set against somebody else's: as they are from 5 up, and half as bad again below it.</summary>
    public static float Edge(int n) => n >= 5 ? n : 5 - 1.5f * (5 - n);

    /// <summary>Evasion counts for more than the aim against it, so that a nimble fighter is hard to pin down.</summary>
    public static float Dodge(int n) => n >= 5 ? 5 + 1.4f * (n - 5) : 5 - 2.2f * (5 - n);

    /// <summary>A keen aim finds where it hurts: a little more damage for each point past 5.</summary>
    public static float Aim(int n) => 1 + 0.02f * Math.Clamp(n - 5, 0, 10);

    private static float Along(int n, float under, float[] over, float past) => n <= 5 ? 1 - under * (5 - n) : 1 + over[Math.Min(n, 10) - 6] + past * Math.Max(0, n - 10);

    /// <summary>A class's stats, before anybody's spent their points some other way. Each comes to 40.</summary>
    public static Nums Of(uint job) => job switch
    {
        1 or 19 => new(6, 7, 5, 5, 5, 5, 3, 4), 3 or 21 => new(8, 7, 3, 4, 3, 5, 4, 6), 32 => new(7, 7, 4, 6, 4, 5, 3, 4), 37 => new(7, 6, 3, 5, 6, 5, 4, 4),
        6 or 24 => new(2, 4, 8, 6, 6, 5, 4, 5), 28 => new(2, 4, 8, 6, 5, 6, 4, 5), 33 => new(2, 3, 8, 6, 6, 7, 4, 4), 40 => new(2, 4, 8, 5, 7, 5, 5, 4),
        2 or 20 => new(7, 5, 2, 3, 8, 5, 6, 4), 4 or 22 => new(8, 5, 2, 3, 5, 6, 5, 6), 29 or 30 => new(6, 4, 3, 3, 8, 5, 8, 3), 34 => new(8, 4, 2, 3, 6, 7, 4, 6),
        39 => new(8, 5, 4, 4, 4, 5, 4, 6), 41 => new(7, 4, 2, 3, 8, 5, 6, 5), 43 => new(6, 5, 2, 4, 8, 5, 5, 5),
        5 or 23 => new(6, 3, 4, 5, 6, 6, 4, 6), 31 => new(7, 4, 2, 4, 5, 5, 4, 9), 38 => new(6, 3, 3, 5, 7, 6, 7, 3),
        7 or 25 => new(1, 4, 9, 6, 5, 5, 4, 6), 26 or 27 => new(2, 3, 8, 6, 6, 5, 5, 5), 35 => new(5, 3, 7, 5, 7, 5, 4, 4), 42 => new(1, 4, 9, 5, 5, 6, 4, 6), 36 => new(3, 4, 8, 5, 5, 6, 4, 5),
        _ => new(5, 5, 5, 5, 5, 5, 5, 5),
    };

    private static (float Wait, float Hit, float Hp) Carriage(uint job) => job switch
    {
        1 or 19 => (0.80f, 0.88f, 1.15f), 3 or 21 => (1.20f, 1.15f, 1.17f), 32 => (1.06f, 1.30f, 1.34f), 37 => (1, 1.05f, 1.15f),
        2 or 20 => (0.91f, 1.11f, 1.05f), 4 or 22 => (1, 1.05f, 1.04f), 29 or 30 => (0.91f, 0.95f, 1.01f), 34 => (0.94f, 0.92f, 1.02f), 39 => (1.14f, 1.32f, 1.05f), 41 => (0.94f, 0.94f, 1.03f), 43 => (0.80f, 0.83f, 1.04f),
        31 => (1.10f, 1.18f, 1.03f), 38 => (0.90f, 0.95f, 1), 7 or 25 => (1.25f, 1.30f, 1.02f), 26 or 27 => (0.95f, 1.10f, 1.05f), 35 => (0.90f, 1.00f, 1.02f), 36 => (1, 1.08f, 1.08f), 5 or 23 => (1, 1.05f, 1.02f), 42 => (1.15f, 1.43f, 1.05f),
        6 or 24 => (1.10f, 1.10f, 1), 28 => (1, 0.94f, 1), 33 => (0.95f, 0.88f, 1), 40 => (0.90f, 0.95f, 1), _ => (1, 1, 1),
    };
}
