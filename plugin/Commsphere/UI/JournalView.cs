using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Quest Journal: the quests this character has started from quest scrolls in their bag. The list down the
/// middle, the chosen quest on the right: what it's about, the steps you've cleared, and the one you're on
/// with its hint. Talk plays that step's conversation; Step done moves you on. Progress stays on this PC.
/// </summary>
public sealed partial class MainWindow
{
    private string? journalSel;

    private void JournalPage(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        var quests = Workshop.MyQuests().ToList();
        if (journalSel == null || quests.All(q => q.ItemId != journalSel))
            journalSel = quests.FirstOrDefault(q => !q.Done)?.ItemId ?? quests.FirstOrDefault()?.ItemId;

        using (Use(Menu)) Text(new Vector2(lx, top - 4 * S), "Quest Journal", Gold);
        var y = top + 34 * S;
        if (quests.Count == 0)
        {
            using (Use(Small))
                TextWrapped(new Vector2(lx, y), "No quests yet. Quests come as scrolls: use one from your bag (Items) to start it, or make your own in the Workshop.", Soft, lx + lw);
        }
        var rh = 46 * S;
        var shownDone = false;
        foreach (var q in quests)
        {
            if (y + rh > pMax.Y) break;
            if (q.Done && !shownDone)
            {
                shownDone = true;
                using (Use(Small)) Text(new Vector2(lx, y + 4 * S), "Finished", Soft);
                y += 26 * S;
            }
            var a = new Vector2(lx, y);
            var b = new Vector2(lx + lw, y + rh - 6 * S);
            var (clicked, hov) = Hit($"##jq{q.ItemId}", a, b - a);
            var sel = journalSel == q.ItemId;
            if (sel || hov) GlowBar(a, b);
            if (sel) PickedRow(a, b);
            if (hov) Cursor(new Vector2(a.X - 30 * S, a.Y + (b.Y - a.Y) / 2));
            var it = q.Quest!;
            var isz = b.Y - a.Y - 6 * S;
            if (it.Icon > 0) GameIcon(it.Icon, a + new Vector2(6 * S, 3 * S), isz);
            else Diamond(a + new Vector2(6 * S + isz / 2, 3 * S + isz / 2), 7, q.Done ? Soft : Gold);
            var nx = a.X + isz + 16 * S;
            using (Use(Menu)) Text(new Vector2(nx, a.Y + 2 * S), Fit(it.Name, b.X - nx - 6 * S), q.Done ? Soft : sel ? White : LightAqua);
            using (Use(Small))
            {
                var steps = it.Data.Steps;
                var sub = q.Done ? "Complete" : steps.Count > q.Step ? Fit(Workshop.Fill(steps[q.Step].Title), b.X - nx - 6 * S) : "";
                Text(new Vector2(nx, a.Y + 22 * S), sub, q.Done ? Green : Soft);
            }
            if (clicked && !sel) { journalSel = q.ItemId; Sfx.Request(Sfx.Kind.Move); }
            var qq = q;
            RightClickMenu(a, b, it.Name, () =>
            [
                new MenuItem("Talk", () => Plugin.Talk.Play(qq, qq.Quest!, qq.Step)),
                new MenuItem(qq.Done ? "Play again" : "Start over", () => { qq.Step = 0; qq.Done = false; qq.Cleared.Clear(); Cfg.Save(); }),
                new MenuItem("Abandon", () => Confirm.Ask($"Abandon {qq.Quest!.Name}?", "Your progress is forgotten. You can start it again from the scroll if you still have it.", "Abandon", () => Workshop.Abandon(qq)), Danger: true, Gap: true),
            ]);
            y += rh;
        }

        Panel(pMin, pMax);
        var p = quests.FirstOrDefault(q => q.ItemId == journalSel);
        if (p?.Quest == null) return;
        QuestDetail(pMin, pMax, p);

        var cur = p.Quest.Data.Steps.ElementAtOrDefault(p.Step);
        var hints = new List<(string, string, Action)>();
        if (!p.Done && cur?.Dialogue.Count > 0) hints.Add(("T", "Talk", () => Plugin.Talk.Play(p, p.Quest, p.Step)));
        if (!p.Done) hints.Add(("D", p.Step + 1 >= p.Quest.Data.Steps.Count ? "Finish" : "Step done", () =>
        {
            Workshop.GoToStep(p, p.Step + 1);
            Sfx.Request(Sfx.Kind.Confirm);
            if (!p.Done && p.Quest.Data.Steps.ElementAtOrDefault(p.Step) is { } next)
            {
                Plugin.Chat.Print($"[Commsphere] {p.Quest.Name}: {Workshop.Fill(next.Title)}");
                if (next.Dialogue.Count > 0) Plugin.Talk.Play(p, p.Quest, p.Step);
            }
        }));
        if (!p.Done && p.Step > 0) hints.Add(("B", "Step back", () => { p.Cleared.Remove(p.Step - 1); p.Step--; Cfg.Save(); }));
        if (p.Done) hints.Add(("R", "Play again", () => { p.Step = 0; p.Done = false; p.Cleared.Clear(); Cfg.Save(); }));
        hints.Add(("A", "Abandon", () => Confirm.Ask($"Abandon {p.Quest.Name}?", "Your progress is forgotten.", "Abandon", () => Workshop.Abandon(p))));
        Hints(pMin, max, hints.ToArray());
    }

    private void QuestDetail(Vector2 pMin, Vector2 pMax, QuestProgress p)
    {
        var it = p.Quest!;
        var d = it.Data;
        var x = pMin.X + 30 * S;
        var right = pMax.X - 30 * S;
        using (Use(Blitz.Title)) Text(new Vector2(x, pMin.Y + 18 * S), Fit(it.Name, right - x), Gold);
        using (Use(Small))
            TextRight(new Vector2(right, pMin.Y + 28 * S), p.Done ? "Complete" : $"Step {p.Step + 1} of {d.Steps.Count}", p.Done ? Green : Aqua);
        VioletLine(x - 4 * S, right, pMin.Y + 60 * S);

        ImGui.SetCursorScreenPos(new Vector2(x, pMin.Y + 74 * S));
        if (ImGui.BeginChild("##questdetail", new Vector2(right - x, pMax.Y - pMin.Y - 90 * S)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var w = ImGui.GetContentRegionAvail().X - 10 * S;
            using (Use(Body))
            {
                ImGui.SetWindowFontScale(Blitz.Fs * Cfg.ReadingScale / 1.25f);
                ImGui.PushTextWrapPos(w);
                if (d.Summary != "") UText(Soft, Workshop.Fill(d.Summary));
                if (it.Maker != "") ImGui.TextColored(Dim, $"From {it.Maker} @ {it.MakerWorld}");
                ImGui.Dummy(new Vector2(1, 10 * S));
                for (var i = 0; i < d.Steps.Count; i++)
                {
                    var st = d.Steps[i];
                    var cleared = p.Done || p.Cleared.Contains(i);
                    var current = !p.Done && i == p.Step;
                    if (!cleared && !current) continue;   // steps ahead stay a surprise
                    var pos = ImGui.GetCursorScreenPos();
                    using (Use(Menu))
                    {
                        ImGui.SetWindowFontScale(Blitz.Fs);
                        if (current) Diamond(new Vector2(pos.X + 14 * S, pos.Y + 12 * S), 7, Gold);
                        else Diamond(new Vector2(pos.X + 14 * S, pos.Y + 12 * S), 5, Green);
                        ImGui.SetCursorScreenPos(new Vector2(pos.X + 46 * S, pos.Y));
                        ImGui.TextColored(current ? White : Soft, Workshop.Fill(st.Title == "" ? $"Step {i + 1}" : st.Title));
                    }
                    ImGui.SetWindowFontScale(Blitz.Fs * Cfg.ReadingScale / 1.25f);
                    if (current)
                    {
                        ImGui.Indent(46 * S);
                        if (st.Text != "") Markup(Workshop.Fill(st.Text), White);
                        if (st.Hint != "") ImGui.TextColored(Teal, "Hint: " + Workshop.Fill(st.Hint));
                        if (st.Dialogue.Count > 0) ImGui.TextColored(Gold, "Press Talk to hear what they have to say.");
                        ImGui.Unindent(46 * S);
                    }
                    ImGui.Dummy(new Vector2(1, 8 * S));
                }
                if (p.Done && d.Reward != "") { ImGui.Dummy(new Vector2(1, 6 * S)); ImGui.TextColored(Gold, "Reward: " + Workshop.Fill(d.Reward)); }
                ImGui.PopTextWrapPos();
            }
        }
        ImGui.EndChild();
    }
}
