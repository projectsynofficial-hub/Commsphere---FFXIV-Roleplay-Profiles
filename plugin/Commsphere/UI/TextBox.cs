using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// A box for more than a few words, which goes onto another line where it's full. ImGui has no such thing: its lines only end where you
/// press Enter. So the space a line's broken at is shown as the end of a line while it's in the box, and is a space again in what's kept.
/// One takes the place of the other, so nothing moves and where you're typing stays put.
/// </summary>
public static class TextBox
{
    private static uint at;                     // the one being typed in
    private static string shown = "";           // what's in it, breaks and all
    private static (string Shown, string Text) before;      // what it was when you clicked into it, which Escape puts back
    private static HashSet<int> soft = [];      // which of its line ends are ours
    private static readonly Dictionary<uint, (string Text, float Width, float Size, string Shown, HashSet<int> Soft)> laid = [];

    private static (string Shown, HashSet<int> Soft) Lay(string v, float width)
    {
        var made = v.ToCharArray();
        var breaks = new HashSet<int>();
        var (space, w) = (-1, 0f);
        for (var i = 0; i < made.Length; i++)
        {
            if (made[i] == '\n') { (space, w) = (-1, 0); continue; }
            w += ImGui.CalcTextSize(made[i].ToString()).X;
            if (made[i] == ' ') { space = i; continue; }
            if (w <= width || space < 0) continue;
            made[space] = '\n';
            breaks.Add(space);
            w = 0;
            for (var k = space + 1; k <= i; k++) w += ImGui.CalcTextSize(made[k].ToString()).X;
            space = -1;
        }
        return (new string(made), breaks);
    }

    private static (string Shown, HashSet<int> Soft) Laid(uint id, string v, float width)
    {
        var size = ImGui.GetFontSize();
        if (laid.TryGetValue(id, out var l) && l.Text == v && l.Width == width && l.Size == size) return (l.Shown, l.Soft);
        if (laid.Count > 200) laid.Clear();
        var (s, b) = Lay(v, width);
        laid[id] = (v, width, size, s, b);
        return (s, b);
    }

    private static float Inner(float width) => width - ImGui.GetStyle().FramePadding.X * 2 - ImGui.GetStyle().ScrollbarSize - 3;

    /// <summary>How tall it has to be to show all of it, and no less than so many lines.</summary>
    public static float Tall(string id, string v, float width, int least = 2, int most = 9)
    {
        var lines = Laid(ImGui.GetID("##" + id), v, Inner(width)).Shown.Count(c => c == '\n') + 1;
        return Math.Clamp(lines, least, most) * ImGui.GetFontSize() + ImGui.GetStyle().FramePadding.Y * 2 + 4;
    }

    public static string Draw(string id, string v, int max, Vector2 size, string hint = "")
    {
        v = v.Replace("\r", "");
        var me = ImGui.GetID("##" + id);
        var width = Inner(size.X);
        var mine = at == me;
        var (buf, breaks) = mine ? (shown, soft) : Laid(me, v, width);
        var (first, typed) = (buf, false);
        var p = ImGui.GetCursorScreenPos();
        int Follow(ImGuiInputTextCallbackDataPtr d)
        {
            typed = true;
            if (at != me) (at, shown, soft, before) = (me, first, breaks, (first, v));
            unsafe
            {
                var now = Encoding.UTF8.GetString(d.Buf, d.BufTextLen);
                if (now == shown) return 0;
                // what's the same before and after whatever was typed keeps its breaks
                int a = 0, z = 0;
                while (a < now.Length && a < shown.Length && now[a] == shown[a]) a++;
                while (z < now.Length - a && z < shown.Length - a && now[^(z + 1)] == shown[^(z + 1)]) z++;
                var by = now.Length - shown.Length;
                var kept = soft.Where(i => i < a || i >= shown.Length - z).Select(i => i < a ? i : i + by).ToHashSet();
                var (next, b) = Lay(Whole(now, kept), width);
                if (next != now)
                {
                    var bytes = Encoding.UTF8.GetBytes(next);
                    if (bytes.Length == d.BufTextLen) { for (var i = 0; i < bytes.Length; i++) d.Buf[i] = bytes[i]; d.BufDirty = true; }
                    else (next, b) = (now, kept);
                }
                (shown, soft) = (next, b);
            }
            return 0;
        }
        var changed = ImGui.InputTextMultiline("##" + id, ref buf, max, size, ImGuiInputTextFlags.CallbackAlways, Follow);
        if (typed) { if (changed || shown != first) v = Whole(shown, soft); }
        else if (mine) { if (changed) v = buf == before.Shown ? before.Text : Whole(buf, soft); at = 0; }
        Edge(typed);
        if (v == "" && hint != "" && !typed) using (Use(Small)) DL.AddText(p + ImGui.GetStyle().FramePadding + new Vector2(2, 1), U(Soft with { W = 0.55f }), hint);
        return v;
    }

    private static string Whole(string s, HashSet<int> breaks)
    {
        if (breaks.Count == 0) return s;
        var c = s.ToCharArray();
        foreach (var i in breaks) if (i < c.Length && c[i] == '\n') c[i] = ' ';
        return new string(c);
    }

    /// <summary>The edge of a box that can be typed in, round the last thing drawn: lit when it's pointed at, and gold while you're typing.</summary>
    public static void Edge(bool typing)
    {
        var (a, b) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var over = ImGui.IsMouseHoveringRect(a, b);
        DL.AddRect(a, b, U(typing ? Gold : Aqua with { W = over ? 0.9f : 0.42f }), 0, ImDrawFlags.None, typing ? 1.6f : 1f);
    }
}
