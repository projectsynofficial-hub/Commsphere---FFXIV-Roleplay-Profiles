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
        HandGlow.Tick();
        var now = DateTime.UtcNow;
        if (Following.Now is { Done: false } on && (now - counted).TotalSeconds is > 0 and < 1 and var gone) on.Played += gone;
        counted = now;
        if (Lit is not { } t) return;
        if (!gave && (now - touched).TotalSeconds > 0.35) { gave = true; Vitals.Rest(); Crew.Rest(false); }
        if (!asked && (now - touched).TotalSeconds > 0.7)
        {
            asked = true;
            if (Following.Now is { Done: false, Quest: not null } p) UI.SaveMenu.Ask(p); else Light();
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
    /// <param name="tell">So that everybody you're on it with saves as well.</param>
    public static void Save(QuestProgress p, int over, bool tell = true)
    {
        var s = Of(p);
        if (over >= 0 && over < p.Files().Count) p.Files()[over] = s;
        else { if (p.Files().Count >= Most) p.Files().RemoveAt(0); p.Files().Add(s); }
        Plugin.Config.Save();
        if (tell && Crew.Shares(p)) Crew.Rest(true);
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

    /// <summary>Back to how it was. With others, whoever's leading takes everyone back.</summary>
    public static bool Can(QuestProgress p) => p is { Done: false, Quest: not null } && p.Files().Count > 0 && (!Crew.Shares(p) || Crew.Lead);
    public static void Load(QuestProgress p, int which)
    {
        if (!Can(p) || which < 0 || which >= p.Files().Count || p.Files()[which].Step >= p.Quest!.Data.Steps.Count) return;
        var from = p.Step;
        Back(p, p.Files()[which]);
        Vitals.Rest();
        if (Crew.Shares(p)) { Crew.Step(from, p.Step); Crew.Rest(false); }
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

    private static (string Path, int Number)? heard;
    private static bool sought, letsGo;
    /// <summary>Attuning has a sound of its own, which comes with the movement. This is for when it hasn't one for letting go, or you've put your own in the battle music folder, called save.</summary>
    private static unsafe void Chime(Vector3 from)
    {
        if (!Plugin.Config.Sounds || Plugin.Config.SoundVolume <= 0) return;
        if (BattleMusic.File("save") != null) { Sfx.PlayBuiltIn("save"); return; }
        try
        {
            if (!sought) { sought = true; heard = Seek(); }
            if (letsGo) return;
            var all = FFXIVClientStructs.FFXIV.Client.Sound.SoundManager.Instance();
            if (heard is { } h && all != null)
            {
                all->PlaySound(h.Path, 1, 0, from.X, from.Y, from.Z, 1, 0, (uint)h.Number, true, FFXIVClientStructs.FFXIV.Client.Sound.SoundVolumeCategory.BypassVolumeRules, false, -1, false, false, true, false);
                return;
            }
        }
        catch (Exception e) { Plugin.Log.Warning(e, "Commsphere save point: its sound"); heard = null; }
        Sfx.PlayBuiltIn("save");
    }

    // what connecting to an aetheryte sounds like. It isn't part of the movement: the game starts it along with the attuning bar
    private const string Connects = "sound/vfx/etc/se_vfx_etc_etelight_start.scd";
    private static unsafe FFXIVClientStructs.FFXIV.Client.Sound.SoundData* hum;
    private static Vector3 humAt;
    /// <summary>Your hand's gone up to it.</summary>
    internal static unsafe void Connect(Vector3 from)
    {
        Disconnect();
        if (HandGlow.Start() && HandGlow.Sings) return;
        if (!Plugin.Config.Sounds || Plugin.Config.SoundVolume <= 0) return;
        try
        {
            var all = FFXIVClientStructs.FFXIV.Client.Sound.SoundManager.Instance();
            if (all == null || !Plugin.Dm.FileExists(Connects)) { Plugin.Log.Information("Commsphere save point: the connecting sound isn't there"); return; }
            hum = all->PlaySound(Connects, 1, 0, from.X, from.Y, from.Z, 1, 0, 0, true, FFXIVClientStructs.FFXIV.Client.Sound.SoundVolumeCategory.BypassVolumeRules, false, -1, false, false, true, false);
            humAt = from;
            Plugin.Log.Information($"Commsphere save point: connecting, {(hum == null ? "but the game didn't play it" : "with its sound")}");
        }
        catch (Exception e) { hum = null; Plugin.Log.Warning(e, "Commsphere save point: the connecting sound"); }
    }
    /// <summary>And it's come away again. The game keeps these to use over, so it's only stopped if it's still the same one.</summary>
    internal static unsafe void Disconnect()
    {
        HandGlow.Stop();
        var s = hum;
        hum = null;
        if (s == null) return;
        try { if (s->IsActive && s->PosX == humAt.X && s->PosY == humAt.Y && s->PosZ == humAt.Z && s->SoundNumber == 0) s->Stop(300); }
        catch (Exception e) { Plugin.Log.Debug("Commsphere save point: " + e.Message); }
    }

    private static (string Path, int Number)? Seek()
    {
        var found = new List<(string Path, int Number, string Of)>();
        void Add(string path, int number, string of) { path = path.ToLowerInvariant(); if (found.All(f => f.Path != path || f.Number != number) && Plugin.Dm.FileExists(path)) found.Add((path, number, of)); }
        void From(AnimationTimes? x, string of)
        {
            if (x == null) return;
            foreach (var (effect, _) in x.Shows) if (Plugin.Dm.FileExists(effect) && Plugin.Dm.GetFile(effect)?.Data is { } b) foreach (var (p, n) in Heard(b)) Add(p, n, $"{of}, {effect}");
            for (var i = 0; i < x.Sounds.Length; i++) Add(x.Sounds[i].Path, i < x.Numbers.Length ? x.Numbers[i] : 0, of);
        }
        // its timeline, and the one that's kept with the movement itself
        void Of(uint timeline)
        {
            if (!Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>().TryGetRow(timeline, out var row)) return;
            var key = row.Key.ExtractText();
            From(AnimationFile.For((ushort)timeline, Plugin.Ot.LocalPlayer?.ObjectIndex ?? 0), key);
            var pap = $"chara/human/c0101/animation/a0001/bt_common/{key}.pap";
            if (Plugin.Dm.FileExists(pap) && Plugin.Dm.GetFile(pap)?.Data is { } b) From(AnimationFile.Embedded(b), key + " movement");
        }
        Of(171);
        letsGo = found.Count > 0;
        Of(169);
        Of(170);
        Plugin.Log.Information($"Commsphere save point: attuning sounds like {(found.Count == 0 ? "nothing" : string.Join(", ", found.Select(f => $"{f.Path} {f.Number} ({f.Of})")))}{(letsGo ? "" : ", with nothing for letting go")}");
        var n = found.Count;
        foreach (var id in new uint[] { 5, 6 }) if (Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(id, out var a)) Of(a.AnimationEnd.RowId);     // Teleport, Return
        return found.Count > n ? (found[n].Path, found[n].Number) : found.Count > 0 ? (found[0].Path, found[0].Number) : null;
    }

    // the sounds an effect makes: each of its emitters can name a file and which sound in it
    internal static List<(string, int)> Heard(byte[] b)
    {
        var got = new List<(string, int)>();
        string? name = null;
        int? number = null;
        void Done() { if (name != null) got.Add((name, number ?? 0)); (name, number) = (null, null); }
        for (var i = 0; i + 8 < b.Length; i++)
        {
            if (b[i + 1] != 'N' || b[i + 2] != 'd' || b[i + 3] != 'S') continue;
            var size = BitConverter.ToInt32(b, i + 4);
            if (b[i] == 'm' && size is > 5 and < 260 && i + 8 + size <= b.Length) { if (name != null) Done(); name = System.Text.Encoding.ASCII.GetString(b, i + 8, size).TrimEnd('\0'); if (!name.EndsWith(".scd")) name = null; }
            else if (b[i] == 'o' && size == 4 && i + 12 <= b.Length) { if (number != null) Done(); number = BitConverter.ToInt32(b, i + 8); }
        }
        Done();
        return got;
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

    internal static void Dispose() { Clear(); Disconnect(); HandGlow.Dispose(); sphere.Off(); ours.Off(); }

    /// <summary>The aethernet shards there are in the game, by where they stand. Every city not named here has the first.</summary>
    public static readonly (string Name, string Look)[] Shards = [("Eorzean", Shard("001_04a")), ("Kugane", Shard("005_01g")), ("Crystarium", Shard("007_02a")), ("Tuliyollal", Shard("014_02a")), ("Solution Nine", Shard("013_02a"))];
    private static string Shard(string n) => $"p:bgcommon/world/aet/shared/for_bg/sgbg_w_aet_{n}.sgb";

    /// <summary>A piece of the game's scenery by its own name, which has to look like one.</summary>
    public static bool Allowed(string look) => System.Text.RegularExpressions.Regex.IsMatch(look, @"^p:bg(common)?/[a-z0-9_/]{1,120}\.(sgb|mdl)$");
}
