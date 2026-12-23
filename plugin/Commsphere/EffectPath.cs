using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Commsphere;

/// <summary>One stretch of something flying through the air: from here to there, in seconds and in yalms ahead of whoever threw it.</summary>
public readonly record struct Leg(float From, float To, Vector3 Start, Vector3 End);

/// <summary>
/// Where the things in an effect really go. Most effects are tied to the target, and the game takes those to it wherever it is.
/// Some have a path of their own, measured from whoever's doing it, and only look right with the target standing where that path
/// comes to a stop. This reads that path from the effect file.
/// </summary>
public static class EffectPath
{
    private const float Fps = 30;
    private const float Out = 3;       // how far something has to go to count as sent at someone

    /// <summary>Every stretch with a path of its own, in order. Empty if there are none.</summary>
    public static Leg[] Read(byte[] b, float begins)
    {
        var legs = new List<Leg>();
        foreach (var (start, life, s, g, h) in Flights(b))
        {
            if (Number(b, s, "BPT") != 0 || Number(b, g, "BPT") != 0 || One(b, s, "Pos") is not { } sp || One(b, g, "Pos") is not { } gp) continue;
            // both ends can move as it goes, so it's followed from key to key
            var way = Way(b, h);
            var times = Times(b, sp).Concat(Times(b, gp)).Concat(way is { } w ? Keys(b, w) : []).Append(0).Append(life).Where(t => t >= 0 && t <= life).Distinct().Order().ToList();
            Vector3 Where(int t) => Vector3.Lerp(Spot(b, sp, t), Spot(b, gp, t), Along(b, way, t, life));
            for (var i = 1; i < times.Count; i++)
                legs.Add(new Leg(begins + (start + times[i - 1]) / Fps, begins + (start + times[i]) / Fps, Where(times[i - 1]), Where(times[i])));
        }
        return [.. legs.OrderBy(l => l.From)];
    }

    /// <summary>The moments something sent from whoever's doing it gets to the target, wherever that is: the game takes these there itself.</summary>
    public static float[] Arrivals(byte[] b, float begins)
    {
        var hits = new List<float>();
        foreach (var (start, life, s, g, h) in Flights(b))
        {
            if (Number(b, s, "BPT") != 0 || Number(b, g, "BPT") != 1) continue;
            var way = Way(b, h);
            for (var t = 1; t <= life; t++)
                if (Along(b, way, t, life) >= 0.985f && Along(b, way, t - 1, life) < 0.985f) { hits.Add(begins + (start + t) / Fps); break; }
        }
        // several things flying together, a ball and its trail, are one arrival
        var each = new List<float>();
        foreach (var x in hits.Order()) if (each.Count == 0 || x - each[^1] > 0.2f) each.Add(x);
        return [.. each.Take(12)];
    }

    /// <summary>Everything that goes from a start to a goal: when, for how long, and the parts of the file that say where.</summary>
    private static IEnumerable<(int Start, int Life, (int, int) From, (int, int) To, (int, int) Whole)> Flights(byte[] b)
    {
        if (b.Length < 16 || Encoding.ASCII.GetString(b, 0, 4) != "XFVA" || Inside(b, 8, b.Length - 8) is not { } top) yield break;
        List<(int At, int Size)> lines = [], holds = [];
        (int At, int Size)? plan = null;
        foreach (var (name, at, size) in top)
            switch (name)
            {
                case "TmLn": lines.Add((at, size)); break;
                case "Bind": holds.Add((at, size)); break;
                case "Schd": plan ??= (at, size); break;
            }
        if (plan is not { } p || Last(b, p, "Item") is not { } items) yield break;
        // each list repeats the ones before it, so the last has them all
        foreach (var (start, line) in Pairs(b, items, "StTm", "TlNo"))
        {
            if (line < 0 || line >= lines.Count || Last(b, lines[line], "Item") is not { } part) continue;
            foreach (var (a, hold) in Pairs(b, part, "StTm", "BdNo"))
            {
                if (hold < 0 || hold >= holds.Count) continue;
                var h = holds[hold];
                if (Number(b, h, "BnVr") != 1 || One(b, h, "PrpS") is not { } s || One(b, h, "PrpG") is not { } g) continue;
                var life = Number(b, h, "Life") ?? 0;
                if (life is > 0 and < 3000) yield return (start + a, life, s, g, h);
            }
        }
    }

    private static (int At, int Size)? Way(byte[] b, (int, int) h) => One(b, h, "Data") is { } data ? One(b, data, "COF") : null;

    /// <summary>How much of the way it's gone.</summary>
    private static float Along(byte[] b, (int At, int Size)? way, int t, int life) => way is { } w && One(b, w, "Keys") is { Size: > 16 } ? Value(b, w, t) : (float)t / life;

    /// <summary>How far ahead the target should be: where the shortest of its trips out comes to a stop. 0 if it never really goes anywhere.</summary>
    public static float Room(Leg[] legs)
    {
        if (legs.Length == 0) return 0;
        float low = legs[0].Start.Z, high = low, room = 0;
        foreach (var z in legs.SelectMany(l => new[] { l.Start.Z, l.End.Z }))
        {
            if (z > high) { high = z; continue; }
            if (high - z >= 2 && high - low >= Out) { room = room == 0 ? high : Math.Min(room, high); low = high = z; }
            else if (z < low) low = high = z;
        }
        if (high - low >= Out) room = room == 0 ? high : Math.Min(room, high);
        return Math.Min(room, 25);
    }

    /// <summary>The moments it reaches something this far ahead, on its way out. Coming back through doesn't count.</summary>
    public static float[] Hits(Leg[] legs, float ahead)
    {
        var hits = new List<float>();
        var ready = true;
        foreach (var l in legs)
        {
            float a = l.Start.Z, z = l.End.Z;
            if (Math.Min(a, z) <= ahead * 0.6f && a <= z) ready = true;
            if (ready && a < ahead && z >= ahead)
            {
                var at = l.From + (l.To - l.From) * (ahead - a) / (z - a);
                if (hits.Count == 0 || at - hits[^1] > 0.2f) hits.Add(at);
                ready = false;
            }
            if (z <= ahead * 0.6f) ready = true;
        }
        return [.. hits.Take(12)];
    }

    // ---------- the file: names and sizes, one inside another ----------

    private static List<(string Name, int At, int Size)>? Inside(byte[] b, int at, int size)
    {
        var all = new List<(string, int, int)>();
        var end = at + size;
        while (at + 8 <= end)
        {
            var n = 4;
            while (n > 0 && b[at + n - 1] == 0) n--;
            var c = new char[n];
            for (var i = 0; i < n; i++) if (!char.IsAsciiLetterOrDigit(c[n - 1 - i] = (char)b[at + i])) return null;
            var s = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at + 4));
            if (s < 0 || s > end - at - 8) return null;
            all.Add((new string(c), at + 8, s));
            at += 8 + (s + 3) / 4 * 4;
        }
        return all;
    }

    private static (int At, int Size)? One(byte[] b, (int At, int Size) of, string name)
    {
        foreach (var (n, at, size) in Inside(b, of.At, of.Size) ?? []) if (n == name) return (at, size);
        return null;
    }

    private static (int At, int Size)? Last(byte[] b, (int At, int Size) of, string name)
    {
        (int, int)? last = null;
        foreach (var (n, at, size) in Inside(b, of.At, of.Size) ?? []) if (n == name) last = (at, size);
        return last;
    }

    private static int? Number(byte[] b, (int At, int Size) of, string name) => One(b, of, name) is { Size: >= 4 } x ? BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(x.At)) : null;

    private static IEnumerable<(int, int)> Pairs(byte[] b, (int At, int Size) of, string first, string second)
    {
        var f = 0;
        foreach (var (n, at, size) in Inside(b, of.At, of.Size) ?? [])
        {
            if (size < 4) continue;
            if (n == first) f = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at));
            else if (n == second) yield return (f, BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at)));
        }
    }

    private static IEnumerable<int> Keys(byte[] b, (int At, int Size) curve)
    {
        if (One(b, curve, "Keys") is not { } k) yield break;
        for (var i = 0; i < k.Size / 16; i++) yield return BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(k.At + i * 16));
    }

    private static IEnumerable<int> Times(byte[] b, (int At, int Size) pos) => new[] { "X", "Y", "Z" }.SelectMany(n => One(b, pos, n) is { } axis ? Keys(b, axis) : []);

    /// <summary>What a curve comes to at this frame.</summary>
    private static float Value(byte[] b, (int At, int Size) curve, int time)
    {
        if (One(b, curve, "Keys") is not { Size: >= 16 } k) return 0;
        float At(int i) => BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(k.At + i * 16 + 12));
        int When(int i) => BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(k.At + i * 16));
        var n = k.Size / 16;
        if (time <= When(0)) return At(0);
        for (var i = 1; i < n; i++)
            if (time <= When(i)) return When(i) == When(i - 1) ? At(i) : At(i - 1) + (At(i) - At(i - 1)) * (time - When(i - 1)) / (When(i) - When(i - 1));
        return At(n - 1);
    }

    private static Vector3 Spot(byte[] b, (int At, int Size) pos, int time)
    {
        float Axis(string name) => One(b, pos, name) is { } axis && Value(b, axis, time) is var v && float.IsFinite(v) ? v : 0;
        return new Vector3(Axis("X"), Axis("Y"), Axis("Z"));
    }
}
