using System.Numerics;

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
    public uint Place { get; set; }
    public string Name { get; set; } = "";
    public double Played { get; set; }
}

/// <summary>
/// Save points. A quest's maker puts them down; touching one gives you back your HP and MP, and you can save there. Your place in
/// a quest is always kept, so what a save's for is going back: a wrong choice, or a stage that went badly.
/// </summary>
public static class Saves
{
    public const double Rises = 1.7;                        // how long the light takes
    public const int Most = 30;
    public static bool Is(QuestThing t) => t.Act == "save";

    /// <summary>Every save point in a quest. They're there from start to finish, whichever stage they were put on.</summary>
    public static IEnumerable<QuestThing> All(WsItem? q) => q == null ? [] : q.Data.Steps.SelectMany(s => s.Things).Where(Is);

    public static QuestThing? Lit { get; private set; }     // the one that's been touched
    private static DateTime touched, at;
    private static bool gave, asked, lit;
    /// <summary>How long its light's been up. It comes once you're done with it.</summary>
    public static double Age => Lit == null || !lit ? 99 : (DateTime.UtcNow - at).TotalSeconds;

    internal static void Touch(QuestThing t) => (Lit, touched, gave, asked, lit) = (t, DateTime.UtcNow, false, false, false);

    private static DateTime counted;
    /// <summary>Every frame.</summary>
    internal static void Tick(Vector3 me)
    {
        var now = DateTime.UtcNow;
        if (Following.Now is { Done: false } on && (now - counted).TotalSeconds is > 0 and < 1 and var gone) on.Played += gone;
        counted = now;
        if (Lit is not { } t) return;
        if (!gave && (now - touched).TotalSeconds > 0.35) { gave = true; Vitals.Rest(); }
        if (!asked && (now - touched).TotalSeconds > 0.7)
        {
            asked = true;
            if (Following.Now is { Done: false, Quest: not null } p && !Crew.Shares(p)) UI.SaveMenu.Ask(p); else Light();
        }
        var spot = Things.Spot(t, me.Y);
        if (UI.SaveMenu.Open && !lit && Vector2.Distance(new(spot.X, spot.Z), new(me.X, me.Z)) > 7) { UI.SaveMenu.Shut(); Light(); }
        if (lit && Age > Rises + 0.6) Lit = null;
    }

    private static void Light()
    {
        if (lit || Lit is not { } t) return;
        (lit, at) = (true, DateTime.UtcNow);
        Chime(Things.Spot(t, Plugin.Ot.LocalPlayer?.Position.Y ?? 0));
        Subtitles.Say("", "HP and MP restored.", t.Name);
    }

    public static void Close() { if (asked) Light(); }
    internal static void Clear() { Lit = null; UI.SaveMenu.Shut(); }

    /// <summary>Here, as it is now, as a new file or over one of the others.</summary>
    public static void Save(QuestProgress p, int over)
    {
        var s = Of(p);
        if (over >= 0 && over < p.Saves.Count) p.Saves[over] = s;
        else { if (p.Saves.Count >= Most) p.Saves.RemoveAt(0); p.Saves.Add(s); }
        if (!p.Test) Plugin.Config.Save();
    }

    public static QuestSave Of(QuestProgress p)
    {
        var here = p.MetAt == p.Step;
        return new()
        {
            Step = p.Step, Cleared = [.. p.Cleared], Met = here ? [.. p.Met] : [], Found = here ? [.. p.Found] : [], At = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Played = p.Played,
            Where = RpMap.ZoneName(Plugin.Cs.TerritoryType), Place = Plugin.Cs.TerritoryType, Name = UI.BattleSetupWindow.Mine().Name,
        };
    }

    /// <summary>Back to how it was. With others the group's place in it is everybody's, so that's only for a quest you're on by yourself.</summary>
    public static bool Can(QuestProgress p) => p is { Done: false, Saves.Count: > 0, Quest: not null } && !Crew.Shares(p);
    public static void Load(QuestProgress p, int which)
    {
        if (!Can(p) || which < 0 || which >= p.Saves.Count || p.Saves[which].Step >= p.Quest!.Data.Steps.Count) return;
        Back(p, p.Saves[which]);
        Vitals.Rest();
        Cast.Clear();
        if (!p.Test) Plugin.Config.Save();
        Following.Moved();
    }
    public static void Back(QuestProgress p, QuestSave s)
    {
        (p.Step, p.Cleared, p.MetAt, p.Met, p.Found) = (s.Step, [.. s.Cleared], s.Step, [.. s.Met], [.. s.Found]);
        if (s.Played > 0) p.Played = s.Played;
        p.Arrived = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    // ---------- what it sounds like ----------

    private static string? heard;
    private static bool sought;
    /// <summary>The game's own sound for going by aetheryte, from wherever its Teleport keeps it. Yours instead, if the battle music folder has one called save.</summary>
    private static unsafe void Chime(Vector3 from)
    {
        if (!Plugin.Config.Sounds || Plugin.Config.SoundVolume <= 0) return;
        if (BattleMusic.File("save") != null) { Sfx.PlayBuiltIn("save"); return; }
        try
        {
            if (!sought) { sought = true; heard = Seek(); }
            var all = FFXIVClientStructs.FFXIV.Client.Sound.SoundManager.Instance();
            if (heard != null && all != null)
            {
                all->PlaySound(heard, 1, 0, from.X, from.Y, from.Z, 1, 0, 0, true, FFXIVClientStructs.FFXIV.Client.Sound.SoundVolumeCategory.BypassVolumeRules, false, -1, false, false, true, false);
                return;
            }
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere save point: its sound"); heard = null; }
        Sfx.PlayBuiltIn("save");
    }

    private static string? Seek()
    {
        var found = new List<string>();
        var index = Plugin.Ot.LocalPlayer?.ObjectIndex ?? 0;
        void Add(IEnumerable<string> more) { foreach (var m in more.Select(x => x.ToLowerInvariant())) if (!found.Contains(m) && Plugin.Dm.FileExists(m)) found.Add(m); }
        void From(ushort timeline)
        {
            if (timeline == 0 || AnimationFile.For(timeline, index) is not { } x) return;
            Add(x.Sounds.Select(s => s.Path));
            // and the ones its effects make
            foreach (var (effect, _) in x.Shows)
                if (Plugin.Dm.GetFile(effect)?.Data is { } b) Add(System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(b), @"sound/[A-Za-z0-9_/]{3,120}\.scd").Select(m => m.Value));
        }
        foreach (var id in new uint[] { 5, 6 })                 // Teleport, Return
            if (Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(id, out var a))
            {
                From((ushort)a.AnimationEnd.RowId);
                From((ushort)(a.AnimationStart.ValueNullable?.Name.RowId ?? 0));
                if (a.VFX.ValueNullable?.VFX.ValueNullable?.Location.ExtractText() is { Length: > 0 } v && Plugin.Dm.GetFile($"vfx/common/eff/{v}.avfx")?.Data is { } b)
                    Add(System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(b), @"sound/[A-Za-z0-9_/]{3,120}\.scd").Select(m => m.Value));
            }
        foreach (var id in new ushort[] { 172, 173, 174 }) From(id);
        Plugin.Log.Information($"Commsphere save point: sounds the game has for it: {string.Join(", ", found)}");
        return found.FirstOrDefault(f => f.Contains("tele") || f.Contains("warp") || f.Contains("aeth")) ?? found.FirstOrDefault();
    }

    // ---------- what they look like ----------

    public const string Mini = "y22";                       // the miniature aetheryte

    /// <summary>Commsphere's own sphere, asked for by name. There's no such file in the game: it's a place to put it.</summary>
    public const string Ours = "p:bgcommon/commsphere/sphere.sgb";

    private static string Folder => Path.Combine(Plugin.Pi.GetPluginConfigDirectory(), "Save sphere");
    private static readonly Model sphere = new("csph", "a", () => Comes("save sphere.model"));
    private static readonly Model ours = new("csp2", "b", () => Comes("commsphere.model"));
    private static string Comes(string name) => Path.Combine(Plugin.Pi.AssemblyLocation.DirectoryName ?? "", "Models", name) is var f && File.Exists(f) ? f : "";

    /// <summary>What's put down for one of these looks: a model with a name that changes when it does, or "orb" when it has to be drawn.</summary>
    public static string Shape(string look)
    {
        if (look != "orb" && look != Ours) return look;
        return (look == "orb" ? sphere : ours).Name is { Length: > 0 } n ? n : "orb";
    }
    /// <summary>One of the two sphere models, by what Shape calls it.</summary>
    internal static Model? Which(string shape) => shape.StartsWith("own a") ? sphere : shape.StartsWith("own b") ? ours : null;

    /// <summary>A sphere model. It's given a place of its own in the game's files through Penumbra, so nothing that's there is swapped for it.</summary>
    internal sealed class Model(string place, string mark, Func<string> where)
    {
        private const string Aetheryte = "/general/0022/", Packed = "/general/csph/";
        private readonly string here = $"/general/{place}/", tag = $"Commsphere save sphere {mark}";
        private volatile Dictionary<string, string>? files;
        private DateTime looked;
        private string pack = "";
        private bool on, broken, unpacking;
        private int turn;

        public string Name
        {
            get
            {
                if (DateTime.UtcNow > looked) { looked = DateTime.UtcNow.AddSeconds(4); try { Look(); } catch (Exception e) { on = false; Plugin.Log.Debug("Commsphere save sphere: " + e.Message); } }
                return on && !broken ? $"own {mark}{turn}" : "";
            }
        }
        /// <summary>Where this has one of the miniature aetheryte's pieces, or the same again if it hasn't.</summary>
        public string Of(string path) => path.Replace(Aetheryte, here) is var p && files?.ContainsKey(p) == true ? p : path;
        public void Broke() { if (broken) return; broken = true; Plugin.Log.Warning($"Commsphere save sphere {mark}: that model couldn't be read"); }

        private void Look()
        {
            if (unpacking) return;
            var from = where();
            var time = from == "" ? 0 : Directory.Exists(from) ? Directory.GetLastWriteTimeUtc(from).Ticks : File.GetLastWriteTimeUtc(from).Ticks;
            var key = $"{from}|{time}";
            if (key != pack)
            {
                Off();
                (pack, files, broken) = (key, null, false);
                if (from == "") return;
                unpacking = true;
                Task.Run(() =>
                {
                    try { files = Unpack(from, Path.Combine(Folder, "model", $"{mark}{(uint)from.ToLowerInvariant().Aggregate(7, (a, c) => a * 31 + c):x}{time:x}")); Plugin.Log.Information($"Commsphere save sphere {mark}: using {Path.GetFileName(from)}"); }
                    catch (Exception e) { broken = true; Plugin.Log.Warning(e, $"Commsphere save sphere {mark}: that one couldn't be opened"); }
                    unpacking = false;
                    looked = default;
                });
                return;
            }
            if (files is not { Count: > 0 } have || broken) return;
            var one = have.Keys.First(k => k.EndsWith(".mdl"));
            bool There() => Path.IsPathRooted(Plugin.Pi.GetIpcSubscriber<string, string>("Penumbra.ResolveDefaultPath").InvokeFunc(one));
            if (There()) { if (!on) turn++; on = true; return; }
            var r = Plugin.Pi.GetIpcSubscriber<string, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryModAll.V5").InvokeFunc(tag, have, "", 0);
            var was = on;
            on = There();
            if (on && !was) turn++;
            Plugin.Log.Information($"Commsphere save sphere {mark}: {have.Count} files, Penumbra said {r}, {(on ? "ready" : "not there")}");
        }

        // only its models and what's on them, each under the new place, and with what they name in each other changed to match
        private Dictionary<string, string> Unpack(string from, string to)
        {
            var got = new Dictionary<string, string>();
            using var zip = Directory.Exists(from) ? null : System.IO.Compression.ZipFile.OpenRead(from);
            var inside = zip != null ? zip.Entries.Select(x => (Name: x.FullName, Size: x.Length, Open: (Func<Stream>)x.Open)) : new DirectoryInfo(from).EnumerateFiles("*", SearchOption.AllDirectories).Select(x => (Name: Path.GetRelativePath(from, x.FullName), Size: x.Length, Open: (Func<Stream>)x.OpenRead));
            long all = 0;
            foreach (var e in inside)
            {
                var n = e.Name.Replace('\\', '/').ToLowerInvariant();
                if (n.IndexOf("bgcommon/", StringComparison.Ordinal) is not (>= 0 and var at)) continue;
                var game = n[at..].Replace(Aetheryte, here).Replace(Packed, here);
                if (!System.Text.RegularExpressions.Regex.IsMatch(game, $@"^bgcommon/hou/outdoor{here}[a-z0-9_/]{{1,100}}\.(mdl|mtrl|tex)$") || got.Count >= 60 || (all += e.Size) > 200_000_000) continue;
                using var m = new MemoryStream();
                using (var o = e.Open()) o.CopyTo(m);
                var b = m.ToArray();
                if (!game.EndsWith(".tex"))
                    foreach (var old in new[] { Aetheryte, Packed }.Where(x => x != here).Select(System.Text.Encoding.ASCII.GetBytes))
                        for (var i = b.AsSpan().IndexOf(old); i >= 0; i = b.AsSpan().IndexOf(old)) System.Text.Encoding.ASCII.GetBytes(here).CopyTo(b, i);
                var file = Path.Combine(to, game.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                if (!File.Exists(file) || new FileInfo(file).Length != b.Length) File.WriteAllBytes(file, b);
                got[game] = file;
            }
            if (!got.Keys.Any(k => k.EndsWith(".mdl"))) throw new InvalidDataException("there's no save sphere model in it");
            return got;
        }

        public void Off()
        {
            if (!on) return;
            on = false;
            try { Plugin.Pi.GetIpcSubscriber<string, int, int>("Penumbra.RemoveTemporaryModAll.V5").InvokeFunc(tag, 0); } catch { }
        }
    }

    internal static void Dispose() { Clear(); sphere.Off(); ours.Off(); }

    /// <summary>The aethernet shards there are in the game, by where they stand. Every city not named here has the first.</summary>
    public static readonly (string Name, string Look)[] Shards = [("Eorzean", Shard("001_04a")), ("Kugane", Shard("005_01g")), ("Crystarium", Shard("007_02a")), ("Tuliyollal", Shard("014_02a")), ("Solution Nine", Shard("013_02a"))];
    private static string Shard(string n) => $"p:bgcommon/world/aet/shared/for_bg/sgbg_w_aet_{n}.sgb";

    /// <summary>A piece of the game's scenery by its own name, which has to look like one.</summary>
    public static bool Allowed(string look) => System.Text.RegularExpressions.Regex.IsMatch(look, @"^p:bg(common)?/[a-z0-9_/]{1,120}\.(sgb|mdl)$");
}
