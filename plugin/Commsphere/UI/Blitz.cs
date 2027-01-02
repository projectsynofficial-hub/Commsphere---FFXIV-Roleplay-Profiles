using System.Numerics;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Textures;

namespace Commsphere.UI;

/// <summary>
/// Drawing kit for the Blitzball menu look (water, crest watermark, glyph frieze, glass panes, gold cursor,
/// orange/teal stats, violet boxes) with FF7 Remake list and options structure.
/// </summary>
public static class Blitz
{
    // ---------- colours ----------
    public static readonly Vector4 White = new(1, 1, 1, 1);
    public static readonly Vector4 Dim = new(0.82f, 0.92f, 0.98f, 0.82f);
    public static readonly Vector4 Orange = new(1.00f, 0.72f, 0.36f, 1);
    public static readonly Vector4 Teal = new(0.37f, 0.88f, 0.78f, 1);
    public static readonly Vector4 Gold = new(1.00f, 0.76f, 0.23f, 1);
    public static readonly Vector4 Aqua = new(0.56f, 0.90f, 1.00f, 1);
    public static readonly Vector4 LightAqua = new(0.80f, 0.96f, 1.00f, 1);
    public static readonly Vector4 Green = new(0.50f, 0.88f, 0.48f, 1);
    public static readonly Vector4 Soft = new(0.82f, 0.93f, 0.98f, 1);
    public static readonly Vector4 Red = new(1.00f, 0.50f, 0.50f, 1);
    public static readonly Vector4 Violet = new(0.36f, 0.20f, 0.85f, 0.95f);
    public static readonly Vector4 Shadow = new(0.0f, 0.03f, 0.10f, 0.75f);

    public static uint U(Vector4 c) => ImGui.GetColorU32(c);
    public static uint U(float r, float g, float b, float a) => ImGui.GetColorU32(new Vector4(r, g, b, a));

    /// <summary>Layout scale for the current window (UI scale setting x Dalamud global scale).</summary>
    public static float S = 1f;

    // font scale for the window being drawn: the main window sets it (UI scale times how far the window is
    // shrunk to fit) and clears it when it's done; everyone else gets the plain UI scale
    private static float? fs;
    public static float Fs { get => fs ?? Plugin.Config.UiScale; set { fs = value; own = false; } }
    private static bool own;      // it's the main window that's being drawn, which has lettering of its own
    public static void MainFs(float value) { fs = value; own = true; Sharpen(value); }
    public static void ClearFs() { fs = null; own = false; }

    // ImGui multiplies a window's text scale by the one of the window it's in. So whatever's asked for here is the size you get:
    // a panel's own window is left at 1 for as long as the panel's being drawn, and a popup allows for the one it came from.
    private static readonly Stack<float> outer = new();

    private static float Above()
    {
        var w = ImGuiP.GetCurrentWindow();
        return w.ParentWindow.IsNull ? 1 : Math.Max(0.01f, w.ParentWindow.FontWindowScale);
    }

    /// <summary>The size of everything written in this window from here on, whatever it's inside.</summary>
    public static void TextScale(float scale) => ImGui.SetWindowFontScale(scale / Above() / (own && crisp != null ? crisp.Q : 1));

    /// <summary>A scrolling panel, with text the same size as what it's in. Always close it with EndChild.</summary>
    public static bool BeginChild(string id, Vector2 size = default, bool border = false, ImGuiWindowFlags flags = ImGuiWindowFlags.None)
    {
        var own = ImGuiP.GetCurrentWindow().FontWindowScale;
        var seen = own * Above();
        outer.Push(own);
        ImGui.SetWindowFontScale(1);
        var open = ImGui.BeginChild(id, size, border, flags);
        ImGui.SetWindowFontScale(seen);
        return open;
    }

    public static void EndChild()
    {
        ImGui.EndChild();
        if (outer.TryPop(out var own)) ImGui.SetWindowFontScale(own);
    }

    public static ImDrawListPtr DL => ImGui.GetWindowDrawList();

    // ---------- fonts ----------
    public static IFontHandle? Battle, Big;
    public static IFontHandle? Title => Now?.Title;
    public static IFontHandle? Menu => Now?.Menu;
    public static IFontHandle? Num => Now?.Num;
    public static IFontHandle? Small => Now?.Small;
    public static IFontHandle? Body => Now?.Body;

    /// <summary>The five the menus are written in, made for one size. Letters made at another size and squeezed to fit come out blurred.</summary>
    private sealed class Lettering(float q)
    {
        public readonly float Q = q;
        // a size up from before across the board: the small font was hard to read
        public readonly IFontHandle Title = Make("Exo2-Bold.ttf", 30 * q), Menu = Make("Exo2-SemiBold.ttf", 22 * q), Num = Make("Exo2-Bold.ttf", 25 * q), Small = Make("Exo2-SemiBold.ttf", 18 * q),
            // everything without its own font (typed values, help lines, About text, tooltips) in the main window
            Body = Make("Exo2-SemiBold.ttf", 20 * q);
        private IFontHandle[] All => [Title, Menu, Num, Small, Body];
        public bool Ready => All.All(f => f.Available);
        public bool Broken => All.Any(f => f.LoadException != null);
        public void Dispose() { foreach (var f in All) f.Dispose(); }
    }

    private static Lettering? plain, crisp, coming;
    private static readonly List<(Lettering Was, DateTime When)> gone = [];
    private static (float Q, DateTime Since) want;
    private static Lettering? Now => own && crisp != null ? crisp : plain;

    /// <summary>The main window's own lettering, made again once it's stopped being dragged to another size. Until that's ready it uses what it had.</summary>
    private static void Sharpen(float q)
    {
        var now = DateTime.UtcNow;
        gone.RemoveAll(g => { if (now - g.When < TimeSpan.FromSeconds(3)) return false; g.Was.Dispose(); return true; });
        if (coming != null)
        {
            if (coming.Broken) { coming.Dispose(); coming = null; want = (q, DateTime.MaxValue); return; }
            if (!coming.Ready) return;
            if (crisp != null) gone.Add((crisp, now));
            (crisp, coming) = (coming, null);
        }
        if (Math.Abs(want.Q - q) > 0.002f) { want = (q, now); return; }
        if (want.Since == DateTime.MaxValue || now - want.Since < TimeSpan.FromSeconds(0.4) || Math.Abs((crisp?.Q ?? 1) - q) <= 0.002f) return;
        coming = new Lettering(q);
    }

    private static IFontHandle Make(string file, float px)
    {
        var dir = Path.Combine(Plugin.Pi.AssemblyLocation.DirectoryName!, "Fonts");
        return Plugin.Pi.UiBuilder.FontAtlas.NewDelegateFontHandle(e =>
            e.OnPreBuild(tk =>
            {
                // Latin, accented letters and punctuation like the middle dot, dashes and the ellipsis
                var f = tk.AddFontFromFile(Path.Combine(dir, file), new SafeFontConfig { SizePx = px, GlyphRanges = [0x0020, 0x024F, 0x2010, 0x2027, 0] });
                // what Exo 2 doesn't have, from Dalamud's own fonts: Greek and Cyrillic, symbols (hearts, stars,
                // arrows), kana; and the game's icons. Names and About pages people write can use any of these.
                tk.AddDalamudAssetFont(Dalamud.DalamudAsset.NotoSansCjkMedium, new SafeFontConfig
                {
                    SizePx = px, MergeFont = f,
                    GlyphRanges = [0x0370, 0x04FF, 0x2000, 0x27BF, 0x2B00, 0x2BFF, 0x3000, 0x30FF, 0],
                });
                tk.AddGameSymbol(new SafeFontConfig { SizePx = px, MergeFont = f });
                tk.Font = f;
            }));
    }

    public static void BuildFonts()
    {
        var dir = Path.Combine(Plugin.Pi.AssemblyLocation.DirectoryName!, "Fonts");
        plain = new Lettering(1);
        // the battle screen's own lettering: one size for its menus, a larger one for the numbers over heads
        Battle = Make("BIZUDPGothic-Bold.ttf", 40);
        Big = Plugin.Pi.UiBuilder.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(tk =>
            tk.Font = tk.AddFontFromFile(Path.Combine(dir, "BIZUDPGothic-Bold.ttf"), new SafeFontConfig { SizePx = 84, GlyphRanges = [0x0020, 0x007E, 0] })));
    }

    public static void DisposeFonts()
    {
        foreach (var l in gone.Select(g => g.Was).Append(plain).Append(crisp).Append(coming)) l?.Dispose();
        gone.Clear();
        plain = crisp = coming = null;
        Battle?.Dispose(); Big?.Dispose();
    }

    /// <summary>Push a font if it's ready; dispose the result to pop.</summary>
    public static IDisposable? Use(IFontHandle? f) => f is { Available: true } ? f.Push() : null;

    // ---------- art ----------
    private static string Img(string file) => Path.Combine(Plugin.Pi.AssemblyLocation.DirectoryName!, "Images", file);
    public static ImTextureID Water => Plugin.Tp.GetFromFile(Img("water.jpg")).GetWrapOrEmpty().Handle;
    public static ImTextureID Frieze => Plugin.Tp.GetFromFile(Img("frieze.png")).GetWrapOrEmpty().Handle;
    public static ImTextureID Emblem => Plugin.Tp.GetFromFile(Img("emblem.png")).GetWrapOrEmpty().Handle;
    public static ImTextureID BrushEdge => Plugin.Tp.GetFromFile(Img("brush_edge.png")).GetWrapOrEmpty().Handle;   // the name bar's dry-brush edge

    public static void GameIcon(uint id, Vector2 pos, float size)
    {
        if (id == 0)
            return;
        try
        {
            var wrap = Plugin.Tp.GetFromGameIcon(new GameIconLookup(id)).GetWrapOrEmpty();
            DL.AddImage(wrap.Handle, pos, pos + new Vector2(size), Vector2.Zero, Vector2.One, U(1, 1, 1, 1));
        }
        catch
        {
            // unknown icon id
        }
    }

    // ---------- text ----------
    public static Vector2 Measure(string s) => ImGui.CalcTextSize(Disguise.Of(s));

    /// <summary>An on/off tick box with its label, for list columns. Returns true when clicked.</summary>
    public static bool TickBox(string id, string label, bool on, Vector2 pos, float width)
    {
        var (clicked, hov) = Hit(id, pos, new Vector2(width, 26 * S));
        var bx = 14 * S;
        var bp = new Vector2(pos.X + 6 * S, pos.Y + 6 * S);
        DL.AddRectFilled(bp, bp + new Vector2(bx), U(on ? new Vector4(0.36f, 0.2f, 0.85f, 1f) : new Vector4(0.02f, 0.08f, 0.2f, 0.9f)), 2 * S);
        DL.AddRect(bp, bp + new Vector2(bx), U(hov ? Gold : new Vector4(0.55f, 0.9f, 1f, 0.8f)), 2 * S, ImDrawFlags.None, 1.2f * S);
        if (on)
        {
            DL.AddLine(bp + new Vector2(3, 7) * S, bp + new Vector2(6, 10) * S, U(Gold), 2 * S);
            DL.AddLine(bp + new Vector2(6, 10) * S, bp + new Vector2(11, 3.5f) * S, U(Gold), 2 * S);
        }
        using (Use(Small)) Text(new Vector2(bp.X + bx + 8 * S, pos.Y + 4 * S), label, hov ? Gold : on ? White : Soft);
        return clicked;
    }

    /// <summary>Text that wraps before rightX. Returns the y just below it.</summary>
    public static float TextWrapped(Vector2 pos, string text, Vector4 col, float rightX)
    {
        ImGui.SetCursorScreenPos(pos);
        WrapAt(rightX);
        UText(col, text);
        ImGui.PopTextWrapPos();
        return ImGui.GetCursorScreenPos().Y;
    }

    /// <summary>Cut text with "…" so it fits a width in the current font (no overlapping what's beside it).</summary>
    public static string Fit(string s, float width)
    {
        s = Disguise.Of(s);
        if (width <= 0 || Measure(s).X <= width) return s;
        var lo = 0; var hi = s.Length;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (Measure(s[..mid].TrimEnd() + "\u2026").X <= width) lo = mid; else hi = mid - 1;
        }
        return s[..lo].TrimEnd() + "\u2026";
    }

    /// <summary>Player-written text: never treated as a format string; wraps at the current wrap position.</summary>
    /// <summary>Wrap text at a screen x position. ImGui counts wrap positions from the current window's left edge.</summary>
    public static void WrapAt(float screenX) => ImGui.PushTextWrapPos(Math.Max(1f, screenX - ImGui.GetWindowPos().X));

    public static void UText(Vector4 col, string s)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, col);
        ImGui.TextUnformatted(Disguise.Of(s));
        ImGui.PopStyleColor();
    }

    public static void Text(Vector2 pos, string s, Vector4 col, bool shadow = true)
    {
        s = Disguise.Of(s);
        // the font keeps more room above its letters than below, so centred on its height they'd sit a little low
        pos.Y -= ImGui.GetFontSize() * 0.06f;
        pos = new Vector2(MathF.Round(pos.X), MathF.Round(pos.Y));      // between two pixels they blur
        // dark words are for bright plates, where a dark shadow only smears them
        if (shadow && col.X + col.Y + col.Z > 0.9f)
            DL.AddText(pos + new Vector2(MathF.Max(1, MathF.Round(S))), U(Shadow), s);
        DL.AddText(pos, U(col), s);
    }

    public static void TextRight(Vector2 rightEdge, string s, Vector4 col) => Text(rightEdge - new Vector2(Measure(s).X, 0), s, col);

    public static void TextCentered(Vector2 centre, string s, Vector4 col) => Text(centre - new Vector2(Measure(s).X / 2, 0), s, col);

    // ---------- backdrop pieces ----------

    // Everything that moves in the water runs a whole number of times in one loop, so it comes round with no jump.
    private const float WaterLoop = 24f;
    private const int WaterX = 28, WaterY = 18;
    private static readonly Vector2[] waterAt = new Vector2[(WaterX + 1) * (WaterY + 1)];
    private static readonly Vector2[] waterUv = new Vector2[(WaterX + 1) * (WaterY + 1)];

    // x, sway, size, trips per loop, where it starts
    private static readonly (float X, float Sway, float Size, int Trips, float Start)[] Bubbles =
    [
        (.06f, .012f, 9, 1, .10f), (.13f, .018f, 12, 1, .55f), (.19f, .010f, 7, 2, .30f), (.27f, .015f, 11, 1, .82f), (.36f, .012f, 8, 2, .65f),
        (.44f, .016f, 13, 1, .38f), (.53f, .010f, 7, 1, .05f), (.61f, .018f, 10, 2, .90f), (.68f, .012f, 12, 1, .72f), (.75f, .010f, 8, 2, .15f),
        (.81f, .015f, 12, 1, .25f), (.88f, .012f, 9, 1, .60f), (.93f, .016f, 13, 1, .95f), (.97f, .010f, 7, 2, .45f),
    ];

    /// <summary>
    /// The water behind everything, cropped to cover: the picture swaying, its light glinting, shafts of light from
    /// above and bubbles rising. With Moving water off it's the same picture, still.
    /// </summary>
    public static void Backdrop(Vector2 min, Vector2 max, float opacity = 1f)
    {
        const float tau = MathF.PI * 2;
        var size = max - min;
        var aspect = 1280f / 635f;
        var ph = Plugin.Config.MovingWater ? (float)(ImGui.GetTime() % WaterLoop) / WaterLoop * tau : 0f;
        Vector2 uv0 = Vector2.Zero, uv1 = Vector2.One;
        if (size.X / size.Y > aspect)
        {
            var h = (size.Y / size.X) * aspect;
            uv0 = new Vector2(0, (1 - h) / 2); uv1 = new Vector2(1, (1 + h) / 2);
        }
        else
        {
            var w = (size.X / size.Y) / aspect;
            uv0 = new Vector2((1 - w) / 2, 0); uv1 = new Vector2((1 + w) / 2, 1);
        }
        DL.PushClipRect(min, max, true);

        // a sheet of small squares, each corner looking at a slightly different spot of the picture as it sways
        void Sheet(ImTextureID tex, float p, float k, Vector2 off, float alpha)
        {
            for (var y = 0; y <= WaterY; y++)
                for (var x = 0; x <= WaterX; x++)
                {
                    var (u, v) = (x / (float)WaterX, y / (float)WaterY);
                    var dx = .0050f * MathF.Sin(tau * (2.1f * v + .6f * u) + 2 * p) + .0030f * MathF.Sin(tau * (3.7f * v - 1.1f * u) - 3 * p + 1.3f);
                    var dy = .0070f * MathF.Sin(tau * (1.7f * u + .8f * v) + 2 * p + .7f) + .0040f * MathF.Sin(tau * (4.1f * u - 1.3f * v) - 3 * p + 2.1f);
                    var i = y * (WaterX + 1) + x;
                    waterAt[i] = min + size * new Vector2(u, v);
                    var at = uv0 + (uv1 - uv0) * (new Vector2(u + dx * k, v + dy * k) + off);
                    waterUv[i] = Vector2.Clamp(new Vector2(.03f) + at * .94f, Vector2.Zero, Vector2.One);   // a hair in from the edge, so swaying never shows it
                }
            var col = U(1, 1, 1, alpha * opacity);
            for (var y = 0; y < WaterY; y++)
                for (var x = 0; x < WaterX; x++)
                {
                    var a = y * (WaterX + 1) + x;
                    var (b, c, d) = (a + 1, a + WaterX + 2, a + WaterX + 1);
                    DL.AddImageQuad(tex, waterAt[a], waterAt[b], waterAt[c], waterAt[d], waterUv[a], waterUv[b], waterUv[c], waterUv[d], col);
                }
        }
        Sheet(Water, ph, 1f, Vector2.Zero, 1f);
        // its light again, twice, one brightening as the other fades: the glints seem to run along the waves
        var glint = .5f + .5f * MathF.Sin(2 * ph);
        Sheet(Pic("water_light.png"), ph + .9f, 1.6f, Vector2.Zero, .30f * glint);
        Sheet(Pic("water_light.png"), -ph + .9f, 1.6f, new Vector2(.055f, .035f), .30f * (1 - glint));

        // shafts of light from the surface, two sets swaying against each other
        var rays = Pic("water_rays.png");
        for (var i = 0; i < 2; i++)
        {
            var (sway, strength, n) = i == 0 ? (.020f, .16f, 1) : (-.026f, .12f, 2);
            var x = .5f + sway * MathF.Sin(ph * n + i * 1.7f);
            var col = U(1, 1, 1, strength * (.75f + .25f * MathF.Sin(ph * (2 + i) + i * 2)) * opacity);
            const int strips = 16;
            for (var k = 0; k < strips; k++)
            {
                var (u0, u1) = (k / (float)strips, (k + 1) / (float)strips);
                Vector2 Top(float u) => new(min.X + size.X * (x - .34f + .68f * u), min.Y);
                Vector2 Low(float u) => new(min.X + size.X * (x - .60f + 1.20f * u), min.Y + size.Y * .72f);
                DL.AddImageQuad(rays, Top(u0), Top(u1), Low(u1), Low(u0), new Vector2(u0, 0), new Vector2(u1, 0), new Vector2(u1, 1), new Vector2(u0, 1), col);
            }
        }

        var bubble = Pic("bubble.png");
        foreach (var (bx, sway, bs, trips, start) in Bubbles)
        {
            var p = (start + trips * ph / tau) % 1f;
            var fade = Math.Clamp(Math.Min(p / .10f, (1 - p) / .12f), 0f, 1f) * .75f;
            var c = min + size * new Vector2(bx + sway * MathF.Sin(tau * 2 * p + start * 9), 1.04f - p * 1.10f);
            var r = new Vector2(bs * (.8f + .35f * p) * S);
            DL.AddImage(bubble, c - r, c + r, Vector2.Zero, Vector2.One, U(1, 1, 1, fade * opacity));
        }
        DL.PopClipRect();
    }

    internal static ImTextureID Pic(string file) => Plugin.Tp.GetFromFile(Img(file)).GetWrapOrEmpty().Handle;

    /// <summary>
    /// The border around the whole window, like a sports-game menu frame: a dark rim with a bright inner edge,
    /// a violet outer line, long corner brackets, and a small gold notch in the middle of each long edge.
    /// </summary>
    public static void WindowFrame(Vector2 min, Vector2 max)
    {
        var rim = 7 * S;
        var navy = U(0.01f, 0.05f, 0.14f, 0.92f);
        // dark rim on all four sides
        DL.AddRectFilled(min, new Vector2(max.X, min.Y + rim), navy);
        DL.AddRectFilled(new Vector2(min.X, max.Y - rim), max, navy);
        DL.AddRectFilled(new Vector2(min.X, min.Y + rim), new Vector2(min.X + rim, max.Y - rim), navy);
        DL.AddRectFilled(new Vector2(max.X - rim, min.Y + rim), new Vector2(max.X, max.Y - rim), navy);
        // violet outer line, aqua inner line
        DL.AddRect(min + new Vector2(0.5f), max - new Vector2(0.5f), U(0.62f, 0.45f, 1f, 0.95f), 0, ImDrawFlags.None, 2f * S);
        DL.AddRect(min + new Vector2(rim), max - new Vector2(rim), U(0.45f, 0.9f, 1f, 0.8f), 0, ImDrawFlags.None, 1.4f * S);
        // long corner brackets sitting on the rim
        var L = 46 * S; var t = 3f * S; var col = U(0.6f, 0.96f, 1f, 1f);
        var a = min + new Vector2(rim / 2); var b = max - new Vector2(rim / 2);
        DL.AddLine(a, a + new Vector2(L, 0), col, t); DL.AddLine(a, a + new Vector2(0, L), col, t);
        DL.AddLine(new Vector2(b.X, a.Y), new Vector2(b.X - L, a.Y), col, t); DL.AddLine(new Vector2(b.X, a.Y), new Vector2(b.X, a.Y + L), col, t);
        DL.AddLine(new Vector2(a.X, b.Y), new Vector2(a.X + L, b.Y), col, t); DL.AddLine(new Vector2(a.X, b.Y), new Vector2(a.X, b.Y - L), col, t);
        DL.AddLine(b, b - new Vector2(L, 0), col, t); DL.AddLine(b, b - new Vector2(0, L), col, t);
        // gold notches: a short bar with a diamond, centred on the top and bottom edges
        var cx = (min.X + max.X) / 2;
        foreach (var y in new[] { min.Y + rim / 2, max.Y - rim / 2 })
        {
            DL.AddLine(new Vector2(cx - 40 * S, y), new Vector2(cx + 40 * S, y), U(Gold with { W = 0.85f }), 2f * S);
            Diamond(new Vector2(cx, y), 5, Gold);
        }
    }

    /// <summary>The Proto-glyph frieze band with the violet line under it.</summary>
    public static void FriezeBand(float x0, float x1, float y)
    {
        var h = 48 * S;
        var tw = 1024 * S;
        DL.PushClipRect(new Vector2(x0, y), new Vector2(x1, y + h + 6 * S), true);
        for (var x = x0 - 30 * S; x < x1; x += tw)
            DL.AddImage(Frieze, new Vector2(x, y), new Vector2(x + tw, y + h), Vector2.Zero, Vector2.One, U(1, 1, 1, 0.75f));
        DL.PopClipRect();
        DL.AddRectFilled(new Vector2(x0, y + h + 2 * S), new Vector2(x1, y + h + 5 * S), U(0.62f, 0.45f, 1f, 0.95f));
        DL.AddRectFilled(new Vector2(x0, y + h + 5 * S), new Vector2(x1, y + h + 6.5f * S), U(0.85f, 0.75f, 1f, 0.6f));
    }

    /// <summary>A glass panel with FF7R-style corner brackets.</summary>
    public static void Panel(Vector2 min, Vector2 max, Vector4? tint = null)
    {
        DL.AddRectFilled(min, max, U(tint ?? new Vector4(0.01f, 0.05f, 0.14f, 0.78f)));
        DL.AddRect(min, max, U(0.45f, 0.9f, 1f, 0.55f), 0, ImDrawFlags.None, 1f);
        Brackets(min - new Vector2(3 * S), max + new Vector2(3 * S));
    }

    public static void Brackets(Vector2 min, Vector2 max)
    {
        var L = 18 * S; var col = U(0.55f, 0.95f, 1f, 0.95f); var t = 2.2f * S;
        DL.AddLine(min, min + new Vector2(L, 0), col, t); DL.AddLine(min, min + new Vector2(0, L), col, t);
        DL.AddLine(new Vector2(max.X, min.Y), new Vector2(max.X - L, min.Y), col, t); DL.AddLine(new Vector2(max.X, min.Y), new Vector2(max.X, min.Y + L), col, t);
        DL.AddLine(new Vector2(min.X, max.Y), new Vector2(min.X + L, max.Y), col, t); DL.AddLine(new Vector2(min.X, max.Y), new Vector2(min.X, max.Y - L), col, t);
        DL.AddLine(max, max - new Vector2(L, 0), col, t); DL.AddLine(max, max - new Vector2(0, L), col, t);
    }

    /// <summary>The FFX menu pointer: silver cone with a gold orb. Tip points right at (x + 36, y).</summary>
    public static void Cursor(Vector2 p)
    {
        var s = S;
        DL.AddCircleFilled(p, 10.5f * s, U(0.70f, 0.35f, 0f, 1f), 20);
        DL.AddCircleFilled(p, 9f * s, U(1f, 0.72f, 0.12f, 1f), 20);
        DL.AddCircleFilled(p + new Vector2(-3, -3) * s, 4f * s, U(1f, 0.95f, 0.65f, 1f), 12);
        var a = p + new Vector2(2, -8) * s; var b = p + new Vector2(36, 0) * s; var c = p + new Vector2(2, 8) * s;
        DL.AddTriangleFilled(a, b, c, U(0.86f, 0.89f, 0.94f, 1f));
        DL.AddTriangleFilled(a, b, p + new Vector2(2, 0) * s, U(1f, 1f, 1f, 1f));
        DL.AddLine(a, b, U(0.25f, 0.3f, 0.4f, 1f), 1f); DL.AddLine(b, c, U(0.25f, 0.3f, 0.4f, 1f), 1f);
    }

    /// <summary>A slow pulse (0.55 to 1) for marking what's picked.</summary>
    public static float Pulse => 0.775f + 0.225f * MathF.Sin((float)ImGui.GetTime() * 3f);

    /// <summary>A picked bar: lit up, with a slowly pulsing gold edge. (The hand cursor only shows on what you point at.)</summary>
    public static void PickedBar(Vector2 a, Vector2 b)
    {
        DL.AddRectFilled(a, b, U(1f, 1f, 1f, 0.10f));
        DL.AddRect(a, b, U(Gold with { W = Pulse }), 0, ImDrawFlags.None, 2.4f * S);
    }

    /// <summary>A picked line in a list: the glow behind it and a pulsing gold underline.</summary>
    public static void PickedRow(Vector2 a, Vector2 b)
    {
        GlowBar(a, b);
        DL.AddRectFilled(new Vector2(a.X, b.Y - 2 * S), new Vector2(a.X + (b.X - a.X) * 0.9f, b.Y), U(Gold with { W = Pulse }));
    }

    /// <summary>FF7R selected-row bar, recoloured toward Blitz violet.</summary>
    public static void GlowBar(Vector2 min, Vector2 max)
    {
        var w = max.X - min.X;
        var mid = new Vector2(min.X + w * 0.08f, max.Y);
        DL.AddRectFilledMultiColor(min, new Vector2(mid.X, max.Y), U(0.25f, 0.55f, 1f, 0f), U(0.25f, 0.55f, 1f, 0.65f), U(0.25f, 0.55f, 1f, 0.65f), U(0.25f, 0.55f, 1f, 0f));
        DL.AddRectFilledMultiColor(new Vector2(mid.X, min.Y), max, U(0.25f, 0.55f, 1f, 0.65f), U(0.4f, 0.4f, 1f, 0.05f), U(0.4f, 0.4f, 1f, 0.05f), U(0.25f, 0.55f, 1f, 0.65f));
        DL.AddRectFilled(new Vector2(min.X, max.Y - 2 * S), new Vector2(min.X + w * 0.9f, max.Y), U(0.65f, 0.5f, 1f, 0.9f));
    }

    public static void RowLine(float x0, float x1, float y) => DL.AddRectFilled(new Vector2(x0, y), new Vector2(x1, y + 1), U(0.55f, 0.9f, 1f, 0.18f));

    public static void VioletLine(float x0, float x1, float y) =>
        DL.AddRectFilledMultiColor(new Vector2(x0, y), new Vector2(x1, y + 5 * S), U(0.4f, 0.3f, 0.95f, 1), U(0.55f, 0.42f, 1f, 1), U(0.55f, 0.42f, 1f, 1), U(0.4f, 0.3f, 0.95f, 1));

    public static void VioletBox(Vector2 min, Vector2 max)
    {
        DL.AddRectFilledMultiColor(min, max, U(0.36f, 0.18f, 0.85f, 0.93f), U(0.36f, 0.18f, 0.85f, 0.93f), U(0.26f, 0.12f, 0.70f, 0.93f), U(0.26f, 0.12f, 0.70f, 0.93f));
        DL.AddRect(min, max, U(0.8f, 0.75f, 1f, 0.5f), 0, ImDrawFlags.None, 1f);
    }

    public static void Diamond(Vector2 c, float r, Vector4 col)
    {
        r *= S;
        DL.AddTriangleFilled(c + new Vector2(0, -r), c + new Vector2(r, 0), c + new Vector2(0, r), U(col));
        DL.AddTriangleFilled(c + new Vector2(0, -r), c + new Vector2(-r, 0), c + new Vector2(0, r), U(col));
    }

    public static void Dot(Vector2 c, float r, Vector4 col) => DL.AddCircleFilled(c, r * S, U(col), 16);

    /// <summary>Two-colour stat bar (left points vs right points out of 20).</summary>
    public static void TraitBar(Vector2 min, float w, Trait t)
    {
        var h = 9 * S;
        var mid = min.X + w * Math.Clamp(t.Value, 0, 20) / 20f;
        var lc = FromHex(t.LeftColor, Orange);
        var rc = FromHex(t.RightColor, Aqua);
        DL.AddRectFilled(min, min + new Vector2(w, h), U(0.05f, 0.15f, 0.3f, 0.8f));
        DL.AddRectFilled(min, new Vector2(mid, min.Y + h), U(lc));
        DL.AddRectFilled(new Vector2(mid, min.Y), min + new Vector2(w, h), U(rc));
    }

    /// <summary>A small purple key plate with a label, FF7R key-hint style. Returns true when clicked.</summary>
    public static bool KeyHint(ref float x, float y, string key, string label, string id)
    {
        Vector2 kSize, lSize;
        using (Use(Small))
            kSize = key == "" ? new Vector2(-4 * S, 0) : Measure(key);
        using (Use(Small))
            lSize = Measure(label);
        var plate = new Vector2(kSize.X + 14 * S, 20 * S);
        var total = new Vector2(plate.X + 6 * S + lSize.X, plate.Y);
        ImGui.SetCursorScreenPos(new Vector2(x, y));
        var clicked = ImGui.InvisibleButton(id, total);
        var hover = ImGui.IsItemHovered();
        if (clicked) Sfx.Request(Sfx.Kind.Move);
        DL.AddRectFilled(new Vector2(x, y), new Vector2(x, y) + plate, U(0.36f, 0.2f, 0.85f, hover ? 1f : 0.9f), 4 * S);
        if (key == "")
            Diamond(new Vector2(x + plate.X / 2, y + plate.Y / 2), 3.5f * S, hover ? Gold : White);
        else
            using (Use(Small))
                Text(new Vector2(x + 7 * S, y + (plate.Y - kSize.Y) / 2), key, Gold, false);
        using (Use(Small))
        {
            Blitz.TextScale(Blitz.Fs);
            Text(new Vector2(x + plate.X + 6 * S, y + (plate.Y - lSize.Y) / 2), label, hover ? Gold : White);
            Blitz.TextScale(Blitz.Fs);
        }
        x += total.X + 18 * S;
        return clicked;
    }

    /// <summary>An invisible clickable area; returns (clicked, hovered).</summary>
    public static (bool Clicked, bool Hovered) Hit(string id, Vector2 min, Vector2 size)
    {
        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton(id, Vector2.Max(size, Vector2.One));
        var hovered = ImGui.IsItemHovered();
        if (clicked) Sfx.Request(Sfx.Kind.Move);
        return (clicked, hovered);
    }

    public static Vector4 FromHex(string? hex, Vector4 fallback)
    {
        hex = (hex ?? "").Trim().TrimStart('#');
        if (hex.Length != 6 || !uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var v))
            return fallback;
        return new Vector4(((v >> 16) & 0xFF) / 255f, ((v >> 8) & 0xFF) / 255f, (v & 0xFF) / 255f, 1f);
    }

    /// <summary>The same colour, lightened until it can be read on the dark cards.</summary>
    public static Vector4 Legible(Vector4 c)
    {
        var light = 0.299f * c.X + 0.587f * c.Y + 0.114f * c.Z;
        if (light >= 0.42f) return c;
        // brighter first, so it stays the colour it is; then towards white for whatever that couldn't do
        var top = Math.Max(c.X, Math.Max(c.Y, c.Z));
        if (top > 0.02f) { var k = Math.Min(1 / top, 0.42f / Math.Max(light, 0.01f)); c = c with { X = c.X * k, Y = c.Y * k, Z = c.Z * k }; light *= k; }
        return light >= 0.42f ? c : Vector4.Lerp(c, new Vector4(1, 1, 1, c.W), (0.42f - light) / (1 - light));
    }

    public static string ToHex(Vector3 c) =>
        $"{(int)Math.Round(c.X * 255):X2}{(int)Math.Round(c.Y * 255):X2}{(int)Math.Round(c.Z * 255):X2}";

    // ---------- About page markup (TRP3 tags) ----------
    // {h1}..{/h1} {h2} {h3} with :c / :r, {p:c}..{/p}, {col:hex}..{/col}, {icon:id:size}, {link*url*text},
    // {img:...:W:H} with a height of 6 or less draws a separator line. Other images arrive with uploads.

    private static readonly Regex BlockTag = new(@"^\{(h[123]|p)(?::([cr]))?\}(.*)\{/\1\}$", RegexOptions.Compiled);
    private static readonly Regex Token = new(@"\{col:([0-9a-fA-F]{6})\}|\{/col\}|\{icon:([^:}]+)(?::(\d+))?\}|\{link\*([^*]*)\*([^}]*)\}|\{img:[^}]*?:(\d+):(\d+)(?::[lrc])?\}|\{/?(?:p|h[123])(?::[cr])?\}", RegexOptions.Compiled);

    private record Seg(string Text, Vector4 Color, uint Icon = 0, int IconSize = 0, string? Link = null, int Rule = 0);

    /// <summary>Text with formatting. A link made with {do*name*words} runs <paramref name="run"/> instead of copying an address.</summary>
    public static void Markup(string text, Vector4 baseColor, Action<string>? run = null)
    {
        string? go = null;
        var linkId = 0;
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Trim().Length == 0)
            {
                ImGui.Dummy(new Vector2(1, 8 * S));
                continue;
            }

            IFontHandle? font = null;
            var align = "";
            var color = baseColor;
            var block = BlockTag.Match(line.Trim());
            if (block.Success)
            {
                align = block.Groups[2].Value;
                line = block.Groups[3].Value;
                switch (block.Groups[1].Value)
                {
                    case "h1": font = Title; color = Gold; break;
                    case "h2": font = Menu; color = Gold; break;
                    case "h3": font = Menu; color = Aqua; break;
                }
            }

            // split into segments
            var segs = new List<Seg>();
            var cur = color;
            var last = 0;
            foreach (Match m in Token.Matches(line))
            {
                if (m.Index > last)
                    segs.Add(new Seg(line[last..m.Index], cur));
                if (m.Groups[1].Success) cur = FromHex(m.Groups[1].Value, color);
                else if (m.Value == "{/col}") cur = color;
                else if (m.Groups[2].Success && uint.TryParse(m.Groups[2].Value, out var icon))
                    segs.Add(new Seg("", cur, icon, m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 20));
                else if (m.Groups[4].Success) segs.Add(new Seg(m.Groups[5].Value, m.Groups[4].Value.StartsWith("do:") ? (baseColor.X + baseColor.Y + baseColor.Z > 1.5f ? Gold : new Vector4(0.55f, 0.16f, 0.05f, 1f)) : Aqua, Link: m.Groups[4].Value));
                else if (m.Groups[6].Success && int.TryParse(m.Groups[7].Value, out var h) && h <= 6) segs.Add(new Seg("", cur, Rule: int.Parse(m.Groups[6].Value)));
                last = m.Index + m.Length;
            }
            if (last < line.Length)
                segs.Add(new Seg(line[last..], cur));

            using (Use(font))
            {
                // separator line
                if (segs.Count == 1 && segs[0].Rule > 0)
                {
                    var avail = ImGui.GetContentRegionAvail().X;
                    var w = Math.Min(avail, segs[0].Rule * S);
                    var p = ImGui.GetCursorScreenPos() + new Vector2((avail - w) / 2, 4 * S);
                    DL.AddRectFilled(p, p + new Vector2(w, 2 * S), U(0.6f, 0.9f, 1f, 0.6f));
                    ImGui.Dummy(new Vector2(avail, 10 * S));
                    continue;
                }

                // width if it fits on one line, for centring / right alignment
                float total = 0;
                foreach (var s in segs)
                    total += s.Icon != 0 ? s.IconSize * S : ImGui.CalcTextSize(s.Text).X;
                var availW = ImGui.GetContentRegionAvail().X;
                var startX = ImGui.GetCursorPosX();
                if (align != "" && total < availW)
                    ImGui.SetCursorPosX(startX + (align == "c" ? (availW - total) / 2 : availW - total));

                // flow layout with word wrapping across segments
                var right = startX + availW;
                var first = true;
                foreach (var s in segs)
                {
                    if (s.Icon != 0)
                    {
                        var size = s.IconSize * S;
                        if (!first) ImGui.SameLine(0, 0);
                        if (!first && ImGui.GetCursorPosX() + size > right) ImGui.NewLine();
                        try
                        {
                            ImGui.Image(Plugin.Tp.GetFromGameIcon(new GameIconLookup(s.Icon)).GetWrapOrEmpty().Handle, new Vector2(size));
                        }
                        catch
                        {
                            ImGui.Dummy(new Vector2(size));
                        }
                        first = false;
                        continue;
                    }

                    foreach (var word in Regex.Split(s.Text, @"(?<= )"))
                    {
                        if (word.Length == 0) continue;
                        var ww = ImGui.CalcTextSize(word).X;
                        if (!first)
                        {
                            ImGui.SameLine(0, 0);
                            if (ImGui.GetCursorPosX() + ww > right)
                            {
                                ImGui.NewLine();
                                if (word.Trim().Length == 0) continue;
                            }
                        }
                        UText(s.Color, word);
                        if (s.Link != null)
                        {
                            var act = s.Link.StartsWith("do:");
                            if (act)
                            {
                                var (ua, ub) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
                                DL.AddLine(new Vector2(ua.X, ub.Y), new Vector2(ub.X - (word.EndsWith(' ') ? ImGui.CalcTextSize(" ").X : 0), ub.Y), U(s.Color with { W = ImGui.IsItemHovered() ? 1f : 0.55f }), 1.4f * S);
                                if (ImGui.IsItemClicked()) go = s.Link[3..];
                            }
                            else
                            {
                                if (ImGui.IsItemHovered())
                                    ImGui.SetTooltip($"{s.Link}\nClick to copy the link.");
                                if (ImGui.IsItemClicked())
                                    ImGui.SetClipboardText(s.Link);
                            }
                            linkId++;
                        }
                        first = false;
                    }
                }
            }
        }
        if (go != null) run?.Invoke(go);
    }
}
