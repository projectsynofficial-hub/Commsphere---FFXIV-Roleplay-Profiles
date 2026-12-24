namespace Commsphere;

/// <summary>
/// How somebody celebrates. The game has one victory pose with a different movement for every class, and picks by the weapon in
/// your hands. To have another class's, Penumbra is asked to hand over that one instead, for as long as the pose takes. Emotes
/// need nothing.
/// </summary>
public static class WinPoses
{
    /// <summary>Another class's pose rather than an emote: its job number, after this.</summary>
    public const uint Class = 3_000_000;
    private const ushort Own = 3779;         // emote/battle03
    private const string Tag = "Commsphere victory pose";
    private const int Over = 99;

    // each class's folder of movements, as the game's files name them
    private static readonly (uint Job, string Set)[] Sets =
    [
        (19, "bt_swd_sld"), (21, "bt_2ax_emp"), (32, "bt_2sw_emp"), (37, "bt_2gb_emp"), (24, "bt_stf_sld"), (28, "bt_2bk_emp"), (33, "bt_2gl_emp"), (40, "bt_2ff_emp"),
        (20, "bt_clw_clw"), (22, "bt_2sp_emp"), (30, "bt_dgr_dgr"), (34, "bt_2kt_emp"), (39, "bt_2km_emp"), (41, "bt_bld_bld"), (23, "bt_2bw_emp"), (31, "bt_2gn_emp"), (38, "bt_chk_chk"),
        (25, "bt_jst_sld"), (27, "bt_2bk_emp"), (35, "bt_2rp_emp"), (42, "bt_brs_plt"), (36, "bt_rod_emp"), (43, "bt_axe_sld"),
    ];

    private static List<(uint Job, string Name)>? list;

    /// <summary>The classes that have one.</summary>
    public static List<(uint Job, string Name)> Classes()
    {
        if (list != null) return list;
        list = [];
        foreach (var (job, set) in Sets)
            if (Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().TryGetRow(job, out var j) && j.Name.ExtractText() is { Length: > 0 } n && Plugin.Dm.FileExists(File("c0101", set)) | Plugin.Dm.FileExists(File("c0201", set)))
                list.Add((job, System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(n)));
        list = list.OrderBy(x => x.Name).ToList();
        return list;
    }

    public static string NameOf(uint win) => win == 0 ? "Your class's own" : win >= Class ? Classes().FirstOrDefault(c => c.Job == win - Class).Name ?? "Your class's own" : Cues.EmoteName(win - Move.Emote);

    private static string File(string body, string set) => $"chara/human/{body}/animation/a0001/{set}/emote/battle03.pap";

    private static string SetOf(uint job)
    {
        // a class has its job's
        if (Sets.All(s => s.Job != job)) job = Sets.FirstOrDefault(s => Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().TryGetRow(s.Job, out var j) && j.ClassJobParent.RowId == job).Job;
        return Sets.FirstOrDefault(s => s.Job == job).Set ?? "";
    }

    /// <summary>The animation to play for this choice, and whether it's an emote.</summary>
    public static (ushort Timeline, bool Emote) For(uint win) =>
        win is >= Move.Emote and < Class && Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.Emote>().TryGetRow(win - Move.Emote, out var e) && e.ActionTimeline.Count > 0 && e.ActionTimeline[0].RowId is > 0 and < ushort.MaxValue and var id ? ((ushort)id, true) : (Own, false);

    // ---------- borrowing ----------

    private static readonly Dictionary<string, string> lent = [];
    private static DateTime until = DateTime.MaxValue;

    /// <summary>Has somebody's pose be another class's, a moment before it's played. False if it can't be done.</summary>
    public static bool Borrow(uint win, uint job, ushort body)
    {
        if (win < Class) return true;
        string from = SetOf(win - Class), to = SetOf(job);
        if (from == "" || to == "" || body == 0) return false;
        if (from == to) return true;
        // the game goes from your own body to the ones it's modelled on until it finds a file
        foreach (var b in new[] { body, (ushort)(body / 100 % 2 == 0 ? 201 : 101), (ushort)101 }.Distinct())
        {
            var want = new[] { b, (ushort)(b / 100 % 2 == 0 ? 201 : 101), (ushort)101 }.Select(x => File($"c{x:0000}", from)).FirstOrDefault(Plugin.Dm.FileExists);
            if (want != null) lent.TryAdd(File($"c{b:0000}", to), want);
        }
        if (lent.Count == 0) return false;
        try
        {
            var r = Plugin.Pi.GetIpcSubscriber<string, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryModAll.V5").InvokeFunc(Tag, new Dictionary<string, string>(lent), "", Over);
            until = DateTime.UtcNow.AddSeconds(14);
            Plugin.Log.Information($"Commsphere battle: victory pose {to} -> {from} for c{body:0000}, Penumbra said {r}");
            return r == 0;
        }
        catch (Exception e) { lent.Clear(); Plugin.Log.Information("Commsphere battle: another class's victory pose needs Penumbra: " + e.Message); return false; }
    }

    public static void Tick() { if (DateTime.UtcNow > until) Return(); }

    public static void Return()
    {
        until = DateTime.MaxValue;
        if (lent.Count == 0) return;
        lent.Clear();
        try { Plugin.Pi.GetIpcSubscriber<string, int, int>("Penumbra.RemoveTemporaryModAll.V5").InvokeFunc(Tag, Over); }
        catch (Exception e) { Plugin.Log.Debug("Commsphere battle: " + e.Message); }
    }

    public static bool Penumbra
    {
        get { try { return Plugin.Pi.InstalledPlugins.Any(p => p.InternalName == "Penumbra" && p.IsLoaded); } catch { return false; } }
    }
}
