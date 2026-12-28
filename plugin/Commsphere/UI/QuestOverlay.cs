using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>What the quest you're following puts on the screen: words along the bottom, a title as a step begins, the time left.</summary>
public static class QuestOverlay
{
    public static void Draw()
    {
        if (!Plugin.Cs.IsLoggedIn) return;
        Names();
        var step = Following.Step;
        if (Subtitles.Now == null && Subtitles.Card == "" && step == null) return;
        S = ImGuiHelpers.GlobalScale * Plugin.Config.UiScale;
        var vp = ImGui.GetMainViewport();
        var dl = ImGui.GetBackgroundDrawList();
        var mid = vp.Pos.X + vp.Size.X / 2;

        if (Subtitles.Now is { } l)
        {
            var a = (float)Math.Clamp(Math.Min(Subtitles.Age / 0.25, (l.For - Subtitles.Age) / 0.35), 0, 1);
            // out of the way of the battle's own menus
            var y = vp.Pos.Y + vp.Size.Y * (CombatStage.Busy ? 0.15f : 0.78f);
            if (l.Who != "") { Words(dl, Blitz.Num, l.Who, mid, y, Gold with { W = a }); y += 32 * S; }
            foreach (var row in Rows(l.Text, vp.Size.X * 0.52f)) { Words(dl, Blitz.Title, row, mid, y, White with { W = a }); y += 39 * S; }
        }

        if (Subtitles.Card != "")
        {
            var t = Subtitles.CardAge;
            var a = (float)Math.Clamp(Math.Min(t / 0.6, (4.5 - t) / 0.9), 0, 1);
            var y = vp.Pos.Y + vp.Size.Y * 0.24f;
            float w;
            using (Use(Blitz.Title)) w = Math.Max(Measure(Subtitles.Card).X, 240 * S) / 2 + 50 * S;
            w *= (float)Math.Clamp(t / 0.5, 0, 1);
            Words(dl, Blitz.Title, Subtitles.Card, mid, y, White with { W = a });
            var line = y + 42 * S;
            uint C(float k) => ImGui.GetColorU32(Gold with { W = k * a });
            dl.AddRectFilledMultiColor(new Vector2(mid - w, line), new Vector2(mid, line + 2 * S), C(0), C(1), C(1), C(0));
            dl.AddRectFilledMultiColor(new Vector2(mid, line), new Vector2(mid + w, line + 2 * S), C(1), C(0), C(0), C(1));
            if (Subtitles.CardUnder != "") Words(dl, Menu, Subtitles.CardUnder, mid, line + 10 * S, LightAqua with { W = a });
        }

        if (step == null || CombatStage.Busy) return;
        var top = vp.Pos.Y + vp.Size.Y * 0.12f;
        if (Following.Left is { } left)
            Words(dl, Blitz.Title, $"{(int)left}:{(int)(left * 60 % 60):00}", mid, top, left <= 1 ? Orange : White);
        if (Following.SearchDone > 0)
        {
            var (a, b) = (new Vector2(mid - 110 * S, vp.Pos.Y + vp.Size.Y * 0.70f), new Vector2(mid + 110 * S, vp.Pos.Y + vp.Size.Y * 0.70f + 10 * S));
            Words(dl, Menu, "Searching", mid, a.Y - 30 * S, White);
            dl.AddRectFilled(a - new Vector2(2 * S), b + new Vector2(2 * S), ImGui.GetColorU32(new Vector4(0.01f, 0.05f, 0.14f, 0.85f)));
            dl.AddRectFilled(a, new Vector2(a.X + (b.X - a.X) * (float)Following.SearchDone, b.Y), ImGui.GetColorU32(Aqua));
        }
        if (Cast.Resting && step.Goal?.Kind == "battle" && Subtitles.Now == null) Words(dl, Menu, "Walk on when you're ready for the next battle.", mid, vp.Pos.Y + vp.Size.Y * 0.72f, White);
        if (Cast.Why != "") Words(dl, Menu, Cast.Why, mid, vp.Pos.Y + vp.Size.Y * 0.72f, Orange);
    }

    /// <summary>Whoever a quest's put in the world has their name over them, and whoever's being put there says how.</summary>
    private static void Names()
    {
        if (CombatStage.Busy || Stand.Here.Count + Cast.Here.Count == 0 && Stand.Hand == null) return;
        S = ImGuiHelpers.GlobalScale * Plugin.Config.UiScale;
        var dl = ImGui.GetBackgroundDrawList();
        var me = Plugin.Ot.LocalPlayer?.Position ?? default;
        foreach (var v in Stand.Here.Concat(Cast.Here))
        {
            var far = Vector3.Distance(v.At, me);
            if (v.Seen < 0.5f || far > 45 || !Plugin.Gui.WorldToScreen(v.At + new Vector3(0, Puppets.Tall(v) * Math.Max(1, v.Who.Size) + 0.35f, 0), out var p)) continue;
            Words(dl, Menu, v.Who.Name, p.X, p.Y - 22 * S, (v.Who == Stand.Hand ? Gold : v.Who.Person ? LightAqua : new Vector4(1f, 0.75f, 0.7f, 1)) with { W = Math.Clamp((45 - far) / 12, 0, 1) });
        }
        if (Stand.Hand is not { } h) return;
        var vp = ImGui.GetMainViewport();
        Words(dl, Blitz.Title, $"Click where {h.Name} stands", vp.Pos.X + vp.Size.X / 2, vp.Pos.Y + vp.Size.Y * 0.12f, White);
        Words(dl, Menu, "Right-click to leave it", vp.Pos.X + vp.Size.X / 2, vp.Pos.Y + vp.Size.Y * 0.12f + 42 * S, Soft);
    }

    private static void Words(ImDrawListPtr dl, Dalamud.Interface.ManagedFontAtlas.IFontHandle? f, string s, float mid, float y, Vector4 col)
    {
        s = Disguise.Of(s);
        using (Use(f))
        {
            var p = new Vector2(mid - ImGui.CalcTextSize(s).X / 2, y);
            var dark = ImGui.GetColorU32(new Vector4(0, 0.02f, 0.08f, 0.8f * col.W));
            for (var i = 0; i < 8; i++) { var (sin, cos) = MathF.SinCos(i * MathF.PI / 4); dl.AddText(p + new Vector2(cos, sin) * 1.6f * S, dark, s); }
            dl.AddText(p, ImGui.GetColorU32(col), s);
        }
    }

    /// <summary>Broken where it fits, and into lines of about the same length rather than one long and one word.</summary>
    public static List<string> Rows(string s, float most)
    {
        using (Use(Blitz.Title))
        {
            var all = ImGui.CalcTextSize(s).X;
            var want = all <= most ? most : Math.Min(most, all / MathF.Ceiling(all / most) * 1.12f);
            var rows = new List<string>();
            var row = "";
            foreach (var w in s.Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var longer = row == "" ? w : row + " " + w;
                if (row != "" && ImGui.CalcTextSize(longer).X > want) { rows.Add(row); row = w; } else row = longer;
            }
            if (row != "") rows.Add(row);
            return rows;
        }
    }

    // ---------- on the game's own map ----------

    /// <summary>The trail of the quest you're following, on whichever zone's map is open: gold ahead of you, dim behind.</summary>
    public static void OnMap(ImDrawListPtr dl, Func<float, float, Vector2> to, uint territory, int ward, float scale)
    {
        if (Following.Step is not { } s) return;
        var here = RpMap.Where();
        var done = here is { } h && h.Territory == territory ? Trails.Along(s.Trail, territory, h.Pos.X, h.Pos.Z) : null;
        Line(dl, s.Trail, to, territory, scale, done);
        if (s.Goal is { Territory: > 0 } g && g.Territory == territory && (g.Ward == 0 || ward == 0 || g.Ward == ward)) End(dl, to(g.X, g.Z), scale, g.Kind == "battle");
    }

    public static void End(ImDrawListPtr dl, Vector2 at, float scale, bool fight)
    {
        var t = (float)(ImGui.GetTime() % 1.6 / 1.6);
        var col = fight ? new Vector4(1f, 0.45f, 0.36f, 1f) : Gold;
        dl.AddCircle(at, (9 + 9 * t) * scale, ImGui.GetColorU32(col with { W = 1 - t }), 28, 2f * scale);
        dl.AddCircleFilled(at, 8.5f * scale, ImGui.GetColorU32(new Vector4(0.02f, 0.05f, 0.16f, 1f)), 24);
        dl.AddCircleFilled(at, 6.5f * scale, ImGui.GetColorU32(col), 24);
    }

    /// <summary>A dotted line with a dark edge, the dots evenly spaced however the points are.</summary>
    public static void Line(ImDrawListPtr dl, List<TrailPoint> p, Func<float, float, Vector2> to, uint territory, float scale, float? done = null)
    {
        float all = 0, at = 0, carry = 0;
        for (var i = 0; i + 1 < p.Count; i++) if (p[i].T == p[i + 1].T) all += Vector2.Distance(new(p[i].X, p[i].Z), new(p[i + 1].X, p[i + 1].Z));
        var dark = ImGui.GetColorU32(new Vector4(0.01f, 0.05f, 0.18f, 0.9f));
        for (var i = 0; i + 1 < p.Count; i++)
            if (p[i].T == territory && p[i + 1].T == territory) { dl.AddLine(to(p[i].X, p[i].Z), to(p[i + 1].X, p[i + 1].Z), dark, 7f * scale); dl.AddCircleFilled(to(p[i + 1].X, p[i + 1].Z), 3.5f * scale, dark, 12); }
        for (var i = 0; i + 1 < p.Count; i++)
        {
            if (p[i].T != p[i + 1].T) continue;
            var real = Vector2.Distance(new(p[i].X, p[i].Z), new(p[i + 1].X, p[i + 1].Z));
            if (p[i].T == territory)
            {
                var (a, b) = (to(p[i].X, p[i].Z), to(p[i + 1].X, p[i + 1].Z));
                var len = Vector2.Distance(a, b);
                var gap = 8f * scale;
                var d = carry;
                for (; d < len && len > 0.01f; d += gap)
                {
                    var k = d / len;
                    var past = done is { } f && all > 0 && (at + real * k) / all < f;
                    dl.AddCircleFilled(Vector2.Lerp(a, b, k), 2.2f * scale, ImGui.GetColorU32(past ? new Vector4(0.45f, 0.55f, 0.75f, 0.9f) : new Vector4(1f, 0.84f, 0.42f, 1f)), 10);
                }
                carry = d - len;
            }
            at += real;
        }
    }
}
