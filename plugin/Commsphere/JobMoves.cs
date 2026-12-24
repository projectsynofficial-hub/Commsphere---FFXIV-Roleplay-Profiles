using FFXIVClientStructs.FFXIV.Client.Game.UI;
using ActionRow = Lumina.Excel.Sheets.Action;

namespace Commsphere;

/// <summary>One of your job's own actions, as a battle move.</summary>
public sealed record JobMove(uint Id, string Name, MoveKind Kind, int Level, int Cost, bool Usual, MoveSetup Default, bool SelfOnly = false, bool Area = false);

/// <summary>
/// What your current job can really do, read from the game: every weaponskill, ability and spell you've learned. The ones that
/// do something a battle has a use for are in by default. What each does comes from the game's own description of it.
/// </summary>
public static class JobMoves
{
    private static (uint Job, int Level) from;
    private static List<JobMove> list = [];

    // jobs whose spells are white magic, and bringing someone back isn't a heal
    private static readonly HashSet<uint> Healers = [6, 24, 28, 33, 40];
    private static readonly HashSet<uint> Raises = [125, 173, 3603, 7523, 24287];

    public static List<JobMove> Mine()
    {
        if (Plugin.Ot.LocalPlayer is not { } me) return [];
        var key = (me.ClassJob.RowId, (int)me.Level);
        if (key == from) return list;
        from = key;
        list = [];
        try
        {
            var parent = me.ClassJob.Value.ClassJobParent.RowId;
            var says = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ActionTransient>(Dalamud.Game.ClientLanguage.English);
            foreach (var a in Plugin.Dm.GetExcelSheet<ActionRow>())
            {
                if (!a.IsPlayerAction || a.IsPvP || a.ClassJobLevel == 0 || a.ClassJobLevel > key.Item2 || a.AnimationEnd.RowId is 0 or > 60000) continue;
                if (a.ClassJob.RowId != key.Item1 && a.ClassJob.RowId != parent) continue;
                if (a.ActionCategory.RowId is not (2 or 3 or 4) || Raises.Contains(a.RowId) || !Learned(a.UnlockLink.RowId)) continue;
                var name = a.Name.ExtractText();
                if (name == "" || list.Any(x => x.Name == name)) continue;
                list.Add(Read(a.RowId, name, a.ActionCategory.RowId, a.ClassJobLevel, a.CanTargetHostile, a.CanTargetSelf, a.CanTargetParty, a.Range, a.EffectRange, a.Recast100ms, Healers.Contains(key.Item1), says.TryGetRow(a.RowId, out var w) ? w.Description.ExtractText() : "", Wide(a)));
            }
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere battle: couldn't read your job's actions"); }
        list = list.OrderBy(x => x.Kind).ThenBy(x => x.Level).ToList();
        return list;
    }

    /// <summary>It's a circle, a cone, a line or the like in the game, rather than for one target.</summary>
    public static bool Wide(ActionRow a) => a.CastType is not (0 or 1) && a.EffectRange > 0;

    public static bool Wide(uint action) => action is > 0 and < Move.Emote && Plugin.Dm.GetExcelSheet<ActionRow>().TryGetRow(action, out var a) && Wide(a);

    public static JobMove Read(uint id, string name, uint category, int level, bool hostile, bool self, bool party, int range, int area, int recast, bool healer, string says = "", bool wide = false)
    {
        var kind = category switch { 3 => MoveKind.Skill, 2 => healer || party && !hostile ? MoveKind.White : MoveKind.Black, _ => MoveKind.Special };
        var strikes = hostile || self && !party && range == 0 && area is > 0 and <= 10;    // the last is a swing all around you
        var heals = !strikes && party && category == 2;
        var known = strikes || heals;
        var does = Does(says);
        if (does != ' ') (strikes, heals, known) = (does == 'd', does == 'h', true);
        var boosts = !strikes && !heals && does != 'p';
        // a stance or a set-up for something else has nothing to do here, so it's left for you to tick
        if (boosts && does != 'b') known = false;
        var weight = !strikes && !heals ? 0 : recast >= 300 ? 2 : 1;
        var cost = kind == MoveKind.Skill && level <= 1 ? 0 : category switch { 3 => weight == 2 ? 8 : 3, 2 => weight == 2 ? 10 : 5, _ => weight != 1 ? 8 : 5 };
        // the kind ones have to say they're for the party: some only mark out the ground you stand on
        var all = wide && (strikes || says.Contains("party", StringComparison.OrdinalIgnoreCase));
        if (all && cost > 0) cost += strikes ? 2 : 4;
        return new JobMove(id, name, kind, level, cost, known, new MoveSetup
        {
            Heals = heals,
            Shields = !strikes && !heals && !boosts,
            Boosts = boosts,
            Weight = weight,
            FromAfar = range > 5 || !strikes || category == 2,
            Use = known,
            Ver = 2,
        }, !strikes && !party && !all, all);
    }

    private static readonly (char What, System.Text.RegularExpressions.Regex Says)[] Words =
    [
        ('d', new(@"delivers an? [\w\s-]*attack|deals [\w\s,-]*damage|to fight your target")),
        ('h', new(@"restores? [\w\s',]*\bhp\b|cure potency|healing over time|grants regen")),
        ('p', new(@"reduc(es|ing) [\w\s]*damage|barrier|impervious|preventing most attacks|nullif(y|ies)|parry rate|absorbs damage")),
        ('b', new(@"increases? damage dealt|cartridges|gauge by|critical hit rate|direct hit rate|recast time|restores [\w\s%]*\bmp\b|without mp cost")),
    ];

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
