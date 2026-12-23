using System.Globalization;
using System.Numerics;

namespace Commsphere.UI;

/// <summary>
/// Finds the face in a picture, so a small tile can show someone's eyes instead of the top of their hair.
/// It runs two ready-made face models, both kept in Faces: one for drawn faces (lbpcascade_animeface, by nagadomi, MIT)
/// and one for realistic ones (Puttemans, Ergun and Goedeme, KU Leuven, BSD). No pictures leave this PC.
/// </summary>
public static class FaceFinder
{
    private sealed record Weak(int Feature, int[] Set, float In, float Out);
    private sealed record Stage(float Pass, Weak[] Weaks);
    private sealed record Model(int Size, Stage[] Stages, (int X, int Y, int W, int H)[] Features);

    private static Model? drawn, real;
    private static readonly object gate = new();

    /// <summary>Where the eyes are and how wide a close-up should be, in pixels of the picture.</summary>
    public readonly record struct Face(float X, float Y, float Width);

    private static Model Read(string file)
    {
        // a compact copy of the model: window size; then features; then stages
        var n = new Queue<string>(File.ReadAllText(file).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        int I() => int.Parse(n.Dequeue(), CultureInfo.InvariantCulture);
        float F() => float.Parse(n.Dequeue(), CultureInfo.InvariantCulture);
        var size = I();
        var features = new (int, int, int, int)[I()];
        for (var i = 0; i < features.Length; i++) features[i] = (I(), I(), I(), I());
        var stages = new Stage[I()];
        for (var i = 0; i < stages.Length; i++)
        {
            var pass = F();
            var weaks = new Weak[I()];
            for (var j = 0; j < weaks.Length; j++)
            {
                var f = I();
                var set = new int[8];
                for (var k = 0; k < 8; k++) set[k] = I();
                weaks[j] = new Weak(f, set, F(), F());
            }
            stages[i] = new Stage(pass, weaks);
        }
        return new Model(size, stages, features);
    }

    /// <summary>
    /// The clearest face in a grey picture (rows of brightness), or null. `strict` is for searching a picture closely, where
    /// folds and knees start to look like faces: only a sure one, in the upper part.
    /// </summary>
    public static Face? Find(byte[] grey, int w, int h, string folder, bool strict = false)
    {
        lock (gate)
        {
            drawn ??= Read(Path.Combine(folder, "drawn.txt"));
            real ??= Read(Path.Combine(folder, "real.txt"));
        }
        var a = Best(Scan(drawn, grey, w, h), out var va);
        var b = Best(Scan(real, grey, w, h), out var vb);
        // the drawn model boxes the whole head, eyes a little above the middle; the other one the features only, eyes near the top
        var fa = new Face(a.X + a.Z * 0.5f, a.Y + a.Z * 0.39f, a.Z * 0.98f);
        var fb = new Face(b.X + b.Z * 0.5f, b.Y + b.Z * 0.20f, b.Z * 2.25f);
        var agree = va >= 2 && vb >= 2 && MathF.Abs(fa.X - fb.X) < fa.Width * 0.35f && MathF.Abs(fa.Y - fb.Y) < fa.Width * 0.35f;
        if (strict) return va >= 8 && fa.Y < h * 0.6f ? fa : agree && va + vb >= 8 && fa.Y < h * 0.6f ? fa : null;
        if (agree) return new Face((fa.X + fb.X) / 2, (fa.Y + fb.Y) / 2, (fa.Width + fb.Width) / 2);
        if (va >= 4 && va >= vb) return fa;
        if (vb >= 5) return fb;
        return va >= 4 ? fa : null;
    }

    private static List<Vector3> Scan(Model m, byte[] grey, int w, int h)
    {
        var hits = new List<Vector3>();
        for (var scale = 1f; ; scale *= 1.1f)
        {
            int sw = (int)(w / scale), sh = (int)(h / scale);
            if (sw < m.Size || sh < m.Size) break;
            // shrink, then sums over every rectangle from the corner
            var sum = new int[(sw + 1) * (sh + 1)];
            for (var y = 0; y < sh; y++)
            {
                var row = 0;
                var fy = Math.Min(h - 1.001f, (y + 0.5f) * h / sh - 0.5f); if (fy < 0) fy = 0;
                int y0 = (int)fy, y1 = Math.Min(h - 1, y0 + 1);
                var ty = fy - y0;
                for (var x = 0; x < sw; x++)
                {
                    var fx = Math.Min(w - 1.001f, (x + 0.5f) * w / sw - 0.5f); if (fx < 0) fx = 0;
                    int x0 = (int)fx, x1 = Math.Min(w - 1, x0 + 1);
                    var tx = fx - x0;
                    row += (int)((grey[y0 * w + x0] * (1 - tx) + grey[y0 * w + x1] * tx) * (1 - ty) + (grey[y1 * w + x0] * (1 - tx) + grey[y1 * w + x1] * tx) * ty + 0.5f);
                    sum[(y + 1) * (sw + 1) + x + 1] = sum[y * (sw + 1) + x + 1] + row;
                }
            }
            var step = scale < 2 ? 2 : 1;
            for (var y = 0; y <= sh - m.Size; y += step)
                for (var x = 0; x <= sw - m.Size; x += step)
                    if (Passes(m, sum, sw + 1, x, y))
                        hits.Add(new Vector3(x * scale, y * scale, m.Size * scale));
        }
        return hits;
    }

    private static bool Passes(Model m, int[] s, int stride, int ox, int oy)
    {
        foreach (var stage in m.Stages)
        {
            var total = 0f;
            foreach (var weak in stage.Weaks)
            {
                var (fx, fy, fw, fh) = m.Features[weak.Feature];
                int x = ox + fx, y = oy + fy;
                int Cell(int cx, int cy)
                {
                    int a = (y + cy * fh) * stride + x + cx * fw, b = a + fh * stride;
                    return s[b + fw] - s[b] - s[a + fw] + s[a];
                }
                var c = Cell(1, 1);
                var code = (Cell(0, 0) >= c ? 128 : 0) | (Cell(1, 0) >= c ? 64 : 0) | (Cell(2, 0) >= c ? 32 : 0) | (Cell(2, 1) >= c ? 16 : 0)
                         | (Cell(2, 2) >= c ? 8 : 0) | (Cell(1, 2) >= c ? 4 : 0) | (Cell(0, 2) >= c ? 2 : 0) | (Cell(0, 1) >= c ? 1 : 0);
                total += (weak.Set[code >> 5] & 1 << (code & 31)) != 0 ? weak.In : weak.Out;
            }
            if (total < stage.Pass - 1e-5f) return false;
        }
        return true;
    }

    /// <summary>Hits that overlap count as votes for one face; the face with the most wins.</summary>
    private static Vector3 Best(List<Vector3> hits, out int votes)
    {
        var groups = new List<(Vector3 Sum, int N)>();
        foreach (var r in hits)
        {
            var i = groups.FindIndex(g =>
            {
                var a = g.Sum / g.N;
                var d = 0.25f * Math.Min(a.Z, r.Z);
                return Math.Abs(a.X - r.X) < d && Math.Abs(a.Y - r.Y) < d && Math.Abs(a.X + a.Z - r.X - r.Z) < d && Math.Abs(a.Y + a.Z - r.Y - r.Z) < d;
            });
            if (i < 0) groups.Add((r, 1)); else groups[i] = (groups[i].Sum + r, groups[i].N + 1);
        }
        votes = 0;
        var best = Vector3.Zero;
        foreach (var (sum, n) in groups) if (n > votes) { votes = n; best = sum / n; }
        return best;
    }
}
