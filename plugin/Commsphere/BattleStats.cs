namespace Commsphere;

/// <summary>Where a profile's HP, MP, stats and abilities come from.</summary>
public enum Kit { Unset, Battle, InGame, Freeform }

/// <summary>
/// Each profile picks where its stats and abilities come from. Battle Ready takes them from the class, the same for everyone, and
/// they're the ones battles use. In-Game shows the character's real ones, and Freeform is written by hand. Everyone can battle,
/// whichever they've picked, and battles only ever go by the class.
/// Nothing written by hand is lost by picking one of the others: it's kept, and comes back.
/// </summary>
public static class BattleStats
{
    public static readonly string[] KitNames = ["Battle Ready", "In-Game", "Freeform"];
    public static readonly string[] KitHelp =
    [
        "Your profile shows your battle stats: the HP, MP, stats and abilities your class has in Commsphere battles, the same for everyone who plays it.",
        "Your character's real HP, MP, attributes and actions, kept up to date. They don't affect battles: your battle stats are kept separately, set by your class, and you can see them during a battle.",
        "Your own numbers and abilities, for dice and storytelling. What you write here doesn't affect battles: your battle stats are kept separately, set by your class, and you can see them during a battle.",
    ];

    private static Card? Card => Plugin.Session.CardById(Plugin.Session.Current?.ActiveCard);

    public static bool Can => Plugin.Config.Combat.On;

    public static string WhyNot => !Plugin.Config.Combat.On ? "RP battles are off. Turn them on in Settings, Battles." : "";

    /// <summary>The class sets its numbers, or the game does: either way they aren't typed in.</summary>
    public static bool Set(Characteristics c) => c.Kit is Kit.Battle or Kit.InGame;

    private static uint last;
    /// <summary>The class you're on. While you're crafting or gathering it's still the last one that fights, or your highest.</summary>
    public static uint Job
    {
        get
        {
            var now = Plugin.Ot.LocalPlayer?.ClassJob.RowId ?? 0;
            if (Arts.Fights(now)) last = now;
            return last != 0 ? last : Card?.Characteristics.Class is > 0 and var had ? had : Best().Job;
        }
    }

    private static (uint Job, int Level) best;
    private static DateTime nextBest;

    /// <summary>Your highest class that fights, for somebody who's logged in on a crafter or gatherer.</summary>
    private static unsafe (uint Job, int Level) Best()
    {
        if (DateTime.UtcNow < nextBest) return best;
        nextBest = DateTime.UtcNow.AddSeconds(10);
        best = default;
        var ps = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance();
        if (ps == null || Plugin.Ot.LocalPlayer == null) return best;
        var levels = ps->ClassJobLevels;
        foreach (var row in Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>())
        {
            int at = row.ExpArrayIndex;
            // a job comes after the class it grew out of, and has the same level
            if (Arts.Fights(row.RowId) && at >= 0 && at < levels.Length && levels[at] > 0 && levels[at] >= best.Level) best = (row.RowId, levels[at]);
        }
        return best;
    }

    // ---------- stats ----------

    /// <summary>What a character's window shows, and where the game keeps it.</summary>
    private static readonly (string Name, int At)[] Real =
    [
        ("Strength", 1), ("Dexterity", 2), ("Vitality", 3), ("Intelligence", 4), ("Mind", 5), ("Defense", 21), ("Magic Defense", 24), ("Critical Hit", 27), ("Determination", 44), ("Direct Hit Rate", 22), ("Skill Speed", 45), ("Spell Speed", 46), ("Tenacity", 19), ("Piety", 6),
    ];

    /// <summary>The stats a Battle Ready or In-Game profile has.</summary>
    public static List<Stat> Of(Characteristics c)
    {
        if (c.Kit == Kit.Battle)
        {
            var n = (c.Plus.Length == 10 ? Arts.Of(c.Class).With(c.Plus) : Arts.Of(c.Class)).InOrder;
            return Labels.StatPresets.Select((x, i) => new Stat { Name = x, Bonus = n[i] }).ToList();
        }
        // the real ones run to thousands, so a roll adds 1 to 10 by how it stands against their best
        var top = Math.Max(1, c.Real.Skip(2).DefaultIfEmpty().Max());
        return Real.Select((x, i) => (x.Name, V: i + 2 < c.Real.Length ? c.Real[i + 2] : 0)).Where(x => x.V > 0)
            .Select(x => new Stat { Name = x.Name, Bonus = Math.Clamp((int)Math.Round(10.0 * x.V / top), 1, 10), Real = x.V.ToString("N0") }).ToList();
    }

    /// <summary>Writes the class's battle numbers onto a sheet that's kept by hand, to change from there.</summary>
    public static void Fill(Characteristics c)
    {
        var from = new Characteristics { Kit = Kit.Battle, Class = Job, Plus = Vitals.Mine.Plus };
        var (hp, mp) = Pools(from);
        (c.Hp, c.Mp) = (hp.ToString(), mp.ToString());
        foreach (var n in Of(from))
        {
            var s = c.Stats.FirstOrDefault(x => x.Name.Trim() == n.Name);
            if (s == null) c.Stats.Add(s = new Stat { Name = n.Name });
            (s.Bonus, s.Dice, s.Off) = (n.Bonus, "", false);
        }
    }

    public static (int Hp, int Mp) Pools(Characteristics c)
    {
        if (c.Kit == Kit.InGame) return c.Real.Length > 1 ? (c.Real[0], c.Real[1]) : default;
        var f = new Fighter { Job = c.Class, Plus = c.Plus };
        return (f.MaxHp, f.MaxMp);
    }

    private static readonly HashSet<string> taken =
    [
        "hp", "maxhp", "hitpoints", "health", "healthpoints", "life", "lifepoints", "mp", "maxmp", "mana", "manapoints", "magicpoints", "strength", "str", "defense", "defence", "def", "magic", "mag",
        "magicdefense", "magicdefence", "mdef", "magdef", "magicdef", "agility", "agi", "luck", "lck", "luk", "evasion", "eva", "evade", "accuracy", "acc", "vitality", "vit", "overdrive", "damage", "dmg", "critical",
        "crit", "criticalhit", "criticalhitrate", "critrate", "attackpower", "magicpower", "armor", "armour", "dexterity", "dex", "intelligence", "int", "mind", "mnd", "determination", "det", "directhit", "directhitrate",
        "skillspeed", "spellspeed", "tenacity", "piety",
    ];

    /// <summary>A name that's already spoken for, or could be taken for it: "HP", "Max HP", "Str.", "Strength 2".</summary>
    public static bool Taken(string name) => taken.Contains(new string(name.Normalize(System.Text.NormalizationForm.FormKC).Where(char.IsLetter).ToArray()).ToLowerInvariant());

    /// <summary>What stops this profile being saved, or "". What was written by hand before doesn't count: it's put away.</summary>
    public static string Problem(Characteristics c, ICollection<Stat> away)
    {
        if (!Set(c)) return "";
        var name = c.Stats.FirstOrDefault(s => !away.Contains(s) && Taken(s.Name))?.Name ?? c.Rows.FirstOrDefault(r => Taken(r.Name) && r.Value.Any(char.IsDigit))?.Name;
        return name == null ? "" : $"\"{name.Trim()}\" is already set for you on {KitNames[(int)c.Kit - 1]} profiles. Give yours another name, or remove it.";
    }

    // ---------- abilities ----------

    /// <summary>In FFX's order, then what only a profile has.</summary>
    private static readonly Dictionary<MoveKind, int> Menu = new() { [MoveKind.Skill] = 0, [MoveKind.Special] = 1, [MoveKind.White] = 2, [MoveKind.Black] = 3, [MoveKind.Overdrive] = 5, [MoveKind.Summon] = 6 };

    private static readonly Dictionary<string, List<CharAbility>> known = [];

    /// <summary>
    /// The abilities a Battle Ready or In-Game profile has: every action of their class at their level, under FFX's menus, with
    /// whatever they call it. Battle Ready says what it does in a battle and its cost there, In-Game what it does in the game.
    /// </summary>
    public static List<CharAbility> Abilities(Characteristics c)
    {
        if (!Set(c) || c.Class == 0) return [];
        var key = $"{c.Kit}|{c.Class}|{c.ClassLevel}|{string.Join(";", c.Moves.OrderBy(m => m.Key, StringComparer.Ordinal).Select(m => m.Key + "=" + m.Value))}";
        if (known.TryGetValue(key, out var had)) return had;
        var list = new List<CharAbility>();
        foreach (var j in JobMoves.Of(c.Class, c.ClassLevel > 0 ? c.ClassLevel : 100))
        {
            var (group, called, left) = c.Moves.TryGetValue(j.Id.ToString(), out var mine) ? Read(mine) : (-1, "", false);
            if (left && c.Kit == Kit.Battle) continue;
            var m = Move.From(j, new MoveSetup { Called = called, Group = group });
            var a = new CharAbility { Name = m.Name, Kind = Menu.GetValueOrDefault(m.Shown), Action = j.Id };
            if (c.Kit == Kit.Battle)
            {
                a.Cost = m.Cost > 0 ? m.Cost.ToString() : "";
                a.Text = m.Does;
                a.Rolls = j.Default.Heals || m.Spell ? "Magic" : Arts.For(j.Id) is { Kind: 'a' } ? Arts.Casts(c.Class) ? "Magic" : "Strength" : "";
            }
            else (a.Cost, a.Text) = JobMoves.InGame(j.Id);
            list.Add(a);
        }
        if (c.Kit == Kit.Battle && list.All(a => a.Kind != 5) || c.Moves.ContainsKey("od"))
            list.Add(new CharAbility { Name = c.Moves.TryGetValue("od", out var od) && Read(od).Called is { Length: > 0 } n ? n : "Overdrive", Kind = 5, Text = new Move("", MoveKind.Overdrive).Does });
        list = [.. list.OrderBy(a => a.Kind)];
        if (known.Count > 60) known.Clear();
        return known[key] = list;
    }

    private static (int Group, string Called, bool Left) Read(string s)
    {
        var at = s.IndexOf(':');
        return s == "-" ? (-1, "", true) : at < 0 ? (-1, s, false) : (int.TryParse(s[..at], out var g) ? g : -1, s[(at + 1)..], false);
    }

    // ---------- keeping it up to date ----------

    /// <summary>Writes in what the profile's choice says it should have, from the character you're on.</summary>
    public static void Stamp(Characteristics c)
    {
        if (Plugin.Ot.LocalPlayer != null) c.Vital = c.Kit is Kit.Battle or Kit.Freeform ? Vitals.Shown(c, true) : [];
        if (!Set(c)) return;
        if (Plugin.Ot.LocalPlayer is not { } me || Job == 0) return;
        c.Class = Job;
        c.Plus = c.Kit == Kit.Battle ? Vitals.Mine.Plus : [];
        if (me.ClassJob.RowId == Job) c.ClassLevel = me.Level;
        else if (c.ClassLevel == 0 && Best() is var b && b.Job == Job) c.ClassLevel = b.Level;
        c.Moves = c.Kit == Kit.Battle ? UI.BattleSetupWindow.Own() : [];
        if (c.Kit != Kit.InGame) c.Real = [];
        else if (InGame(me) is { Length: > 0 } real && real.Skip(2).Any(v => v > 0)) c.Real = real;     // otherwise it keeps the last ones
    }

    private static unsafe int[] InGame(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter me)
    {
        var ps = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance();
        if (ps == null) return [];
        var all = ps->Attributes;
        var list = new List<int> { (int)me.MaxHp, (int)me.MaxMp };
        foreach (var (_, at) in Real) list.Add(at < all.Length ? all[at] : 0);
        return [.. list];
    }

    private static string Look(Characteristics c) => $"{c.Kit}|{c.Class}|{c.ClassLevel}|{string.Join(",", c.Real)}|{string.Join(",", c.Vital)}|{string.Join(",", c.Plus)}|{string.Join(";", c.Moves.OrderBy(m => m.Key, StringComparer.Ordinal).Select(m => m.Key + "=" + m.Value))}";

    /// <summary>Battles used to be off until somebody switched them on. They come on for everyone, once.</summary>
    private static void Offer()
    {
        var c = Plugin.Config.Combat;
        if (c.Offered) return;
        (c.Offered, c.On) = (true, true);
        Plugin.Config.Save();
        Plugin.Chat.Print("[Commsphere] RP battles are on. Right-click a player, an NPC or a monster to start one. You can switch them off, or choose who can ask you, in Settings, Battles.");
    }

    private static void Tell(bool wrote)
    {
        const string done = "Your Commsphere profile's stats and abilities are now set from your class.";
        Plugin.Session.Note(done);
        Plugin.Chat.Print("[Commsphere] " + done + (wrote ? " The ones you wrote are saved: pick Freeform to show them again." : "") + " You can change what your profile shows in Edit profile, Stats.");
        try { Plugin.Toast.ShowNormal(done); } catch (Exception e) { Plugin.Log.Debug("Commsphere stats: " + e.Message); }
    }

    private static DateTime since = DateTime.MaxValue, next = DateTime.MinValue;
    private static string wanted = "";

    /// <summary>
    /// Once a second: keeps the profile you're wearing up to date, so everyone sees the right numbers. A change waits until it's
    /// settled, so trying on gear or running through your classes isn't saved each time.
    /// </summary>
    public static void Tick()
    {
        if (Plugin.Ot.LocalPlayer != null) Offer();
        var now = DateTime.UtcNow;
        if (Plugin.Ot.LocalPlayer == null || Plugin.Session.Busy || CombatStage.Fight != null || now < next || Plugin.Session.Me is not { } me || Card is not { } card) return;
        var c = card.Characteristics;
        // everyone starts out Battle Ready, once, and is told. What they'd written themselves is kept, for if they'd rather show that
        var first = c.Kit == Kit.Unset && Job != 0;
        var wrote = c.Hp.Trim() != "" || c.Mp.Trim() != "" || c.Abilities.Any(a => a.Kind != 4 && a.Name.Trim() != "") || c.Stats.Any(s => (s.Bonus != 0 || s.Dice.Trim() != "") && Taken(s.Name));
        if (!first && c.Kit == Kit.Unset) return;
        var copy = card.Clone();
        if (first) copy.Characteristics.Kit = Kit.Battle;
        Stamp(copy.Characteristics);
        var look = Look(copy.Characteristics);
        if (look == Look(c)) { since = DateTime.MaxValue; return; }
        if (look != wanted) (wanted, since) = (look, now);
        if (!first && (now - since).TotalSeconds < 20) return;
        since = DateTime.MaxValue;
        next = now.AddSeconds(c.Kit == Kit.InGame && c.Class == copy.Characteristics.Class ? 300 : 45);
        var i = me.Cards.FindIndex(x => x.Id == card.Id);
        if (i < 0) return;
        Plugin.Session.Act(api => api.SaveCard(copy), _ =>
        {
            var at = Plugin.Session.Me?.Cards.FindIndex(x => x.Id == copy.Id) ?? -1;
            if (at >= 0)
            {
                var k = Plugin.Session.Me!.Cards[at].Characteristics;
                (k.Kit, k.Class, k.ClassLevel, k.Real, k.Vital, k.Plus, k.Moves) = (copy.Characteristics.Kit, copy.Characteristics.Class, copy.Characteristics.ClassLevel, copy.Characteristics.Real, copy.Characteristics.Vital, copy.Characteristics.Plus, copy.Characteristics.Moves);
            }
            Plugin.Cache.Forget();
            if (first) Tell(wrote);
        });
    }
}
