using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The screen breaking as a battle starts. It takes a picture of your screen, cracks it with a white flash, holds for a
/// beat, then lets the pieces go from one side to the other over black, and the battle fades in behind.
/// </summary>
public static class GlassBreak
{
    private sealed record Shard(Vector2 A, Vector2 B, Vector2 C, float Leaves, float Spin, float Flip, Vector2 Drift);

    // seconds, measured from battle openings
    private const float FlashFor = 0.35f, Breaks = 0.6f, Sweep = 0.75f, Falls = 0.7f, Fades = 2.1f, Ends = 2.7f;

    private static readonly List<Shard> shards = [];
    private static IDalamudTextureWrap? shot;
    private static Task<IDalamudTextureWrap>? taking;
    private static DateTime start;
    private static bool on, begun;

    public static void Start()
    {
        Stop();
        on = true;
        begun = false;
        start = DateTime.UtcNow;
        Cut();
        try { taking = Plugin.Tp.CreateFromImGuiViewportAsync(new ImGuiViewportTextureArgs { ViewportId = ImGui.GetMainViewport().ID }, "Commsphere battle"); }
        catch (Exception e) { Plugin.Log.Debug("Commsphere battle: no screen picture: " + e.Message); }
    }

    public static void Stop()
    {
        on = false;
        shot?.Dispose();
        shot = null;
        taking?.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); });
        taking = null;
    }

    /// <summary>A loose grid with its corners pushed about, each cell split in two: 56 uneven pieces.</summary>
    private static void Cut()
    {
        const int nx = 7, ny = 4;
        var r = new Random();
        float J() => (float)r.NextDouble() - 0.5f;
        var at = new Vector2[nx + 1, ny + 1];
        for (var x = 0; x <= nx; x++)
        for (var y = 0; y <= ny; y++)
            at[x, y] = new Vector2((x + (x is 0 or nx ? 0 : J() * 0.75f)) / nx, (y + (y is 0 or ny ? 0 : J() * 0.75f)) / ny);
        shards.Clear();
        var fromLeft = r.Next(2) == 0;
        for (var x = 0; x < nx; x++)
        for (var y = 0; y < ny; y++)
        {
            Vector2 a = at[x, y], b = at[x + 1, y], c = at[x + 1, y + 1], d = at[x, y + 1];
            if (r.Next(2) == 0) { Add(a, b, c); Add(a, c, d); } else { Add(a, b, d); Add(b, c, d); }
        }
        void Add(Vector2 a, Vector2 b, Vector2 c)
        {
            var mid = (a + b + c) / 3;
            var along = fromLeft ? mid.X : 1 - mid.X;
            shards.Add(new Shard(a, b, c, along * Sweep + 0.08f * (J() + 0.5f), J() * 5f, 3f + 5f * (J() + 0.5f), new Vector2((fromLeft ? -1 : 1) * (0.05f + 0.1f * (J() + 0.5f)), 0.10f + 0.25f * (J() + 0.5f))));
        }
    }

    public static void Draw(Vector2 o, Vector2 size)
    {
        if (!on) return;
        if (!begun)
        {
            // the picture takes a frame or two; without it after a quarter of a second, plain glass breaks instead
            if (taking is { IsCompleted: true }) { if (taking.IsCompletedSuccessfully) shot = taking.Result; taking = null; }
            if (shot == null && taking != null && (DateTime.UtcNow - start).TotalSeconds < 0.25) return;
            begun = true;
            start = DateTime.UtcNow;
            Sfx.PlayBuiltIn("glass");     // with the first crack, not before
        }
        var t = (float)(DateTime.UtcNow - start).TotalSeconds;
        if (t > Ends) { Stop(); return; }
        Paint(ImGui.GetForegroundDrawList(), o, size, t, shot?.Handle);
    }

    public static void Paint(ImDrawListPtr dl, Vector2 o, Vector2 size, float t, ImTextureID? tex)
    {
        var black = t < Fades ? 1f : 1 - (t - Fades) / (Ends - Fades);
        dl.AddRectFilled(o, o + size, U(0, 0, 0, black));
        foreach (var s in shards)
        {
            var k = t < Breaks ? 0 : (t - Breaks - s.Leaves) / Falls;
            if (k >= 1) continue;
            k = Math.Max(0, k);
            var mid = (s.A + s.B + s.C) / 3 * size;
            var scale = (t < Breaks ? 0.975f : 0.96f) * (1 - 0.75f * k * k);
            var flip = MathF.Cos(s.Flip * k);
            var (sin, cos) = MathF.SinCos(s.Spin * k);
            var move = s.Drift * size * (k * 0.5f + k * k);
            Vector2 P(Vector2 v)
            {
                var d = v * size - mid;
                d = new Vector2(d.X * flip, d.Y) * scale;
                return o + mid + move + new Vector2(d.X * cos - d.Y * sin, d.X * sin + d.Y * cos);
            }
            Vector2 a = P(s.A), b = P(s.B), c = P(s.C);
            var alpha = 1 - k * k * k;
            var shade = 0.65f + 0.35f * Math.Abs(flip);
            if (tex is { } h) dl.AddImageQuad(h, a, b, c, c, s.A, s.B, s.C, s.C, U(shade, shade, shade, alpha));
            else dl.AddTriangleFilled(a, b, c, U(0.10f * shade, 0.22f * shade, 0.42f * shade, 0.95f * alpha));
            // light along the broken edges, and a glint as a piece turns
            var edge = U(0.85f, 0.95f, 1f, 0.55f * alpha);
            dl.AddLine(a, b, edge, 1.5f);
            dl.AddLine(b, c, edge, 1.5f);
            dl.AddLine(c, a, U(0.4f, 0.55f, 0.75f, 0.5f * alpha), 1.5f);
            if (k > 0 && Math.Abs(flip) > 0.93f) dl.AddTriangleFilled(a, b, c, U(1, 1, 1, 0.25f * alpha));
        }
        if (t < FlashFor + 0.07f) dl.AddRectFilled(o, o + size, U(1, 1, 1, t < 0.07f ? 0.95f : 0.95f * (1 - (t - 0.07f) / FlashFor)));
    }
}
