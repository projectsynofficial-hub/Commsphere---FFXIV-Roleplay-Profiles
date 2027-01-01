using System.Numerics;
using Lumina.Data.Files;
using Lumina.Data.Parsing.Layer;
using Lumina.Excel.Sheets;

namespace Commsphere;

/// <summary>Where somebody was in a quest when they last saved.</summary>
public class QuestSave
{
    public int Step { get; set; }
    public List<int> Cleared { get; set; } = [];
    public List<int> Met { get; set; } = [];
    public List<int> Found { get; set; } = [];
    public long At { get; set; }
    public string Where { get; set; } = "";
}

/// <summary>
/// Save points. A quest's maker puts them down; touching one gives you back your HP and MP, and you can save there. Your place in
/// a quest is always kept, so what a save's for is going back: a wrong choice, or a stage that went badly.
/// </summary>
public static class Saves
{
    public const double Rises = 1.7, Asks = 1.15;          // how long the light takes, and when it asks about saving
    public static bool Is(QuestThing t) => t.Act == "save";

    /// <summary>Every save point in a quest. They're there from start to finish, whichever stage they were put on.</summary>
    public static IEnumerable<QuestThing> All(WsItem? q) => q == null ? [] : q.Data.Steps.SelectMany(s => s.Things).Where(Is);

    public static QuestThing? Lit { get; private set; }     // the one that's been touched
    public static bool Asking { get; private set; }
    private static DateTime at;
    private static bool gave;
    public static double Age => Lit == null ? 99 : (DateTime.UtcNow - at).TotalSeconds;

    internal static void Touch(QuestThing t)
    {
        (Lit, at, gave, Asking) = (t, DateTime.UtcNow, false, false);
        Sfx.PlayBuiltIn("save", 1);
    }

    /// <summary>Every frame.</summary>
    internal static void Tick(Vector3 me)
    {
        if (Lit is not { } t) return;
        if (!gave && Age > 0.45)
        {
            gave = true;
            Vitals.Rest();
            Subtitles.Say("", "HP and MP restored.", t.Name);
        }
        if (Age > Asks && !Asking && Age < Asks + 0.5) { Asking = Following.Now is { Done: false } p && !Crew.Shares(p); if (!Asking && Age > Rises) Close(); }
        var spot = Things.Spot(t, me.Y);
        if (Asking && Vector2.Distance(new(spot.X, spot.Z), new(me.X, me.Z)) > 7) Close();
        if (!Asking && Age > Rises + 0.6) Lit = null;
    }

    public static void Close() { Asking = false; if (Lit != null) at = DateTime.UtcNow.AddSeconds(-Rises - 0.2); }
    internal static void Clear() => (Lit, Asking) = (null, false);

    /// <summary>Here, as it is now.</summary>
    public static void Save()
    {
        if (Following.Now is not { Done: false, Quest: { } q } p) { Close(); return; }
        p.Saved = Of(p);
        p.Saved.Where = Lit?.Name.Trim() is { Length: > 0 } n ? Workshop.Fill(n) : RpMap.ZoneName(Plugin.Cs.TerritoryType);
        if (!p.Test) Plugin.Config.Save();
        Sfx.Request(Sfx.Kind.Confirm);
        Subtitles.Title("Saved", $"{Workshop.Fill(q.Name)}, stage {p.Step + 1} of {q.Data.Steps.Count}");
        Close();
    }

    public static QuestSave Of(QuestProgress p)
    {
        var here = p.MetAt == p.Step;
        return new() { Step = p.Step, Cleared = [.. p.Cleared], Met = here ? [.. p.Met] : [], Found = here ? [.. p.Found] : [], At = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
    }

    /// <summary>Back to how it was. With others the group's place in it is everybody's, so that's only for a quest you're on by yourself.</summary>
    public static bool Can(QuestProgress p) => p is { Done: false, Saved: { } s, Quest: { } q } && s.Step < q.Data.Steps.Count && !Crew.Shares(p);
    public static void Load(QuestProgress p)
    {
        if (!Can(p)) return;
        Back(p);
        Vitals.Rest();
        Cast.Clear();
        if (!p.Test) Plugin.Config.Save();
        Following.Moved();
        Subtitles.Title("Back to your save", $"{Workshop.Fill(p.Quest!.Name)}, stage {p.Step + 1} of {p.Quest.Data.Steps.Count}");
    }
    public static void Back(QuestProgress p)
    {
        var s = p.Saved!;
        (p.Step, p.Cleared, p.MetAt, p.Met, p.Found) = (s.Step, [.. s.Cleared], s.Step, [.. s.Met], [.. s.Found]);
        p.Arrived = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }
    public static string Says(QuestSave s, WsItem q) => $"Stage {s.Step + 1}, {Workshop.Fill(q.Data.Steps.ElementAtOrDefault(s.Step)?.Title ?? "")}. Saved {DateTimeOffset.FromUnixTimeMilliseconds(s.At).LocalDateTime:d MMM, HH:mm}{(s.Where != "" ? " at " + s.Where : "")}.";

    // ---------- what they look like ----------

    public const string Mini = "y22";                       // the miniature aetheryte

    private const string Theirs = "/general/0022/", Ours = "/general/csph/", Tag = "Commsphere save sphere";
    /// <summary>A save sphere mod put in here is used for its model. It's given a place of its own, so nothing in the game is swapped for it.</summary>
    public static string Folder => Path.Combine(Plugin.Pi.GetPluginConfigDirectory(), "Save sphere");
    private static DateTime looked;
    private static volatile Dictionary<string, string>? files;
    private static string pack = "";
    private static bool on, broken, unpacking;
    private static int turn;
    /// <summary>There's a model of your own to use, and it changes when that does. Empty without one.</summary>
    public static string Mine
    {
        get
        {
            if (DateTime.UtcNow > looked) { looked = DateTime.UtcNow.AddSeconds(4); try { Look(); } catch (Exception e) { on = false; Plugin.Log.Debug("Commsphere save sphere: " + e.Message); } }
            return on && !broken ? "own" + turn : "";
        }
    }
    public static bool Waiting => pack != "" && !on && !broken;
    public static bool Has(string path) => files?.ContainsKey(path) == true;
    public static string Swap(string path) => path.Replace(Theirs, Ours);
    internal static void Broke() { if (broken) return; broken = true; Plugin.Log.Warning("Commsphere save sphere: that model couldn't be read, so it's drawn instead"); }

    private static void Look()
    {
        if (unpacking) return;
        var f = Directory.Exists(Folder) ? new DirectoryInfo(Folder).GetFiles("*.pmp").OrderByDescending(x => x.LastWriteTimeUtc).FirstOrDefault() : null;
        var key = f == null ? "" : $"{f.Name}|{f.Length}|{f.LastWriteTimeUtc.Ticks}";
        if (key != pack)
        {
            Off();
            (pack, files, broken) = (key, null, false);
            if (f == null) return;
            unpacking = true;
            Task.Run(() =>
            {
                try { files = Unpack(f.FullName, Path.Combine(Folder, "model", $"{f.LastWriteTimeUtc.Ticks:x}")); }
                catch (Exception e) { broken = true; Plugin.Log.Warning(e, "Commsphere save sphere: that file couldn't be opened"); }
                unpacking = false;
                looked = default;
            });
            return;
        }
        if (files is not { Count: > 0 } have || broken) return;
        var one = have.Keys.First(k => k.EndsWith(".mdl"));
        bool There() => Path.IsPathRooted(Plugin.Pi.GetIpcSubscriber<string, string>("Penumbra.ResolveDefaultPath").InvokeFunc(one));
        if (There()) { if (!on) turn++; on = true; return; }
        var r = Plugin.Pi.GetIpcSubscriber<string, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryModAll.V5").InvokeFunc(Tag, have, "", 0);
        var was = on;
        on = There();
        if (on && !was) turn++;
        Plugin.Log.Information($"Commsphere save sphere: {have.Count} files, Penumbra said {r}, {(on ? "ready" : "not there")}");
    }

    // only its models and what's on them, each under the new place, and with what they name in each other changed to match
    private static Dictionary<string, string> Unpack(string from, string to)
    {
        var got = new Dictionary<string, string>();
        using var zip = System.IO.Compression.ZipFile.OpenRead(from);
        long all = 0;
        foreach (var e in zip.Entries)
        {
            var n = e.FullName.Replace('\\', '/').ToLowerInvariant();
            if (n.IndexOf("bgcommon/", StringComparison.Ordinal) is not (>= 0 and var at)) continue;
            var game = Swap(n[at..]);
            if (!System.Text.RegularExpressions.Regex.IsMatch(game, @"^bgcommon/hou/outdoor/general/csph/[a-z0-9_/]{1,100}\.(mdl|mtrl|tex)$") || got.Count >= 60 || (all += e.Length) > 200_000_000) continue;
            using var m = new MemoryStream();
            using (var o = e.Open()) o.CopyTo(m);
            var b = m.ToArray();
            if (!game.EndsWith(".tex"))
            {
                var (old, now) = (System.Text.Encoding.ASCII.GetBytes(Theirs), System.Text.Encoding.ASCII.GetBytes(Ours));
                for (var i = b.AsSpan().IndexOf(old); i >= 0; i = b.AsSpan().IndexOf(old)) now.CopyTo(b, i);
            }
            var file = Path.Combine(to, game.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            if (!File.Exists(file) || new FileInfo(file).Length != b.Length) File.WriteAllBytes(file, b);
            got[game] = file;
        }
        if (!got.Keys.Any(k => k.EndsWith(".mdl"))) throw new InvalidDataException("there's no save sphere model in it");
        return got;
    }

    private static void Off()
    {
        if (!on) return;
        on = false;
        try { Plugin.Pi.GetIpcSubscriber<string, int, int>("Penumbra.RemoveTemporaryModAll.V5").InvokeFunc(Tag, 0); } catch { }
    }
    internal static void Dispose() { Clear(); Off(); }

    private static volatile List<(string Name, string Look)>? shards;
    private static bool reading;
    /// <summary>
    /// Every aethernet shard the game has. A town's map marks where each of them is and what it's made of. Ones that don't say what
    /// they're made of are whatever stands at the most of that town's marks. Null until it's done.
    /// </summary>
    public static List<(string Name, string Look)>? Shards()
    {
        if (shards != null || reading) return shards;
        reading = true;
        Task.Run(() =>
        {
            var found = new Dictionary<(string Look, bool Great), List<string>>();
            try
            {
                var sheet = Plugin.Dm.GetExcelSheet<Aetheryte>();
                foreach (var town in sheet.Where(a => a.AethernetName.RowId > 0 && a.Territory.RowId > 1).GroupBy(a => a.Territory.RowId))
                {
                    if (town.First().Territory.ValueNullable is not { } t || t.Bg.ExtractText() is not { Length: > 0 } bg || bg.LastIndexOf('/') is not (> 0 and var cut)) continue;
                    var name = t.PlaceName.Value.Name.ExtractText().Split(" - ")[0];
                    var things = new List<(uint Id, string Path, Vector3 At)>();
                    var marks = new List<(bool Great, uint Of, Vector3 At)>();
                    foreach (var part in new[] { "bg", "planmap", "planevent", "planner", "planlive" })
                        try
                        {
                            if (Plugin.Dm.GetFile<LgbFile>($"bg/{bg[..cut]}/{part}.lgb") is not { } f) continue;
                            foreach (var l in f.Layers) foreach (var i in l.InstanceObjects)
                            {
                                var at = new Vector3(i.Transform.Translation.X, i.Transform.Translation.Y, i.Transform.Translation.Z);
                                if (i.Object is LayerCommon.AetheryteInstanceObject a) marks.Add((sheet.GetRowOrDefault(a.ParentData.BaseId)?.IsAetheryte == true, a.BoundInstanceID, at));
                                else if ((i.Object is LayerCommon.SharedGroupInstanceObject g ? g.AssetPath : i.Object is LayerCommon.BGInstanceObject b ? b.AssetPath : null)?.ToLowerInvariant() is { Length: > 0 } path && Allowed("p:" + path)) things.Add((i.InstanceId, path, at));
                            }
                        }
                        catch (Exception e) { Plugin.Log.Information($"Commsphere quest: {bg}/{part}: {e.Message}"); }
                    void Add(string path, bool great) { if (!found.TryGetValue(("p:" + path, great), out var l)) found[("p:" + path, great)] = l = []; if (!l.Contains(name)) l.Add(name); }
                    foreach (var kind in marks.GroupBy(m => m.Great))
                    {
                        var bound = kind.Select(m => things.FirstOrDefault(x => x.Id == m.Of && m.Of != 0).Path).Where(x => x != null).Distinct().ToList();
                        var near = kind.SelectMany(m => things.Where(x => Vector3.Distance(x.At, m.At) < 3).Select(x => x.Path).Distinct()).GroupBy(x => x).OrderByDescending(x => x.Count() + (x.Key.Contains("aet") ? 0.5 : 0)).Select(x => (Path: x.Key, N: x.Count())).ToList();
                        if (bound.Count > 0) foreach (var x in bound) Add(x!, kind.Key);
                        else if (near.Count > 0 && (near[0].N > 1 || near[0].Path.Contains("aet"))) Add(near[0].Path, kind.Key);
                        Plugin.Log.Information($"Commsphere quest: {name}: {kind.Count()} {(kind.Key ? "aetheryte" : "shards")}, made of {string.Join(", ", bound)}; near them {string.Join(", ", near.Take(4).Select(x => $"{x.Path} x{x.N}"))}");
                    }
                    if (marks.Count == 0) Plugin.Log.Information($"Commsphere quest: {name}: no marks, {things.Count} things");
                    foreach (var x in things.Where(x => x.Path.Contains("aet")).GroupBy(x => x.Path))
                        if (found.Keys.All(k => k.Look != "p:" + x.Key)) Add(x.Key, x.Count() == 1);
                }
            }
            catch (Exception e) { Plugin.Log.Warning(e, "Commsphere quest: the list of aethernet shards"); }
            shards = [.. found.OrderBy(f => f.Key.Great).ThenBy(f => f.Value[0]).Select(f => ($"{(f.Key.Great ? "Aetheryte" : "Aethernet shard")}, {string.Join(", ", f.Value)}", f.Key.Look)).DistinctBy(f => f.Look)];
        });
        return null;
    }

    /// <summary>A piece of the game's scenery by its own name, which has to look like one.</summary>
    public static bool Allowed(string look) => System.Text.RegularExpressions.Regex.IsMatch(look, @"^p:bg(common)?/[a-z0-9_/]{1,120}\.(sgb|mdl)$");
}
