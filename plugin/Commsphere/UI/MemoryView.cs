using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The Journal's Memories: a page for every scene you were in (and every match your team played), written when
/// it ended. Who was there, the rolls worth remembering, a word of thanks, and room for your own notes.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly string[] JournalTabs = ["Quests", "Memories", "Spheres"];
    private int journalTab;
    private string? memorySel;
    private string memoryNote = "";
    private string memoryNoteFor = "";
    private MemoryPerson? thankWho;
    private int memoryFrame = -1000;
    private long memoryFresh;

    private void JournalPage(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        var hit = TabStrip("jtab", JournalTabs, journalTab, lx, pMin.X - lx - 20 * S, top);
        if (hit >= 0) { journalTab = hit; if (hit == 1) Story.LoadMemories(); if (hit == 2) { Story.LoadMySpheres(); Story.LookForSpheres(true); } }
        if (journalTab == 1) MemoriesTab(lx, lw, top + 40 * S, pMin, pMax, max);
        else if (journalTab == 2) SpheresTab(lx, lw, top + 40 * S, pMin, pMax, max);
        else QuestsTab(lx, lw, top + 40 * S, pMin, pMax, max);
    }

    private static string Day(long ms)
    {
        var d = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime();
        return d.Year == DateTime.Now.Year ? d.ToString("ddd d MMM") : d.ToString("d MMM yyyy");
    }

    private void MemoriesTab(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        Panel(pMin, pMax);
        var list = Story.Memories;
        if (list == null)
        {
            using (Use(Small)) Text(new Vector2(lx + 14 * S, top + 8 * S), Ses.Current == null ? "Link this character first." : "Loading...", Soft);
            return;
        }
        if (list.Count == 0)
        {
            PanelText(pMin, "", "When a scene ends, everyone who was in it gets a page here: who was there, the rolls worth remembering, and space for your own notes. Blitzball matches your team plays end up here too.\n\nStart or join a scene from Home, Scene.");
            return;
        }
        if (memorySel == null || list.All(m => m.Id != memorySel)) memorySel = list[0].Id;
        // "New" stays on them for this visit; the count on Home clears right away
        if (ImGui.GetFrameCount() - memoryFrame > 30) memoryFresh = Cfg.MemorySeen.GetValueOrDefault(Ses.Current?.Id ?? 0);
        memoryFrame = ImGui.GetFrameCount();
        var fresh = memoryFresh;
        Story.MemoriesSeen();

        ImGui.SetCursorScreenPos(new Vector2(lx - 40 * S, top));
        if (ImGui.BeginChild("##memlist", new Vector2(lw + 52 * S, pMax.Y - top)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var y = ImGui.GetCursorScreenPos().Y;
            var month = "";
            foreach (var m in list)
            {
                var mo = DateTimeOffset.FromUnixTimeMilliseconds(m.Started).ToLocalTime().ToString("MMMM yyyy");
                if (mo != month)
                {
                    month = mo;
                    using (Use(Small)) Text(new Vector2(lx, y + 4 * S), mo, Teal);
                    y += 26 * S;
                }
                var a = new Vector2(lx, y);
                var b = new Vector2(lx + lw, y + 44 * S);
                var (clicked, hov) = Hit($"##mem{m.Id}", a, b - a);
                var sel = memorySel == m.Id;
                if (sel) PickedRow(a, b);
                if (hov) Cursor(new Vector2(a.X - 26 * S, a.Y + 22 * S));
                Diamond(new Vector2(a.X + 16 * S, a.Y + 22 * S), 5, m.Kind == "match" ? Orange : Aqua);
                using (Use(Menu)) Text(new Vector2(a.X + 34 * S, a.Y + 2 * S), Fit(m.Title, lw - 100 * S), hov && !sel ? Gold : White);
                using (Use(Small))
                {
                    Text(new Vector2(a.X + 34 * S, a.Y + 24 * S), Fit($"{Day(m.Started)}  \u00B7  {(m.Kind == "match" ? $"{m.Data.HomeScore}\u2013{m.Data.AwayScore}" : m.Zone)}", lw - 90 * S), Soft);
                    if (m.Ended > fresh) TextRight(new Vector2(b.X - 8 * S, a.Y + 14 * S), "New", Gold);
                }
                RowLine(a.X, b.X, b.Y);
                if (clicked && !sel) { memorySel = m.Id; Sfx.Request(Sfx.Kind.Move); }
                y += 48 * S;
            }
            ImGui.SetCursorScreenPos(new Vector2(lx, y));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();

        var page = list.First(m => m.Id == memorySel);
        MemoryDetail(pMin, pMax, page);
        var hints = new List<(string, string, Action)>();
        if (page.Kind == "scene") hints.Add(("S", "Leave a sphere of it", () => SphereFromMemory(page)));
        hints.Add(("D", "Remove", () => Confirm.Ask($"Remove \"{page.Title}\"?", "The page and your notes on it leave your Journal. Everyone else keeps theirs.", "Remove page", () =>
        {
            if (Ses.Current is not { } c) return;
            Ses.Act(api => api.ForgetMemory(page.Id, c.Id), _ => { Story.Memories?.Remove(page); memorySel = null; }, "Removed.");
        })));
        Hints(pMin, max, hints.ToArray());
    }

    private void MemoryDetail(Vector2 pMin, Vector2 pMax, MemoryPage m)
    {
        var x = pMin.X + 30 * S;
        var right = pMax.X - 30 * S;
        using (Use(Blitz.Title)) Text(new Vector2(x, pMin.Y + 16 * S), Fit(m.Title, right - x), Gold);
        var from = DateTimeOffset.FromUnixTimeMilliseconds(m.Started).ToLocalTime();
        var to = DateTimeOffset.FromUnixTimeMilliseconds(m.Ended).ToLocalTime();
        var place = m.Kind == "match" ? string.Join("  \u00B7  ", new[] { m.Data.Stage, m.Zone }.Where(s => s != "")) : $"{m.Zone}{(m.Ward > 0 ? $", Ward {m.Ward}" : "")}, {m.World}";
        using (Use(Small))
            Text(new Vector2(x, pMin.Y + 52 * S), Fit($"{from:dddd d MMMM yyyy}, {from:t}{(to - from > TimeSpan.FromMinutes(1) && m.Kind == "scene" ? $" to {to:t}" : "")}{(place != "" ? "  \u00B7  " + place : "")}", right - x), Soft);
        VioletLine(x - 4 * S, right, pMin.Y + 76 * S);

        ImGui.SetCursorScreenPos(new Vector2(x, pMin.Y + 88 * S));
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##memdetail", new Vector2(right - x + 10 * S, pMax.Y - pMin.Y - 100 * S)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var y = ImGui.GetCursorScreenPos().Y;
            var x1 = right - 6 * S;

            if (m.Kind == "match")
            {
                ScoreLine(x, x1, y, m.Data.Home, m.Data.Away, m.Data.HomeScore, m.Data.AwayScore, Aqua, Orange);
                y += 84 * S;
                if (m.Data.Note != "") y = TextWrapped(new Vector2(x + 6 * S, y), m.Data.Note, White, x1) + 14 * S;
            }

            y = SubHeading(x, x1, y, m.Kind == "match" ? "On the rosters" : "Who was there");
            foreach (var p in m.People)
            {
                var a = new Vector2(x, y);
                var (clicked, hov) = Hit($"##mp{p.Name}{p.World}", a, new Vector2(x1 - x - 130 * S, 28 * S));
                if (hov) Cursor(new Vector2(x + 4 * S, y + 14 * S));
                using (Use(Menu)) Text(new Vector2(x + 34 * S, y + 2 * S), Fit(p.Display, 260 * S), FromHex(p.Color, White));
                using (Use(Small))
                {
                    Text(new Vector2(x + 310 * S, y + 6 * S), p.Mine ? "you" : p.Display == p.Name ? Disguise.Home(p.World) : $"{p.Name}, {p.World}", Soft);
                    if (!p.Mine)
                    {
                        if (p.Thanked) TextRight(new Vector2(x1 - 10 * S, y + 6 * S), "Thanked", Green);
                        else
                        {
                            var ts = Measure("Thank them");
                            var tp = new Vector2(x1 - 10 * S - ts.X, y + 6 * S);
                            var (tc, th) = Hit($"##mt{p.Name}{p.World}", tp - new Vector2(6 * S, 4 * S), ts + new Vector2(12 * S, 8 * S));
                            Text(tp, "Thank them", th ? Gold : Aqua);
                            if (tc) { thankWho = p; thankText = ""; ImGui.OpenPopup("memthank"); }
                        }
                    }
                }
                if (clicked) { ShowPlayer(p.Name, p.World); profileReturn = Page.Journal; }
                RowLine(x, x1, y + 30 * S);
                y += 33 * S;
            }
            MemoryThankPopup();
            y += 10 * S;

            if (m.Data.Best.Count > 0)
            {
                y = SubHeading(x, x1, y, "The dice");
                foreach (var r in m.Data.Best)
                {
                    var who = m.People.FirstOrDefault(p => p.Name == r.Name)?.Display ?? r.Name;
                    var big = r.Nat == 20 ? Gold : r.Nat == 1 ? Red : White;
                    using (Use(Num)) TextRight(new Vector2(x + 74 * S, y - 1 * S), r.Total.ToString(), big);
                    using (Use(Menu)) Text(new Vector2(x + 92 * S, y + 2 * S), Fit(who + (r.Label != "" ? $", {r.Label}" : ""), x1 - x - 300 * S), White);
                    using (Use(Small)) TextRight(new Vector2(x1 - 10 * S, y + 6 * S), r.Nat == 20 ? "Natural 20" : r.Nat == 1 ? "Natural 1" : r.Spec, r.Nat == 0 ? Soft : big);
                    y += 32 * S;
                }
                if (m.Data.Rolls > m.Data.Best.Count)
                    using (Use(Small)) Text(new Vector2(x + 92 * S, y), $"{m.Data.Rolls} rolls in all", Soft);
                y += 26 * S;
            }

            y = SubHeading(x, x1, y, "Your notes");
            if (memoryNoteFor != m.Id) { memoryNoteFor = m.Id; memoryNote = m.Note; }
            ImGui.SetCursorScreenPos(new Vector2(x, y));
            ImGui.InputTextMultiline("##memnote", ref memoryNote, 3000, new Vector2(x1 - x, 130 * S));
            y += 138 * S;
            using (Use(Small)) Text(new Vector2(x, y + 6 * S), "Only you can see these.", Soft);
            if (memoryNote != m.Note && Ses.Current is { } me && Options.Plate("Save notes", new Vector2(x1 - 130 * S, y), 130 * S))
            {
                var text = memoryNote;
                Ses.Act(api => api.NoteMemory(m.Id, me.Id, text), _ => m.Note = text, "Notes saved.");
            }
            ImGui.SetCursorScreenPos(new Vector2(x, y + 44 * S));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();
        Options.PopFieldStyle();
    }

    private void MemoryThankPopup()
    {
        if (!ImGui.BeginPopup("memthank")) return;
        if (thankWho is not { } p) { ImGui.CloseCurrentPopup(); ImGui.EndPopup(); return; }
        Options.VioletTitle($"Thank {p.Display}");
        ImGui.TextColored(Soft, "Only they see it, unless they choose to show it on their profile.");
        ImGui.InputTextMultiline("##memthanks", ref thankText, 300, new Vector2(460 * S, 80 * S));
        if (Options.Btn("Send") && Ses.Current is { } c && thankText.Trim().Length >= 2)
        {
            var t = thankText.Trim();
            Ses.Act(api => api.Thank(c.Id, p.Name, p.World, t), _ => p.Thanked = true, "Sent. That'll make their day.");
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    /// <summary>Two names either side of a score, like the end of a match.</summary>
    internal static void ScoreLine(float x0, float x1, float y, string home, string away, int hs, int aws, Vector4 hc, Vector4 ac)
    {
        var h = 66 * S;
        var mid = (x0 + x1) / 2;
        DL.AddRectFilledMultiColor(new Vector2(x0, y), new Vector2(mid, y + h), U((hc * 0.55f) with { W = 0.75f }), U(0.02f, 0.05f, 0.16f, 0.9f), U(0.02f, 0.05f, 0.16f, 0.9f), U((hc * 0.35f) with { W = 0.75f }));
        DL.AddRectFilledMultiColor(new Vector2(mid, y), new Vector2(x1, y + h), U(0.02f, 0.05f, 0.16f, 0.9f), U((ac * 0.55f) with { W = 0.75f }), U((ac * 0.35f) with { W = 0.75f }), U(0.02f, 0.05f, 0.16f, 0.9f));
        DL.AddRect(new Vector2(x0, y), new Vector2(x1, y + h), U(0.6f, 0.92f, 1f, 0.8f), 0, ImDrawFlags.None, 1.4f * S);
        using (Use(Blitz.Title))
        {
            var dash = Measure("\u2013");
            Text(new Vector2(mid - dash.X / 2, y + (h - dash.Y) / 2), "\u2013", Soft);
            var a = hs.ToString();
            var b = aws.ToString();
            Text(new Vector2(mid - 22 * S - Measure(a).X, y + (h - Measure(a).Y) / 2), a, hs >= aws ? Gold : White);
            Text(new Vector2(mid + 22 * S, y + (h - Measure(b).Y) / 2), b, aws >= hs ? Gold : White);
        }
        using (Use(Menu))
        {
            var room = mid - x0 - 90 * S;
            var n = Fit(home, room);
            Text(new Vector2(x0 + 16 * S, y + (h - Measure(n).Y) / 2), n, White);
            n = Fit(away, room);
            Text(new Vector2(x1 - 16 * S - Measure(n).X, y + (h - Measure(n).Y) / 2), n, White);
        }
    }
}
