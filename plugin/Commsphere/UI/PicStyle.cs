using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// How a profile's picture is shown: a frame around it (or none) and what's behind it (or nothing, so a cut-out
/// picture stands right on the page). Everywhere a picture appears draws it through here.
/// Frames are images cut in nine, so their corners keep their shape at any size.
/// </summary>
public static class PicStyle
{
    // Edge = the frame's colour where the picture is too small for the real thing
    public static readonly (string Id, string Name, Vector4 Edge)[] Frames =
    [
        ("none", "No frame", default),
        ("", "Silver", new(0.85f, 0.9f, 1f, 1f)),
        ("gold", "Gold", new(0.95f, 0.74f, 0.32f, 1f)),
        ("blitz", "Match screen", new(0.55f, 0.92f, 1f, 1f)),
        ("sphere", "Sea glass", new(0.3f, 0.82f, 0.95f, 1f)),
        ("crystal", "Crystal", new(0.68f, 0.8f, 1f, 1f)),
        ("orbs", "Four orbs", new(0.42f, 0.47f, 0.56f, 1f)),
        ("window", "Menu window", new(0.95f, 0.96f, 1f, 1f)),
        ("filigree", "Filigree", new(0.9f, 0.68f, 0.28f, 1f)),
        ("airship", "Airship", new(0.72f, 0.44f, 0.25f, 1f)),
        ("glyph", "Glyphs", new(0.62f, 0.45f, 1f, 1f)),
    ];

    public static readonly (string Id, string Name)[] Backs =
    [
        ("", "Transparent"), ("water", "Underwater"), ("pool", "Sphere pool"), ("motes", "Drifting lights"), ("sunset", "Sunset sea"),
        ("city", "City at night"), ("crystal", "Crystal cave"), ("aether", "Aether"), ("stars", "Falling stars"), ("snow", "Northern lights"),
        ("ember", "Embers"), ("menu", "Menu blue"), ("parchment", "Old map"), ("colour", "Your own colour"),
    ];

    private const float Canvas = 224, Inset = 28, Corner = 80;   // the frame images' own measurements

    /// <summary>The picture in its frame. The outside edge is always p..p+size plus `edge`, whichever frame it has.</summary>
    public static void Draw(ImDrawListPtr dl, Vector2 p, Vector2 size, Characteristics? c, IDalamudTextureWrap? tex, float edge)
    {
        var frame = c?.PicFrame ?? "";
        var known = Frames.FirstOrDefault(f => f.Id == frame);
        if (known.Name == null) { known = Frames[1]; frame = ""; }   // from a newer version: silver
        var bare = frame == "none";
        var min = p - new Vector2(edge);
        var max = p + size + new Vector2(edge);
        var small = Math.Min(size.X, size.Y) < 80 * S;
        var thick = bare ? 0 : small ? edge : Math.Clamp(Math.Min(size.X, size.Y) * 0.07f, 7 * S, 30 * S);
        var (a, b) = bare ? (p, p + size) : (min + new Vector2(thick), max - new Vector2(thick));

        if (small && !bare) dl.AddRect(min + new Vector2(edge / 2), max - new Vector2(edge / 2), U(known.Edge), 0, ImDrawFlags.None, edge);
        Back(dl, a, b, c);
        if (tex != null)
        {
            // fill the opening, cropped evenly at the sides and from the bottom
            var ta = (float)tex.Width / tex.Height;
            var fa = (b.X - a.X) / (b.Y - a.Y);
            Vector2 uv0 = Vector2.Zero, uv1 = Vector2.One;
            if (ta > fa) { var w = fa / ta; uv0.X = (1 - w) / 2; uv1.X = (1 + w) / 2; }
            else uv1.Y = ta / fa;
            dl.AddImage(tex.Handle, a, b, uv0, uv1, U(1, 1, 1, 1));
        }
        else if (string.IsNullOrEmpty(c?.PicBack))
            dl.AddRectFilledMultiColor(a, b, U(0.1f, 0.45f, 0.78f, 1), U(0.1f, 0.45f, 0.78f, 1), U(0.02f, 0.12f, 0.32f, 1), U(0.02f, 0.12f, 0.32f, 1));
        if (!small && !bare) Nine(dl, min, max, frame == "" ? "silver" : frame, thick);
    }

    /// <summary>What's behind the picture: nothing, a colour, or one of the scenes (cropped to fit).</summary>
    private static void Back(ImDrawListPtr dl, Vector2 a, Vector2 b, Characteristics? c)
    {
        var back = c?.PicBack ?? "";
        if (back == "") return;
        if (back == "colour") { dl.AddRectFilled(a, b, U(FromHex(c!.PicBackColor, new Vector4(0.1f, 0.3f, 0.6f, 1f)))); return; }
        if (Backs.All(x => x.Id != back)) return;
        var fa = (b.X - a.X) / (b.Y - a.Y);
        const float ta = 480f / 640f;
        Vector2 uv0 = Vector2.Zero, uv1 = Vector2.One;
        if (ta > fa) { var w = fa / ta; uv0.X = (1 - w) / 2; uv1.X = (1 + w) / 2; }
        else { var h = ta / fa; uv0.Y = (1 - h) / 2; uv1.Y = (1 + h) / 2; }
        dl.AddImage(Pic($"back_{back}.jpg"), a, b, uv0, uv1, U(1, 1, 1, 1));
    }

    private static void Nine(ImDrawListPtr dl, Vector2 min, Vector2 max, string frame, float thick)
    {
        var k = thick / Inset;
        var tex = Pic(k < 0.6f ? $"frame_{frame}_s.png" : $"frame_{frame}.png");   // a smaller drawing for smaller pictures: crisp at both
        var cs = Corner * k;
        Span<float> u = [0, Corner / Canvas, 1 - Corner / Canvas, 1];
        Span<float> x = [min.X, min.X + cs, max.X - cs, max.X];
        Span<float> y = [min.Y, min.Y + cs, max.Y - cs, max.Y];
        for (var j = 0; j < 3; j++)
            for (var i = 0; i < 3; i++)
                if (i != 1 || j != 1)
                    dl.AddImage(tex, new Vector2(x[i], y[j]), new Vector2(x[i + 1], y[j + 1]), new Vector2(u[i], u[j]), new Vector2(u[i + 1], u[j + 1]), U(1, 1, 1, 1));
    }

    // ---------- choosing ----------

    /// <summary>Call after OpenPopup("##picstyle"): the picture as it'll look, and every frame and background to click. True when something changed.</summary>
    public static bool Popup(Characteristics c, string url)
    {
        var changed = false;
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("##picstyle"))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            Options.VioletTitle("Frame and Background");
            var o = ImGui.GetCursorScreenPos();
            var big = new Vector2(168, 224) * S;
            Draw(ImGui.GetWindowDrawList(), o + new Vector2(8 * S), big, c, ImageCache.GetSmall(url, (int)big.X, (int)big.Y), 5 * S);

            const int per = 7;
            var tile = new Vector2(54, 72) * S;
            var step = tile + new Vector2(12 * S);
            var x = o.X + big.X + 34 * S;
            var y = o.Y;
            var f = c.PicFrame; var bk = c.PicBack;
            y = Heading(x, y, "Frame", Frames.FirstOrDefault(n => n.Id == f).Name ?? "Silver", "");
            for (var i = 0; i < Frames.Length; i++)
            {
                var id = Frames[i].Id;
                var look = new Characteristics { PicFrame = id, PicBack = bk == "" ? "menu" : bk, PicBackColor = c.PicBackColor };
                if (Tile($"##pf{i}", new Vector2(x + i % per * step.X, y + i / per * step.Y), tile, look, Frames[i].Name, f == id)) { c.PicFrame = id; changed = true; }
            }
            y += (Frames.Length + per - 1) / per * step.Y + 4 * S;
            // a photo covers its background completely, so say why nothing seems to happen
            var solid = ImageCache.SeeThrough(url) == false;
            y = Heading(x, y, "Background", Backs.FirstOrDefault(n => n.Id == bk).Name ?? "Transparent", solid ? "shows behind cut-out pictures; this one has no see-through parts" : "");
            for (var i = 0; i < Backs.Length; i++)
            {
                var id = Backs[i].Id;
                var look = new Characteristics { PicFrame = "none", PicBack = id, PicBackColor = c.PicBackColor };
                if (Tile($"##pb{i}", new Vector2(x + i % per * step.X, y + i / per * step.Y), tile, look, Backs[i].Name, bk == id)) { c.PicBack = id; changed = true; }
            }
            y += (Backs.Length + per - 1) / per * step.Y;
            if (c.PicBack == "colour")
            {
                ImGui.SetCursorScreenPos(new Vector2(o.X + 8 * S, o.Y + big.Y + 26 * S));
                var hex = c.PicBackColor;
                Options.Swatch("picback", ref hex, 28 * S, Labels.JobColors);
                if (hex != c.PicBackColor) { c.PicBackColor = hex; changed = true; }
                using (Use(Small)) Text(new Vector2(o.X + 46 * S, o.Y + big.Y + 32 * S), "Colour", Aqua);
            }
            ImGui.SetCursorScreenPos(o);
            ImGui.Dummy(new Vector2(x - o.X + per * step.X, Math.Max(y - o.Y, big.Y + 60 * S)));
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
        return changed;
    }

    private static float Heading(float x, float y, string what, string now, string note)
    {
        using (Use(Small))
        {
            Text(new Vector2(x, y), what, Gold);
            var w = Measure(what).X + 10 * S;
            Text(new Vector2(x + w, y), now, White);
            if (note != "") Text(new Vector2(x + w + Measure(now).X + 10 * S, y), note, Soft);
            return y + Measure(what).Y + 6 * S;
        }
    }

    private static bool Tile(string id, Vector2 p, Vector2 size, Characteristics look, string name, bool on)
    {
        var dl = ImGui.GetWindowDrawList();
        if (look.PicFrame == "none" && look.PicBack == "")   // transparent: the usual checks
            for (var i = 0; i < 6 * 8; i++)
            {
                var q = p + new Vector2(i % 6, i / 6) * (size.X / 6);
                dl.AddRectFilled(q, q + new Vector2(size.X / 6), (i % 6 + i / 6) % 2 == 0 ? U(0.35f, 0.42f, 0.55f, 1) : U(0.2f, 0.26f, 0.38f, 1));
            }
        else
        {
            Back(dl, p, p + size, look);
            if (look.PicFrame != "none") Nine(dl, p, p + size, look.PicFrame == "" ? "silver" : look.PicFrame, 9 * S);
        }
        var (clicked, hov) = Hit(id, p, size);
        if (on || hov) dl.AddRect(p - new Vector2(3 * S), p + size + new Vector2(3 * S), U(on ? Gold : Aqua), 0, ImDrawFlags.None, 2.2f * S);
        if (hov) ImGui.SetTooltip(name);
        if (clicked) Sfx.Request(Sfx.Kind.Confirm);
        return clicked && !on;
    }
}
