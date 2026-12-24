namespace Commsphere;

/// <summary>
/// How somebody celebrates. The game has one victory pose with a different movement for every class, and picks by the weapon in
/// your hands. To have another class's, or another class's attacks, Penumbra is asked to hand over that movement while it's
/// needed. Emotes need nothing.
/// </summary>
public static class WinPoses
{
    /// <summary>Another class's pose rather than an emote: its job number, after this.</summary>
    public const uint Class = 3_000_000;
    private const ushort Own = 3779;         // emote/battle03
    private const string Pose = "emote/battle03";
    private const string Tag = "Commsphere battles";
    private const int Over = 1_000_000;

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
            if (Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().TryGetRow(job, out var j) && j.Name.ExtractText() is { Length: > 0 } n && (Find(101, set, Pose) ?? Find(201, set, Pose)) != null)
                list.Add((job, System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(n)));
        list = list.OrderBy(x => x.Name).ToList();
        return list;
    }

    public static string NameOf(uint win) => win == 0 ? "Your class's own" : win >= Class ? Classes().FirstOrDefault(c => c.Job == win - Class).Name ?? "Your class's own" : Cues.EmoteName(win - Move.Emote);

    private static string SetOf(uint job)
    {
        // a class has its job's
        if (Sets.All(s => s.Job != job)) job = Sets.FirstOrDefault(s => Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().TryGetRow(s.Job, out var j) && j.ClassJobParent.RowId == job).Job;
        return Sets.FirstOrDefault(s => s.Job == job).Set ?? "";
    }

    // Once somebody's done their pose the game keeps hold of it and never asks for the file again, so swapping that does nothing.
    // Each class's comes in under the name of another animation instead. These are looked for with the weapon in hand, as the pose
    // itself is, and leave it there: ones from story scenes, then a few emotes that use it
    private static readonly ushort[] Armed =
    [
        5637, 5632, 5633, 5634, 5635, 5636, 5501, 1050, 5521, 5534, 5631, 5682, 5684, 5685, 5687, 5688, 5690, 4244, 5706, 5753, 4261, 5742, 5743, 5745, 5747, 5748, 5758,
        9037, 995, 1042, 1064, 4264, 5726, 9050, 5584, 5600, 13363, 13364, 13365, 3778,
    ];
    // and these put it away, so they're only for when there's nothing else
    private static readonly ushort[] Carriers = [8171, 8173, 8175, 8177, 8139, 8154, 8155, 6254, 6256, 6255, 8105, 4816, 640, 641, 13361, 13362, 13352, 8195, 8119, 8120, 8095, 5795, 5797, 4806, 4808, 9087, 13370, 13368, 8169, 8167, 3186, 3165, 3166, 3167, 3168];

    private static string KeyOf(ushort timeline) => Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>().TryGetRow(timeline, out var r) ? r.Key.ExtractText() : "";

    // which class's pose is coming in as what, for each class that's borrowing; the one longest unused goes first when they run out
    private static readonly Dictionary<(string Own, string Want), (ushort As, long Used)> taken = [];
    private static long uses;

    /// <summary>The animation a class's pose comes in as, for somebody of this class and body, and the folder it's looked for in. 0 if there isn't one.</summary>
    private static (ushort As, string Set) Carrier(string own, string want, ushort body)
    {
        if (own != "" && Armed.Where(c => Find(body, own, KeyOf(c)) != null).ToList() is { Count: > 0 } can)
        {
            if (!taken.TryGetValue((own, want), out var t) || !can.Contains(t.As))
            {
                var used = taken.Where(x => x.Key.Own == own).ToList();
                t.As = can.FirstOrDefault(c => used.All(x => x.Value.As != c));
                if (t.As == 0)
                {
                    var old = used.Where(x => can.Contains(x.Value.As)).MinBy(x => x.Value.Used);
                    taken.Remove(old.Key);
                    t.As = old.Value.As;
                }
            }
            taken[(own, want)] = (t.As, ++uses);
            return (t.As, own);
        }
        var at = Sets.Select(s => s.Set).Distinct().ToList().IndexOf(want);
        return (at < 0 ? (ushort)0 : Carriers.Where(c => Find(body, "bt_common", KeyOf(c)) != null).Skip(at).FirstOrDefault(), "bt_common");
    }

    /// <summary>The animation to play for this choice, and whether it's an emote.</summary>
    public static (ushort Timeline, bool Emote) For(uint win, uint job, ushort body)
    {
        if (win is >= Move.Emote and < Class && Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.Emote>().TryGetRow(win - Move.Emote, out var e) && e.ActionTimeline.Count > 0 && e.ActionTimeline[0].RowId is > 0 and < ushort.MaxValue and var id) return ((ushort)id, true);
        if (win >= Class && SetOf(win - Class) is { Length: > 0 } set && set != SetOf(job) && Carrier(SetOf(job), set, body) is { As: > 0 } c && lent.Values.Any(l => l.ContainsKey(PathOf(body, c.Set, KeyOf(c.As))))) return (c.As, false);
        return (Own, false);
    }

    // ---------- borrowing ----------

    // The game looks for every one of a class's movements in the folder for the weapon you're holding. A dark knight's swing isn't
    // in the gunbreaker's, so nothing moves; the victory pose is, so it's always your own. Penumbra can say it's there after all.
    // by Penumbra collection, so it's only for whoever needs it
    private static readonly Dictionary<Guid, Dictionary<string, string>> lent = [];
    private static readonly HashSet<Guid> added = [];
    private static DateTime until = DateTime.MaxValue;

    // Whose movements a body uses when it has none of its own. The women's battle ones are mostly kept with the miqo'te's
    public static IEnumerable<ushort> Bodies(ushort body) => (body == 1201 ? new ushort[] { 1201, 1101, 101 } : body / 100 % 2 == 0 ? [body, 801, 201, 101] : [body, 101]).Distinct();

    /// <summary>
    /// The same movement from another folder, under the name of every body's, since which of them the game goes to is up to it:
    /// each gets its own if there is one, or else what this body would use.
    /// </summary>
    private static Dictionary<string, string> Everyone(ushort body, string set, string key, string from, string file)
    {
        var usual = Find(body, from, file);
        var all = new Dictionary<string, string>();
        if (usual == null) return all;
        for (ushort b = 101; b <= 1801; b += 100) all[PathOf(b, set, key)] = PathOf(b, from, file) is var p && Plugin.Dm.FileExists(p) ? p : usual;
        return all;
    }
    private static string PathOf(ushort body, string set, string key) => $"chara/human/c{body:0000}/animation/a0001/{set}/{key}.pap";
    private static string? Find(ushort body, string set, string key) => Bodies(body).Select(b => PathOf(b, set, key)).FirstOrDefault(Plugin.Dm.FileExists);

    /// <summary>
    /// Makes sure somebody of this class has the movement for an animation, whatever class it belongs to. True if it's theirs
    /// already or could be borrowed.
    /// </summary>
    public static bool Lend(ushort timeline, int index, uint job, ushort body)
    {
        if (timeline == 0 || body == 0) return true;
        var key = KeyOf(timeline);
        var own = SetOf(job);
        if (key == "" || key.Contains('[') || own == "" || Find(body, own, key) != null || Find(body, "bt_common", key) != null) return true;
        var set = Sets.Select(s => s.Set).Distinct().FirstOrDefault(s => Find(body, s, key) != null);
        if (set == null) { Plugin.Log.Information($"Commsphere battle: no movement of its own for {key}, c{body:0000}"); return true; }
        return Put(index, $"{key} for {own} from {set}, c{body:0000}", Everyone(body, own, key, set, key));
    }

    /// <summary>Gets somebody ready to celebrate this way, a moment before they do. False if it can't be done.</summary>
    public static bool Ready(uint win, int index, uint job, ushort body)
    {
        if (win < Class) return true;
        string own = SetOf(job), want = SetOf(win - Class);
        if (want == own) return true;
        if (want == "" || body == 0 || Carrier(own, want, body) is not { As: > 0 } c) return false;
        var key = KeyOf(c.As);
        var files = Everyone(body, c.Set, key, want, Pose);
        files[$"chara/action/{key}.tmb"] = $"chara/action/{Pose}.tmb";
        return Put(index, $"victory pose {want} for {own} as {key} in {c.Set}, c{body:0000}", files);
    }

    private static bool Put(int index, string what, Dictionary<string, string> files)
    {
        until = DateTime.UtcNow.AddSeconds(20);
        try
        {
            var (_, _, c) = Plugin.Pi.GetIpcSubscriber<int, (bool, bool, (Guid Id, string))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(index);
            if (!lent.TryGetValue(c.Id, out var have)) lent[c.Id] = have = [];
            var fresh = false;
            foreach (var (path, file) in files) if (have.GetValueOrDefault(path) != file) { have[path] = file; fresh = true; }
            if (!fresh && added.Contains(c.Id)) return true;
            Listen();
            var r = Plugin.Pi.GetIpcSubscriber<string, Guid, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryMod.V5").InvokeFunc(Tag, c.Id, new Dictionary<string, string>(have), "", Over);
            if (r == 0) added.Add(c.Id);
            Plugin.Log.Information($"Commsphere battle: {what}: Penumbra said {r}; " + string.Join(", ", files.Where(f => Path.GetExtension(f.Key) == ".tmb" || new[] { "c0101", "c0201", "c0801" }.Any(f.Key.Contains)).Select(f => $"{f.Key} is now {AnimationFile.Resolve(f.Key, index)}")));
            return r == 0;
        }
        catch (Exception e) { lent.Clear(); added.Clear(); Plugin.Log.Information("Commsphere battle: another class's movements need Penumbra: " + e.Message); return false; }
    }

    /// <summary>For as long as a battle's on.</summary>
    public static void Hold() { if (added.Count > 0) until = DateTime.UtcNow.AddSeconds(20); }

    public static void Tick() { if (DateTime.UtcNow > until) Return(); }

    public static void Return()
    {
        until = DateTime.MaxValue;
        lent.Clear();
        foreach (var c in added)
            try { Plugin.Pi.GetIpcSubscriber<string, Guid, int, int>("Penumbra.RemoveTemporaryMod.V5").InvokeFunc(Tag, c, Over); }
            catch (Exception e) { Plugin.Log.Debug("Commsphere battle: " + e.Message); }
        added.Clear();
    }

    // ---------- listening ----------

    private static bool listening;
    private static int heard;

    /// <summary>Which movements the game really asks for while something's borrowed, and what it's given. In the log, to go by.</summary>
    private static void Listen()
    {
        heard = 0;
        if (listening) return;
        try { Plugin.Pi.GetIpcSubscriber<nint, string, string, object>("Penumbra.GameObjectResourcePathResolved").Subscribe(Heard); listening = true; }
        catch (Exception e) { Plugin.Log.Debug("Commsphere battle: " + e.Message); }
    }

    private static void Heard(nint who, string asked, string given)
    {
        if (until == DateTime.MaxValue || heard > 40 || !asked.EndsWith(".pap") || asked.Contains("/resident/")) return;
        heard++;
        Plugin.Log.Information($"Commsphere battle: the game asked for {asked}" + (asked == given ? "" : $" and got {given}"));
    }

    public static void Dispose()
    {
        Return();
        if (!listening) return;
        listening = false;
        try { Plugin.Pi.GetIpcSubscriber<nint, string, string, object>("Penumbra.GameObjectResourcePathResolved").Unsubscribe(Heard); } catch { }
    }

    public static bool Penumbra
    {
        get { try { return Plugin.Pi.InstalledPlugins.Any(p => p.InternalName == "Penumbra" && p.IsLoaded); } catch { return false; } }
    }
}
