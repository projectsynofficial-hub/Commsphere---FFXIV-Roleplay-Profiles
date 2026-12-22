using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Reading someone's story on its own. The Story bar on About has a pair of chevrons either side of its title; a click
/// slides the story up over the whole page, on a darker sheet in a column that's comfortable to read. The same bar,
/// Back or Esc slides it down again.
/// </summary>
public sealed partial class MainWindow
{
    private string? readFor;        // the profile whose story is open
    private string readCard = "";   // the one the slide belongs to (it outlives readFor while closing)
    private float readT;            // 0 on the page, 1 covering it
    private float readFrom;         // where the bar sits on the page: the sheet rises from there
    private float? readScroll;      // where a click on the lower chevrons is scrolling to

    private bool ReadingStory => readFor != null && show == Show.About && (ProfileOpen || Page == Page.Cards);

    private void ToggleStory(Card card)
    {
        readFor = readFor == card.Id ? null : card.Id;
        readScroll = null;
        Sfx.Request(readFor != null ? Sfx.Kind.Open : Sfx.Kind.Back);
    }

    /// <summary>Moves the slide along, once a frame. True when the story covers everything, so the page needn't be drawn.</summary>
    private bool StoryCovers(Card card)
    {
        if (show != Show.About || !CardPanel.HasStory(card)) { readFor = null; readT = 0; return false; }
        if (readFor != null && readFor != card.Id) readFor = null;
        if (readCard != card.Id) { readCard = card.Id; readT = 0; }
        readT = Math.Clamp(readT + ImGui.GetIO().DeltaTime / 0.28f * (readFor != null ? 1 : -1), 0f, 1f);
        return readT >= 1f;
    }

    /// <summary>The Story bar: its title between two pairs of chevrons, up to open, down to close.</summary>
    private static bool StoryBar(string id, float x0, float x1, float y, float h, bool open)
    {
        var (a, b) = (new Vector2(x0, y), new Vector2(x1, y + h));
        var (clicked, hov) = Hit(id, a, b - a);
        DL.AddRectFilled(a, b, U(0.02f, 0.07f, 0.2f, 0.9f));
        DL.AddRect(a, b, U(hov ? Gold : BarEdge with { W = 0.6f }), 0, ImDrawFlags.None, (hov ? 1.8f : 1.2f) * S);
        using (Use(Menu))
        {
            var ts = Measure("Story");
            var c = (a + b) / 2;
            Text(c - ts / 2, "Story", Gold);
            foreach (var side in new[] { -1, 1 })
            {
                var m = c + new Vector2(side * (ts.X / 2 + 30 * S), 0);
                Chevrons(m, !open, hov ? 1f : Pulse, hov);
                // a line from the chevrons out toward the ends, fading away: they're part of the bar
                var (n, f) = (m.X + side * 20 * S, m.X + side * 170 * S);
                var (on, off) = (U(Gold with { W = 0.55f }), U(Gold with { W = 0f }));
                var (l, r) = side < 0 ? (f, n) : (n, f);
                DL.AddRectFilledMultiColor(new Vector2(l, c.Y - 0.8f * S), new Vector2(r, c.Y + 0.8f * S), side < 0 ? off : on, side < 0 ? on : off, side < 0 ? on : off, side < 0 ? off : on);
            }
        }
        return clicked;
    }

    /// <summary>Two stacked chevrons, gold over a dark edge, the leading one brighter.</summary>
    private static void Chevrons(Vector2 c, bool up, float alpha, bool lift = false)
    {
        var dir = up ? -1f : 1f;
        var (w, h) = (9f * S, 5f * S);
        for (var i = 0; i < 2; i++)
        {
            var y = c.Y + dir * ((i == 0 ? -4f : 3f) * S + (lift ? 1.5f * S : 0));
            var tip = new Vector2(c.X, y + dir * h / 2);
            var (l, r) = (new Vector2(c.X - w, y - dir * h / 2), new Vector2(c.X + w, y - dir * h / 2));
            var dark = U(0.01f, 0.03f, 0.1f, 0.9f * alpha);
            DL.AddLine(l, tip, dark, 5f * S); DL.AddLine(tip, r, dark, 5f * S);
            var col = U(Gold with { W = (i == 1 ? 1f : 0.55f) * alpha });
            DL.AddLine(l, tip, col, 2.4f * S); DL.AddLine(tip, r, col, 2.4f * S);
        }
    }

    /// <summary>
    /// Fades what's been drawn in this window since `first`, from solid at one height to nothing at the other. It's the
    /// letters themselves that fade, so there's no box over the water behind them.
    /// </summary>
    private static void FadeText(int first, float solid, float gone)
    {
        var drawn = DL.VtxBuffer.AsSpan();
        for (var i = first; i < drawn.Length; i++)
        {
            var k = Math.Clamp((gone - drawn[i].Pos.Y) / (gone - solid), 0f, 1f);
            if (k >= 1f) continue;
            var col = drawn[i].Col;
            drawn[i].Col = col & 0x00FFFFFF | (uint)((col >> 24) * k) << 24;
        }
    }

    private (string Card, float Scale, float Width, float Height) storySize;

    /// <summary>The start of the story on the page. A short one is all there; a long one fades out, and opens from there too.</summary>
    private float StoryStart(float x0, float x1, float y, Card card)
    {
        var tall = 250 * S;
        var scale = Blitz.Fs * Cfg.ReadingScale;
        var known = storySize.Card == card.Id && storySize.Scale == scale && Math.Abs(storySize.Width - (x1 - x0)) < 1;
        var cut = !known || storySize.Height > tall + 40 * S;
        var h = cut ? tall : storySize.Height;
        ImGui.SetCursorScreenPos(new Vector2(x0, y));
        if (ImGui.BeginChild("##storystart", new Vector2(x1 - x0, h), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            ImGui.SetWindowFontScale(scale);   // reading text a size up
            var first = DL.VtxBuffer.Size;
            ImGui.PushTextWrapPos(x1 - x0);
            CardPanel.Story(card);
            ImGui.PopTextWrapPos();
            storySize = (card.Id, scale, x1 - x0, ImGui.GetCursorScreenPos().Y - y);   // the page needs its height before drawing it: next frame has it
            ImGui.SetWindowFontScale(Blitz.Fs);
            if (cut && known)
            {
                FadeText(first, y + h - 120 * S, y + h - 34 * S);
                var (open, hov) = Hit("##storyrest", new Vector2(x0, y + h - 40 * S), new Vector2(x1 - x0, 40 * S));
                Chevrons(new Vector2((x0 + x1) / 2, y + h - 14 * S), true, hov ? 1f : Pulse, hov);
                if (open) ToggleStory(card);
            }
        }
        ImGui.EndChild();
        return y + h;
    }

    /// <summary>The story on its sheet, from the bar's place on the page (t = 0) up to top (t = 1).</summary>
    private void StorySheet(float x0, float x1, float top, float bottom, Card card, string name)
    {
        if (readT <= 0) return;
        var e = 1 - MathF.Pow(1 - readT, 3);
        var y0 = Math.Clamp(readFrom, top, bottom - 60 * S) + (top - Math.Clamp(readFrom, top, bottom - 60 * S)) * e;
        ImGui.SetCursorScreenPos(new Vector2(x0 - 6 * S, y0));
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##storysheet", new Vector2(x1 - x0 + 12 * S, bottom - y0), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var (a, b) = (new Vector2(x0, y0), new Vector2(x1, bottom));
            DL.AddRectFilled(a, b, U(0.01f, 0.05f, 0.15f, 0.55f + 0.29f * e));
            DL.AddRect(a, b, U(BarEdge with { W = 0.45f }), 0, ImDrawFlags.None, 1.2f * S);
            var barH = 36 * S;
            if (StoryBar("##storyclose", x0, x1, y0, barH, true)) ToggleStory(card);
            using (Use(Small))
                Text(new Vector2(x0 + 16 * S, y0 + (barH - Measure("A").Y) / 2), Fit(name, (x1 - x0) * 0.28f), FromHex(card.Characteristics.NameColor, White));

            // one column down the middle, never so wide that the eye loses the line
            var foot = 34 * S;
            var w = Math.Min(x1 - x0 - 48 * S, 860 * S * Math.Max(1f, Cfg.ReadingScale));
            var cx = (x0 + x1) / 2;
            var ty = y0 + barH + 14 * S;
            if (CardPanel.ThemeStrip(new Vector2(cx - w / 2, ty), cx + w / 2, card)) ty += 50 * S;
            var th = bottom - foot - ty;
            var (at, end) = (0f, 0f);
            if (th > 40 * S)
            {
                ImGui.SetCursorScreenPos(new Vector2(cx - w / 2, ty));
                if (ImGui.BeginChild("##storytext", new Vector2(w, th)))
                {
                    ImGui.SetWindowFontScale(Blitz.Fs * Cfg.ReadingScale);
                    var first = DL.VtxBuffer.Size;
                    ImGui.PushTextWrapPos(w - 22 * S);
                    CardPanel.Story(card);
                    ImGui.PopTextWrapPos();
                    ImGui.Dummy(new Vector2(1, 16 * S));
                    ImGui.SetWindowFontScale(Blitz.Fs);
                    (at, end) = (ImGui.GetScrollY(), ImGui.GetScrollMaxY());
                    if (ImGui.GetIO().MouseWheel != 0) readScroll = null;
                    if (readScroll is { } to)
                    {
                        var next = at + (to - at) * Math.Min(1f, ImGui.GetIO().DeltaTime * 9f);
                        if (Math.Abs(to - at) < 1.5f) { next = to; readScroll = null; }
                        ImGui.SetScrollY(next);
                    }
                    // the last lines melt away while there's more below, and the first ones once it's scrolled
                    if (at < end - 2) FadeText(first, ty + th - 70 * S, ty + th - 4 * S);
                    if (at > 2) FadeText(first, ty + 34 * S, ty);
                }
                ImGui.EndChild();
            }
            if (at < end - 2)
            {
                var (more, over) = Hit("##storymore", new Vector2(cx - 60 * S, bottom - foot), new Vector2(120 * S, foot - 4 * S));
                Chevrons(new Vector2(cx, bottom - foot / 2 - 2 * S), false, over ? 1f : Pulse, over);
                if (more) readScroll = Math.Min(end, (readScroll ?? at) + th * 0.85f);
            }
        }
        ImGui.EndChild();
        Options.PopFieldStyle();
    }
}
