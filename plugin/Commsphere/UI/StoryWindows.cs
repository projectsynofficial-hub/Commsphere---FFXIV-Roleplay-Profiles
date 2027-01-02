using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Reading a document from your bag: a letter, a flyer, a book. Its look follows the style its maker picked
/// (parchment, letter paper, a book page, a sphere screen or plain). Page through with the arrows or the
/// Left and Right keys. Text uses the same formatting as About pages, at your reading size.
/// </summary>
public sealed class DocumentWindow : Window
{
    private WsItem? doc;
    private bool live;            // read from your bag, not a preview: its links do things
    private int page;
    private bool leftHeld, rightHeld;
    private int step;
    private bool focused;

    public DocumentWindow() : base("Document###CommsphereDoc",
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoCollapse)
    {
        Size = new Vector2(620, 760);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(380, 360), MaximumSize = new Vector2(1600, 1400) };
        RespectCloseHotkey = true;
    }

    public void Show(WsItem item, bool preview = false)
    {
        doc = item;
        live = !preview;
        if (live) Cues.Fire(item, null, "opened");
        page = 0;
        IsOpen = true;
        BringToFront();
        Sfx.Request(Sfx.Kind.Open);
    }

    public override void OnClose() => Sfx.Request(Sfx.Kind.Back);

    /// <summary>Left and Right turn pages while this window has focus (taken from the game so the camera stays put).</summary>
    public void TakeKeys(Dalamud.Plugin.Services.IFramework _)
    {
        if (!IsOpen || !focused || ImGui.GetIO().WantTextInput) { leftHeld = rightHeld = false; return; }
        var keys = Plugin.Keys;
        var l = keys[VirtualKey.LEFT];
        var r = keys[VirtualKey.RIGHT];
        if (l) { if (!leftHeld) step = -1; keys[VirtualKey.LEFT] = false; }
        if (r) { if (!rightHeld) step = 1; keys[VirtualKey.RIGHT] = false; }
        leftHeld = l;
        rightHeld = r;
    }

    private static (Vector4 Paper, Vector4 Paper2, Vector4 Ink, Vector4 Edge) Look(string style) => style switch
    {
        "letter" => (new(0.96f, 0.95f, 0.91f, 0.98f), new(0.90f, 0.88f, 0.82f, 0.98f), new(0.12f, 0.12f, 0.16f, 1f), new(0.55f, 0.5f, 0.42f, 1f)),
        "book" => (new(0.86f, 0.78f, 0.62f, 0.98f), new(0.74f, 0.64f, 0.46f, 0.98f), new(0.18f, 0.11f, 0.05f, 1f), new(0.35f, 0.2f, 0.1f, 1f)),
        "sphere" => (new(0.03f, 0.12f, 0.3f, 0.95f), new(0.02f, 0.05f, 0.16f, 0.95f), new(0.9f, 0.97f, 1f, 1f), new(0.55f, 0.9f, 1f, 1f)),
        "plain" => (new(0.08f, 0.09f, 0.12f, 0.95f), new(0.05f, 0.06f, 0.08f, 0.95f), new(0.92f, 0.92f, 0.92f, 1f), new(0.5f, 0.5f, 0.55f, 1f)),
        _ => (new(0.93f, 0.85f, 0.66f, 0.98f), new(0.82f, 0.70f, 0.48f, 0.98f), new(0.22f, 0.13f, 0.05f, 1f), new(0.5f, 0.33f, 0.15f, 1f)),
    };

    public override void Draw()
    {
        GameCursor.Mark();
        S = ImGuiHelpers.GlobalScale * Plugin.Config.UiScale;
        focused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
        if (doc == null) { IsOpen = false; return; }
        var pages = doc.Data.Pages.Count == 0 ? new List<string> { "" } : doc.Data.Pages;
        if (step != 0) { var np = Math.Clamp(page + step, 0, pages.Count - 1); if (np != page) { page = np; Sfx.Request(Sfx.Kind.Move); } step = 0; }
        page = Math.Clamp(page, 0, pages.Count - 1);

        var min = ImGui.GetWindowPos();
        var max = min + ImGui.GetWindowSize();
        var (paper, paper2, ink, edge) = Look(doc.Data.Style);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilledMultiColor(min, max, U(paper), U(paper), U(paper2), U(paper2));
        dl.AddRect(min, max, U(edge), 4 * S, ImDrawFlags.None, 2.4f * S);
        dl.AddRect(min + new Vector2(6 * S), max - new Vector2(6 * S), U(edge with { W = 0.45f }), 3 * S, ImDrawFlags.None, 1f);
        if (doc.Data.Style == "sphere") Brackets(min + new Vector2(4 * S), max - new Vector2(4 * S));

        // title and close
        var pad = 28 * S;
        using (Use(Menu))
        {
            Blitz.TextScale(Plugin.Config.UiScale);
            Text(new Vector2(min.X + pad, min.Y + 16 * S), Fit(doc.Name, max.X - min.X - pad * 2 - 30 * S), doc.Data.Style == "sphere" ? Gold : ink, false);
        }
        var cx = new Vector2(max.X - 36 * S, min.Y + 14 * S);
        var (close, hov) = Hit("##docclose", cx, new Vector2(22 * S));
        var xc = U(hov ? Gold : ink with { W = 0.8f });
        dl.AddLine(cx + new Vector2(4 * S), cx + new Vector2(18 * S), xc, 2f * S);
        dl.AddLine(cx + new Vector2(18 * S, 4 * S), cx + new Vector2(4 * S, 18 * S), xc, 2f * S);
        if (close) IsOpen = false;
        // drag by the top strip
        Hit("##docdrag", min, new Vector2(max.X - min.X - 50 * S, 46 * S));
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);
        dl.AddLine(new Vector2(min.X + pad, min.Y + 50 * S), new Vector2(max.X - pad, min.Y + 50 * S), U(edge with { W = 0.6f }), 1.2f * S);

        // the page
        var areaMin = new Vector2(min.X + pad, min.Y + 60 * S);
        var areaMax = new Vector2(max.X - pad, max.Y - 56 * S);
        ImGui.SetCursorScreenPos(areaMin);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarBg, new Vector4(0, 0, 0, 0));
        if (Blitz.BeginChild("##docpage", areaMax - areaMin))
        {
            Blitz.TextScale(Plugin.Config.UiScale);
            using (Use(Body))
            {
                Blitz.TextScale(Plugin.Config.UiScale * Plugin.Config.ReadingScale / 1.25f);
                ImGui.PushTextWrapPos(ImGui.GetContentRegionAvail().X);
                var d = doc;
                Markup(Cues.Links(Cues.Shape(pages[page], doc)), ink, name =>
                {
                    Sfx.Request(Sfx.Kind.Confirm);
                    if (live) Cues.Fire(d, null, "link", name);
                    else Plugin.Session.Note($"This link runs the rules for \"{name}\". Read it from your bag to try them.");
                });
                ImGui.PopTextWrapPos();
            }
        }
        Blitz.EndChild();
        ImGui.PopStyleColor(2);

        // page turner
        var by = max.Y - 44 * S;
        var mid = (min.X + max.X) / 2;
        using (Use(Small))
        {
            Blitz.TextScale(Plugin.Config.UiScale);
            var label = pages.Count > 1 ? $"Page {page + 1} / {pages.Count}" : doc.Maker != "" ? $"by {doc.Maker}" : "";
            var ls = Measure(label);
            Text(new Vector2(mid - ls.X / 2, by + 6 * S), label, ink with { W = 0.85f }, false);
            if (pages.Count > 1)
            {
                if (Arrow("##prev", new Vector2(mid - ls.X / 2 - 50 * S, by), false, page > 0, ink)) step = -1;
                if (Arrow("##next", new Vector2(mid + ls.X / 2 + 22 * S, by), true, page < pages.Count - 1, ink)) step = 1;
            }
        }
    }

    private static bool Arrow(string id, Vector2 p, bool right, bool enabled, Vector4 ink)
    {
        var (clicked, hov) = Hit(id, p, new Vector2(28 * S));
        var c = U(!enabled ? ink with { W = 0.25f } : hov ? Gold : ink);
        var m = p + new Vector2(14 * S);
        var d = right ? 1 : -1;
        ImGui.GetWindowDrawList().AddTriangleFilled(m + new Vector2(-7 * d, -9) * S, m + new Vector2(8 * d, 0) * S, m + new Vector2(-7 * d, 9) * S, c);
        return clicked && enabled;
    }
}

/// <summary>
/// Quest talk, in a box along the bottom of the screen like the game's own: the speaker's name in gold,
/// their line typed out, click (or Space) to go on, and a pointer to pick an answer when there's a choice.
/// </summary>
public sealed class DialogueWindow : Window
{
    private QuestProgress? quest;
    private List<DlgLine> lines = new();
    private int line;
    private float shown;          // letters typed out so far
    private int pick;
    private string title = "";
    private bool spaceHeld;
    private bool spaceTap;
    private bool focused;
    private Action? after;        // a memory sphere: what to do once it's played out
    private bool memory;
    private WsItem? from;         // the quest the lines belong to
    private string? rolled;       // a check was just rolled: how it went, shown before going on
    private Action? onward;

    /// <summary>Space goes on to the next line while the talk box has focus (taken from the game so you don't jump).</summary>
    public void TakeKeys(Dalamud.Plugin.Services.IFramework _)
    {
        if (!IsOpen || !focused) { spaceHeld = false; return; }
        var keys = Plugin.Keys;
        if (keys[VirtualKey.SPACE])
        {
            if (!spaceHeld) spaceTap = true;
            keys[VirtualKey.SPACE] = false;
            spaceHeld = true;
        }
        else spaceHeld = false;
    }

    public DialogueWindow() : base("Talk###CommsphereTalk",
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoCollapse |
        ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings)
    {
        RespectCloseHotkey = true;
    }

    /// <summary>Play the current step's talk of a quest (or a preview from the Workshop with no progress).</summary>
    public void Play(QuestProgress? progress, WsItem quest, int stepIndex)
    {
        var steps = quest.Data.Steps;
        if (stepIndex < 0 || stepIndex >= steps.Count || steps[stepIndex].Dialogue.Count == 0)
        {
            Plugin.Session.Note("Nobody has anything to say on this step.");
            return;
        }
        Open(progress, quest, steps[stepIndex].Dialogue.ToList());
    }

    /// <summary>Somebody on the step, talked to.</summary>
    public void With(QuestProgress progress, WsItem quest, QuestFoe who, bool again = false)
    {
        var said = again ? [new DlgLine { Text = who.Again }] : who.Talk;
        Open(progress, quest, said.Select(l => new DlgLine { Icon = l.Icon, Speaker = l.Speaker.Trim() == "" ? who.Name : l.Speaker, Text = l.Text, Choices = l.Choices }).ToList());
    }

    private void Open(QuestProgress? progress, WsItem quest, List<DlgLine> said)
    {
        this.quest = progress;
        Heard = false;
        after = null;
        memory = false;
        lines = said;
        from = quest;
        rolled = null;
        onward = null;
        title = quest.Name;
        line = 0;
        shown = 0;
        pick = 0;
        IsOpen = true;
        BringToFront();
        Sfx.Request(Sfx.Kind.Open);
    }

    /// <summary>Play a memory sphere: its lines one by one, then whatever comes after.</summary>
    public void PlayMemory(string name, List<SphereLine> said, Action then)
    {
        if (said.Count == 0) { then(); return; }
        quest = null;
        after = then;
        memory = true;
        from = null;
        rolled = null;
        onward = null;
        lines = said.Select(l => new DlgLine { Speaker = l.Speaker, Text = l.Text, Icon = l.Icon }).ToList();
        title = name;
        line = 0;
        shown = 0;
        pick = 0;
        IsOpen = true;
        BringToFront();
        Sfx.Request(Sfx.Kind.OnAir);
    }

    public override void OnClose() { lines = new(); after = null; rolled = null; onward = null; }

    public override void PreDraw()
    {
        var vp = ImGui.GetMainViewport();
        var w = Math.Min(vp.Size.X * 0.62f, 1100 * ImGuiHelpers.GlobalScale);
        var h = 230 * ImGuiHelpers.GlobalScale;
        Position = new Vector2(vp.Pos.X + (vp.Size.X - w) / 2, vp.Pos.Y + vp.Size.Y - h - vp.Size.Y * 0.07f);
        PositionCondition = ImGuiCond.Always;
        Size = new Vector2(w, h) / ImGuiHelpers.GlobalScale;
        SizeCondition = ImGuiCond.Always;
        base.PreDraw();
    }

    public override void Draw()
    {
        GameCursor.Mark();
        S = ImGuiHelpers.GlobalScale;
        if (lines.Count == 0 || line >= lines.Count) { IsOpen = false; return; }
        var ln = lines[line];
        var text = Said(ln.Text);
        // a line that's all {if:...} and has nothing to say right now is skipped
        while (rolled == null && text.Trim() == "" && ln.Text.Trim() != "" && ln.Choices.Count == 0)
        {
            if (++line >= lines.Count) { line--; Next(); return; }
            ln = lines[line];
            text = Said(ln.Text);
        }
        if (rolled != null) { ln = new DlgLine(); text = rolled; }
        var min = ImGui.GetWindowPos();
        var max = min + ImGui.GetWindowSize();
        var dl = ImGui.GetWindowDrawList();

        // the box: deep blue glass, bright rim, violet inner line, menu brackets
        var boxMin = min + new Vector2(0, 30 * S);
        dl.AddRectFilledMultiColor(boxMin, max, U(0.03f, 0.12f, 0.32f, 0.93f), U(0.03f, 0.12f, 0.32f, 0.93f), U(0.01f, 0.04f, 0.14f, 0.95f), U(0.01f, 0.04f, 0.14f, 0.95f));
        dl.AddRect(boxMin, max, U(0.6f, 0.92f, 1f, 0.95f), 6 * S, ImDrawFlags.None, 2f * S);
        dl.AddRect(boxMin + new Vector2(5 * S), max - new Vector2(5 * S), U(0.55f, 0.42f, 1f, 0.55f), 4 * S, ImDrawFlags.None, 1f);
        Brackets(boxMin - new Vector2(2 * S), max + new Vector2(2 * S));

        if (memory)
        {
            // an old recording: faint lines across it, and a slow band of light passing down
            for (var sy = boxMin.Y + 8 * S; sy < max.Y - 8 * S; sy += 4 * S)
                dl.AddLine(new Vector2(boxMin.X + 7 * S, sy), new Vector2(max.X - 7 * S, sy), U(0.6f, 0.95f, 1f, 0.045f), 1f * S);
            var at = (float)(ImGui.GetTime() * 0.22 % 1.0);
            var by = boxMin.Y + 8 * S + at * (max.Y - boxMin.Y - 46 * S);
            dl.AddRectFilledMultiColor(new Vector2(boxMin.X + 7 * S, by), new Vector2(max.X - 7 * S, by + 30 * S), U(0.6f, 0.95f, 1f, 0f), U(0.6f, 0.95f, 1f, 0f), U(0.6f, 0.95f, 1f, 0.07f), U(0.6f, 0.95f, 1f, 0.07f));
        }

        // speaker plate
        var speaker = Workshop.Fill(ln.Speaker).Trim();
        using (Use(Menu))
        {
            if (speaker != "")
            {
                var ss = Measure(speaker);
                var pMin = new Vector2(min.X + 24 * S, min.Y + 12 * S);
                var pMax = pMin + new Vector2(ss.X + 28 * S, 34 * S);
                VioletBox(pMin, pMax);
                Text(new Vector2(pMin.X + 14 * S, pMin.Y + (34 * S - ss.Y) / 2), speaker, Gold);
            }
            using (Use(Small))
            {
                var t = $"{title}  \u00B7  {line + 1}/{lines.Count}";
                Text(new Vector2(max.X - 20 * S - Measure(t).X, min.Y + 38 * S), t, Soft with { W = 0.7f });
            }
        }

        // typed out
        var full = text.Length;
        if (Plugin.Config.DialogueTypewriter && shown < full) shown = Math.Min(full, shown + ImGui.GetIO().DeltaTime * 55f);
        else shown = full;
        var done = (int)shown >= full;
        var tx = min.X + 34 * S;
        var ty = min.Y + 62 * S;
        // the speaker's face, if the maker gave them one
        if (ln.Icon > 0)
        {
            var fsz = 76 * S;
            var fp = new Vector2(min.X + 26 * S, min.Y + 58 * S);
            dl.AddRectFilled(fp - new Vector2(3 * S), fp + new Vector2(fsz + 3 * S), U(0.6f, 0.92f, 1f, 0.8f));
            GameIcon(ln.Icon, fp, fsz);
            tx += fsz + 16 * S;
        }
        float endY;
        using (Use(Body))
        {
            Blitz.TextScale(Plugin.Config.ReadingScale / 1.25f * 1.05f);
            endY = TextWrapped(new Vector2(tx, ty), text[..Math.Min(full, (int)shown)], White, max.X - 34 * S);
            Blitz.TextScale(1f);
        }

        // answers, or a little "more" mark
        var choices = done ? ln.Choices.Where(c => from == null ? c.Text.Trim() != "" : Cues.Offered(c, from)).ToList() : new List<DlgChoice>();
        pick = Math.Clamp(pick, 0, Math.Max(0, choices.Count - 1));
        var advance = false;
        focused = ImGui.IsWindowFocused();
        var spacePressed = spaceTap;
        spaceTap = false;
        if (choices.Count > 0)
        {
            var cy = Math.Max(endY + 10 * S, ty + 40 * S);
            using (Use(Menu))
            {
                for (var i = 0; i < choices.Count; i++)
                {
                    var p = new Vector2(tx + 50 * S, cy + i * 30 * S);
                    var (clicked, hov) = Hit($"##choice{i}", p - new Vector2(10 * S, 2 * S), new Vector2(max.X - p.X - 30 * S, 28 * S));
                    if (hov && pick != i) { pick = i; Sfx.Request(Sfx.Kind.Move); }
                    if (pick == i) { GlowBar(p - new Vector2(10 * S, 2 * S), new Vector2(max.X - 40 * S, p.Y + 26 * S)); Cursor(new Vector2(p.X - 44 * S, p.Y + 12 * S)); }
                    Text(p, Said(choices[i].Text) + (Cues.IsDice(choices[i].Dice) ? $"  ({choices[i].Dice}, {choices[i].Need} or more)" : ""), pick == i ? White : Soft);
                    if (clicked) { Choose(choices[i]); return; }
                }
            }
            if (ImGui.IsWindowFocused())
            {
                if (ImGui.IsKeyPressed(ImGuiKey.DownArrow)) { pick = (pick + 1) % choices.Count; Sfx.Request(Sfx.Kind.Move); }
                if (ImGui.IsKeyPressed(ImGuiKey.UpArrow)) { pick = (pick + choices.Count - 1) % choices.Count; Sfx.Request(Sfx.Kind.Move); }
                if (spacePressed || ImGui.IsKeyPressed(ImGuiKey.Enter)) { Choose(choices[Math.Clamp(pick, 0, choices.Count - 1)]); return; }
            }
        }
        else
        {
            if (done && (int)(ImGui.GetTime() * 2) % 2 == 0)
                Diamond(new Vector2(max.X - 30 * S, max.Y - 24 * S), 6, Gold);
            // click anywhere on the box (or Space / Enter) to go on
            ImGui.SetCursorScreenPos(boxMin);
            if (ImGui.InvisibleButton("##advance", max - boxMin)) advance = true;
            if (ImGui.IsWindowFocused() && (spacePressed || ImGui.IsKeyPressed(ImGuiKey.Enter))) advance = true;
        }

        if (advance)
        {
            if (!done) { shown = full; return; }
            if (rolled != null) { rolled = null; shown = 0; var go = onward; onward = null; go?.Invoke(); return; }
            Next();
        }
    }

    /// <summary>The last talk went all the way to its end, rather than being closed or cut short by an answer.</summary>
    public bool Heard { get; private set; }

    private void Next()
    {
        line++;
        shown = 0;
        pick = 0;
        Sfx.Request(Sfx.Kind.Move);
        if (line < lines.Count) return;
        Heard = true;
        var then = after;
        after = null;
        IsOpen = false;
        then?.Invoke();
    }

    private string Said(string text) => from == null ? Workshop.Fill(text) : Cues.Shape(text, from);

    private void Choose(DlgChoice c)
    {
        Sfx.Request(Sfx.Kind.Confirm);
        if (Cues.IsDice(c.Dice) && Cues.Roll(c.Dice) is { } got)
        {
            var made = got >= c.Need;
            rolled = $"You rolled {got}. You needed {c.Need}{(made ? ", and made it." : ".")}";
            shown = 0;
            onward = () => { if (made) Take(c, c.Goto); else Go(c.Fail); };
            return;
        }
        Take(c, c.Goto);
    }

    private void Take(DlgChoice c, int to)
    {
        if (from != null && quest is { Done: false } q) Cues.Answered(from, q, c);
        Go(to);
    }

    private void Go(int to)
    {
        switch (to)
        {
            case -1: Next(); break;
            case -2: IsOpen = false; break;
            case -3:
                IsOpen = false;
                if (quest != null && !quest.Done) Workshop.Advance(quest, quest.Quest?.Data.Steps.Count ?? 0);
                break;
            default:
                IsOpen = false;
                if (quest != null && !quest.Done)
                {
                    Workshop.Advance(quest, to);
                }
                break;
        }
    }
}
