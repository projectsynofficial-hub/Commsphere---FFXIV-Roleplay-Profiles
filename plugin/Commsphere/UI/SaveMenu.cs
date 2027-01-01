using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>Where you save, and where you go back to a save: a page of files, newest first, each with its place, its face and its time.</summary>
public static class SaveMenu
{
    private enum At { Shut, Ask, Files, Sure, Told }
    private static At at;
    private static bool loading;
    private static QuestProgress? who;
    private static int pick, yes, top;
    private static DateTime since;
    private static float u;
    private static Vector2 o;
    private static ImDrawListPtr dl;

    public static bool Open => at != At.Shut;

    public static void Ask(QuestProgress p) { (who, loading, at, yes, top) = (p, false, At.Ask, 0, 0); Opened(); }
    /// <param name="picked">What to do with the one that's chosen.</param>
    public static void Load(QuestProgress p, Action<int> picked) { (who, loading, at, pick, top, then) = (p, true, At.Files, 0, 0, picked); Opened(); }
    private static Action<int>? then;
    private static void Opened() { since = DateTime.UtcNow; focus = true; escHit = false; }
    private static bool focus;
    public static void Shut() { if (at == At.Shut) return; at = At.Shut; who = null; }
    private static void Leave() { var was = loading; Shut(); if (!was) Saves.Close(); }

    private static DateTime escSeen;
    private static bool escHit;
    /// <summary>Before the game looks at its keys each frame: Escape backs out of this, and the game doesn't hear it.</summary>
    internal static void Keys()
    {
        const Dalamud.Game.ClientState.Keys.VirtualKey esc = Dalamud.Game.ClientState.Keys.VirtualKey.ESCAPE;
        if (!Plugin.Keys[esc] || !Open && (DateTime.UtcNow - escSeen).TotalSeconds > 0.2) return;
        // holding it isn't pressing it again, and the press that shut this isn't the game's either
        if ((DateTime.UtcNow - escSeen).TotalSeconds > 0.2) escHit = true;
        escSeen = DateTime.UtcNow;
        Plugin.Keys[esc] = false;
    }
    private static bool Escape() { var was = escHit || ImGui.IsKeyPressed(ImGuiKey.Escape, false); escHit = false; return was; }

    private static uint C(float r, float g, float b, float a = 1) => ImGui.GetColorU32(new Vector4(r, g, b, a));
    private static Vector2 P(float x, float y) => o + new Vector2(x, y) * u;

    private static void Word(float x, float y, string s, float px, int align = 0, float wide = 9999, float a = 1)
    {
        using var f = Use(Battle);
        s = Disguise.Of(s);
        var font = ImGui.GetFont();
        var k = px * u / ImGui.GetFontSize();
        var w = ImGui.CalcTextSize(s).X * k;
        if (w > wide * u) { while (s.Length > 1 && ImGui.CalcTextSize(s + "...").X * k > wide * u) s = s[..^1]; s = s.TrimEnd() + "..."; w = ImGui.CalcTextSize(s).X * k; }
        var p = P(x, y) - new Vector2(align == 0 ? 0 : align == 1 ? w : w / 2, 0);
        dl.AddText(font, px * u, p + new Vector2(2.5f, 2.5f) * u, C(0.02f, 0.02f, 0.07f, 0.85f * a), s);
        dl.AddText(font, px * u, p, C(1, 1, 1, a), s);
    }

    public static void Draw()
    {
        if (at == At.Shut) return;
        if (who is not { Quest: { } q } p || Plugin.Ot.LocalPlayer == null || CombatStage.Busy) { Leave(); return; }
        var vp = ImGui.GetMainViewport();
        // what it asks first is a small box, and the world around it is still yours to turn
        var small = at == At.Ask;
        u = Math.Min(vp.Size.Y / 1080, vp.Size.X / 1920);
        var (pos, size) = small ? (vp.Pos + new Vector2(vp.Size.X / 2 - Wide / 2 * u, vp.Size.Y * 0.56f), new Vector2(Wide, 84) * u) : (vp.Pos, vp.Size);
        ImGui.SetNextWindowPos(pos);
        ImGui.SetNextWindowSize(size);
        if (focus) { ImGui.SetNextWindowFocus(); focus = false; }
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        if (ImGui.Begin(small ? "##commspheresave" : "##commspheresaves", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoNav))
        {
            Page(ImGui.GetWindowDrawList(), pos, size, p, q);
            GameCursor.Mark();
        }
        ImGui.End();
        ImGui.PopStyleVar(3);
    }
    private const float Wide = 168;

    public static void Page(ImDrawListPtr list, Vector2 pos, Vector2 size, QuestProgress p, WsItem q)
    {
        dl = list;
        var age = (float)(DateTime.UtcNow - since).TotalSeconds;
        var esc = Escape();
        var back = age > 0.15f && (esc || ImGui.IsMouseClicked(ImGuiMouseButton.Right));
        if (at == At.Ask) { o = pos; Small2(age > 0.15f && (esc || ImGui.IsWindowHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))); return; }
        u = Math.Min(size.Y / 1080, size.X / 1920);
        o = pos + (size - new Vector2(1920, 1080) * u) / 2;
        Back(pos, size);
        Files(p, q, back && at == At.Files);
        if (at == At.Sure) Sure(p, back);
        if (at == At.Told) { Box(P(560, 470), P(1360, 590)); Word(960, 508, "Saved.", 42, 2); if (age > 0.9f) Leave(); }
    }

    // the first thing it asks: small, over the world, with nothing else on it
    private static void Small2(bool back)
    {
        Box(P(3, 3), P(Wide - 7, 77));
        for (var i = 0; i < 2; i++)
        {
            var (a, b) = (P(10, 9 + i * 32), P(Wide - 14, 39 + i * 32));
            var hit = Press($"ask{i}", a, b, ref yes, i);
            if (yes == i) dl.AddRectFilledMultiColor(a, b, C(0.55f, 0.60f, 1, 0.55f), C(0.55f, 0.60f, 1, 0), C(0.55f, 0.60f, 1, 0), C(0.55f, 0.60f, 1, 0.55f));
            Word(56, 13 + i * 32, i == 0 ? "Save" : "Cancel", 21);
            if (hit && i == 0) { Sfx.Request(Sfx.Kind.Confirm); (at, pick, top) = (At.Files, 0, 0); Opened(); return; }
            if (hit) back = true;
        }
        Hand(P(47, 24 + yes * 32), 0.55f);
        if (back) { Sfx.Request(Sfx.Kind.Back); Leave(); }
    }

    /// <summary>Somewhere to click. The pointer goes to whatever the mouse is on.</summary>
    private static bool Press(string id, Vector2 a, Vector2 b, ref int on, int me)
    {
        ImGui.SetCursorScreenPos(a);
        var hit = ImGui.InvisibleButton("##sv" + id, b - a);
        if (ImGui.IsItemHovered() && on != me) { on = me; Sfx.Request(Sfx.Kind.Move); }
        return hit;
    }

    private const float X0 = 162, X1 = 1716, Pic = 1462, Y0 = 176, High = 158, Gap = 6;
    private const int Shown = 5;

    private static void Files(QuestProgress p, WsItem q, bool back)
    {
        var extra = loading ? 0 : 1;
        var n = p.Files().Count + extra;
        // what it's asking, on a strip of dark that runs out to nothing
        Word(150, 62, "HELP", 24);
        dl.AddRectFilledMultiColor(P(150, 94), P(1500, 146), C(0.02f, 0.02f, 0.06f), C(0.20f, 0.18f, 0.42f, 0), C(0.20f, 0.18f, 0.42f, 0), C(0.02f, 0.02f, 0.06f));
        dl.AddLine(P(150, 146), P(1500, 146), C(1, 1, 1, 0.45f), 2 * u);
        Word(172, 98, loading ? "Choose a file to load" : "Choose where to save", 40);
        Word(X1, 126, $"{p.Files().Count}/{Saves.Most}", 32, 1);

        if (at == At.Files)
        {
            var wheel = ImGui.GetIO().MouseWheel;
            if (wheel != 0) top -= Math.Sign(wheel);
            top = Math.Clamp(top, 0, Math.Max(0, n - Shown));
        }
        for (var r = 0; r < Shown && top + r < n; r++)
        {
            var i = top + r;
            var y = Y0 + r * (High + Gap);
            var (a, b) = (P(X0, y), P(X1, y + High));
            var hit = at == At.Files && Press($"row{r}", a, b, ref pick, i);
            // newest at the top
            var k = p.Files().Count - 1 - (i - extra);
            Row(a, b, y, i == pick);
            if (i < extra) Blank(y); else File(y, k + 1, p.Files()[k], q);
            if (i == pick && at is At.Files or At.Sure && i == pick) Hand(P(X0 - 4, y + High * 0.52f));
            if (hit)
            {
                Sfx.Request(Sfx.Kind.Confirm);
                if (i < extra) { Put(p, -1); return; }
                (at, yes, pick, since) = (At.Sure, loading ? 0 : 1, i, DateTime.UtcNow);
                return;
            }
        }
        // how far down the list it is
        var (s0, s1) = (Y0 + 4, Y0 + Shown * (High + Gap) - 10);
        dl.AddRectFilled(P(1752, s0), P(1766, s1), C(0.93f, 0.95f, 1, 0.9f), 7 * u);
        var part = Math.Max(0.12f, Math.Min(1, Shown / (float)Math.Max(1, n)));
        var down = n > Shown ? top / (float)(n - Shown) * (1 - part) : 0;
        dl.AddRectFilled(P(1750, s0 + (s1 - s0) * down), P(1768, s0 + (s1 - s0) * (down + part)), C(0.10f, 0.09f, 0.26f), 7 * u);
        if (n == 0) Word(960, 500, "No files yet.", 42, 2);
        if (back) { Sfx.Request(Sfx.Kind.Back); Leave(); }
    }

    private static void Row(Vector2 a, Vector2 b, float y, bool lit)
    {
        dl.AddRectFilledMultiColor(a, b, C(0.60f, 0.61f, 0.85f, 0.75f), C(0.50f, 0.52f, 0.78f, 0.75f), C(0.36f, 0.38f, 0.66f, 0.80f), C(0.44f, 0.45f, 0.73f, 0.80f));
        if (lit) dl.AddRectFilledMultiColor(a, b, C(0.85f, 0.88f, 1, 0.28f), C(0.85f, 0.88f, 1, 0.04f), C(0.85f, 0.88f, 1, 0.04f), C(0.85f, 0.88f, 1, 0.28f));
        dl.AddRectFilledMultiColor(a, P(X1, y + 48), C(0.01f, 0.01f, 0.05f), C(0.45f, 0.43f, 0.74f, 0.9f), C(0.45f, 0.43f, 0.74f, 0.9f), C(0.01f, 0.01f, 0.05f));
        dl.AddLine(P(X0, y + 48), P(Pic, y + 48), C(0.90f, 0.91f, 1, 0.75f), 2 * u);
        dl.AddRect(a, b, C(0.94f, 0.95f, 1, 0.85f), 0, ImDrawFlags.None, 2.5f * u);
    }

    private static void Blank(float y)
    {
        Word(X0 + 14, y + 84, "New save", 40);
        dl.AddRectFilled(P(Pic, y + 2), P(X1 - 2, y + High - 2), C(0.13f, 0.13f, 0.17f));
        var c = P((Pic + X1) / 2, y + High / 2);
        dl.AddCircle(c, 37 * u, C(0.90f, 0.91f, 0.95f), 48, 3.5f * u);
        dl.AddLine(c - new Vector2(19 * u, 0), c + new Vector2(19 * u, 0), C(0.90f, 0.91f, 0.95f), 5 * u);
        dl.AddLine(c - new Vector2(0, 19 * u), c + new Vector2(0, 19 * u), C(0.90f, 0.91f, 0.95f), 5 * u);
    }

    private static void File(float y, int number, QuestSave s, WsItem q)
    {
        var when = DateTimeOffset.FromUnixTimeMilliseconds(s.At).LocalDateTime;
        Word(X0 + 16, y + 3, number.ToString(), 38);
        Word(X0 + 116, y + 3, s.Where, 38, 0, 700);
        Word(Pic - 16, y + 3, when.ToString("g"), 38, 1);
        var (fa, fb) = (P(X0 + 14, y + 56), P(X0 + 14 + 138, y + High - 10));
        dl.AddRectFilled(fa, fb, C(0.08f, 0.08f, 0.22f, 0.8f));
        if (Mine() is { Picture.Length: > 0 } me && ImageCache.GetFace(me.Picture, (int)(138 * u), (int)((High - 66) * u), me.Frame) is { } face) dl.AddImage(face.Handle, fa, fb);
        else Word((X0 + 83), y + 74, (s.Name.Length > 0 ? s.Name[..1] : "?"), 54, 2);
        dl.AddRect(fa, fb, C(0.94f, 0.95f, 1, 0.6f), 0, ImDrawFlags.None, 2 * u);
        Word(X0 + 176, y + 56, s.Name, 36, 0, 420);
        Word(X0 + 176, y + 104, $"Play time: {(long)s.Played / 3600:00}:{(long)s.Played / 60 % 60:00}:{(long)s.Played % 60:00}", 36);
        Word(Pic - 16, y + 56, $"Stage {s.Step + 1} of {q.Data.Steps.Count}", 36, 1);
        Word(Pic - 16, y + 104, Workshop.Fill(q.Data.Steps.ElementAtOrDefault(s.Step)?.Title ?? ""), 36, 1, 560);
        var (pa, pb) = (P(Pic, y + 2), P(X1 - 2, y + High - 2));
        dl.AddRectFilled(pa, pb, C(0.08f, 0.08f, 0.20f));
        if (Scene(s.Place) is { } path)
            try
            {
                if (Plugin.Tp.GetFromGame(path).GetWrapOrDefault() is { } t)
                {
                    // as much of the middle of it as fits the frame
                    var want = (pb.X - pa.X) / (pb.Y - pa.Y) / (t.Width / (float)t.Height);
                    var (cx, cy) = want < 1 ? (want / 2, 0.5f) : (0.5f, 0.5f / want);
                    dl.AddImage(t.Handle, pa, pb, new Vector2(0.5f - cx * 0.9f, 0.5f - cy * 0.9f), new Vector2(0.5f + cx * 0.9f, 0.5f + cy * 0.9f));
                }
            }
            catch { /* no picture of that one */ }
        dl.AddLine(P(Pic, y), P(Pic, y + High), C(0.94f, 0.95f, 1, 0.85f), 2.5f * u);
    }

    private static readonly Dictionary<uint, string?> scenes = [];
    /// <summary>The game's own picture of a place, the one it shows on the way there.</summary>
    private static string? Scene(uint place)
    {
        if (place == 0) return null;
        if (scenes.TryGetValue(place, out var had)) return had;
        string? got = null;
        try
        {
            if (Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().TryGetRow(place, out var t) && t.LoadingImage.ValueNullable?.FileName.ExtractText() is { Length: > 0 } n)
                got = new[] { $"ui/loadingimage/{n}_hr1.tex", $"ui/loadingimage/{n}.tex" }.FirstOrDefault(Plugin.Dm.FileExists);
        }
        catch { /* then it goes without */ }
        return scenes[place] = got;
    }

    private static Fighter? mine;
    private static DateTime nextMine;
    private static Fighter? Mine()
    {
        if (DateTime.UtcNow > nextMine) { nextMine = DateTime.UtcNow.AddSeconds(20); try { mine = BattleSetupWindow.Mine(); } catch { mine = null; } }
        return mine;
    }

    private static void Sure(QuestProgress p, bool back)
    {
        Box(P(560, 440), P(1360, 640));
        var chose = -1;
        Word(960, 468, loading ? "Load this file?" : "Save over this file?", 42, 2);
        for (var i = 0; i < 2; i++)
        {
            var (a, b) = (P(660 + i * 330, 552), P(930 + i * 330, 612));
            if (Press($"sure{i}", a, b, ref yes, i)) chose = i;
            dl.AddRectFilledMultiColor(a, b, C(0.35f, 0.38f, 0.80f, yes == i ? 0.95f : 0.35f), C(0.14f, 0.15f, 0.48f, yes == i ? 0.95f : 0.35f), C(0.10f, 0.11f, 0.40f, yes == i ? 0.95f : 0.35f), C(0.26f, 0.28f, 0.68f, yes == i ? 0.95f : 0.35f));
            dl.AddRect(a, b, C(0.75f, 0.78f, 1, yes == i ? 0.9f : 0.3f), 0, ImDrawFlags.None, 2 * u);
            Word(795 + i * 330, 558, i == 0 ? "Yes" : "No", 42, 2);
        }
        Hand(P(672 + yes * 330, 584));
        if (back || chose == 1) { Sfx.Request(Sfx.Kind.Back); (at, since) = (At.Files, DateTime.UtcNow); return; }
        if (chose != 0) return;
        var k = p.Files().Count - 1 - (pick - (loading ? 0 : 1));
        if (!loading) { Put(p, k); return; }
        Sfx.Request(Sfx.Kind.Confirm);
        Shut();
        then?.Invoke(k);
    }

    private static void Put(QuestProgress p, int over)
    {
        Saves.Save(p, over);
        Sfx.Request(Sfx.Kind.Confirm);
        (at, since) = (At.Told, DateTime.UtcNow);
    }

    // ---------- what it's drawn with ----------

    private static void Box(Vector2 a, Vector2 b)
    {
        dl.AddRectFilled(a + new Vector2(8, 8) * u, b + new Vector2(8, 8) * u, C(0, 0, 0.05f, 0.35f));
        dl.AddRectFilledMultiColor(a, b, C(0.30f, 0.33f, 0.74f, 0.97f), C(0.20f, 0.22f, 0.60f, 0.97f), C(0.08f, 0.09f, 0.34f, 0.97f), C(0.14f, 0.15f, 0.46f, 0.97f));
        dl.AddRect(a, b, C(0.08f, 0.08f, 0.25f), 0, ImDrawFlags.None, 6 * u);
        dl.AddRect(a, b, C(0.80f, 0.83f, 1), 0, ImDrawFlags.None, 2.5f * u);
    }

    private static void Hand(Vector2 tip, float big = 1)
    {
        var u = SaveMenu.u * big;
        var bob = MathF.Sin((float)ImGui.GetTime() * 5) * 3 * u;
        tip.X += bob;
        var c = tip - new Vector2(44 * u, 0);
        for (var i = 4; i >= 1; i--) dl.AddCircleFilled(c, (15 + i * 2.4f) * u, C(1f, 0.66f, 0.05f, 0.13f), 28);
        dl.AddCircleFilled(c, 16 * u, C(0.95f, 0.56f, 0.02f), 28);
        dl.AddCircleFilled(c + new Vector2(-2, -2) * u, 12 * u, C(1f, 0.78f, 0.16f), 28);
        dl.AddTriangleFilled(c + new Vector2(-10, -9) * u, c + new Vector2(2, 0) * u, c + new Vector2(-6, 11) * u, C(0.35f, 0.22f, 0.02f));
        Vector2 b = c - new Vector2(3 * u, 0), h = b - new Vector2(0, 14 * u), l = b + new Vector2(0, 14 * u);
        dl.AddTriangleFilled(h - new Vector2(2, 4) * u, l + new Vector2(-2, 4) * u, tip + new Vector2(6 * u, 0), C(0.05f, 0.05f, 0.06f));
        dl.AddTriangleFilled(h, tip, b, C(0.93f, 0.93f, 0.95f));
        dl.AddTriangleFilled(l, tip, b, C(0.58f, 0.58f, 0.62f));
    }

    // a lilac sheet with slow rings of water across it, and a big wheel of them in the corner
    private static void Back(Vector2 pos, Vector2 size)
    {
        var end = pos + size;
        dl.AddRectFilledMultiColor(pos, end, C(0.50f, 0.49f, 0.76f), C(0.62f, 0.64f, 0.86f), C(0.50f, 0.58f, 0.78f), C(0.40f, 0.40f, 0.68f));
        dl.PushClipRect(pos, end, true);
        var t = (float)ImGui.GetTime();
        var hub = P(1560, 60);
        for (var i = 0; i < 9; i++)
        {
            var r = (150 + i * 46 + (i % 3) * 9) * u;
            dl.AddCircle(hub, r, C(0.30f, 0.30f, 0.60f, 0.16f), 96, (i % 3 == 0 ? 16 : 5) * u);
            for (var k = 0; k < 3; k++) { var q = t * 0.05f * (i % 2 == 0 ? 1 : -1) + k * MathF.Tau / 3 + i; dl.PathArcTo(hub, r, q, q + 0.7f, 24); dl.PathStroke(C(0.86f, 0.88f, 1, 0.10f), ImDrawFlags.None, 7 * u); }
        }
        for (var i = 0; i < 26; i++)
        {
            var c = new Vector2(pos.X + Frac(i * 0.618f) * size.X, pos.Y + Frac(i * 0.377f + 0.13f) * size.Y);
            var k = Frac(t * 0.035f + i * 0.271f);
            dl.AddCircle(c, (30 + 190 * k) * u, C(0.88f, 0.92f, 1, 0.10f * (1 - k)), 48, 10 * u);
        }
        dl.PopClipRect();
        dl.AddRect(pos + new Vector2(5) * u, end - new Vector2(5) * u, C(0.30f, 0.29f, 0.55f, 0.5f), 0, ImDrawFlags.None, 10 * u);
    }
    private static float Frac(float x) => x - MathF.Floor(x);
}
