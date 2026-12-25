using FFXIVClientStructs.FFXIV.Client.Game.UI;
using ActionRow = Lumina.Excel.Sheets.Action;

namespace Commsphere;

/// <summary>One of your job's own actions, as a battle move.</summary>
public sealed record JobMove(uint Id, string Name, MoveKind Kind, int Level, int Cost, bool Usual, MoveSetup Default, bool SelfOnly = false, bool Area = false, bool Changed = false);

/// <summary>
/// What your current job can really do, read from the game: every weaponskill, ability and spell you've learned. The ones that
/// do something a battle has a use for are in by default. What each does comes from the game's own description of it.
/// </summary>
public static class JobMoves
{
    private static (uint Job, int Level) from;
    private static List<JobMove> list = [];

    // jobs whose spells are white magic
    private static readonly HashSet<uint> Healers = [6, 24, 28, 33, 40];

    public static List<JobMove> Mine()
    {
        if (Plugin.Ot.LocalPlayer is not { } me) return [];
        var key = (me.ClassJob.RowId, (int)me.Level);
        if (key == from) return list;
        from = key;
        return list = List(key.Item1, key.Item2, true);
    }

    private static readonly Dictionary<(uint, int), List<JobMove>> others = [];

    /// <summary>Everything a class has by a level, whoever's asking.</summary>
    public static List<JobMove> Of(uint job, int level)
    {
        if (others.TryGetValue((job, level), out var had)) return had;
        if (others.Count > 60) others.Clear();
        return others[(job, level)] = List(job, level, false);
    }

    /// <summary>What an action costs and does in the game, in the game's language.</summary>
    public static (string Cost, string Says) InGame(uint id)
    {
        try
        {
            var cost = Plugin.Dm.GetExcelSheet<ActionRow>().TryGetRow(id, out var a) && a.PrimaryCostType == 3 && a.PrimaryCostValue > 0 ? (a.PrimaryCostValue * 100).ToString() : "";
            var says = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ActionTransient>().TryGetRow(id, out var t) ? System.Text.RegularExpressions.Regex.Replace(t.Description.ExtractText(), @"\s+", " ").Trim() : "";
            // the help line holds a sentence or two
            if (says.Length > 170) says = says[..170].LastIndexOf(". ", StringComparison.Ordinal) is var end and > 40 ? says[..(end + 1)] : says[..says.LastIndexOf(' ', 165)] + "...";
            return (cost, says);
        }
        catch { return ("", ""); }
    }

    private static List<JobMove> List(uint job, int level, bool mine)
    {
        var list = new List<JobMove>();
        try
        {
            if (!Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().TryGetRow(job, out var row)) return list;
            var parent = row.ClassJobParent.RowId;
            var called = row.Abbreviation.ExtractText();
            var says = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ActionTransient>(Dalamud.Game.ClientLanguage.English);
            foreach (var a in Plugin.Dm.GetExcelSheet<ActionRow>())
            {
                if (!a.IsPlayerAction || a.IsPvP || a.ClassJobLevel == 0 || a.ClassJobLevel > level || a.AnimationEnd.RowId is 0 or > 60000) continue;
                if (a.ClassJob.RowId != job && a.ClassJob.RowId != parent && !(a.IsRoleAction && Shares(a, called))) continue;
                if (a.ActionCategory.RowId is not (2 or 3 or 4) || mine && !Learned(a.UnlockLink.RowId)) continue;
                var name = a.Name.ExtractText();
                if (name == "" || list.Any(x => x.Name == name)) continue;
                list.Add(Read(a.RowId, name, a.ActionCategory.RowId, a.ClassJobLevel, a.CanTargetHostile, a.CanTargetSelf, a.CanTargetParty, a.Range, a.EffectRange, a.Recast100ms, Healers.Contains(job), says.TryGetRow(a.RowId, out var w) ? w.Description.ExtractText() : "", Wide(a), job));
            }
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere battle: couldn't read your job's actions"); }
        return list.OrderBy(x => x.Kind).ThenBy(x => x.Level).ToList();
    }

    /// <summary>An action a whole role has, this class among them (Rampart, Second Wind).</summary>
    private static bool Shares(ActionRow a, string job)
    {
        try { return typeof(Lumina.Excel.Sheets.ClassJobCategory).GetProperty(job)?.GetValue(a.ClassJobCategory.Value) is true; }
        catch { return false; }
    }

    // ---------- moving about ----------

    /// <summary>How an action moves whoever uses it, by the game's own word for it.</summary>
    public enum Way { None, Dash, Back, Forward }

    public static Way Moves(uint action) => action is > 0 and < Move.Emote && Plugin.Dm.GetExcelSheet<ActionRow>().TryGetRow(action, out var a) && a.AffectsPosition
        ? a.BehaviourType switch { 1 => Way.Dash, 3 or 4 => Way.Back, 19 or 50 => Way.Forward, _ => Way.None } : Way.None;

    /// <summary>It's a circle, a cone, a line or the like in the game, rather than for one target.</summary>
    public static bool Wide(ActionRow a) => a.CastType is not (0 or 1) && a.EffectRange > 0;

    public static bool Wide(uint action) => action is > 0 and < Move.Emote && Plugin.Dm.GetExcelSheet<ActionRow>().TryGetRow(action, out var a) && Wide(a);

    public static JobMove Read(uint id, string name, uint category, int level, bool hostile, bool self, bool party, int range, int area, int recast, bool healer, string says = "", bool wide = false, uint job = 0)
    {
        var kind = category switch { 3 => MoveKind.Skill, 2 => healer || party && !hostile ? MoveKind.White : MoveKind.Black, _ => MoveKind.Special };
        var strikes = hostile || self && !party && range == 0 && area is > 0 and <= 10;    // the last is a swing all around you
        var heals = !strikes && party && category == 2;
        var known = strikes || heals;
        var does = What(id, hostile, says);
        if (does != ' ') (strikes, heals, known) = (does == 'd', does == 'h', true);
        if (does == 'x') known = false;
        var evades = does == 'e';
        var boosts = !strikes && !heals && does != 'p';
        // a stance or a set-up for something else has nothing to do here, so it's left for you to tick
        if (boosts && does != 'b') known = false;
        var weight = !strikes && !heals ? 0 : recast >= 300 ? 2 : 1;
        // a dash that does damage is quick rather than hard
        if (strikes && category == 4 && !wide && Moves(id) == Way.Dash) weight = 0;
        var cost = kind == MoveKind.Skill && level <= 1 ? 0 : category switch { 3 => weight == 2 ? 8 : 3, 2 => weight == 2 ? 10 : 5, _ => weight != 1 ? 8 : 5 };
        if (evades) cost = 3;
        // the kind ones have to say they're for the party: some only mark out the ground you stand on
        var all = Arts.For(id) is { } listed ? listed.All : Whole.Contains(id) || wide && (strikes || says.Contains("party", StringComparison.OrdinalIgnoreCase))
            // songs, faeries and summons aren't marked as reaching everyone, but say they do
            || !Alone.Contains(id) && (strikes ? AllFoes : AllFriends).IsMatch(says.ToLowerInvariant());
        if (all && cost > 0) cost += strikes ? 2 : 4;
        var off = !known;           // it used to be left out until you ticked it
        // what's written down for it comes first; the description is for anything newer than that
        if (Arts.For(id) is { } fx)
        {
            strikes = fx.Kind == 'a';
            heals = fx.Kind is 'h' or 'r';
            evades = fx.Has("rfx");
            boosts = evades || fx.Kind == 's' && fx.Parts.Any(p => p.Code is "hst" or "chr" or "foc" or "lck" or "aim" or "bsk" or "odg" or "mpr");
            if (!strikes) weight = fx.Kind switch { 'h' => recast >= 300 ? 2 : 1, 's' => 0, _ => 1 };
            kind = Under(id, category, fx, says, job, healer);
            cost = Cost(fx, cost, all);
            return new JobMove(id, name, kind, level, cost, true, new MoveSetup { Heals = heals, Shields = evades || fx.Kind == 's' && !boosts, Boosts = boosts, Weight = weight, FromAfar = range > 5 || !strikes || category == 2 || Sent.Contains(id), Use = true, Ver = 4 },
                evades || fx.Kind is 's' or 'h' && !party && !all, all, off || does != Does(says));
        }
        return new JobMove(id, name, kind, level, cost, known, new MoveSetup
        {
            Heals = heals,
            Shields = evades || !strikes && !heals && !boosts,
            Boosts = boosts,
            Weight = weight,
            FromAfar = range > 5 || !strikes || category == 2 || Sent.Contains(id),
            Use = true,
            Ver = 4,
        }, evades || !strikes && !party && !all, all, off || does != Does(says));
    }

    // light magic, which is the only kind FFX counts as white: Holy, Glare, Dia and the like, and a paladin's
    private static readonly HashSet<uint> Holy = [139, 25860, 16533, 25859, 37009, 16532, 16535, 3571, 7384, 16458, 16459, 23270, 34662];

    // what FFX's Special menu does for nothing: Cheer, Focus, Aim, Luck, Reflex, Guard and Sentinel, and what's its equal here
    private static readonly HashSet<string> Free = ["chr", "foc", "lck", "aim", "rfx", "grd", "avl", "sen", "stn", "att", "shk", "ctr", "mpr"];

    /// <summary>
    /// What it costs, going by FFX: every skill and spell takes MP, and most of Special doesn't. Of those, Provoke, Threaten and
    /// Entrust do. Anything that heals, hastens or shields is a spell there, so it's paid for here whatever menu it's in.
    /// </summary>
    public static int Cost(Fx fx, int usual, bool all) => fx.Kind switch
    {
        'a' or 'h' => usual,
        'r' => 12,
        'e' => fx.Has("prv") ? 4 : fx.Has("thr") ? 8 : 5,
        _ => fx.Has("odg") ? 8 : fx.Has("prv") ? 4 : fx.Parts.All(p => Free.Contains(p.Code)) ? 0 : all ? 9 : 5,
    };

    /// <summary>
    /// The menu FFX would have it under. Skill is anything done with a weapon, breaks and delays among them. Special is what isn't
    /// an attack or a spell: Cheer, Focus, Guard, Provoke, Threaten, Pray. White magic heals, raises, shields, hastens and cleanses,
    /// and has Holy. Black magic is every other spell that harms.
    /// </summary>
    private static MoveKind Under(uint id, uint category, Fx fx, string says, uint job, bool healer)
    {
        var spell = category == 2;
        var casts = healer || Arts.Casts(job);
        switch (fx.Kind)
        {
            case 'r': return MoveKind.White;
            case 'h': return spell || casts ? MoveKind.White : MoveKind.Special;
            case 'a':
                if (Holy.Contains(id)) return spell || casts ? MoveKind.White : MoveKind.Skill;
                return spell || casts && category == 4 && !says.Contains("elivers a", StringComparison.Ordinal) ? MoveKind.Black : MoveKind.Skill;
            case 'e':
                if (spell) return fx.Has("dsp") || fx.Parts.All(p => p.Code == "slw") ? MoveKind.White : MoveKind.Black;
                return fx.Parts.Any(p => p.Code is "pbr" or "mbr" or "abr" or "tbr" or "sil" or "dly" or "slw") ? MoveKind.Skill : MoveKind.Special;
            default:
                return (spell || casts) && fx.Parts.Any(p => p.Code is "pro" or "she" or "nul" or "rgn" or "hst" or "esu" or "aut") ? MoveKind.White : MoveKind.Special;
        }
    }

    private static readonly (char What, System.Text.RegularExpressions.Regex Says)[] Words =
    [
        ('d', new(@"delivers an? [\w\s-]*attack|deals [\w\s,-]*damage|to fight your target")),
        ('h', new(@"restores? [\w\s',]*\bhp\b|cure potency|healing over time|grants regen")),
        ('p', new(@"reduc(es|ing) [\w\s]*damage|barrier|impervious|preventing most attacks|nullif(y|ies)|parry rate|absorbs damage")),
        ('b', new(@"increases? damage dealt|cartridges|gauge by|critical hit rate|direct hit rate|recast time|restores [\w\s%]*\bmp\b|without mp cost")),
    ];

    private static readonly System.Text.RegularExpressions.Regex Lands = new(@"\b(delivers?|deals?|delivering|dealing)\b[^.]{0,60}\b(attack|damage|hit)\b"),
        AllFoes = new(@"all (nearby )?enemies"), AllFriends = new(@"all (nearby )?party members|nearby party members");

    // Read by hand, for the ones whose description doesn't say it in so many words, or says something else first.
    // d damages, h heals, p protects, b boosts, e is about not being there when it lands, x only fills a gauge, sets up something else or draws attention: there to
    // tick, but not in by itself
    private static readonly Dictionary<uint, char> Known = new (char What, uint[] Ids)[]
    {
        // the dashes, leaps and backsteps with no blow in them
        ('e', [2262, 11401, 24295, 25762, 34646, 36926, 36934, 36951, 155, 112, 94, 37008, 16010, 24401, 24402, 34684, 11410, 2245]),
        // a turret, a shadow, a patch of ground or a beast does the hitting for you
        ('d', [3639, 25755, 7418, 34581, 16472, 2864, 7415, 16501, 16502, 11384, 11413, 11416, 18312, 23277, 47093, 44890]),
        // more HP, or more from every heal
        ('h', [40, 25867, 65, 7408, 3612, 25875, 24317, 3586, 11409, 7541, 7542, 7568]),
        // taking the blow for someone, or leaving whoever's swinging weaker, stunned or asleep
        ('p', [27, 22, 7385, 3638, 2887, 11418, 34565, 11431, 18306, 18315, 3585, 11388, 11392, 11403, 18301, 11414, 11383, 7531,
            7535, 7548, 7549, 7560, 7540, 7863, 16560, 25880]),
        // more strength, for you or everyone, and openings made in the target
        ('b', [7520, 7518, 7521, 52, 25766, 107, 3625, 7499, 16482, 7403, 16493, 24300, 24394, 25800, 11393, 11415, 18309, 23276, 7436, 18321, 11411, 11421]),
        ('x', [28, 48, 3629, 16142, 7419, 11412, 18302, 18307, 18322, 149, 36988, 2259, 2260, 2261, 2263, 7533, 7537, 7546, 7557, 7559, 7571, 36940, 36941, 36942, 36943, 4262, 69, 7497,
            7495, 24387, 24309, 25796, 16542, 3587, 16006, 44895, 44904, 44905, 16506, 17209, 7414, 7421, 3606, 7561, 7562, 34683, 34647, 16013, 16489, 7538, 7551, 7553, 7554, 44882]),
    }.SelectMany(k => k.Ids.Select(i => (i, k.What))).ToDictionary(x => x.i, x => x.What);

    // for everyone though it doesn't say; for one though it mentions the rest; and sent out rather than swung
    private static readonly HashSet<uint> Whole = [7535, 7436], Alone = [24404], Sent = [7418, 34581, 16472, 2864, 7415, 16501, 16502, 11384, 47093, 44890];

    /// <summary>What an action does in a battle: d, h, p, b, e or x as above, or a space if it doesn't say.</summary>
    public static char What(uint id, bool hostile, string says)
    {
        if (Known.TryGetValue(id, out var k)) return k;
        var does = Does(says);
        return hostile && (does is 'b' or ' ') && Lands.IsMatch(says.ToLowerInvariant()) ? 'd' : does;
    }

    /// <summary>What an action's description says first: damages, heals, protects or boosts. A space if it's none of those.</summary>
    public static char Does(string says)
    {
        var t = says.ToLowerInvariant();
        return Words.Select(w => (w.What, At: w.Says.Match(t))).Where(x => x.At.Success).OrderBy(x => x.At.Index).Select(x => x.What).FirstOrDefault(' ');
    }

    private static unsafe bool Learned(uint link)
    {
        if (link == 0) return true;
        try { return UIState.Instance() == null || UIState.Instance()->IsUnlockLinkUnlockedOrQuestCompleted(link); }
        catch { return true; }
    }
}
