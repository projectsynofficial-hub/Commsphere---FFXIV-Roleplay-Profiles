using System.Numerics;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using static Commsphere.UI.Blitz;
using Topic = Commsphere.UI.HelpTopics.Topic;

namespace Commsphere.UI;

/// <summary>
/// Help: topics down the left under their headings, or whatever a search finds, and the one you're on to the right. "Show me" jumps to
/// the screen it's about. Opens by itself the first time; after that it's on Home, in Config and /sphere help.
/// </summary>
public sealed class TutorialWindow : Window
{
    private string at = "start", search = "";
    private readonly Stack<string> past = [];
    private bool upHeld, downHeld, focused, toTop, reveal;
    private int step;

    public TutorialWindow() : base("Commsphere Help###CommsphereTutorial",
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse)
    {
        Size = new Vector2(1060, 660);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(760, 460), MaximumSize = new Vector2(1900, 1300) };
        RespectCloseHotkey = true;
    }

    /// <summary>Opens it, on a topic if one's given, or looking for some words.</summary>
    public void Open(string topic = "", string find = "")
    {
        search = find.Trim();
        if (search != "" && Shown().FirstOrDefault() is { } first) topic = first.Id;
        if (topic != "") Go(topic);
        IsOpen = true;
        BringToFront();
    }

    public override void OnOpen() => Sfx.Request(Sfx.Kind.Open);

    public override void OnClose()
    {
        Sfx.Request(Sfx.Kind.Back);
        if (!Plugin.Config.TutorialSeen) { Plugin.Config.TutorialSeen = true; Plugin.Config.Save(); }
    }

    /// <summary>Up and Down go through the topics while this window has focus (taken from the game so the camera stays put).</summary>
    public void TakeKeys(Dalamud.Plugin.Services.IFramework _)
    {
        if (!IsOpen || !focused || ImGui.GetIO().WantTextInput) { upHeld = downHeld = false; return; }
        var keys = Plugin.Keys;
        var u = keys[Dalamud.Game.ClientState.Keys.VirtualKey.UP];
        var d = keys[Dalamud.Game.ClientState.Keys.VirtualKey.DOWN];
        if (u) { if (!upHeld) step = -1; keys[Dalamud.Game.ClientState.Keys.VirtualKey.UP] = false; }
        if (d) { if (!downHeld) step = 1; keys[Dalamud.Game.ClientState.Keys.VirtualKey.DOWN] = false; }
        upHeld = u;
        downHeld = d;
    }

    private void Go(string id, bool back = false)
    {
        if (id == at || HelpTopics.All.All(t => t.Id != id)) return;
        if (!back) past.Push(at);
        at = id;
        toTop = reveal = true;
        Sfx.Request(Sfx.Kind.Move);
    }

    private void Run(string what)
    {
        if (what.StartsWith("show:")) { Plugin.Main.ShowForTutorial(what[5..]); Sfx.Request(Sfx.Kind.Confirm); }
        else Go(what);
    }

    /// <summary>What the list has in it: everything, or what has every word of the search in it, titles first.</summary>
    private List<Topic> Shown()
    {
        var all = HelpTopics.All.Where(t => !t.Mods || Plugin.Session?.Moderator == true);
        var words = search.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? [.. all] : [.. all.Where(t => words.All(t.Words.Contains)).OrderByDescending(t => words.All(t.Title.ToLowerInvariant().Contains))];
    }

    public override void Draw()
    {
        GameCursor.Mark();
        S = ImGuiHelpers.GlobalScale * Plugin.Config.UiScale;
        focused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
        var min = ImGui.GetWindowPos();
        var max = min + ImGui.GetWindowSize();
        Backdrop(min, max);
        WindowFrame(min, max);
        ImGui.SetWindowFontScale(Plugin.Config.UiScale);

        // title, drag strip and close
        using (Use(Blitz.Title)) Text(new Vector2(min.X + 30 * S, min.Y + 18 * S), "Help", Gold);
        Hit("##tutdrag", min, new Vector2(max.X - min.X - 60 * S, 60 * S));
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);
        var cx = new Vector2(max.X - 46 * S, min.Y + 20 * S);
        var (close, hov) = Hit("##tutclose", cx, new Vector2(24 * S));
        DL.AddLine(cx + new Vector2(5 * S), cx + new Vector2(19 * S), U(hov ? Gold : White), 2f * S);
        DL.AddLine(cx + new Vector2(19 * S, 5 * S), cx + new Vector2(5 * S, 19 * S), U(hov ? Gold : White), 2f * S);
        if (close) IsOpen = false;

        var list = Shown();
        if (step != 0)
        {
            var i = list.FindIndex(t => t.Id == at) + step;
            step = 0;
            if (i >= 0 && i < list.Count) Go(list[i].Id);
        }

        // the search, then the topics
        var lx = min.X + 26 * S;
        var top = min.Y + 72 * S;
        var foot = max.Y - 24 * S;
        var lw = 264 * S;
        ImGui.SetCursorScreenPos(new Vector2(lx, top));
        Options.PushFieldStyle();
        ImGui.SetNextItemWidth(lw);
        if (ImGui.InputTextWithHint("##helpfind", "Search", ref search, 40) && search.Trim() != "" && Shown() is { Count: > 0 } hits && hits.All(t => t.Id != at)) Go(hits[0].Id);
        Options.PopFieldStyle();
        var y0 = top + ImGui.GetFrameHeight() + 10 * S;
        ImGui.SetCursorScreenPos(new Vector2(lx, y0));
        if (ImGui.BeginChild("##helptopics", new Vector2(lw, foot - y0)))
        {
            ImGui.SetWindowFontScale(Plugin.Config.UiScale);
            var o = ImGui.GetCursorScreenPos();
            var y = o.Y;
            var group = "";
            if (list.Count == 0) { using (Use(Small)) Text(new Vector2(o.X + 6 * S, y + 6 * S), "Nothing about that.", Soft); }
            foreach (var t in list)
            {
                if (search.Trim() == "" && t.Group != group)
                {
                    if (group != "") y += 10 * S;
                    group = t.Group;
                    using (Use(Small)) { Text(new Vector2(o.X + 6 * S, y), group.ToUpperInvariant(), Aqua); y += Measure("Ag").Y + 5 * S; }
                }
                var a = new Vector2(o.X + 2 * S, y);
                var size = new Vector2(lw - 22 * S, 30 * S);
                var (clicked, over) = Hit($"##topic{t.Id}", a, size);
                if (t.Id == at) PickedRow(a, a + size);
                else if (over) DL.AddRectFilledMultiColor(a, a + size, U(0.25f, 0.55f, 1f, 0.45f), U(0.25f, 0.55f, 1f, 0.05f), U(0.25f, 0.55f, 1f, 0.05f), U(0.25f, 0.55f, 1f, 0.45f));
                using (Use(Menu)) { var n = Fit(t.Title, size.X - 20 * S); Text(a + new Vector2(12 * S, (size.Y - Measure(n).Y) / 2), n, t.Id == at ? White : over ? Gold : Dim); }
                if (t.Id == at && reveal) { ImGui.SetCursorScreenPos(a); ImGui.SetScrollHereY(0.5f); reveal = false; }
                if (clicked) Go(t.Id);
                y += 33 * S;
            }
            ImGui.SetCursorScreenPos(o);
            ImGui.Dummy(new Vector2(1, y - o.Y));
        }
        ImGui.EndChild();

        // the topic
        var pMin = new Vector2(lx + lw + 20 * S, top);
        var pMax = new Vector2(max.X - 26 * S, foot - 46 * S);
        Panel(pMin, pMax);
        var now = HelpTopics.All.First(t => t.Id == at);
        using (Use(Blitz.Title)) Text(pMin + new Vector2(26, 16) * S, now.Title, White);
        DL.AddRectFilledMultiColor(pMin + new Vector2(26, 56) * S, new Vector2(pMax.X - 26 * S, pMin.Y + 58 * S), U(Gold), U(Gold with { W = 0 }), U(Gold with { W = 0 }), U(Gold));
        ImGui.SetCursorScreenPos(pMin + new Vector2(26, 70) * S);
        string? go = null;
        if (ImGui.BeginChild("##helppage", new Vector2(pMax.X - pMin.X - 40 * S, pMax.Y - pMin.Y - 84 * S)))
        {
            if (toTop) { ImGui.SetScrollY(0); toTop = false; }
            ImGui.SetWindowFontScale(Plugin.Config.UiScale);
            using (Use(Body))
            {
                ImGui.SetWindowFontScale(Plugin.Config.UiScale * Plugin.Config.ReadingScale / 1.25f);
                var n = 0;
                foreach (var p in now.Parts)
                {
                    if (n++ > 0) ImGui.Dummy(new Vector2(1, 8 * S));
                    ImGui.PushID(n);
                    if (p.Text != "") Words(p.Text, x => go = x);
                    if (p.Rows != null) Table(p.Rows, x => go = x);
                    ImGui.PopID();
                }
            }
        }
        ImGui.EndChild();
        if (go != null) Run(go);

        var by = foot - 36 * S;
        if (past.Count > 0 && Options.Plate("Back", new Vector2(pMin.X, by), 120 * S)) Go(past.Pop(), true);
        if (now.Show != "" && Options.Plate("Show me", new Vector2((pMin.X + pMax.X) / 2 - 80 * S, by), 160 * S)) Run("show:" + now.Show);
        var next = list.FindIndex(t => t.Id == at) + 1;
        if (next > 0 && next < list.Count && Options.Plate("Next", new Vector2(pMax.X - 120 * S, by), 120 * S)) Go(list[next].Id);
    }

    private static readonly Regex Tags = new(@"\{/?col[^}]*\}|\{do\*[^*]*\*([^}]*)\}");

    /// <summary>Paragraphs, and headings between {h3} and {/h3}.</summary>
    private static void Words(string text, Action<string> run)
    {
        var o = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X - 8 * S;
        var y = o.Y;
        var n = 0;
        foreach (var l in text.Split('\n'))
        {
            if (l == "") y += 10 * S;
            else if (l.StartsWith("{h3}")) { using (Use(Menu)) y += Flow(new Vector2(o.X, y), l.Replace("{h3}", "").Replace("{/h3}", ""), Aqua, w, run, $"h{n}") + 4 * S; }
            else y += Flow(new Vector2(o.X, y), l, White, w, run, $"p{n}");
            n++;
        }
        ImGui.SetCursorScreenPos(o);
        ImGui.Dummy(new Vector2(1, y - o.Y));
    }

    /// <summary>Rows with a name on the left and what it is beside it, with an icon or its three letters first where it has one.</summary>
    private static void Table(List<HelpTopics.Row> rows, Action<string> run)
    {
        var o = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X - 8 * S;
        var lead = rows.Any(r => r.Mark != Marks.Mark.None || r.Tag != "") ? 54 * S : 12 * S;
        var names = Math.Min(w * 0.36f, rows.Max(r => ImGui.CalcTextSize(Tags.Replace(r.Name, "$1")).X) + 22 * S);
        var line = Measure("Ag").Y;
        var y = o.Y;
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            Vector2 a = new(o.X + lead, y + 5 * S), b = new(a.X + names, a.Y);
            float wide = names - 10 * S, rest = w - lead - names - 8 * S;
            var tall = Math.Max(Flow(a, r.Name, Gold, wide, null), Flow(b, r.Says, White, rest, null));
            var end = y + tall + 10 * S;
            if (i % 2 == 0) DL.AddRectFilledMultiColor(new Vector2(o.X, y), new Vector2(o.X + w, end), U(0.10f, 0.28f, 0.60f, 0.42f), U(0.10f, 0.28f, 0.60f, 0.10f), U(0.10f, 0.28f, 0.60f, 0.10f), U(0.10f, 0.28f, 0.60f, 0.42f));
            var c = new Vector2(o.X + 28 * S, a.Y + line / 2);
            if (r.Mark != Marks.Mark.None) Marks.Draw(r.Mark, c, 13 * S, corner: false);
            else if (r.Tag != "")
                using (Use(Small))
                {
                    var ts = Measure(r.Tag);
                    var half = new Vector2(20 * S, ts.Y / 2 + 1 * S);
                    DL.AddRectFilled(c - half, c + half, r.Bad ? U(0.45f, 0.10f, 0.12f, 0.9f) : U(0.06f, 0.30f, 0.46f, 0.9f), 3 * S);
                    Text(c - ts / 2, r.Tag, r.Bad ? new Vector4(1f, 0.72f, 0.62f, 1) : Aqua, false);
                }
            Flow(a, r.Name, Gold, wide, run, $"n{i}");
            Flow(b, r.Says, White, rest, run, $"s{i}");
            y = end;
        }
        ImGui.SetCursorScreenPos(o);
        ImGui.Dummy(new Vector2(1, y - o.Y));
    }

    private static readonly Regex Bits = new(@"\{col:([0-9A-F]{6})\}(.*?)\{/col\}|\{do\*([^*]*)\*([^}]*)\}(?!\})|\{\{([^}]*\})|([^{]+|\{)");

    /// <summary>A few words that wrap inside a column, with colours and links. Answers how tall they are; with nothing to run, that's all it does.</summary>
    private static float Flow(Vector2 o, string text, Vector4 col, float wide, Action<string>? run, string id = "")
    {
        var line = Measure("Ag").Y * 1.12f;
        var space = ImGui.CalcTextSize(" ").X;
        float x = 0, y = 0;
        var n = 0;
        foreach (Match m in Bits.Matches(text))
        {
            var link = m.Groups[3].Value;
            var said = m.Groups[1].Success ? m.Groups[2].Value : link != "" ? m.Groups[4].Value : m.Groups[5].Success ? "{" + m.Groups[5].Value : m.Groups[6].Value;
            var c = m.Groups[1].Success ? FromHex(m.Groups[1].Value, col) : link != "" ? Aqua : col;
            // a space at either end is kept, so words before and after a link don't run together
            var words = said.Split(' ');
            var hovering = false;
            var drawn = new List<(Vector2 A, float W)>();
            for (var i = 0; i < words.Length; i++)
            {
                if (i > 0 && x > 0) x += space;
                if (words[i] == "") continue;
                var w = ImGui.CalcTextSize(words[i]).X;
                if (x > 0 && x + w > wide && !(i == 0 && words[i].Length < 3 && char.IsPunctuation(words[i][0]))) { x = 0; y += line; }
                var p = o + new Vector2(x, y);
                x += w;
                if (run == null) continue;
                if (link != "")
                {
                    var (click, over) = Hit($"##fl{id}.{n}.{i}", p, new Vector2(w + space, line));
                    hovering |= over;
                    if (click) run(link);
                    drawn.Add((p, w));
                }
                Text(p, words[i], c);
            }
            foreach (var (a, w) in drawn) DL.AddLine(new Vector2(a.X, a.Y + line - 3 * S), new Vector2(a.X + w, a.Y + line - 3 * S), U(hovering ? Gold : Aqua with { W = 0.6f }), 1 * S);
            n++;
        }
        return y + line;
    }
}
