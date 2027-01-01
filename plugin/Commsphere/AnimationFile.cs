using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace Commsphere;

/// <summary>What an animation's own timeline file says: when its blows land, when its last effect starts, and how long it is, in seconds.</summary>
public sealed record AnimationTimes(float[] Hits, float Peak, float Free, float Length)
{
    /// <summary>The sounds it plays and when each starts, for one that doesn't say when it lands.</summary>
    public (string Path, float At)[] Sounds { get; init; } = [];
    /// <summary>Which sound in each of those files it is: one file can hold a lot of them.</summary>
    public int[] Numbers { get; init; } = [];
    /// <summary>The effects it shows and when each starts.</summary>
    public (string Path, float At)[] Shows { get; init; } = [];
    /// <summary>Whatever it sends out along a path of its own.</summary>
    public Leg[] Flight { get; init; } = [];
    /// <summary>How far away that path needs the target to be; 0 when it doesn't matter.</summary>
    public float Room { get; init; }
    /// <summary>What it sends out goes to the target by itself, so it needs one, and how far off they are doesn't matter.</summary>
    public bool Homes { get; init; }
    /// <summary>It only says when the game counts it as landed, not when anything's seen to.</summary>
    public bool Loose { get; init; }
    /// <summary>The blows are only a guess: neither the timeline nor the sound says.</summary>
    public bool Guess { get; init; }
}

/// <summary>
/// Reads the timeline file behind an action. It lists every effect and sound with the frame it starts on, so the blows are known
/// exactly rather than watched for. If a mod replaces the file, Penumbra says where the replacement is and that one's read.
/// </summary>
public static class AnimationFile
{
    private static readonly Dictionary<string, AnimationTimes?> read = [];

    public static AnimationTimes? For(ushort timeline, int objectIndex, ushort body = 0, string beast = "")
    {
        if (timeline == 0) return null;
        try
        {
            if (!Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ActionTimeline>().TryGetRow(timeline, out var row)) return null;
            var key = row.Key.ExtractText();
            if (beast != "") key = key.Replace("[SKL_ID]", beast);
            if (key == "" || key.Contains('[')) return null;
            var game = $"chara/action/{key}.tmb";
            var path = Resolve(game, objectIndex);
            var own = Path.IsPathRooted(path) && File.Exists(path);
            var mark = own ? path + File.GetLastWriteTimeUtc(path).Ticks : path;      // an edited mod is read again
            var (moves, movesMark) = Movement(key, body, objectIndex);
            mark += "|" + movesMark;
            if (read.TryGetValue(mark, out var had)) return had;
            var bytes = own ? File.ReadAllBytes(path) : Plugin.Dm.GetFile(path)?.Data;
            var times = bytes == null ? null : Parse(bytes);
            if (times != null) times = Follow(times, moves, objectIndex);
            if (times is { Hits.Length: 0 }) times = Listen(times, key.StartsWith("emote"), objectIndex);
            read[mark] = times;
            Plugin.Log.Information($"Commsphere battle: {key}{(own ? " (modded)" : "")}: {(times == null ? "couldn't be read" : $"{times.Hits.Length} hits at {string.Join(", ", times.Hits.Select(h => h.ToString("0.00")))}, {times.Length:0.0} seconds{(times.Room > 0 ? $", from {times.Room:0.0} away" : "")}")}");
            return times;
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere battle: animation file: " + e.Message); return null; }
    }

    /// <summary>The movement file that goes with it, which can have effects of its own. Found the way the game does, for this kind of body.</summary>
    private static (string? Path, string Mark) Movement(string key, ushort body, int index)
    {
        if (body == 0) return (null, "");
        var set = key.Split('/').FirstOrDefault(x => x.StartsWith("bt_")) ?? "bt_common";
        foreach (var b in WinPoses.Bodies(body))
        {
            var path = Resolve($"chara/human/c{b:0000}/animation/a0001/{set}/{key}.pap", index);
            if (Path.IsPathRooted(path) && File.Exists(path)) return (path, path + File.GetLastWriteTimeUtc(path).Ticks);
            if (!Path.IsPathRooted(path) && Plugin.Dm.FileExists(path)) return (path, path);
        }
        return (null, "");
    }

    private static byte[]? Bytes(string game, int index)
    {
        var path = Resolve(game, index);
        return Path.IsPathRooted(path) && File.Exists(path) ? File.ReadAllBytes(path) : Plugin.Dm.GetFile(path)?.Data;
    }

    /// <summary>Where its effects go. If one has a path of its own, that says when it lands and how far off the target should be.</summary>
    private static AnimationTimes Follow(AnimationTimes x, string? moves, int index)
    {
        try
        {
            var shows = x.Shows.ToList();
            if (moves != null && (Path.IsPathRooted(moves) ? File.ReadAllBytes(moves) : Plugin.Dm.GetFile(moves)?.Data) is { Length: > 32 } pap && Embedded(pap) is { } more) shows.AddRange(more.Shows);
            Leg[] best = [];
            float room = 0;
            float[] gets = [];
            foreach (var (effect, at) in shows)
                if (!OnTarget.IsMatch(effect) && Bytes(effect, index) is { } bytes && EffectPath.Read(bytes, at) is { Length: > 0 } legs && EffectPath.Room(legs) is > 0 and var r && r > room) { best = legs; room = r; }
            if (room <= 0 && (x.Hits.Length == 0 || x.Loose))
                foreach (var (effect, at) in shows)
                    if (!OnTarget.IsMatch(effect) && Bytes(effect, index) is { } bytes && EffectPath.Arrivals(bytes, at) is { Length: > 0 } a && a.Length > gets.Length) gets = a;
            return gets.Length > 0 ? x with { Hits = gets, Homes = true, Loose = false } : room <= 0 ? x : x with { Flight = best, Room = room, Hits = EffectPath.Hits(best, room - 0.05f) is { Length: > 0 } hits ? hits : x.Hits };
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere battle: effect file: " + e.Message); return x; }
    }

    /// <summary>The timeline kept inside a movement file.</summary>
    public static AnimationTimes? Embedded(byte[] pap)
    {
        if (pap.Length < 32 || Encoding.ASCII.GetString(pap, 0, 4) != "pap ") return null;
        var at = BinaryPrimitives.ReadInt32LittleEndian(pap.AsSpan(22));
        return at <= 0 || at + 12 > pap.Length ? null : Parse(pap[at..]);
    }

    /// <summary>An emote never says when it lands, so its sound is asked instead: the loudest moment is the blow.</summary>
    private static AnimationTimes Listen(AnimationTimes x, bool emote, int index)
    {
        if (!emote) return x;
        foreach (var (sound, at) in x.Sounds)
            try
            {
                var path = Resolve(sound, index);
                var bytes = Path.IsPathRooted(path) && File.Exists(path) ? File.ReadAllBytes(path) : Plugin.Dm.GetFile(path)?.Data;
                if (bytes != null && SoundFile.Loudest(bytes) is { } loud && at + loud is > 0.2f and var hit && (x.Length < 0.5f || hit < x.Length)) return x with { Hits = [hit] };
            }
            catch (Exception e) { Plugin.Log.Debug("Commsphere battle: sound file: " + e.Message); }
        return x with { Hits = [Math.Clamp(x.Length * 0.6f, 0.3f, 20)], Guess = true };
    }

    public static string Resolve(string game, int index)
    {
        try { return Plugin.Pi.GetIpcSubscriber<string, int, string>("Penumbra.ResolveGameObjectPath").InvokeFunc(game, index) is { Length: > 0 } p ? Path.IsPathRooted(p) ? p : p.Replace('\\', '/') : game; }
        catch { return game; }       // no Penumbra: the game's own
    }

    // effects and sounds made for the target end in t: 2gb_ws_s01t0i.avfx, SE_VFX_Wep_Bgb_WS1_t.scd
    private static readonly Regex OnTarget = new(@"t\d[a-z]?\.avfx$|_t\d?\.scd$", RegexOptions.IgnoreCase);

    public static AnimationTimes? Parse(byte[] b)
    {
        if (b.Length < 12 || Encoding.ASCII.GetString(b, 0, 4) != "TMLB") return null;
        const float fps = 30;
        var count = I(8);
        int at = 12, length = 0, free = 0, peak = 0, lands = 0;
        var marks = new SortedSet<int>();
        var sounds = new List<(string, float)>();
        var numbers = new List<int>();
        var shows = new List<(string, float)>();
        for (var i = 0; i < count && at + 12 <= b.Length; i++)
        {
            var kind = Encoding.ASCII.GetString(b, at, 4);
            var size = I(at + 4);
            if (size < 8 || at + size > b.Length) break;
            int start = S(at + 10);
            switch (kind)
            {
                case "TMDH": if (size >= 16) length = S(at + 12); break;
                case "C011": lands = lands == 0 ? start : lands; break;       // when the game takes it as having landed
                case "C131": free = Math.Max(free, start); break;             // you can move again
                case "C067": marks.Add(start); break;                         // the target flinches
                case "C012" or "C063" when size >= 24:
                    peak = Math.Max(peak, start);
                    if (kind == "C012" && Text(at + 8 + I(at + 20)) is { Length: > 4 } seen) shows.Add((seen, start / fps));
                    if (kind == "C063" && Text(at + 8 + I(at + 20)) is { Length: > 4 } heard) { sounds.Add((heard, start / fps)); numbers.Add(size >= 28 ? I(at + 24) : 0); }
                    if (OnTarget.IsMatch(Text(at + 8 + I(at + 20)))) marks.Add(start);
                    break;
            }
            at += size;
        }
        // marks a few frames apart are one blow; one right at the start is a long sound with the blows inside it
        var hits = new List<int>();
        var last = -100;
        foreach (var m in marks.Where(m => m >= 4)) { if (m - last >= 6) hits.Add(m); last = m; }
        var loose = hits.Count == 0 && lands >= 4;
        if (loose) hits.Add(lands);
        if (length == 0) length = Math.Max(free, peak + 30);
        return new AnimationTimes(hits.Take(12).Select(h => h / fps).ToArray(), peak / fps, free / fps, length / fps) { Sounds = [.. sounds], Numbers = [.. numbers], Shows = [.. shows], Loose = loose };

        int I(int o) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(o));
        short S(int o) => BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(o));
        string Text(int o)
        {
            if (o < 0 || o >= b.Length) return "";
            var end = Array.IndexOf(b, (byte)0, o);
            return Encoding.ASCII.GetString(b, o, (end < 0 ? b.Length : end) - o);
        }
    }
}

/// <summary>Finds the loudest moment in one of the game's sound files (the plain compressed kind, which is what short effects use).</summary>
public static class SoundFile
{
    private static readonly int[] Steps = [230, 230, 230, 230, 307, 409, 512, 614, 768, 614, 512, 409, 307, 230, 230, 230];

    /// <summary>Seconds from the start, or null if it's quiet all through or another kind of file.</summary>
    public static float? Loudest(byte[] b)
    {
        if (b.Length < 0x60 || Encoding.ASCII.GetString(b, 0, 8) != "SEDBSSCF") return null;
        int head = U(0x0E), count = U(head + 4), table = I(head + 12);
        if (count < 1 || table <= 0) return null;
        var at = I(table);
        if (at <= 0 || at + 32 > b.Length) return null;
        int size = I(at), channels = I(at + 4), rate = I(at + 8), kind = I(at + 12), extra = I(at + 24);
        if (kind != 12 || channels is < 1 or > 2 || rate < 4000 || size <= 0) return null;
        int f = at + 32, block = U(f + 12), start = f + extra, end = Math.Min(b.Length, start + size), sets = U(f + 20);
        if (block < 7 * channels || sets is < 1 or > 64) return null;

        // how loud each hundredth of a second is
        var window = rate / 100;
        var loud = new List<double>();
        double sum = 0;
        var n = 0;
        int[] c1 = new int[2], c2 = new int[2], step = new int[2], s1 = new int[2], s2 = new int[2];
        void Heard(int v) { sum += (double)v * v; if (++n < window * channels) return; loud.Add(Math.Sqrt(sum / n)); sum = 0; n = 0; }
        for (var o = start; o + block <= end; o += block)
        {
            var p = o;
            for (var c = 0; c < channels; c++) { var k = Math.Min(b[p++], sets - 1); c1[c] = S(f + 22 + k * 4); c2[c] = S(f + 24 + k * 4); }
            for (var c = 0; c < channels; c++, p += 2) step[c] = S(p);
            for (var c = 0; c < channels; c++, p += 2) s1[c] = S(p);
            for (var c = 0; c < channels; c++, p += 2) s2[c] = S(p);
            for (var c = 0; c < channels; c++) Heard(s2[c]);
            for (var c = 0; c < channels; c++) Heard(s1[c]);
            var turn = 0;
            for (; p < o + block; p++)
                foreach (var bits in (ReadOnlySpan<int>)[b[p] >> 4, b[p] & 15])
                {
                    var v = Math.Clamp((s1[turn] * c1[turn] + s2[turn] * c2[turn]) / 256 + (bits >= 8 ? bits - 16 : bits) * step[turn], -32768, 32767);
                    s2[turn] = s1[turn]; s1[turn] = v;
                    step[turn] = Math.Max(16, Steps[bits] * step[turn] / 256);
                    Heard(v);
                    turn = (turn + 1) % channels;
                }
        }
        if (loud.Count == 0) return null;
        var top = loud.Max();
        return top < 300 ? null : loud.FindIndex(x => x >= top * 0.7) / 100f;

        int I(int o) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(o));
        int U(int o) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o));
        int S(int o) => BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(o));
    }
}
