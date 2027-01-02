using System.Numerics;
using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;
using Action = System.Action;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The Quest Maker: your quests, your enemies, and everybody's quests to play. A quest is a row of steps along the top; the one
/// you've picked is below it, its words on the left and its map or its battle on the right. It's all kept on this PC until you save.
/// </summary>
public sealed partial class MainWindow
{
    private int questTab = 2;                        // 0 mine, 1 my enemies, 2 play
    private QuestDraft? quest;                   // the one being worked on
    private int questStep = -1;                  // -1 the story itself
    private int questPane;                       // 0 the step, 1 the battle, 2 on the way, 3 talk; on the story: 0 story, 1 rewards
    private bool questAdd;                       // picking what the next step is
    private int questSlide;                      // the first step showing along the top
    private List<QuestDraft>? drafts;
    private List<ListedQuest> mineListed = [];
    private DateTime nextKeep;
    private bool questsLoading;

    private static readonly string[] QuestTabs = ["Play quests", "Quest Maker", "My enemies"];
    private static readonly int[] QuestOrder = [2, 0, 1];      // playing comes first
    public static readonly string[] QuestKinds = ["Story", "Battles", "Mystery", "Slice of life", "Comedy", "Romance", "Horror", "Good alone", "Good for groups"];

    private static readonly (string Group, (string Kind, string Name, Marks.Mark Mark, string Says)[] Of)[] StepKinds =
    [
        ("Go and talk", [("place", "Reach a place", Marks.Mark.Map, "They follow the trail and it's done when they get there."), ("talk", "Go up to someone", Marks.Mark.Mask, "One of the game's own characters. It's done when they target them from close by."), ("", "By hand", Marks.Mark.Usable, "Nothing the game can check. They press Step done, or an answer in the talk moves them on.")]),
        ("Find", [("search", "Search a spot", Marks.Mark.Key, "They click on something there and look it over."), ("item", "Have an item", Marks.Mark.Gem, "One you've made. Give it to them, or leave it in a stash.")]),
        ("Fight", [("boss", "Boss", Marks.Mark.Overdrive, "One tough enemy with its own lines, and anybody it brings along."), ("battle", "Battle", Marks.Mark.Sword, "Any enemies you like, waiting at a place or turning up where they are.")]),
        ("Act", [("emote", "Use an emote", Marks.Mark.Flower, "To anyone, or to someone in particular."), ("say", "Say something", Marks.Mark.Scroll, "The right words, out loud."), ("time", "Wait for a time", Marks.Mark.SphereYellow, "A certain part of the Eorzean day."), ("weather", "Wait for weather", Marks.Mark.SphereBlue, "A certain weather.")]),
    ];

    private static bool IsBoss(QuestStep s) => s.Goal?.Kind == "battle" && s.Fight?.Foes.Any(f => !f.Ally && f.Level == 3) == true;
    private static Marks.Mark StepMark(QuestStep s) => s.Goal?.Kind == "battle" ? IsBoss(s) ? Marks.Mark.Overdrive : Marks.Mark.Sword
        : s.Goal == null && s.Dialogue.Count > 0 ? Marks.Mark.Mask : StepKinds.SelectMany(g => g.Of).First(k => k.Kind == (s.Goal?.Kind ?? "")).Mark;

    // ---------- coming in ----------

    /// <summary>The step that's open in the Quest Maker, so everybody in it can stand where they've been put.</summary>
    internal static QuestStep? Editing => Plugin.Main is { quest: { } q } w && (w.IsOpen && w.Page == Page.Quests && w.questTab == 0 || Stand.Hand != null) ? q.Item.Data.Steps.ElementAtOrDefault(w.questStep) : null;

    internal static WsItem? EditingQuest => Editing != null ? Plugin.Main?.quest?.Item : null;

    private void OpenDraft(QuestDraft d)
    {
        Page = Page.Quests;
        questTab = 0;
        quest = d;
        (questStep, questPane, questAdd, questSlide) = (-1, 0, false, 0);
        foeSel = 0;
        view.Forget();
        if (!Workshop.MineLoaded) Workshop.LoadCreations();
        LoadMyTeams();
        Story.EnsureBonds();
        view.Added = i => { questPane = 2; spotSel = i; };
        view.Down = PutOn;
    }

    private void OpenQuest(WsItem it)
    {
        Page = Page.Quests;
        questTab = 0;
        drafts ??= QuestDraft.All();
        var d = it.Id == "" ? null : drafts.FirstOrDefault(x => x.Key == it.Id);
        if (d == null || !d.Dirty && d.Item.Version < it.Version)
        {
            if (d != null) drafts.Remove(d);
            var set = mineListed.FirstOrDefault(m => m.Item.Id == it.Id);
            d = new QuestDraft { Key = it.Id != "" ? it.Id : "new-" + Rule.NewId(), Item = it.Clone(), Set = set == null ? new QuestSettings() : Settings(set) };
            d.Was = d.Text();
            drafts.Add(d);
            if (!d.Blank) d.Write();
        }
        OpenDraft(d);
    }

    private static QuestSettings Settings(ListedQuest q) => new() { Who = q.Who, Code = q.Code, Named = q.Named, Adult = q.Adult, Finished = q.Finished, Notes = q.Notes, Copies = q.Copies, Kinds = [.. q.Kinds], People = [.. q.People] };

    private void LoadMyQuests()
    {
        if (questsLoading || !Ses.SignedIn) return;
        questsLoading = true;
        Task.Run(async () =>
        {
            try { var r = await Plugin.Api.MyQuests(); await Plugin.Framework.RunOnFrameworkThread(() => { mineListed = r.Results; if (Cfg.QuestParty != r.Results.Any(q => q.Who == "party")) { Cfg.QuestParty = !Cfg.QuestParty; Cfg.Save(); } }); }
            catch (Exception e) { Plugin.Log.Debug("Commsphere quests: " + e.Message); }
            finally { questsLoading = false; }
        });
        Workshop.LoadCreations();
    }

    private void OpenQuests(int tab)
    {
        Page = Page.Quests;
        questTab = tab;
        if (tab == 0) LoadMyQuests();
        if (tab == 2) LoadPlay();
    }

    /// <summary>The quest you're on, said on every one of these pages, and who's on it with you.</summary>
    private static string OnNow()
    {
        if (Following.Now is not { Quest: { } q } p) return "";
        var at = $"step {p.Step + 1} of {q.Data.Steps.Count}";
        if (p.Test) return $"You're testing {q.Name}, {at}. Your party isn't in it.   ";
        var with = Crew.Shares(p) ? Crew.Now?.People.Where(x => !x.You && !x.Asks).Select(x => x.Display).ToList() ?? [] : [];
        return $"You're on {q.Name}, {at}{(with.Count == 0 ? "" : with.Count < 4 ? ", with " + Disguise.Of(string.Join(", ", with)) : $", with {with.Count} others")}.   ";
    }

    private bool QuestBack(bool dry)
    {
        if (questNote != null) { if (!dry) questNote = null; return true; }
        if (questTab != 0) return false;                  // a quest left open under My quests isn't what you're looking at
        if (questAdd) { if (!dry) questAdd = false; return true; }
        if (quest != null) { if (!dry) { quest.Keep(); if (quest.Blank) { quest.Forget(); drafts?.Remove(quest); } quest = null; LoadMyQuests(); } return true; }
        return false;
    }

    // ---------- the page ----------

    private void QuestsPage(float lx, float top, Vector2 pMax, Vector2 max)
    {
        var x0 = lx;
        var x1 = pMax.X;
        if (Ses.Current is null)
        {
            HelpStrip(x0, x1, top, "Link a character first (Characters), then you can make quests and play them.");
            return;
        }
        if (questNote != null) { NoteScreen(x0, x1, top, max); return; }
        if (quest is { } q && questTab == 0)
        {
            if (DateTime.UtcNow > nextKeep) { nextKeep = DateTime.UtcNow.AddSeconds(3); q.Keep(); }
            QuestEditor(q, x0, x1, max);
            return;
        }
        HelpStrip(x0, x1, top, OnNow() + questTab switch { 1 => "Enemies you've made, to use in any quest.", 2 => "Pick a quest, then start it on the right.", _ => "Quests you've made. Pick one to change it or play it." });
        var hit = TabStrip("qtab", QuestTabs, Array.IndexOf(QuestOrder, questTab), x0, 520 * S, top);
        if (hit >= 0) OpenQuests(QuestOrder[hit]);
        var y = top + 38 * S;
        var bottom = max.Y - 74 * S;
        switch (questTab)
        {
            case 1: MyEnemiesTab(x0, x1, y, bottom, max); break;
            case 2: PlayTab(x0, x1, y, bottom, max); break;
            default: MyQuestsTab(x0, x1, y, bottom, max); break;
        }
    }

    // ---------- small parts ----------

    /// <summary>Choices side by side, one of them on. Returns which.</summary>
    private static int Seg(string id, string[] names, int on, Vector2 p, float w, float h = 0)
    {
        if (h == 0) h = 32 * S;
        // the same width each if the words fit, and otherwise as much as each one's words need
        float[] need;
        using (Use(Small)) need = names.Select(n => Measure(n).X).ToArray();
        var pad = (w - need.Sum()) / names.Length;
        var even = w / names.Length >= need.Max() + 12 * S;
        var less = pad < 6 * S ? Math.Max(0.84f, (w - 6 * S * names.Length) / Math.Max(1, need.Sum())) : 1f;      // still too long: a little smaller
        pad = (w - need.Sum() * less) / names.Length;
        var x = p.X;
        for (var i = 0; i < names.Length; i++)
        {
            var each = even ? w / names.Length : need[i] * less + pad;
            var (a, b) = (new Vector2(x, p.Y), new Vector2(x + each, p.Y + h));
            x += each;
            var (clicked, hov) = Hit($"##{id}{i}", a, b - a);
            if (i == on) DL.AddRectFilledMultiColor(a, b, U(0.18f, 0.49f, 0.91f, 1), U(0.18f, 0.49f, 0.91f, 1), U(0.09f, 0.25f, 0.62f, 1), U(0.09f, 0.25f, 0.62f, 1));
            else DL.AddRectFilled(a, b, U(0.01f, 0.06f, 0.23f, hov ? 0.9f : 0.6f));
            DL.AddRect(a, b, U(0.45f, 0.75f, 0.95f, i == on ? 0.9f : 0.4f), 0, ImDrawFlags.None, 1f);
            if (i == on) DL.AddRectFilled(new Vector2(a.X, b.Y - 2 * S), b, U(Gold));
            using (Use(Small)) { if (less < 1) Blitz.TextScale(Blitz.Fs * less); var t = Fit(names[i], each - 2 * S); Text(new Vector2((a.X + b.X - Measure(t).X) / 2, a.Y + (h - Measure(t).Y) / 2), t, i == on ? White : hov ? Gold : Soft); if (less < 1) Blitz.TextScale(Blitz.Fs); }
            if (clicked) on = i;
        }
        return on;
    }

    private static void Label(Vector2 p, string s) { using (Use(Small)) Text(p, s, Teal); }

    /// <summary>A small violet button, lit when it's on. Returns its right edge too.</summary>
    private static bool Pill(string id, string s, Vector2 p, out float right, bool on = false, float h = 0)
    {
        if (h == 0) h = 28 * S;
        float w;
        using (Use(Small)) w = Measure(s).X + 22 * S;
        right = p.X + w;
        var (clicked, hov) = Hit($"##{id}", p, new Vector2(w, h));
        var b = p + new Vector2(w, h);
        if (on) DL.AddRectFilled(p, b, U(0.12f, 0.36f, 0.78f, 1)); else VioletBox(p, b);
        if (on || hov) DL.AddRect(p, b, U(Gold), 0, ImDrawFlags.None, 1.5f * S);
        using (Use(Small)) Text(p + (new Vector2(w, h) - Measure(s)) / 2, s, hov && !on ? Gold : White);
        return clicked;
    }

    /// <summary>A row of pills that goes onto another line when it's full. Returns the one pressed, or -1.</summary>
    private static int Pills(string id, IReadOnlyList<string> names, Func<int, bool> on, float x, ref float y, float right)
    {
        var hit = -1;
        var at = x;
        for (var i = 0; i < names.Count; i++)
        {
            float w;
            using (Use(Small)) w = Measure(names[i]).X + 22 * S;
            if (at > x && at + w > right) { at = x; y += 34 * S; }
            if (Pill($"{id}{i}", names[i], new Vector2(at, y), out var r, on(i))) hit = i;
            at = r + 8 * S;
        }
        y += 34 * S;
        return hit;
    }

    private static string Field(string id, string v, int max, Vector2 p, float w, string hint = "", bool edge = true)
    {
        ImGui.SetCursorScreenPos(p);
        ImGui.SetNextItemWidth(w);
        ImGui.InputTextWithHint($"##{id}", hint, ref v, max);
        if (edge) TextBox.Edge(ImGui.IsItemActive());
        return v;
    }

    private static string Area(string id, string v, int max, Vector2 p, Vector2 size, string hint = "")
    {
        ImGui.SetCursorScreenPos(p);
        return TextBox.Draw(id, v, max, size, hint);
    }

    /// <summary>A box as wide as there's room for, and as tall as what's in it. It moves you down past itself.</summary>
    private static string Words(string id, string v, int max, float x, ref float y, float r, int least = 2, string hint = "")
    {
        ImGui.SetCursorScreenPos(new Vector2(x, y));
        var tall = TextBox.Tall(id, v, r - x, least);
        v = TextBox.Draw(id, v, max, new Vector2(r - x, tall), hint);
        y += tall + 12 * S;
        return v;
    }

    private static int Number(string id, int v, int lo, int hi, Vector2 p, float w = 110)
    {
        ImGui.SetCursorScreenPos(p);
        ImGui.SetNextItemWidth(w * S);
        if (ImGui.InputInt($"##{id}", ref v, 1, 5)) v = Math.Clamp(v, lo, hi);
        return v;
    }

    /// <summary>Everything in a panel that might need scrolling. The body's given its left edge, top and right edge, and returns where it ended.</summary>
    private static void Scroll(string id, Vector2 a, Vector2 b, Func<float, float, float, float> body)
    {
        ImGui.SetCursorScreenPos(a);
        Options.PushFieldStyle();
        if (Blitz.BeginChild(id, b - a))
        {
            Blitz.TextScale(Blitz.Fs);
            var p = ImGui.GetCursorScreenPos();
            var end = body(p.X + 2 * S, p.Y + 2 * S, a.X + (b.X - a.X) - 18 * S);
            ImGui.SetCursorScreenPos(new Vector2(p.X, end));
            ImGui.Dummy(new Vector2(1, 10 * S));
        }
        Blitz.EndChild();
        Options.PopFieldStyle();
    }

    private static void Heading(Vector2 pMin, Vector2 pMax, string s)
    {
        using (Use(Menu)) Text(new Vector2(pMin.X + 22 * S, pMin.Y + 12 * S), Fit(s, pMax.X - pMin.X - 44 * S), Aqua);
        VioletLine(pMin.X + 20 * S, pMax.X - 20 * S, pMin.Y + 42 * S);
    }

    // ---------- the steps along the top ----------

    private void Spine(QuestDraft q, Vector2 a, Vector2 b)
    {
        DL.AddRectFilled(a, b, U(0.015f, 0.065f, 0.19f, 1));
        DL.AddRectFilled(new Vector2(a.X, b.Y), new Vector2(b.X, b.Y + 3 * S), U(0.62f, 0.45f, 1f, 0.95f));
        var steps = q.Item.Data.Steps;
        var gap = 158 * S;
        var x = a.X + 94 * S;
        var y = a.Y + 42 * S;
        var fit = Math.Max(2, (int)((b.X - a.X - 190 * S) / gap) - 1);      // steps showing between the story and +
        questSlide = Math.Clamp(questSlide, 0, Math.Max(0, steps.Count - fit));
        var bad = QuestDraft.Missing(q.Item).Select(m => m.Step).ToHashSet();
        if (ImGui.IsMouseHoveringRect(a, b)) questSlide -= (int)ImGui.GetIO().MouseWheel;
        questSlide = Math.Clamp(questSlide, 0, Math.Max(0, steps.Count - fit));

        void Link(float from, float to, bool dots, bool fights)
        {
            if (dots) for (var d = from; d < to; d += 11 * S) DL.AddCircleFilled(new Vector2(d, y), 2.2f * S, U(0.62f, 0.91f, 1f, 0.9f), 8);
            else DL.AddLine(new Vector2(from, y), new Vector2(to, y), U(0.62f, 0.91f, 1f, 0.7f), 3.5f * S);
            if (!fights) return;
            var c = new Vector2((from + to) / 2, y);
            DL.AddCircleFilled(c, 14 * S, U(0.02f, 0.12f, 0.31f, 1), 24);
            DL.AddCircle(c, 14 * S, U(1f, 0.6f, 0.54f, 1), 24, 1.6f * S);
            Marks.Draw(Marks.Mark.Claw, c, 9 * S, corner: false);
        }
        bool Node(int i, float cx, Marks.Mark m, string name, bool on, bool fight, Func<List<MenuItem>>? menu = null)
        {
            var c = new Vector2(cx, y);
            var (clicked, hov) = Hit($"##qs{i}", c - new Vector2(60, 28) * S, new Vector2(120, 82) * S);
            if (menu != null) RightClickMenu(c - new Vector2(60, 28) * S, c + new Vector2(60, 54) * S, name, menu);
            if (on) { DL.AddCircleFilled(c, 33 * S, U(Gold with { W = 0.25f * Pulse }), 32); DL.AddCircle(c, 30 * S, U(Gold with { W = Pulse }), 32, 2.6f * S); }
            var (lit, body, dark) = fight ? (new Vector4(1f, 0.6f, 0.54f, 1), new Vector4(0.62f, 0.13f, 0.13f, 1), new Vector4(0.36f, 0.04f, 0.04f, 1)) : (new Vector4(0.62f, 0.91f, 1f, 1), new Vector4(0.11f, 0.36f, 0.72f, 1), new Vector4(0.04f, 0.17f, 0.42f, 1));
            DL.AddCircleFilled(c, 25 * S, U(dark), 36);
            DL.AddCircleFilled(c - new Vector2(1.5f, 2.5f) * S, 21.5f * S, U(body), 36);
            DL.AddCircleFilled(c - new Vector2(7, 9) * S, 8 * S, U(lit with { W = 0.25f }), 24);
            DL.AddCircle(c, 25 * S, U(hov ? Gold : lit), 36, 2f * S);
            Marks.Draw(m, c, 15 * S, corner: false);
            if (bad.Contains(i)) { var d = c + new Vector2(20, -19) * S; DL.AddCircleFilled(d, 8 * S, U(Orange), 16); using (Use(Small)) Text(d - Measure("!") / 2, "!", new Vector4(0.15f, 0.05f, 0, 1), false); }
            using (Use(Small))
            {
                // a long title goes onto a second line
                var (one, two) = (name, "");
                if (Measure(name).X > gap - 14 * S)
                {
                    var words = name.Split(' ');
                    var n = words.Length - 1;
                    while (n > 1 && Measure(string.Join(' ', words[..n])).X > gap - 14 * S) n--;
                    if (n > 0) (one, two) = (string.Join(' ', words[..n]), string.Join(' ', words[n..]));
                }
                var col = on ? Gold : hov ? White : LightAqua;
                foreach (var (t, down) in new[] { (Fit(one, gap - 14 * S), 31), (Fit(two, gap - 14 * S), 49) }) if (t != "") Text(new Vector2(cx - Measure(t).X / 2, y + down * S), t, col);
            }
            return clicked;
        }

        if (Node(-1, x, Marks.Mark.Scroll, "Story", questStep < 0 && !questAdd, false)) { (questStep, questPane, questAdd) = (-1, 0, false); view.Forget(); }
        if (questSlide > 0) { using (Use(Small)) Text(new Vector2(x + 34 * S, y + 6 * S), $"{questSlide} more", Soft); }
        for (var k = 0; k < fit && questSlide + k < steps.Count; k++)
        {
            var i = questSlide + k;
            var s = steps[i];
            var cx = x + gap * (k + 1);
            Link(cx - gap + 33 * S, cx - 33 * S, s.Trail.Count > 1, s.Walk == "mine" || s.Spots.Any(o => o.Kind == "ambush"));
            if (Node(i, cx, StepMark(s), $"{i + 1}. {(s.Title == "" ? "(untitled)" : s.Title)}", questStep == i && !questAdd, s.Goal?.Kind == "battle", () => StepMenu(q, i))) { (questStep, questPane, questAdd) = (i, 0, false); foeSel = 0; view.Forget(); }
        }
        if (steps.Count >= 30) return;
        var px = x + gap * (Math.Min(fit, steps.Count - questSlide) + 1);
        Link(px - gap + 33 * S, px - 33 * S, false, false);
        var pc = new Vector2(px, y);
        var (add, over) = Hit("##qsadd", pc - new Vector2(60, 28) * S, new Vector2(120, 82) * S);
        var none = steps.Count == 0 && !questAdd;
        if (none) DL.AddCircleFilled(pc, (30 + 6 * Pulse) * S, U(Gold with { W = 0.35f * Pulse }), 36);
        DL.AddCircleFilled(pc, 25 * S, U(0.01f, 0.06f, 0.23f, 0.7f), 36);
        for (var d = 0; d < 16; d += 2) { var (s0, c0) = MathF.SinCos(d * MathF.Tau / 16); var (s1, c1) = MathF.SinCos((d + 1.2f) * MathF.Tau / 16); DL.AddLine(pc + new Vector2(c0, s0) * 25 * S, pc + new Vector2(c1, s1) * 25 * S, U(over || questAdd || none ? Gold : new Vector4(0.62f, 0.91f, 1f, 0.7f)), 2f * S); }
        using (Use(Blitz.Title)) Text(pc - Measure("+") / 2, "+", over || questAdd || none ? Gold : LightAqua);
        using (Use(Small)) Text(new Vector2(px - Measure(steps.Count == 0 ? "Add the first step" : "Add a step").X / 2, y + 33 * S), steps.Count == 0 ? "Add the first step" : "Add a step", over || questAdd || none ? Gold : Soft);
        if (add) questAdd = true;
    }

    private void CutStep(QuestDraft q, int i)
    {
        var steps = q.Item.Data.Steps;
        if (i >= steps.Count) return;
        // save points are the whole quest's, so they don't go with the step they happen to be kept in
        var keep = steps[i].Things.Where(Saves.Is).ToList();
        steps.RemoveAt(i);
        foreach (var t in keep) steps.OrderBy(o => Math.Abs(steps.IndexOf(o) - i)).FirstOrDefault(o => o.Things.Count < 12)?.Things.Add(t);
        ShiftSteps(q.Item.Data, i, -1);
        questStep = Math.Min(questStep > i ? questStep - 1 : questStep, steps.Count - 1);
        questPane = 0;
        view.Forget();
    }

    private List<MenuItem> StepMenu(QuestDraft q, int i)
    {
        var steps = q.Item.Data.Steps;
        var l = new List<MenuItem> { new("Open", () => { (questStep, questPane, questAdd) = (i, 0, false); view.Forget(); }) };
        if (i > 0) l.Add(new("Move left", () => { SwapSteps(q.Item.Data, i, i - 1); if (questStep == i) questStep--; }));
        if (i < steps.Count - 1) l.Add(new("Move right", () => { SwapSteps(q.Item.Data, i, i + 1); if (questStep == i) questStep++; }));
        l.Add(new("Test from here", () => TryQuest(q, i)));
        l.Add(new("Delete step", () => Confirm.Ask($"Delete step {i + 1}?", steps[i].Title, "Delete", () => CutStep(q, i)), Danger: true, Gap: true));
        return l;
    }

    private void QuestEditor(QuestDraft q, float x0, float x1, Vector2 max)
    {
        var d = q.Item.Data;
        questStep = Math.Clamp(questStep, -1, d.Steps.Count - 1);
        // the steps take the place of the band across the window, which says nothing here
        var sa = new Vector2(bandMin.X, bandMin.Y);
        var sb = new Vector2(bandMax.X, bandMin.Y + 116 * S);
        Spine(q, sa, sb);
        var y = sb.Y + 18 * S;
        var bottom = max.Y - 72 * S;
        if (questAdd) AddStep(q, x0, x1, y, bottom);
        else if (questStep < 0) StoryPane(q, x0, x1, y, bottom);
        else StepPane(q, d.Steps[questStep], x0, x1, y, bottom);
        QuestFoot(q, x0, x1, max);
    }

    private void QuestFoot(QuestDraft q, float x0, float x1, Vector2 max)
    {
        var y = max.Y - 50 * S;
        var testing = Following.Test != null;
        var x = x0;
        void Next(string s, Action a, bool danger = false) { float w; using (Use(Small)) { Blitz.TextScale(Blitz.Fs); w = Measure(s).X + 30 * S; Blitz.TextScale(Blitz.Fs); } if (Options.Plate(s, new Vector2(x, y), w, danger)) a(); x += w + 10 * S; }
        if (q.Item.Data.Steps.Count > 0)
        {
            if (testing) Next("Stop testing", Following.StopTest);
            else
            {
                if (questStep > 0) Next("Test from here", () => TryQuest(q, questStep));
                Next("Test it all", () => TryQuest(q, 0));
            }
        }
        if (questStep >= 0 && !questAdd)
        {
            var i = questStep;
            var steps = q.Item.Data.Steps;
            if (i > 0) Next("Move left", () => { SwapSteps(q.Item.Data, i, i - 1); questStep--; });
            if (i < steps.Count - 1) Next("Move right", () => { SwapSteps(q.Item.Data, i, i + 1); questStep++; });
            Next("Delete step", () => Confirm.Ask($"Delete step {i + 1}?", steps[i].Title, "Delete", () => CutStep(q, i)), true);
        }
        else if (questStep < 0 && !questAdd) Next("Delete quest", () => AskDrop(q), true);

        // what's missing, and a click to get to it
        var gaps = QuestDraft.Missing(q.Item);
        var save = q.Set.Who == "me" ? "Save" : q.Item.Id == "" || mineListed.FirstOrDefault(m => m.Item.Id == q.Item.Id) is not { Who: not "me" } ? "Publish" : "Update";
        float sw;
        using (Use(Small)) { Blitz.TextScale(Blitz.Fs); sw = Measure(save).X + 44 * S; Blitz.TextScale(Blitz.Fs); }
        var sp = new Vector2(x1 - sw, y);
        var (go, hov) = Hit("##qsave", sp, new Vector2(sw, 32 * S));
        DL.AddRectFilledMultiColor(sp, sp + new Vector2(sw, 32 * S), U(0.89f, 0.60f, 0.12f, 1), U(0.89f, 0.60f, 0.12f, 1), U(0.62f, 0.34f, 0.03f, 1), U(0.62f, 0.34f, 0.03f, 1));
        DL.AddRect(sp, sp + new Vector2(sw, 32 * S), U(hov ? White : new Vector4(1f, 0.89f, 0.63f, 1)), 0, ImDrawFlags.None, 1.4f * S);
        using (Use(Small)) { Blitz.TextScale(Blitz.Fs); Text(sp + (new Vector2(sw, 32 * S) - Measure(save)) / 2, save, White); Blitz.TextScale(Blitz.Fs); }
        if (go) SaveQuest(q);
        // it can be put away as it is at any time, whoever it's going to be for. Once it's out there, it's Update
        if (save == "Publish")
        {
            float kw;
            using (Use(Small)) kw = Measure("Save").X + 44 * S;
            sp.X -= kw + 10 * S;
            if (Options.Plate("Save", sp, kw)) SaveQuest(q, alone: true);
        }
        using (Use(Small))
        {
            var room = sp.X - x - 30 * S;
            if (q.Item.Data.Steps.Count == 0 && gaps.FindIndex(g => g.Says == "Add a step.") is > 0 and var first) (gaps[0], gaps[first]) = (gaps[first], gaps[0]);
            var says = gaps.Count == 0 ? q.Dirty ? "Not saved yet" : q.Item.Id == "" ? "" : "Saved" : gaps.Count == 1 ? gaps[0].Says : $"{gaps.Count} things to fix. {gaps[0].Says}";
            if (says == "") return;
            var t = Fit(says, room - 26 * S);
            var tx = new Vector2(x + 34 * S, y + 7 * S);
            Marks.Draw(gaps.Count > 0 ? Marks.Mark.SphereOrange : q.Dirty ? Marks.Mark.SphereYellow : Marks.Mark.SphereGreen, new Vector2(x + 18 * S, y + 16 * S), 9 * S, corner: false);
            if (gaps.Count > 0)
            {
                var (c, h) = Hit("##qgap", tx - new Vector2(30, 6) * S, new Vector2(Measure(t).X + 34 * S, 30 * S));
                Text(tx, t, h ? White : Orange);
                if (c && q.Item.Data.Steps.Count == 0) questAdd = true;
                else if (c) { (questStep, questAdd) = (gaps[0].Step, false); questPane = gaps[0].Says.Contains("fight") ? 1 : gaps[0].Says.Contains("on the map") && !gaps[0].Says.Contains("the place") ? 4 : gaps[0].Says.Contains("way there") || gaps[0].Says.Contains("ambush") || gaps[0].Says.Contains("message") ? 2 : gaps[0].Says.Contains("talk is") || gaps[0].Says.Contains("answer") ? 3 : 0; view.Forget(); }
            }
            else Text(tx, t, q.Dirty ? Soft : Green);
        }
    }

    private static void TryQuest(QuestDraft q, int from) { q.Keep(); Following.TryOut(q.Item, from); }

    /// <summary>Two steps next to each other change places, and everything that points at either follows it.</summary>
    internal static void SwapSteps(ItemData d, int a, int b)
    {
        (d.Steps[a], d.Steps[b]) = (d.Steps[b], d.Steps[a]);
        int Moved(int s) => s == a ? b : s == b ? a : s;
        foreach (var r in d.Rules) { r.Step = Moved(r.Step); foreach (var t in r.Then.Where(t => t.Kind == "step")) t.N = Moved(t.N); }
        foreach (var c in d.Steps.SelectMany(s => s.Spoken()).SelectMany(l => l.Choices))
        {
            (c.Goto, c.Fail) = (Moved(c.Goto), Moved(c.Fail));
            foreach (var t in c.Then.Where(t => t.Kind == "step")) t.N = Moved(t.N);
        }
    }

    /// <param name="alone">Saved for later, with nobody else able to open it yet, whatever's been picked.</param>
    private void SaveQuest(QuestDraft q, bool alone = false)
    {
        if (Ses.Current is not { } c) return;
        if (q.Item.Name.Trim() == "") { Ses.Note("Give it a title first.", true); return; }
        if (q.Set.Who != "me" && !alone)
        {
            if (QuestDraft.Missing(q.Item) is { Count: > 0 } gaps) { Ses.Note(gaps[0].Says, true); (questStep, questPane, questAdd) = (gaps[0].Step, 0, false); return; }
            if (Unfinished(q.Item) is { } gap) { Ses.Note(gap, true); return; }
            if (q.Set.Who == "people" && q.Set.People.Count == 0) { Ses.Note("Add the people who can play it, or press Save to keep it for later.", true); (questStep, questPane, questAdd) = (-1, 0, false); return; }
        }
        q.Keep();
        var copy = q.Item.Clone();
        var set = q.Set;
        if (alone) { set = System.Text.Json.JsonSerializer.Deserialize<QuestSettings>(System.Text.Json.JsonSerializer.Serialize(set, Json.Options), Json.Options)!; set.Who = "me"; }
        else if (set.Who == "party") set.People = Crew.PartyNow();
        var text = q.Text();
        Ses.Act(async api =>
        {
            if (copy.Id == "") copy.Id = (await api.CreateItem(copy, c.Id, false)).Id; else await api.SaveItem(copy);
            // it has its place from here on, even if what comes next doesn't work
            await Plugin.Framework.RunOnFrameworkThread(() => { if (q.Key != copy.Id) { q.Forget(); q.Item.Id = q.Key = copy.Id; q.Was = q.Text(); q.Write(); } });
            return await api.SetQuest(copy.Id, set);
        }, r =>
        {
            if (!alone) (q.Set.Code, q.Set.People) = (r.Code, r.People);
            q.Item.Version++;
            // anything typed while it was on its way still needs saving
            q.Dirty = text != q.Text() && JsonDiffers(text, q);
            q.Was = q.Text();
            q.Write();
            Ses.Note(set.Who switch { "me" => alone ? "Saved. Only you can open it until you publish it." : "Saved. Only you can open it.", "party" => "Published to your party. It follows whoever's in it.", "people" => "Published to the people you picked.", "bonds" => "Published to your bonds.", "fc" => "Published to your Free Company.", "code" => $"Published. The code is {r.Code}.", _ => "Published. It's in Play quests." });
            LoadMyQuests();
            LoadPlay();
        });
    }

    private static bool JsonDiffers(string sent, QuestDraft q)
    {
        // what the server's filled in doesn't count as a change
        try { var was = System.Text.Json.JsonDocument.Parse(sent).RootElement.GetProperty("item").GetProperty("data").GetRawText(); return was != System.Text.Json.JsonSerializer.Serialize(q.Item.Data, Json.Options); }
        catch { return true; }
    }

    private void AskDrop(QuestDraft q) => Confirm.Ask($"Delete {(q.Item.Name == "" ? "this quest" : q.Item.Name)}?", q.Item.Id == "" ? "It's only on this PC, so it's gone for good." : "Nobody new can start it. Anybody already playing can finish.", "Delete", () => DropQuest(q));

    private void DropQuest(QuestDraft q)
    {
        void Gone() { q.Forget(); drafts?.Remove(q); quest = null; LoadMyQuests(); }
        if (Following.Test?.ItemId == q.Item.Id) Following.StopTest();
        if (q.Item.Id == "") { Gone(); return; }
        Ses.Act(api => api.DeleteItem(q.Item.Id), _ => Gone(), "Deleted.");
    }

    // ---------- adding one ----------

    private string addPick = "place";

    private void AddStep(QuestDraft q, float x0, float x1, float y, float bottom)
    {
        var split = x1 - 420 * S;
        var (a, b) = (new Vector2(x0, y), new Vector2(split - 22 * S, bottom));
        Panel(a, b);
        Heading(a, b, "Add a step");
        var w = (b.X - a.X - 44 * S) / StepKinds.Length;
        for (var g = 0; g < StepKinds.Length; g++)
        {
            var gx = a.X + 22 * S + w * g;
            Label(new Vector2(gx + 4 * S, a.Y + 58 * S), StepKinds[g].Group);
            var ry = a.Y + 82 * S;
            foreach (var k in StepKinds[g].Of)
            {
                var (p, r) = (new Vector2(gx, ry), new Vector2(gx + w - 16 * S, ry + 54 * S));
                var (clicked, hov) = Hit($"##add{k.Kind}", p, r - p);
                if (addPick == k.Kind) PickedRow(p, r); else if (hov) GlowBar(p, r); else RowLine(p.X, r.X, r.Y);
                Marks.Draw(k.Mark, new Vector2(p.X + 24 * S, p.Y + 27 * S), 15 * S, corner: false);
                using (Use(Small)) { Blitz.TextScale(Blitz.Fs); Text(new Vector2(p.X + 48 * S, p.Y + 17 * S), Fit(k.Name, r.X - p.X - 50 * S), addPick == k.Kind ? White : LightAqua); Blitz.TextScale(Blitz.Fs); }
                if (clicked) addPick = k.Kind;
                ry += 58 * S;
            }
        }
        var pick = StepKinds.SelectMany(g => g.Of).First(k => k.Kind == addPick);
        var (c, d) = (new Vector2(split, y), new Vector2(x1, bottom));
        Panel(c, d);
        Heading(c, d, pick.Name);
        using (Use(Small)) TextWrapped(new Vector2(c.X + 22 * S, c.Y + 62 * S), pick.Says, White, d.X - 22 * S);
        if (Options.Plate("Add this step", new Vector2(c.X + 22 * S, d.Y - 52 * S), d.X - c.X - 44 * S))
        {
            var s = new QuestStep { Goal = addPick switch { "" => null, "boss" => new StepGoal { Kind = "battle" }, _ => new StepGoal { Kind = addPick } } };
            if (s.Goal?.Kind == "battle") { s.Fight = new QuestFight(); s.Goal.Radius = 8; }
            if (addPick == "talk") s.Goal!.Radius = 6;
            newBoss = addPick == "boss";
            var at = questStep >= 0 ? questStep + 1 : q.Item.Data.Steps.Count;
            ShiftSteps(q.Item.Data, at, 1);
            q.Item.Data.Steps.Insert(at, s);
            (questStep, questAdd, questPane) = (at, false, s.Fight != null ? 1 : 0);
            foeSel = 0;
            questSlide = Math.Max(questSlide, at - 3);
            view.Forget();
        }
    }

    private bool newBoss;                        // the next enemy picked is the one they came for

    // ---------- the story ----------

    private void StoryPane(QuestDraft q, float x0, float x1, float y, float bottom)
    {
        var mid = x0 + (x1 - x0) * 0.48f;
        var (a, b) = (new Vector2(x0, y), new Vector2(mid - 12 * S, bottom));
        Panel(a, b);
        var it = q.Item;
        var d = it.Data;
        var t = Seg("spane", ["Story", "Rewards and what happens"], Math.Min(questPane, 1), new Vector2(a.X + 20 * S, a.Y + 12 * S), b.X - a.X - 40 * S, 30 * S);
        questPane = t;
        if (t == 1)
            Scroll("##qrew", new Vector2(a.X + 12 * S, a.Y + 52 * S), b - new Vector2(8 * S), (x, yy, r) =>
            {
                var o = new Options(x + 150 * S, r - x - 200 * S, yy, x) { Right = r };
                var rw = d.Reward; o.TextField("In words", ref rw, 200, "Anything that isn't an item: a favour owed, a bag of gil.", ""); d.Reward = rw;
                RewardFields(o, it);
                var camp = d.Campaign; o.TextField("Campaign", ref camp, 60, "The bigger story this is part of."); d.Campaign = camp;
                if (camp.Trim() != "") { var n = d.Chapter; o.Int("Chapter", ref n, 0, 99, ""); d.Chapter = n; }
                RuleFields(o, it);
                return o.Y;
            });
        else
            Scroll("##qstory", new Vector2(a.X + 20 * S, a.Y + 54 * S), b - new Vector2(10 * S, 8 * S), (x, yy, r) =>
            {
                Label(new Vector2(x, yy), "Title"); yy += 20 * S;
                it.Name = Field("qname", it.Name, 60, new Vector2(x, yy), r - x - 44 * S);
                ImGui.SetCursorScreenPos(new Vector2(r - 36 * S, yy - 2 * S));
                var ic = it.Icon; if (IconPicker.Button("qicon", ref ic, 32 * S, "Icon")) it.Icon = ic;
                yy += 40 * S;
                Label(new Vector2(x, yy), "What it's about"); yy += 20 * S;
                d.Summary = Words("qabout", d.Summary, 600, x, ref yy, r, 4);
                Label(new Vector2(x, yy), "Kind of quest, up to three"); yy += 22 * S;
                var k = Pills("qk", QuestKinds, i => q.Set.Kinds.Contains(QuestKinds[i]), x, ref yy, r);
                if (k >= 0 && !q.Set.Kinds.Remove(QuestKinds[k]) && q.Set.Kinds.Count < 3) q.Set.Kinds.Add(QuestKinds[k]);
                yy += 10 * S;
                if (d.Steps.Count == 0)
                {
                    var (na, nb) = (new Vector2(x, yy), new Vector2(r, yy + 92 * S));
                    DL.AddRectFilled(na, nb, U(0.12f, 0.10f, 0.02f, 0.55f));
                    DL.AddRect(na, nb, U(Gold with { W = Pulse }), 0, ImDrawFlags.None, 1.6f * S);
                    using (Use(Menu)) Text(na + new Vector2(16, 12) * S, "It needs steps", Gold);
                    using (Use(Small)) Text(na + new Vector2(16, 40) * S, Fit("They're what people do: go somewhere, find someone, fight.", r - x - 32 * S), White);
                    if (Pill("firststep", "Add the first step", na + new Vector2(16 * S, 60 * S), out _)) questAdd = true;
                    return yy + 100 * S;
                }
                var fights = d.Steps.Count(s => s.Goal?.Kind == "battle");
                var bosses = d.Steps.Count(IsBoss);
                Marks.Draw(Marks.Mark.Map, new Vector2(x + 12 * S, yy + 10 * S), 11 * S, corner: false);
                using (Use(Small))
                    Text(new Vector2(x + 32 * S, yy + 2 * S), string.Join(", ", new[] { Many(d.Steps.Count, "step"), fights - bosses > 0 ? Many(fights - bosses, "battle") : "", bosses > 0 ? Many(bosses, "boss", "bosses") : "" }.Where(s => s != "")), White);
                return yy + 30 * S;
            });

        var (c, e) = (new Vector2(mid + 12 * S, y), new Vector2(x1, bottom));
        Panel(c, e);
        Heading(c, e, "Who can play it");
        Scroll("##qwho", new Vector2(c.X + 20 * S, c.Y + 54 * S), e - new Vector2(10 * S, 8 * S), (x, yy, r) => WhoCan(q, x, yy, r));
    }

    private static string Many(int n, string one, string? more = null) => $"{n} {(n == 1 ? one : more ?? one + "s")}";

    private static readonly (string Key, string Name, string Says, Marks.Mark Mark)[] Whos =
    [
        ("me", "Only me", "Nobody else can open it", Marks.Mark.Key), ("party", "My party", "Whoever's in it at the time", Marks.Mark.Sword), ("people", "People I pick", "Friends or a whole team", Marks.Mark.Helm),
        ("bonds", "My bonds", "Everyone this character has a bond with", Marks.Mark.Mask), ("fc", "My Free Company", "Whoever's in it at the time", Marks.Mark.Blitzball),
        ("code", "Anyone with the code", "Not listed anywhere", Marks.Mark.Scroll), ("all", "Everyone", "Listed in Play quests", Marks.Mark.Usable),
    ];

    private string personName = "";

    private float WhoCan(QuestDraft q, float x, float y, float r)
    {
        var s = q.Set;
        foreach (var (key, name, says, mark) in Whos)
        {
            var (a, b) = (new Vector2(x, y), new Vector2(r, y + 42 * S));
            var (clicked, hov) = Hit($"##who{key}", a, b - a);
            if (s.Who == key) PickedRow(a, b); else if (hov) GlowBar(a, b); else RowLine(a.X, b.X, b.Y);
            Marks.Draw(mark, new Vector2(a.X + 22 * S, a.Y + 21 * S), 13 * S, corner: false);
            using (Use(Small)) { Blitz.TextScale(Blitz.Fs); Text(new Vector2(a.X + 46 * S, a.Y + 11 * S), name, s.Who == key ? White : LightAqua); Blitz.TextScale(Blitz.Fs); }
            using (Use(Small)) Text(new Vector2(a.X + 250 * S, a.Y + 13 * S), Fit(says, r - a.X - 254 * S), Soft);
            if (clicked) s.Who = key;
            y += 45 * S;
        }
        y += 8 * S;
        if (s.Who == "party")
        {
            var with = Crew.PartyNow();
            var on = with.Where(p => Plugin.Cache.GetGentle(p.Name, p.World) is { Found: true }).ToList();
            var says = with.Count == 0 ? "You're not in a party. They're added by themselves when you are." : on.Count == 0 ? "Nobody in your party's on Commsphere yet." : Disguise.Of($"In it now: {string.Join(", ", on.Select(p => p.Name))}.");
            using (Use(Small)) y = TextWrapped(new Vector2(x + 4 * S, y), says, on.Count == 0 ? Soft : White, r) + 12 * S;
        }
        if (s.Who == "people")
        {
            var at = x;
            foreach (var p in s.People.ToList())
            {
                float w;
                using (Use(Small)) w = Measure(p.Name).X + 58 * S;
                if (at > x && at + w > r) { at = x; y += 36 * S; }
                var (a, b) = (new Vector2(at, y), new Vector2(at + w, y + 30 * S));
                var (off, hov) = Hit($"##pp{p.Kind}{p.Name}{p.World}", a, b - a);
                DL.AddRectFilledMultiColor(a, b, U(0.09f, 0.25f, 0.5f, 1), U(0.09f, 0.25f, 0.5f, 1), U(0.05f, 0.15f, 0.33f, 1), U(0.05f, 0.15f, 0.33f, 1));
                DL.AddRect(a, b, U(hov ? Red : new Vector4(0.45f, 0.75f, 0.95f, 0.6f)), 0, ImDrawFlags.None, 1.2f * S);
                Marks.Draw(p.Kind == "team" ? Marks.Mark.Blitzball : Marks.Mark.Helm, new Vector2(a.X + 16 * S, a.Y + 15 * S), 9 * S, corner: false);
                using (Use(Small)) { Text(new Vector2(a.X + 30 * S, a.Y + 6 * S), p.Name, White); Text(new Vector2(b.X - 18 * S, a.Y + 6 * S), "x", hov ? Red : Soft); }
                if (off) s.People.Remove(p);
                at += w + 8 * S;
            }
            if (s.People.Count > 0) y += 38 * S;
            personName = Field("person", personName, 60, new Vector2(x, y), 230 * S, "Name@World");
            if (Pill("addp", "+ Add", new Vector2(x + 238 * S, y), out var e1))
            {
                var bits = personName.Split('@', StringSplitOptions.TrimEntries);
                var world = bits.Length > 1 ? bits[1] : Ses.Current!.World;
                if (bits[0].Split(' ').Length == 2) { AddPerson(s, bits[0], world); personName = ""; } else Ses.Note("Type a first and last name.", true);
            }
            if (Pill("addf", "+ Bond", new Vector2(e1 + 8 * S, y), out var e2)) ImGui.OpenPopup("qbond");
            if (Pill("addt", "+ Team", new Vector2(e2 + 8 * S, y), out _)) ImGui.OpenPopup("qteam");
            if (ImGui.BeginPopup("qbond"))
            {
                var bonds = (Story.Bonds ?? []).Where(k => k.Status == "accepted").ToList();
                if (bonds.Count == 0) UText(Soft, "No bonds yet.");
                foreach (var k in bonds) if (ImGui.Selectable($"{Disguise.Of(k.Name)}##{k.Id}")) AddPerson(s, k.Name, k.World);
                ImGui.EndPopup();
            }
            if (ImGui.BeginPopup("qteam"))
            {
                if (joinedTeams.Count == 0) UText(Soft, "You aren't in a team or Free Company here.");
                foreach (var t in joinedTeams) if (ImGui.Selectable($"{t.Name}##{t.Id}") && s.People.All(p => p.Ref != t.Id)) s.People.Add(new QuestPerson { Kind = "team", Ref = t.Id, Name = t.Name });
                ImGui.EndPopup();
            }
            y += 42 * S;
        }
        if (s.Who == "code")
        {
            using (Use(Menu)) Text(new Vector2(x + 4 * S, y), s.Code == "" ? "You get a code when you publish it." : s.Code, s.Code == "" ? Soft : Gold);
            if (s.Code != "")
            {
                if (Pill("cc", "Copy", new Vector2(x + 190 * S, y - 2 * S), out var e1)) { ImGui.SetClipboardText(s.Code); Ses.Note("Code copied."); }
                if (Pill("cn", "New code", new Vector2(e1 + 8 * S, y - 2 * S), out _)) Confirm.Ask("Change the code?", "The one you've given out stops working.", "Change it", () => Ses.Act(api => api.NewQuestCode(q.Item.Id), n => { s.Code = n.Code; q.Was = q.Text(); q.Write(); }, "Here's the new code."));
            }
            y += 38 * S;
        }
        bool Row(string id, string name, bool on)
        {
            using (Use(Small)) Text(new Vector2(x + 4 * S, y + 7 * S), name, White);
            var v = Seg(id, ["On", "Off"], on ? 0 : 1, new Vector2(r - 116 * S, y + 2 * S), 116 * S, 27 * S) == 0;
            RowLine(x, r, y + 34 * S);
            y += 38 * S;
            return v;
        }
        s.Named = Row("named", "Show my name as the maker", s.Named);
        s.Adult = Row("adult", "18+", s.Adult);
        s.Notes = Row("notes", "Let people leave me comments", s.Notes);
        s.Copies = Row("copies", "Let people copy it", s.Copies);
        using (Use(Small)) Text(new Vector2(x + 4 * S, y + 8 * S), "It is", White);
        s.Finished = Seg("fin", ["Still testing", "Finished"], s.Finished ? 1 : 0, new Vector2(r - 260 * S, y + 2 * S), 260 * S, 29 * S) == 1;
        return y + 40 * S;
    }

    private static void AddPerson(QuestSettings s, string name, string world)
    {
        if (s.People.Any(p => p.Kind == "char" && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && p.World.Equals(world, StringComparison.OrdinalIgnoreCase))) return;
        s.People.Add(new QuestPerson { Name = name, World = world });
    }

    // ---------- a step ----------

    private void StepPane(QuestDraft q, QuestStep s, float x0, float x1, float y, float bottom)
    {
        var battle = s.Goal?.Kind == "battle";
        if (questPane == 1 && !battle) questPane = 0;
        string[] names = battle ? ["Step", "Fight", "Characters", "Objects", "Saves", "Battles", "Narration"] : ["Step", "Characters", "Objects", "Saves", "Battles", "Narration"];
        int[] panes = battle ? [0, 1, 4, 5, 6, 2, 3] : [0, 4, 5, 6, 2, 3];
        var talk = questPane == 3;
        var split = talk ? x1 : x0 + (x1 - x0) * (questPane == 1 ? 0.34f : 0.44f);
        var (a, b) = (new Vector2(x0, y), new Vector2(talk ? x1 : split - 11 * S, bottom));
        Panel(a, b);
        questPane = panes[Seg("pane", names, Array.IndexOf(panes, questPane), a + new Vector2(20 * S, 12 * S), Math.Min(b.X - a.X - 40 * S, 640 * S), 30 * S)];
        var (ia, ib) = (new Vector2(a.X + 20 * S, a.Y + 54 * S), b - new Vector2(10 * S, 8 * S));
        if (talk)
        {
            Scroll("##qtalk", ia, ib, (x, yy, r) =>
            {
                var o = new Options(x + 110 * S, Math.Min(620 * S, r - x - 300 * S), yy, x) { Right = r };
                o.Note("Said over the scene when this step starts. What a character says is with them, in Characters or Fight.");
                // lines from before characters had their own
                if (s.Dialogue.Count > 0 && s.Goal is { Kind: "talk", Territory: > 0 } g && s.People.FirstOrDefault(f => f.Base == g.Npc) is { Talk.Count: 0 } host)
                {
                    if (Pill("tohost", $"These are {host.Name}'s lines", new Vector2(o.ValueX, o.Y), out _)) { host.Talk = s.Dialogue; s.Dialogue = []; (questPane, personSel, talkOf) = (4, host, host); return o.Y; }
                    o.Y += 40 * S;
                }
                TalkFields(o, q.Item, s.Dialogue, "");
                return o.Y;
            });
            return;
        }
        var (c, e) = (new Vector2(split + 11 * S, y), new Vector2(x1, bottom));
        if (questPane == 1)
        {
            s.Fight ??= new QuestFight();
            WhoTheyFight(s, ia, ib);
            if (view.Hand != null) view.Draw(q, questStep, c, e); else FoePanel(s, c, e);
            return;
        }
        if (questPane == 4) Scroll("##qpeople", ia, ib, (x, yy, r) => Characters(s, x, yy, r));
        else if (questPane == 5) Scroll("##qthings", ia, ib, (x, yy, r) => Objects(s, x, yy, r));
        else if (questPane == 6) Scroll("##qsaves", ia, ib, (x, yy, r) => SavePoints(s, x, yy, r));
        else if (questPane == 2) Scroll("##qway", ia, ib, (x, yy, r) => OnTheWay(s, x, yy, r));
        else Scroll("##qstep", ia, ib, (x, yy, r) => TheStep(q, s, x, yy, r));
        if (questPane == 4 && talkOf is { } who && s.People.Contains(who))
        {
            Panel(c, e);
            Heading(c, e, $"What {who.Name} says");
            float pw; using (Use(Small)) pw = Measure("Back to the map").X + 22 * S;
            if (Pill("talkback", "Back to the map", new Vector2(e.X - 18 * S - pw, c.Y + 9 * S), out _)) talkOf = null;
            Scroll("##ptalk", c + new Vector2(20, 54) * S, e - new Vector2(10, 8) * S, (x, yy, r) =>
            {
                var o = new Options(x + 64 * S, Math.Max(160 * S, Math.Min(620 * S, r - x - 238 * S)), yy, x) { Right = r };
                TalkFields(o, q.Item, who.Talk, who.Name);
                return o.Y;
            });
            return;
        }
        view.Draw(q, questStep, c, e);
    }

    private QuestFoe? personSel, talkOf;          // the character that's open, and the one whose lines are being written

    private static readonly string[] FailNames = ["Try again", "Step back", "Goes on"];
    private static readonly string[] FailKeys = ["", "back", "on"];

    private float TheStep(QuestDraft q, QuestStep s, float x, float y, float r)
    {
        Label(new Vector2(x, y), "Title"); y += 20 * S;
        s.Title = Field("stitle", s.Title, 80, new Vector2(x, y), r - x, "Follow the wagon tracks"); y += 38 * S;
        var kinds = StepKinds.SelectMany(g => g.Of).Where(k => k.Kind != "boss").ToArray();
        Label(new Vector2(x, y), "They finish it when they"); y += 20 * S;
        var k = Array.FindIndex(kinds, g => g.Kind == (s.Goal?.Kind ?? ""));
        ImGui.SetCursorScreenPos(new Vector2(x, y));
        string[] ends = kinds.Select(g => g.Kind switch { "place" => "reach a place", "talk" => "go up to someone", "" => "say it's done", "search" => "search a spot", "item" => "have an item", "battle" => "win a battle", "emote" => "use an emote", "say" => "say something", "time" => "wait for a time", _ => "wait for the weather" }).ToArray();
        if (Options.Dropdown("##sgoal", "They finish it when they", ref k, ends, (r - x) * 0.55f)) { var to = kinds[k].Kind; if (to == "") s.Goal = null; else { s.Goal ??= new StepGoal(); s.Goal.Kind = to; } if (to == "battle") s.Fight ??= new QuestFight(); }
        var g = s.Goal;
        if (g?.Kind is "place" or "search" or "battle")
        {
            using (Use(Small)) Text(new Vector2(x + (r - x) * 0.55f + 12 * S, y + 6 * S), Fit(g.Territory == 0 ? g.Kind == "battle" ? "wherever they are" : "Pick it on the map" : g.Zone, (r - x) * 0.45f - 12 * S), g.Territory == 0 && g.Kind != "battle" ? Orange : White);
            y += 36 * S;
            using (Use(Small)) Text(new Vector2(x, y + 6 * S), g.Kind == "battle" ? "Starts within" : "Within", Soft);
            g.Radius = Number("srad", g.Radius, 3, 100, new Vector2(x + 110 * S, y));
            using (Use(Small)) Text(new Vector2(x + 228 * S, y + 6 * S), "yalms", Soft);
            if (g.Kind == "search" && s.Things.All(t => t.Extra)) { using (Use(Small)) Text(new Vector2(x + 290 * S, y + 6 * S), "for", Soft); g.Seconds = Number("ssec", g.Seconds, 0, 60, new Vector2(x + 320 * S, y)); using (Use(Small)) Text(new Vector2(x + 438 * S, y + 6 * S), "seconds", Soft); }
            y += 38 * S;
        }
        else if (g != null)
        {
            y += 36 * S;
            var o = new Options(x + 100 * S, r - x - 150 * S, y, x) { Right = r };
            if (g.Kind == "item")
            {
                var all = Workshop.Mine.Where(m => !m.IsQuest).ToList();
                if (all.Count == 0) o.Note("Make the item in the Workshop first.");
                else
                {
                    var gi = all.FindIndex(m => m.Id == g.Item);
                    o.Begin("Having", ""); if (Options.Dropdown("##gi", "Item", ref gi, gi < 0 ? ["Pick one", .. all.Select(m => m.Name)] : all.Select(m => m.Name).ToArray(), o.ValueW)) { var m = all[Math.Max(0, g.Item == "" ? gi - 1 : gi)]; (g.Item, g.ItemName) = (m.Id, m.Name); } o.Finish();
                    var n = g.Count; o.Int("How many", ref n, 1, 99, ""); g.Count = n;
                }
            }
            else
            {
                if (g.Kind is "talk" or "emote" or "say")
                {
                    using (Use(Small)) Text(new Vector2(x, y + 6 * S), g.Kind == "talk" ? "Who" : "To", Soft);
                    var (got, end) = PickButton("goalwho", g.Npc == 0 ? g.Kind == "talk" ? "Pick someone" : "Anyone" : g.NpcName, new Vector2(x + 50 * S, y));
                    if (got != null) { s.People.RemoveAll(p => p.Base == g.Npc && p.Person == got.Person && g.Territory > 0); s.People.Add(got); (g.Npc, g.NpcName, g.Territory) = (got.Base, got.Name, 0); view.Hold(got); }
                    if (g.Npc != 0)
                    {
                        var who = s.People.FirstOrDefault(p => p.Base == g.Npc);
                        if (who != null) { if (Pill("goalmap", who.T > 0 ? "Move" : "Put on the map", new Vector2(end + 8 * S, y), out end, view.Hand == who)) view.Hold(who); if (Pill("goalworld", "In the world", new Vector2(end + 8 * S, y), out end)) Stand.PutDown(who, () => PutOn(who)); }
                        else if (Pill("goaladd", "They're already there", new Vector2(end + 8 * S, y), out end, true)) { }
                        if (Pill("goalx", "x", new Vector2(end + 8 * S, y), out _)) { if (who != null) s.People.Remove(who); (g.Npc, g.NpcName, g.Territory) = (0, "", 0); }
                    }
                    y += 36 * S;
                    if (g.Kind == "talk") using (Use(Small)) { Text(new Vector2(x, y), g.Territory > 0 ? "They walk up, hear the talk, and it's done." : "Done when they target them from close by.", Soft); y += 24 * S; }
                    o.Y = y;
                }
                if (g.Kind is not "talk") GoalFields(o, g, false);
            }
            y = o.Y + 4 * S;
        }
        else y += 38 * S;

        Label(new Vector2(x, y), "They read"); y += 20 * S;
        s.Text = Words("stext", s.Text, 1500, x, ref y, r, 3);
        var half = (r - x - 12 * S) / 2;
        Label(new Vector2(x, y), "A hint, if they're stuck"); y += 20 * S;
        s.Hint = Words("shint", s.Hint, 200, x, ref y, r);
        Label(new Vector2(x, y), "On the screen when it's done"); y += 20 * S;
        s.After = Words("safter", s.After, 300, x, ref y, r);

        Label(new Vector2(x, y), "This step is"); Label(new Vector2(x + half + 12 * S, y), "Title on the screen"); y += 20 * S;
        s.Optional = Seg("sopt", ["Must do", "Optional"], s.Optional ? 1 : 0, new Vector2(x, y), half) == 1;
        s.Card = Seg("scard", ["Show it", "No"], s.Card ? 0 : 1, new Vector2(x + half + 12 * S, y), half) == 0; y += 42 * S;
        Label(new Vector2(x, y), "Time limit"); Label(new Vector2(x + half + 12 * S, y), "If they fail"); y += 20 * S;
        var timed = Seg("stime", ["None", "Timed"], s.Minutes > 0 ? 1 : 0, new Vector2(x, y), s.Minutes > 0 ? half * 0.52f : half) == 1;
        s.Minutes = timed ? Math.Max(1, s.Minutes == 0 ? 10 : s.Minutes) : 0;
        if (timed) { s.Minutes = Number("smin", s.Minutes, 1, 1440, new Vector2(x + half * 0.52f + 8 * S, y), 90); using (Use(Small)) Text(new Vector2(x + half * 0.52f + 104 * S, y + 7 * S), "min", Soft); }
        s.OnFail = FailKeys[Seg("sfail", FailNames, Math.Max(0, Array.IndexOf(FailKeys, s.OnFail)), new Vector2(x + half + 12 * S, y), half)]; y += 42 * S;
        if (timed || g?.Kind == "battle") { Label(new Vector2(x, y), "What they see if they fail"); y += 20 * S; s.FailText = Words("sft", s.FailText, 300, x, ref y, r); }
        return y;
    }

    // ---------- on the way ----------

    private int spotSel = -1;

    private float OnTheWay(QuestStep s, float x, float y, float r)
    {
        Label(new Vector2(x, y), "Random battles on the way"); y += 20 * S;
        string[] keys = ["none", "", "mine"];
        s.Walk = keys[Seg("walk", ["None", "Their own setting", "My enemies"], Array.IndexOf(keys, s.Walk), new Vector2(x, y), r - x)]; y += 42 * S;
        if (s.Walk == "mine")
        {
            y = Groups(s, x, y, r);
            if (s.Groups.Any(g => g.Again)) {
            using (Use(Small)) Text(new Vector2(x, y + 7 * S), "How often", Soft);
            s.WalkOften = Seg("often", ["Rarely", "Normal", "Often"], s.WalkOften, new Vector2(x + 100 * S, y), r - x - 100 * S); y += 38 * S; }
            using (Use(Small)) Text(new Vector2(x, y + 7 * S), "If riding", Soft);
            s.OnFoot = Seg("ride", ["Stopped anyway", "Left alone"], s.OnFoot ? 1 : 0, new Vector2(x + 100 * S, y), r - x - 100 * S) == 1; y += 38 * S;
            using (Use(Small)) Text(new Vector2(x, y + 7 * S), "They get", Soft);
            s.Pace = Seg("pace", ["No harder", "Harder", "Waves", "Hard finish"], s.Pace, new Vector2(x + 100 * S, y), r - x - 100 * S); y += 46 * S;
        }
        Label(new Vector2(x, y), "At exact spots"); y += 22 * S;
        if (s.Spots.Count == 0) using (Use(Small)) { Text(new Vector2(x, y), "Put them down with + Ambush or + Message on the map.", Soft); y += 28 * S; }
        for (var i = 0; i < s.Spots.Count; i++)
        {
            var o = s.Spots[i];
            var ambush = o.Kind == "ambush";
            var col = ambush ? new Vector4(1f, 0.6f, 0.54f, 1) : Gold;
            var (a, b) = (new Vector2(x, y), new Vector2(r, y + 32 * S));
            var (clicked, hov) = Hit($"##spot{i}", a, new Vector2(b.X - a.X - 34 * S, 32 * S));
            if (spotSel == i) PickedRow(a, b); else if (hov) GlowBar(a, b); else RowLine(a.X, b.X, b.Y);
            using (Use(Menu)) Text(new Vector2(x + 8 * S, y + 4 * S), ((char)('A' + i)).ToString(), col);
            using (Use(Small)) Text(new Vector2(x + 36 * S, y + 8 * S), Fit(ambush ? "Ambush: " + (o.Foes.Count == 0 ? "nobody yet" : string.Join(", ", o.Foes.GroupBy(f => f.Name).Select(g => g.Count() > 1 ? $"{g.Count()} {g.Key}" : g.Key))) : o.Text == "" ? "A message" : $"\"{o.Text}\"", r - x - 80 * S), White);
            if (Pill($"spx{i}", "x", new Vector2(r - 28 * S, y + 2 * S), out _, h: 26 * S)) { s.Spots.RemoveAt(i); spotSel = -1; break; }
            if (clicked) spotSel = spotSel == i ? -1 : i;
            y += 36 * S;
            if (spotSel != i) continue;
            y += 4 * S;
            if (ambush) FoeChips($"sf{i}", o.Foes, 4, x + 16 * S, ref y, r);
            o.Speaker = Field($"sps{i}", o.Speaker, 40, new Vector2(x + 16 * S, y), 150 * S, "Who says it");
            o.Text = Field($"spt{i}", o.Text, 300, new Vector2(x + 174 * S, y), r - x - 174 * S, ambush ? "As they jump out, if anything" : "What they see"); y += 36 * S;
            using (Use(Small)) Text(new Vector2(x + 16 * S, y + 6 * S), "Within", Soft);
            o.Radius = Number($"spr{i}", o.Radius, 3, 40, new Vector2(x + 76 * S, y));
            using (Use(Small)) Text(new Vector2(x + 194 * S, y + 6 * S), "yalms", Soft); y += 40 * S;
            if (ambush) DropFields($"sd{i}", o.Drops, x + 16 * S, ref y, r);
        }
        return y;
    }

    /// <summary>Some enemies, each with how tough it is, and a way to add more.</summary>
    private void FoeChips(string id, List<QuestFoe> foes, int most, float x, ref float y, float r)
    {
        for (var i = 0; i < foes.Count; i++)
        {
            var f = foes[i];
            using (Use(Small)) Text(new Vector2(x + 4 * S, y + 6 * S), Fit(f.Name, r - x - 270 * S), White);
            f.Level = Seg($"{id}l{i}", ["Easy", "Fair", "Hard"], Math.Min(2, f.Level), new Vector2(r - 252 * S, y), 212 * S, 28 * S);
            if (Pill($"{id}x{i}", "x", new Vector2(r - 28 * S, y), out _, h: 28 * S)) { foes.RemoveAt(i); break; }
            y += 34 * S;
        }
        if (foes.Count < most && Pill($"{id}add", "+ Enemy", new Vector2(x, y), out _)) { foeFind = ""; ImGui.OpenPopup($"{id}pick"); }
        if (ImGui.BeginPopup($"{id}pick"))
        {
            if (FoeList($"{id}list", new Vector2(380 * S, 440 * S)) is { } f) { foes.Add(f); ImGui.CloseCurrentPopup(); }
            ImGui.EndPopup();
        }
        y += foes.Count < most ? 38 * S : 6 * S;
    }

    // ---------- picking enemies ----------

    private string foeFind = "";
    private int foeFrom;                         // 0 enemies, 1 people, 2 around me, 3 mine
    private int foeSel;
    private int foeBy;                           // enemies by zone, by duty or by kind
    private string foeOpen = "";                 // the group that's open
    private (string Key, List<(string Head, int Count, Bestiary.Entry? One, QuestFoe? Mine)> Rows, DateTime At) foeRows = ("\0", [], default);

    private static QuestFoe Foe(Bestiary.Entry e) => new() { Name = e.Name, Base = e.Base, NameId = e.NameId, Person = e.Person };

    /// <summary>What to show: groups to open while nothing's typed, and everything that matches as soon as something is.</summary>
    internal static List<(string Head, int Count, Bestiary.Entry? One, QuestFoe? Mine)> Rows(List<Bestiary.Entry> all, string find, string open, int by = 2)
    {
        var rows = new List<(string, int, Bestiary.Entry?, QuestFoe?)>();
        find = find.Trim();
        bool Has(string s) => s.Contains(find, StringComparison.CurrentCultureIgnoreCase);
        if (find != "")
        {
            // names that start with it come before names that only have it somewhere, and a zone, duty or family finds everyone in it
            int Rank(string n) => n.Equals(find, StringComparison.CurrentCultureIgnoreCase) ? 0 : n.StartsWith(find, StringComparison.CurrentCultureIgnoreCase) || Has2(n) ? 1 : 2;
            bool Has2(string n) => n.Contains(" " + find, StringComparison.CurrentCultureIgnoreCase);
            foreach (var e in all.Where(e => Has(e.Name)).OrderBy(e => Rank(e.Name)).ThenBy(e => e.Boss ? 0 : 1)
                .Concat(all.Where(e => !Has(e.Name) && (e.Group.StartsWith(find, StringComparison.CurrentCultureIgnoreCase) || e.Places.Any(p => Has(p.Name)))).OrderBy(e => e.Boss ? 0 : 1)).Take(400)) rows.Add(("", 0, e, null));
            return rows;
        }
        static string Plain(string s) => s.StartsWith("The ") ? s[4..] : s;
        // zones and families are one level, duties sit under their kind, and anything that runs into hundreds goes by letter
        var groups = by switch
        {
            0 => all.SelectMany(e => e.Places.Length == 0 ? [("Elsewhere", e)] : e.Places.Where(p => p.Duty == "").Select(p => (p.Name, e))),
            1 => all.SelectMany(e => e.Places.Where(p => p.Duty != "").Select(p => (p.Duty, e)).Distinct()),
            _ => all.Select(e => (e.Group, e)),
        };
        foreach (var g in groups.GroupBy(x => x.Item1, x => x.Item2).OrderBy(g => g.Key is "Elsewhere" or "Other fiends" or "Beastfolk and others" or "Other duties" ? 1 : 0).ThenBy(g => Plain(g.Key), StringComparer.CurrentCultureIgnoreCase))
        {
            rows.Add((g.Key, g.Count(), null, null));
            if (open != g.Key && !open.StartsWith(g.Key + "/")) continue;
            if (by != 1 && g.Count() <= 400) { foreach (var e in g.OrderBy(e => e.Boss ? 0 : 1)) rows.Add(("", 0, e, null)); continue; }
            var under = by == 1 ? g.SelectMany(e => e.Places.Where(p => p.Duty == g.Key).Select(p => (p.Name, e))) : g.Select(e => (char.ToUpperInvariant(e.Name[0]).ToString(), e));
            foreach (var l in under.GroupBy(x => x.Item1, x => x.Item2).OrderBy(l => Plain(l.Key), StringComparer.CurrentCultureIgnoreCase))
            {
                rows.Add(($"{g.Key}/{l.Key}", l.Count(), null, null));
                if (open == $"{g.Key}/{l.Key}") foreach (var e in l.OrderBy(e => e.Boss ? 0 : 1)) rows.Add(("", 0, e, null));
            }
        }
        return rows;
    }

    /// <summary>The search box and what it finds. Returns the one that's been picked.</summary>
    private QuestFoe? FoeList(string id, Vector2 size)
    {
        QuestFoe? got = null;
        var p = ImGui.GetCursorScreenPos();
        ImGui.SetNextItemWidth(size.X - 112 * S);
        ImGui.InputTextWithHint($"##{id}find", "Type a name or a place", ref foeFind, 40);
        if (Pill(id + "tgt", "My target", new Vector2(p.X + size.X - 104 * S, p.Y), out _)) { if (Bestiary.Of(Plugin.Tm.Target) is { } t) got = Foe(t); else Ses.Note("Target an enemy or one of the game's characters first.", true); }
        var tab = Seg(id + "from", ["Enemies", "People", "Around me", "Mine"], foeFrom, new Vector2(p.X, p.Y + 34 * S), size.X, 27 * S);
        if (tab != foeFrom) (foeFrom, foeOpen) = (tab, "");
        var folk = foeFrom == 1 ? Bestiary.Folk() : foeFrom == 0 ? Bestiary.Foes() : null;
        var key = $"{foeFrom}{foeBy}{foeFind}|{foeOpen}|{folk?.Count}|{(foeFrom == 3 ? Cfg.MyEnemies.Count : 0)}";
        if (foeRows.Key != key || foeFrom == 2 && (DateTime.UtcNow - foeRows.At).TotalSeconds > 2)
            foeRows = (key, foeFrom switch
            {
                3 => Cfg.MyEnemies.Where(f => f.Name.Contains(foeFind.Trim(), StringComparison.CurrentCultureIgnoreCase)).Select(f => ("", 0, (Bestiary.Entry?)null, (QuestFoe?)f)).ToList(),
                2 => Bestiary.Near().Where(e => e.Name.Contains(foeFind.Trim(), StringComparison.CurrentCultureIgnoreCase)).Select(e => ("", 0, (Bestiary.Entry?)e, (QuestFoe?)null)).ToList(),
                1 => Rows(folk ?? [], foeFind, foeOpen),
                _ => Rows(folk ?? [], foeFind, foeOpen, foeBy),
            }, DateTime.UtcNow);
        var top = p.Y + 68 * S;
        if (foeFrom == 0 && foeFind.Trim() == "")
        {
            var by = Seg(id + "by", ["Zones", "Duties", "Kinds"], foeBy, new Vector2(p.X, top), size.X, 25 * S);
            if (by != foeBy) (foeBy, foeOpen) = (by, "");
            top += 31 * S;
        }
        ImGui.SetCursorScreenPos(new Vector2(p.X, top));
        if (Blitz.BeginChild($"##{id}", new Vector2(size.X, p.Y + size.Y - top)))
        {
            Blitz.TextScale(Blitz.Fs);
            var y = ImGui.GetCursorScreenPos().Y;
            var r = p.X + size.X - 14 * S;
            var rows = foeRows.Rows;
            if (rows.Count == 0) using (Use(Small)) Text(new Vector2(p.X + 6 * S, y + 6 * S), foeFrom < 2 && folk == null ? "Reading the names" : foeFrom == 3 ? "None saved yet." : foeFrom == 2 ? "Nobody around you." : "Nobody by that name, or there.", Soft);
            for (var i = 0; i < rows.Count; i++)
            {
                var (head, count, one, mine) = rows[i];
                var (a, b) = (new Vector2(p.X, y), new Vector2(r, y + 32 * S));
                y += 33 * S;
                if (b.Y < top - 40 * S || a.Y > top + size.Y) continue;
                var (clicked, hov) = Hit($"##f{i}", a, b - a);
                if (head != "")
                {
                    var letter = head.Contains('/');
                    var on = foeOpen == head || foeOpen.StartsWith(head + "/");
                    DL.AddRectFilled(a, b, U(0.07f, 0.20f, 0.45f, hov ? 0.95f : letter ? 0.45f : 0.75f));
                    var c = new Vector2(a.X + (letter ? 32 : 16) * S, a.Y + 16 * S);
                    if (on) DL.AddTriangleFilled(c + new Vector2(-5, -3) * S, c + new Vector2(5, -3) * S, c + new Vector2(0, 4) * S, U(Gold)); else DL.AddTriangleFilled(c + new Vector2(-3, -5) * S, c + new Vector2(4, 0) * S, c + new Vector2(-3, 5) * S, U(Gold));
                    using (Use(Small)) { Text(new Vector2(c.X + 14 * S, a.Y + 8 * S), Fit(letter ? head[(head.IndexOf('/') + 1)..] : head, r - c.X - 74 * S), on ? Gold : White); TextRight(new Vector2(r - 8 * S, a.Y + 8 * S), count.ToString("N0"), Soft); }
                    if (clicked) foeOpen = on ? letter ? head[..head.IndexOf('/')] : "" : head;
                    continue;
                }
                var person = one?.Person ?? mine!.Person;
                var name = one != null ? one.Look > 1 ? $"{one.Name} ({one.Look})" : one.Name : mine!.Name;
                var side = one != null && (foeFind.Trim() != "" || foeFrom == 2) ? one.Places.Length == 0 ? one.Group : (foeFind.Trim() is { Length: > 0 } f && one.Places.FirstOrDefault(p => p.Name.Contains(f, StringComparison.CurrentCultureIgnoreCase)) is { Name: not null } hit ? hit : one.Places[0]).Name : "";
                if (side != "") using (Use(Small)) side = Fit(side, (r - a.X) * 0.5f);
                if (hov) GlowBar(a, b); else RowLine(a.X, b.X, b.Y);
                Marks.Draw(person ? Marks.Mark.Mask : Marks.Mark.Claw, new Vector2(a.X + 18 * S, a.Y + 16 * S), 10 * S, corner: false);
                using (Use(Small))
                {
                    var sw = side == "" ? 0 : Measure(side).X + 16 * S;
                    Text(new Vector2(a.X + 38 * S, a.Y + 8 * S), Fit(name, r - a.X - 44 * S - sw), one?.Boss == true ? Gold : White);
                    if (side != "") TextRight(new Vector2(r - 8 * S, a.Y + 8 * S), side, Soft);
                }
                if (clicked) got = one != null ? Foe(one) : mine!.Clone();
            }
            ImGui.SetCursorScreenPos(new Vector2(p.X, y));
            ImGui.Dummy(new Vector2(1, 1));
        }
        Blitz.EndChild();
        return got;
    }

    /// <summary>A button that opens the lists. Returns whoever's picked, and where the button ends.</summary>
    private (QuestFoe? Got, float Right) PickButton(string id, string label, Vector2 p)
    {
        if (Pill(id, label, p, out var end)) { foeFind = ""; ImGui.OpenPopup(id + "pop"); }
        QuestFoe? got = null;
        if (ImGui.BeginPopup(id + "pop"))
        {
            got = FoeList(id + "l", new Vector2(380 * S, 440 * S));
            if (got != null) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        return (got, end);
    }

    // ---------- putting them somewhere ----------

    /// <summary>Somebody's been put down: whatever goes by where they are follows.</summary>
    private void PutOn(QuestFoe f)
    {
        view.Hold(null);
        if (quest?.Item.Data.Steps.ElementAtOrDefault(questStep) is not { } s || s.Goal is not { } g) return;
        if (f is QuestThing t)
        {
            // the first thing to find is where the step sends them
            if (g.Kind == "search" && !t.Extra && s.Things.FirstOrDefault(o => !o.Extra) == t) (g.Territory, g.X, g.Y, g.Z, g.Ward, g.Zone) = (f.T, f.X, f.Y, f.Z, RpMap.Where() is { } hw && hw.Territory == f.T ? hw.Ward : 0, RpMap.ZoneName(f.T));
            return;
        }
        var leads = g.Kind == "battle" && s.Fight?.Foes.FirstOrDefault(x => !x.Ally) == f;
        if (!leads && !(g.Kind is "talk" or "emote" or "say" && g.Npc == f.Base && s.People.Contains(f))) return;
        (g.Territory, g.X, g.Y, g.Z, g.Ward, g.Zone) = (f.T, f.X, f.Y, f.Z, RpMap.Where() is { } h && h.Territory == f.T ? h.Ward : 0, RpMap.ZoneName(f.T));
        if (!leads) g.Radius = 4;
    }

    private float Whereabouts(string id, QuestFoe f, float x, float y, float r)
    {
        Label(new Vector2(x, y), f is QuestThing ? "Where it is" : "Where they stand"); y += 20 * S;
        using (Use(Small)) Text(new Vector2(x + 2 * S, y), Fit(f.T == 0 ? "Not put anywhere yet" : RpMap.ZoneName(f.T), r - x), f.T == 0 ? Soft : White); y += 24 * S;
        if (Pill(id + "m", f.T == 0 ? "Put on the map" : "Move", new Vector2(x, y), out var e1, view.Hand == f)) view.Hold(view.Hand == f ? null : f);
        if (Pill(id + "w", "In the world", new Vector2(e1 + 8 * S, y), out e1)) Stand.PutDown(f, () => PutOn(f));
        y += 40 * S;
        if (f.T == 0) return y;
        var half = (r - x - 12 * S) / 2;
        Label(new Vector2(x, y), "Facing"); Label(new Vector2(x + half + 12 * S, y), "Height"); y += 20 * S;
        ImGui.SetCursorScreenPos(new Vector2(x, y));
        ImGui.SetNextItemWidth(half);
        var deg = (int)MathF.Round((f.Yaw * 180 / MathF.PI % 360 + 360) % 360);
        if (ImGui.SliderInt($"##{id}yaw", ref deg, 0, 359, "%d\u00B0")) f.Yaw = MathF.Round(deg * MathF.PI / 180, 3);
        ImGui.SetCursorScreenPos(new Vector2(x + half + 12 * S, y));
        ImGui.SetNextItemWidth(half);
        var lift = f.Lift;
        if (ImGui.DragFloat($"##{id}lift", ref lift, 0.02f, -10, 50, "%+.2f")) f.Lift = MathF.Round(Math.Clamp(lift, -10, 50), 2);
        return y + 40 * S;
    }

    private float Characters(QuestStep s, float x, float y, float r)
    {
        if (s.People.Count == 0) using (Use(Small)) { Text(new Vector2(x, y), "Anyone you want standing about during this step.", Soft); y += 28 * S; }
        for (var i = 0; i < s.People.Count; i++)
        {
            var f = s.People[i];
            f.Talk ??= [];
            if (talkOf != f && f.Talk is [{ Text: "", Choices.Count: 0 }]) f.Talk.Clear();      // opened, and then nothing written
            var was = f.Name;
            var (toggle, gone) = ThingRow($"pn{i}", f, "Name them", f.Person ? Marks.Mark.Mask : Marks.Mark.Claw, personSel == f, x, y, r);
            if (s.Goal is { } g && g.Npc == f.Base && g.NpcName == was) g.NpcName = f.Name;
            if (gone) { if (talkOf == f) talkOf = null; if (view.Hand == f) view.Hold(null); if (s.Goal is { } g2 && g2.Npc == f.Base && g2.Kind is "talk" or "emote" or "say") (s.Goal.Npc, s.Goal.NpcName, s.Goal.Territory) = (0, "", 0); s.People.RemoveAt(i); break; }
            if (toggle) { personSel = personSel == f ? null : f; if (talkOf != personSel) talkOf = null; }
            y += 38 * S;
            if (personSel != f) continue;
            y += 4 * S;
            var l = x + 16 * S;
            y = Whereabouts($"pw{i}", f, l, y, r);
            Label(new Vector2(l, y), "As they come near"); y += 20 * S;
            f.Meet = Words($"pmeet{i}", f.Meet ?? "", 300, l, ref y, r, 2, "Nothing");
            Label(new Vector2(l, y), Following.Host(s) == f || s.Goal is { Kind: "talk", Territory: > 0 } to && to.Npc == f.Base ? "When they walk up and talk" : "When they're talked to"); y += 20 * S;
            foreach (var line in f.Talk.Take(2)) using (Use(Small)) { Text(new Vector2(l + 4 * S, y), Fit($"\u201C{line.Text.Replace('\n', ' ')}\u201D", r - l - 8 * S), White); y += 21 * S; }
            if (f.Talk.Count > 2) using (Use(Small)) { Text(new Vector2(l + 4 * S, y), $"and {f.Talk.Count - 2} more", Soft); y += 21 * S; }
            if (Pill($"ptalk{i}", f.Talk.Count == 0 ? "Write what they say" : "Change what they say", new Vector2(l, y + 2 * S), out _, talkOf == f)) { talkOf = talkOf == f ? null : f; if (talkOf != null) view.Hold(null); if (f.Talk.Count == 0) f.Talk.Add(new DlgLine()); }
            y += 42 * S;
            Label(new Vector2(l, y), "If they're talked to again"); y += 20 * S;
            f.Again = Words($"pagain{i}", f.Again ?? "", 300, l, ref y, r, 2, "The same again");
        }
        if (s.People.Count < 8 && PickButton("addperson", "+ Character", new Vector2(x, y)).Got is { } got) { s.People.Add(got); personSel = got; talkOf = null; view.Hold(got); }
        return y + 40 * S;
    }

    // ---------- the battle ----------

    private void WhoTheyFight(QuestStep s, Vector2 a, Vector2 b)
    {
        var f = s.Fight!;
        var slots = 118 * S;
        Options.PushFieldStyle();
        ImGui.SetCursorScreenPos(a);
        if (FoeList("bf", new Vector2(b.X - a.X - 8 * S, b.Y - a.Y - slots)) is { } got && f.Foes.Count < 5)
        {
            if (newBoss || f.Foes.Count == 0 && s.Title == "") got.Level = newBoss ? 3 : got.Level;
            newBoss = false;
            f.Foes.Add(got);
            foeSel = f.Foes.Count - 1;
            view.Hold(got);
            if (s.Title == "") s.Title = got.Level == 3 ? $"Defeat {got.Name}" : "Win the battle";
        }
        Options.PopFieldStyle();
        var y = b.Y - slots + 8 * S;
        Label(new Vector2(a.X, y), "On the field");
        float pw; using (Use(Small)) pw = Measure("+ A player").X + 24 * S;
        if (f.Foes.Count < 5 && Pill("addplayer", "+ A player", new Vector2(b.X - 8 * S - pw, y - 9 * S), out _)) { (partName, partTitle, partNote) = ("", "", ""); ImGui.OpenPopup("qpart"); }
        AskPlayer(s, f);
        y += 22 * S;
        var w = (b.X - a.X - 8 * S - 16 * S) / 3;
        for (var i = 0; i < 5; i++)
        {
            var (p, q) = (new Vector2(a.X + i % 3 * (w + 8 * S), y + i / 3 * 42 * S), new Vector2(a.X + i % 3 * (w + 8 * S) + w, y + i / 3 * 42 * S + 37 * S));
            var one = f.Foes.ElementAtOrDefault(i);
            var (clicked, hov) = Hit($"##field{i}", p, q - p);
            if (one != null) { var gone = i; RightClickMenu(p, q, one.Name, () => [new("Put on the map", () => { foeSel = gone; view.Hold(one); }), new("Put in the world", () => Stand.PutDown(one, () => PutOn(one))), new("Remove", () => DropFoe(f, gone), Danger: true, Gap: true)]); }
            DL.AddRectFilled(p, q, U(one == null ? new Vector4(0.01f, 0.06f, 0.23f, 0.4f) : one.Ally ? new Vector4(0.05f, 0.3f, 0.3f, 0.9f) : new Vector4(0.07f, 0.2f, 0.43f, 0.95f)));
            DL.AddRect(p, q, U(one != null && i == foeSel ? Gold : new Vector4(0.45f, 0.75f, 0.95f, one == null ? 0.25f : hov ? 0.9f : 0.55f)), 0, ImDrawFlags.None, (one != null && i == foeSel ? 2f : 1f) * S);
            if (one == null) continue;
            Marks.Draw(one.Ally ? Marks.Mark.Shield : one.Level == 3 ? Marks.Mark.Overdrive : one.Person ? Marks.Mark.Mask : Marks.Mark.Claw, new Vector2(p.X + 17 * S, (p.Y + q.Y) / 2), 10 * S, corner: false);
            using (Use(Small)) Text(new Vector2(p.X + 34 * S, p.Y + 10 * S), Fit(one.Name, q.X - p.X - 38 * S), White);
            if (clicked) { foeSel = i; view.Hold(null); }
        }
    }

    private string partName = "", partTitle = "", partNote = "";
    private (string Item, List<QuestRole> L, DateTime Next, bool Busy) parts = ("", [], default, false);

    /// <summary>The players who've been asked to be in this quest, and what they've said.</summary>
    private List<QuestRole> PartsOf(string item)
    {
        if (parts.Item != item) parts = (item, [], default, false);
        if (item != "" && !parts.Busy && DateTime.UtcNow > parts.Next)
        {
            parts.Busy = true;
            Task.Run(async () =>
            {
                List<QuestRole>? got = null;
                try { got = (await Plugin.Api.QuestRoles(item)).Results; } catch (Exception e) { Plugin.Log.Debug("Commsphere quest: players in it: " + e.Message); }
                await Plugin.Framework.RunOnFrameworkThread(() => { if (parts.Item == item) parts = (item, got ?? parts.L, DateTime.UtcNow.AddSeconds(30), false); });
            });
        }
        return parts.L;
    }

    /// <summary>Asking somebody to be one of the enemies. A stranger stands there until they've said yes.</summary>
    private void AskPlayer(QuestStep s, QuestFight f)
    {
        if (!ImGui.BeginPopup("qpart")) return;
        var item = quest?.Item.Id ?? "";
        if (item == "") { UText(Soft, "Save the quest first, then you can ask people."); ImGui.EndPopup(); return; }
        ImGui.SetNextItemWidth(300 * S); ImGui.InputTextWithHint("##pn", "Name@World", ref partName, 60);
        var bonds = (Story.Bonds ?? []).Where(k => k.Status == "accepted").ToList();
        if (bonds.Count > 0 && ImGui.BeginCombo("##pb", "Or one of your bonds")) { foreach (var k in bonds) if (ImGui.Selectable($"{Disguise.Of(k.Name)}##{k.Id}")) partName = $"{k.Name}@{k.World}"; ImGui.EndCombo(); }
        ImGui.SetNextItemWidth(300 * S); ImGui.InputTextWithHint("##pt", "Who they are in it: The Warlord", ref partTitle, 60);
        ImGui.InputTextMultiline("##pw", ref partNote, 400, new Vector2(300, 70) * S);
        UText(Soft, "What to tell them about it. They choose how they look,\nwhat they say, and who gets to see them.");
        var who = partName.Split('@', 2, StringSplitOptions.TrimEntries);
        if (Options.SmallBtn("Ask them") && f.Foes.Count < 5)
        {
            if (who.Length != 2 || who[0] == "" || who[1] == "") Ses.Note("Type it like Name@World.", true);
            else
            {
                var (title, note) = (partTitle.Trim() == "" ? "The challenger" : partTitle.Trim(), partNote.Trim());
                Ses.Act(api => api.AskRole(item, who[0], who[1], title, note), r =>
                {
                    parts.Next = default;
                    if (f.Foes.Count >= 5) return;
                    f.Foes.Add(new QuestFoe { Name = title, Base = Roles.Stranger, Person = true, Role = r.Id, Level = 3 });
                    foeSel = f.Foes.Count - 1;
                    if (s.Title == "") s.Title = $"Defeat {title}";
                }, $"Asked {who[0]}. Save the quest to keep them in it.");
                ImGui.CloseCurrentPopup();
            }
        }
        ImGui.EndPopup();
    }

    private static readonly Dictionary<string, string> LineNames = new() { ["start"] = "At the start", ["hit"] = "Hit hard", ["half"] = "Half HP", ["ko"] = "Knocking somebody out", ["won"] = "Winning", ["lost"] = "Beaten" };
    private static readonly (string At, string Name)[] LineKinds =
    [
        ("seen", "When they notice you"), ("start", "When it begins"), ("hurt", "When they're first hurt"), ("hp", "At this much HP"), ("alone", "When they're the last one left"), ("flees", "When they get away"), ("down", "When they're beaten"), ("turns", "When they turn on you"), ("lost", "When they beat you"),
    ];

    private void FoePanel(QuestStep s, Vector2 a, Vector2 b)
    {
        var f = s.Fight!;
        Panel(a, b);
        foeSel = Math.Clamp(foeSel, 0, Math.Max(0, f.Foes.Count - 1));
        if (f.Foes.ElementAtOrDefault(foeSel) is not { } one)
        {
            Heading(a, b, "The battle");
            using (Use(Small)) TextWrapped(new Vector2(a.X + 22 * S, a.Y + 62 * S), "Pick who they fight. Search for any enemy in the game, use whoever you have targeted, or one of your own.", White, b.X - 22 * S);
            return;
        }
        var mid = a.X + (b.X - a.X) * 0.46f;
        using (Use(Menu)) { Text(new Vector2(a.X + 22 * S, a.Y + 12 * S), Fit(one.Name, mid - a.X - 40 * S), Aqua); Text(new Vector2(mid + 14 * S, a.Y + 12 * S), Fit($"What {one.Name} says", b.X - mid - 34 * S), Aqua); }
        VioletLine(a.X + 20 * S, b.X - 20 * S, a.Y + 42 * S);
        Scroll("##foe", new Vector2(a.X + 20 * S, a.Y + 54 * S), new Vector2(mid - 4 * S, b.Y - 8 * S), (x, y, r) =>
        {
            Label(new Vector2(x, y), "Name"); y += 20 * S;
            one.Name = Field("fname", one.Name, 60, new Vector2(x, y), r - x); y += 40 * S;
            if (one.Role != "")
            {
                var part = PartsOf(quest?.Item.Id ?? "").FirstOrDefault(p => p.Id == one.Role);
                using (Use(Small))
                {
                    Text(new Vector2(x, y), Fit(part == null ? "Looking..." : Disguise.Of($"{part.Name} @ {part.World}"), r - x), Aqua); y += 20 * S;
                    var (says, col) = part?.State switch
                    {
                        null => ("", Soft), "asked" => ("Hasn't answered yet. A stranger stands in until they do.", Soft), "no" => ("Said no. A stranger stands in for them.", Orange),
                        _ when part.Wider => ("You've opened the quest to more people since they agreed, so new players see a stranger until they say yes to that.", Orange),
                        _ => ($"Said yes, as {part.Shown}{(part.Pack != null ? $", with {PartsWindow.Size(part.Pack.Bytes)} of mods" : "")}.{(part.Live ? " They'll play it themselves when they're in the group." : "")}", White),
                    };
                    TextWrapped(new Vector2(x, y), says, col, r);
                    y += (Measure(says).X > (r - x) * 2 ? 62 : Measure(says).X > r - x ? 42 : 24) * S;
                    if (part is { State: "yes", Lines.Count: > 0 })
                    {
                        Text(new Vector2(x, y), "What they'll say", LightAqua); y += 20 * S;
                        foreach (var l in part.Lines.Take(40)) { var t = $"{(l.At == "move" ? l.Move == "" ? "A move" : l.Move : LineNames.GetValueOrDefault(l.At, l.At))}: {l.Text}"; TextWrapped(new Vector2(x, y), t, Soft, r); y += (MathF.Ceiling(Measure(t).X / Math.Max(1, r - x)) * 18 + 4) * S; }
                    }
                }
                y += 8 * S;
            }
            y = Whereabouts("fw", one, x, y, r);
            Label(new Vector2(x, y), "On whose side"); y += 20 * S;
            one.Ally = Seg("fside", ["Against them", "Fights with them"], one.Ally ? 1 : 0, new Vector2(x, y), r - x) == 1; y += 42 * S;
            if (!one.Ally) one.Betrays = false;
            if (one.Ally)
            {
                Label(new Vector2(x, y), "Once it's won"); y += 20 * S;
                one.Betrays = Seg("fbet", ["They're a friend", "They turn on them"], one.Betrays ? 1 : 0, new Vector2(x, y), r - x) == 1; y += 42 * S;
            }
            if (!one.Ally || one.Betrays)
            {
                Label(new Vector2(x, y), one.Betrays ? "Toughness when they turn" : "Toughness"); y += 20 * S;
                one.Level = Seg("flev", QuestFoe.Levels, one.Level, new Vector2(x, y), r - x); y += 40 * S;
                using (Use(Small)) Text(new Vector2(x + 2 * S, y), one.Level switch { 0 => "Goes down fast.", 1 => "An even match for one player.", 2 => "They'll have to heal.", _ => "A long fight. Most ailments don't work on it." }, Soft); y += 28 * S;
            }
            if (!one.Person)
            {
                Label(new Vector2(x, y), "Size"); y += 20 * S;
                ImGui.SetCursorScreenPos(new Vector2(x, y));
                ImGui.SetNextItemWidth(r - x);
                var z = one.Size; if (ImGui.SliderFloat("##fsize", ref z, 0.3f, 4f, "%.1fx")) one.Size = MathF.Round(z, 1); y += 40 * S;
            }
            if (Pill("fkeep", "Save to My enemies", new Vector2(x, y), out var e1)) { Cfg.MyEnemies.RemoveAll(m => m.Name == one.Name); var c = one.Clone(); (c.Ally, c.Betrays) = (false, false); Cfg.MyEnemies.Add(c); Cfg.Save(); Ses.Note($"{one.Name} is in My enemies."); }
            if (Pill("fdrop", "Remove", new Vector2(e1 + 8 * S, y), out _)) DropFoe(f, foeSel);
            return y + 34 * S;
        });
        Scroll("##scene", new Vector2(mid + 12 * S, a.Y + 54 * S), new Vector2(b.X - 10 * S, b.Y - 8 * S), (x, y, r) => TheScene(s, f, x, y, r));
    }

    private void DropFoe(QuestFight f, int i)
    {
        if (i >= f.Foes.Count) return;
        if (view.Hand == f.Foes[i]) view.Hold(null);
        // out of the quest altogether: they needn't go on being asked
        if (f.Foes[i].Role is { Length: > 0 } role && quest?.Item.Data.Steps.Sum(s => s.Fight?.Foes.Count(z => z.Role == role) ?? 0) == 1) Ses.Act(api => api.DropRole(role), _ => parts.Next = default, "They're out of the quest.");
        f.Foes.RemoveAt(i);
        f.Lines.RemoveAll(l => l.Who == i);
        foreach (var l in f.Lines.Where(l => l.Who > i)) l.Who--;
        foeSel = Math.Max(0, Math.Min(foeSel, f.Foes.Count - 1));
    }

    private readonly HashSet<(QuestFoe Who, string At)> moments = [];     // asked for, with nothing written yet

    private float TheScene(QuestStep s, QuestFight f, float x, float y, float r)
    {
        var one = f.Foes[foeSel];
        // how it starts and how it ends, and any other moment only once it's been asked for
        void Say(string id, FightLine? l, string at, ref float yy)
        {
            var now = Words(id, l?.Text ?? "", 300, x, ref yy, r, 1, "Nothing");
            if (now == (l?.Text ?? "")) return;
            if (l == null) { if (f.Lines.Count < 16) f.Lines.Add(new FightLine { At = at, Who = foeSel, Text = now }); }
            else if (now == "" && at != "hp") f.Lines.Remove(l);
            else l.Text = now;
        }
        foreach (var (at, called) in LineKinds)
        {
            var said = f.Lines.Where(l => l.At == at && l.Who == foeSel).ToList();
            if (said.Count == 0 && at is not ("start" or "down") && !moments.Contains((one, at))) continue;
            if (at == "hp")
            {
                for (var i = 0; i < said.Count; i++)
                {
                    Label(new Vector2(x, y + 6 * S), "Down to"); said[i].Hp = Number($"lhp{foeSel}{i}", said[i].Hp, 1, 99, new Vector2(x + 70 * S, y), 92); using (Use(Small)) Text(new Vector2(x + 168 * S, y + 6 * S), "% HP", Soft);
                    if (Pill($"lhx{i}", "x", new Vector2(r - 27 * S, y), out _)) { f.Lines.Remove(said[i]); break; }
                    y += 32 * S;
                    Say($"lhp{foeSel}{i}t", said[i], at, ref y);
                }
                continue;
            }
            Label(new Vector2(x, y), called); y += 20 * S;
            if (said.Count == 0) Say($"l{at}{foeSel}0", null, at, ref y);
            for (var i = 0; i < said.Count; i++) Say($"l{at}{foeSel}{i}", said[i], at, ref y);
        }
        if (f.Lines.Count < 16 && Pill("lmore", "+ Another moment", new Vector2(x, y), out _))
            Plugin.Menu.Open("", LineKinds.Where(k => k.At == "hp" || k.At is not ("start" or "down") && f.Lines.All(l => l.At != k.At || l.Who != foeSel) && !moments.Contains((one, k.At))
                    && (k.At != "turns" || one.Ally && one.Betrays) && (k.At != "alone" || f.Foes.Count(z => z.Ally == one.Ally) > 1))
                .Select(k => new MenuItem(k.Name, () =>
                {
                    if (k.At != "hp") { moments.Add((one, k.At)); return; }
                    var low = f.Lines.Where(l => l.At == "hp" && l.Who == foeSel).Select(l => l.Hp).DefaultIfEmpty(75).Min();
                    f.Lines.Add(new FightLine { At = "hp", Who = foeSel, Hp = f.Lines.Any(l => l.At == "hp" && l.Who == foeSel) ? Math.Max(5, low - 25) : 50 });
                })).ToList(), ImGui.GetMousePos());
        y += 46 * S;
        using (Use(Menu)) Text(new Vector2(x, y), "The battle", Aqua); y += 28 * S;
        VioletLine(x, r, y); y += 14 * S;
        Label(new Vector2(x, y), "Posting"); y += 20 * S;
        f.Posts = Seg("fposts", ["No posts", "Welcome", "Required"], Math.Clamp(f.Posts, 0, 2), new Vector2(x, y), r - x); y += 42 * S;
        var lead = f.Foes.FirstOrDefault(z => !z.Ally)?.Name ?? "The leader";
        Label(new Vector2(x, y), Fit($"{lead} gets away", r - x)); y += 20 * S;
        var run = Seg("flee", ["Never", "At this much HP"], f.FleeHp > 0 ? 1 : 0, new Vector2(x, y), f.FleeHp > 0 ? r - x - 124 * S : r - x);
        f.FleeHp = run == 0 ? 0 : f.FleeHp == 0 ? 25 : f.FleeHp;
        if (run == 1) { f.FleeHp = Number("fhp", f.FleeHp, 1, 99, new Vector2(r - 116 * S, y), 92); using (Use(Small)) Text(new Vector2(r - 18 * S, y + 6 * S), "%", Soft); }
        y += 40 * S;
        if (f.Foes.Count(z => !z.Ally) > 1)
        {
            Label(new Vector2(x, y), "Once the others are gone"); y += 20 * S;
            f.FleeAlone = Seg("fal", ["Fights on", "Gets away"], f.FleeAlone ? 1 : 0, new Vector2(x, y), r - x) == 1; y += 42 * S;
            Label(new Vector2(x, y), Fit($"When {lead} falls", r - x)); y += 20 * S;
            f.LeaderOnly = Seg("flo", ["The rest fight on", "The rest run"], f.LeaderOnly ? 1 : 0, new Vector2(x, y), r - x) == 1; y += 42 * S;
        }
        Label(new Vector2(x, y), "Music"); y += 20 * S;
        if (Pill("song", f.Song == 0 ? "Their own battle theme" : ThemeSong.NameOf(f.Song, $"Track {f.Song}"), new Vector2(x, y), out var e1)) { songFind = ""; ImGui.OpenPopup("qsong"); }
        if (f.Song > 0 && Pill("songx", "x", new Vector2(e1 + 6 * S, y), out _)) f.Song = 0;
        if (ImGui.BeginPopup("qsong"))
        {
            ImGui.SetNextItemWidth(300 * S);
            ImGui.InputTextWithHint("##sf", "Search songs", ref songFind, 40);
            if (Blitz.BeginChild("##sl", new Vector2(300 * S, 300 * S)))
                if (ThemeSong.Tracks().Count == 0) UText(Soft, "Install Orchestrion to pick from every song."); else foreach (var t in ThemeSong.Tracks().Where(t => songFind == "" || t.Name.Contains(songFind, StringComparison.OrdinalIgnoreCase)).Take(200))
                    if (ImGui.Selectable($"{t.Name}##{t.Id}", t.Id == f.Song)) { f.Song = t.Id; ImGui.CloseCurrentPopup(); }
            Blitz.EndChild();
            ImGui.EndPopup();
        }
        y += 46 * S;
        DropFields("fd", f.Drops, x, ref y, r);
        return y;
    }

    private string songFind = "";
}
