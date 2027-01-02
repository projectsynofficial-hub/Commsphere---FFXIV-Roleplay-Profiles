using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The Journal's Quests: the quests this character has started from quest scrolls in their bag. The list down the
/// middle, the chosen quest on the right: what it's about, the steps you've cleared, and the one you're on
/// with its hint. Talk plays that step's conversation; Step done moves you on. Progress stays on this PC.
/// </summary>
public sealed partial class MainWindow
{
    private string? journalSel;
    private int journalKind, journalScroll;            // the ones you're on, or the ones you've finished

    /// <summary>The Journal, on one of its quests.</summary>
    public void OpenJournal(string item)
    {
        (Page, journalTab, journalSel, journalScroll) = (Page.Journal, 0, item, 0);
        if (Workshop.Progress(item) is { } p) journalKind = p.Done ? 1 : 0;
        IsOpen = true;
        BringToFront();
    }

    private void QuestsTab(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        var every = Workshop.MyQuests().ToList();
        var (going, over) = (every.Count(q => !q.Done), every.Count(q => q.Done));
        var y = top;
        // like the game's own: what you're on, and what you've done
        var kind = Seg("jkind", [$"Current ({going})", $"Completed ({over})"], journalKind, new Vector2(lx, y), lw, 27 * S);
        if (kind != journalKind) (journalKind, journalScroll, journalSel) = (kind, 0, null);
        y += 36 * S;
        var quests = every.Where(q => q.Done == (journalKind == 1)).OrderByDescending(q => journalKind == 1 ? q.Finished : Following.Is(q) ? long.MaxValue : q.Started).ToList();
        if (journalSel == null || quests.All(q => q.ItemId != journalSel)) journalSel = quests.FirstOrDefault()?.ItemId;

        Crew.LoadInvites();
        foreach (var inv in Crew.Invites.ToList())
        {
            var (ia, ib) = (new Vector2(lx, y), new Vector2(lx + lw, y + 104 * S));
            DL.AddRectFilled(ia, ib, U(0.05f, 0.16f, 0.42f, 0.8f));
            DL.AddRect(ia, ib, U(Gold with { W = inv.Coming ? 0.35f : 0.9f }), 0, ImDrawFlags.None, 1.3f * S);
            using (Use(Menu)) Text(ia + new Vector2(12, 8) * S, Fit(inv.Name, lw - 24 * S), Gold);
            using (Use(Small))
            {
                Text(ia + new Vector2(12, 32) * S, Fit(Disguise.Of(inv.Coming ? $"You told {inv.From} you're coming" : inv.PartyLead ? $"{inv.From} wants you to bring a party" : $"{inv.From} invited you"), lw - 24 * S), White);
                Text(ia + new Vector2(12, 50) * S, $"{(inv.Step == 0 ? "Just starting" : $"Stage {inv.Step + 1} of {inv.Steps}")}, {(inv.People == 1 ? "1 person" : $"{inv.People} people")}{(inv.Adult ? ", 18+" : "")}", Soft);
            }
            if (Pill("ij" + inv.Id, "Join now", ia + new Vector2(12, 71) * S, out var ie)) Crew.Answer(inv, "join");
            if (!inv.Coming && Pill("iy" + inv.Id, "I'm coming", new Vector2(ie + 8 * S, ia.Y + 71 * S), out ie)) Crew.Answer(inv, "yes");
            if (Pill("in" + inv.Id, inv.Coming ? "Can't make it" : "Not this time", new Vector2(ie + 8 * S, ia.Y + 71 * S), out _)) Crew.Answer(inv, "no");
            y += 114 * S;
        }
        // your party's on something you'd want to be asked about first
        if (Crew.Offer is { } offer)
        {
            using (Use(Small)) y = TextWrapped(new Vector2(lx, y), $"Your party's on {offer.Name}. It's marked 18+.", White, lx + lw) + 6 * S;
            if (Pill("crewoffer", "Join them", new Vector2(lx, y), out _)) Crew.Accept();
            y += 38 * S;
        }
        if (quests.Count == 0)
        {
            using (Use(Small))
                TextWrapped(new Vector2(lx, y), journalKind == 1 ? "You haven't finished any yet." : "No quests yet. Pick one in Quests, or use a scroll from your bag.", Soft, lx + lw);
        }
        var rh = 52 * S;
        var room = Math.Max(1, (int)((pMax.Y - y) / rh));
        if (ImGui.IsMouseHoveringRect(new Vector2(lx, y), new Vector2(lx + lw, pMax.Y))) journalScroll -= (int)ImGui.GetIO().MouseWheel;
        journalScroll = Math.Clamp(journalScroll, 0, Math.Max(0, quests.Count - room));
        foreach (var q in quests.Skip(journalScroll).Take(room))
        {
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
                var sub = q.Done ? Workshop.Times(Workshop.Runs(q)) : steps.Count > q.Step ? Fit(Workshop.Fill(steps[q.Step].Title), b.X - nx - 6 * S) : "";
                Text(new Vector2(nx, a.Y + 25 * S), sub, q.Done ? Green : Soft);
                if (!q.Done) TextRight(new Vector2(b.X - 8 * S, a.Y + 4 * S), !Following.Is(q) ? "Paused" : q.Test ? "Testing" : Crew.Shares(q) ? "Together" : "Active", Following.Is(q) ? Gold : Orange);
            }
            if (clicked) { journalSel = q.ItemId; Sfx.Request(Sfx.Kind.Move); }
            var qq = q;
            RightClickMenu(a, b, it.Name, () =>
            [
                .. qq.Done || Crew.Shares(qq) && !Crew.Lead ? Array.Empty<MenuItem>() : [new MenuItem(Following.Is(qq) ? qq.Test ? "Stop testing" : "Pause" : "Resume", () => { if (Following.Is(qq)) Workshop.Pause(qq); else Following.Follow(qq); })],
                .. QuestCardWindow.HasSpot(qq) ? [new MenuItem("Show on map", () => Plugin.QuestCard.Open(qq, true))] : Array.Empty<MenuItem>(),
                new MenuItem("Talk", () => Plugin.Talk.Play(qq, qq.Quest!, qq.Step)),
                .. Crew.Shares(qq) && !Crew.Lead ? Array.Empty<MenuItem>() : [new MenuItem(qq.Done ? "Play again" : "Start over", () => { Workshop.StartOver(qq); if (!qq.Test && !Following.Is(qq)) Following.Follow(qq); })],
                .. Crew.Shares(qq) && !Crew.Lead ? Array.Empty<MenuItem>() : [new MenuItem("Abandon", () => Confirm.Ask(Crew.Shares(qq) ? $"Abandon {qq.Quest!.Name} for everyone?" : $"Abandon {qq.Quest!.Name}?", Crew.Shares(qq) ? "It's over for everyone on it with you, and their progress is forgotten too." : "Your progress is forgotten. You can start it again from the scroll if you still have it.", "Abandon", () => Workshop.Abandon(qq)), Danger: true, Gap: true)],
            ]);
            y += rh;
        }

        Panel(pMin, pMax);
        var p = quests.FirstOrDefault(q => q.ItemId == journalSel);
        if (p?.Quest == null) return;
        QuestDetail(pMin, pMax, p);

        var cur = p.Quest.Data.Steps.ElementAtOrDefault(p.Step);
        // what you'd do next is along the bottom, and the rest is under More
        var hints = new List<(string, string, Action)>();
        var more = new List<MenuItem>();
        var (together, led) = (Crew.Shares(p), Crew.Shares(p) && !Crew.Lead);
        if (!p.Done && !led) hints.Add(("F", Following.Is(p) ? p.Test ? "Stop testing" : "Pause" : "Resume", () => { if (Following.Is(p)) Workshop.Pause(p); else Following.Follow(p); }));
        if (!p.Done && cur?.Dialogue.Count > 0) hints.Add(("T", "Talk", () => Plugin.Talk.Play(p, p.Quest, p.Step)));
        if (QuestCardWindow.HasSpot(p)) hints.Add(("O", "Show on map", () => Plugin.QuestCard.Open(p, true)));
        if (!p.Done && Following.Is(p) && cur?.Goal?.Kind == "battle" && Cast.Waiting) hints.Add(("G", "Fight again", Cast.Again));
        // a battle has to be won, unless its maker says it can be left out or there are no battles here at all
        if (led) { }                // moving the story on is the leader's
        else if (!p.Done && cur?.Goal?.Kind == "battle" && (cur.Optional || p.Test || !Cfg.Combat.On || BattleStats.WhyNot != "")) hints.Add(("K", "Skip the battle", () => Workshop.Advance(p, p.Step + 1)));
        else if (!p.Done && cur?.Goal?.Kind != "battle") hints.Add(("D", p.Step + 1 >= p.Quest.Data.Steps.Count ? "Finish" : "Step done", () =>
        {
            Workshop.Advance(p, p.Step + 1);
        }));
        if (p.Done && p.Due) hints.Add(("C", "Claim reward", () => Cues.Fire(p.Quest, p, "finished")));
        if (p.Done) hints.Add(("R", "Play again", () => { Workshop.StartOver(p); Following.Follow(p); OpenJournal(p.ItemId); }));
        if (together) more.Add(new("Leave the group", () => Confirm.Ask("Leave the group?", led ? "They go on without you. You can pick it up from here by yourself." : "They go on without you, and somebody else leads it.", "Leave", () => { Crew.Leave(); if (Workshop.Progress(p.ItemId) is { Done: false } own) Following.Follow(own); })));
        else if (!p.Done && !p.Test && p.ItemId.StartsWith("IT-")) more.Add(new("Play together", () => { Following.StopTest(); Following.Follow(p); Crew.Open(p, true); }));
        if (!p.Done && p.Step > 0 && !led) more.Add(new("Step back", () => { p.Cleared.Remove(p.Step - 1); p.Step--; Cfg.Save(); if (Crew.Shares(p)) Crew.Step(p.Step + 1, p.Step); }));
        if (Roles.Wanted(p.ItemId) is { } modded) more.Add(new(modded ? "See without mods" : "Download mods", () => { if (modded) Confirm.Ask("See them without mods?", $"What was downloaded for this quest is deleted from your PC ({PartsWindow.Size(Roles.Kept(p.ItemId))}). Your own mods aren't touched.", "Delete", () => { Roles.Delete(p.ItemId); Roles.Refuse(p.ItemId, p.Quest!.Name); }); else Roles.Change(p.ItemId, p.Quest!.Name); }));
        else if (Roles.Kept(p.ItemId) is > 0 and var had) more.Add(new("Delete its mods", () => Confirm.Ask("Delete this quest's mods?", $"{PartsWindow.Size(had)} that was downloaded for it goes from your PC. Your own mods aren't touched.", "Delete", () => Roles.Delete(p.ItemId))));
        if (Saves.Can(p)) more.Add(new("Load a save", () => PickSave(p.Quest!, null, p)));
        if (!led) more.Add(new(p.Done ? "Remove from Journal" : "Abandon", () => Confirm.Ask(p.Done ? $"Remove {p.Quest.Name}?" : together ? $"Abandon {p.Quest.Name} for everyone?" : $"Abandon {p.Quest.Name}?", p.Done ? "It's taken out of your Journal." : together ? "It's over for everyone on it with you, and their progress is forgotten too." : "Your progress is forgotten.", p.Done ? "Remove" : "Abandon", () => Workshop.Abandon(p)), Danger: true, Gap: true));
        Hints(pMin, max, more, hints.ToArray());
    }

    /// <summary>Who's on it with you, who's leading, and anybody who's asked to come along.</summary>
    private void Together(float w)
    {
        if (Crew.Now is not { } n) return;
        var at = ImGui.GetCursorScreenPos();
        var y = at.Y;
        using (Use(Small))
        {
            Text(new Vector2(at.X, y + 4 * S), "With you", Aqua);
            if (Pill("crewcode", n.Code, new Vector2(at.X + 84 * S, y), out var e)) { ImGui.SetClipboardText(n.Code); Ses.Note("Copied. Anyone you give it to can join you from Play quests."); }
            Text(new Vector2(e + 10 * S, y + 4 * S), "Copy the group's code", Soft);
        }
        y += 34 * S;
        foreach (var p in n.People.Where(p => p.Asks))
        {
            using (Use(Small)) Text(new Vector2(at.X + 14 * S, y + 4 * S), Fit($"{p.Display} wants to join", w - 180 * S), Gold);
            if (Pill($"crewy{p.Id}", "Let them in", new Vector2(at.X + w - 160 * S, y), out var e)) Crew.Admit(p.Id, true);
            if (Pill($"crewn{p.Id}", "No", new Vector2(e + 8 * S, y), out _)) Crew.Admit(p.Id, false);
            y += 34 * S;
        }
        var all = n.People.Where(p => !p.Asks).Concat(n.Guests).ToList();
        var leads = all.Where(p => p.PartyLead).ToList();
        // party by party once it's been organised, and otherwise just everyone
        foreach (var l in leads) y = Party(all, l, Disguise.Of(l.Display) + "'s party", [l, .. all.Where(p => p.Team == l.Id)], at.X, y, w);
        var rest = all.Where(p => !p.PartyLead && leads.All(l => l.Id != p.Team)).OrderByDescending(p => p.Lead).ToList();
        if (rest.Count > 0) y = Party(all, null, leads.Count > 0 ? "Not in a party yet" : "", rest, at.X, y, w);
        if (Crew.Lead)
        {
            y += 4 * S;
            using (Use(Small)) Text(new Vector2(at.X, y + 5 * S), "Invite", Aqua);
            Options.PushFieldStyle();
            crewName = Field("crewname", crewName, 60, new Vector2(at.X + 58 * S, y), Math.Min(210 * S, w - 330 * S), "Name@World");
            Options.PopFieldStyle();
            var ix = at.X + 66 * S + Math.Min(210 * S, w - 330 * S);
            var who = crewName.Split('@', 2, StringSplitOptions.TrimEntries);
            void Ask(bool lead) { if (who.Length == 2 && who[0] != "" && who[1] != "") { Crew.Invite(who[0], who[1], lead); crewName = ""; } else Ses.Note("Type it like Name@World.", true); }
            if (Pill("crewinv", "Invite", new Vector2(ix, y), out ix)) Ask(false);
            if (Pill("crewinvl", "As party lead", new Vector2(ix + 6 * S, y), out ix)) Ask(true);
            if (Pill("crewbonds", "Bonds", new Vector2(ix + 6 * S, y), out _)) ImGui.OpenPopup("##crewbonds");
            if (ImGui.BeginPopup("##crewbonds"))
            {
                Story.EnsureBonds();
                var bonds = (Story.Bonds ?? []).Where(k => k.Status == "accepted" && all.All(p => p.Name != k.Name || p.World != k.World)).ToList();
                if (bonds.Count == 0) UText(Soft, "Nobody left to ask.");
                foreach (var k in bonds) if (ImGui.Selectable($"{Disguise.Of(k.Name)}##{k.Id}")) crewName = $"{k.Name}@{k.World}";
                ImGui.EndPopup();
            }
            y += 36 * S;
        }
        ImGui.SetCursorScreenPos(at);
        ImGui.Dummy(new Vector2(w, y - at.Y + 10 * S));
    }

    private string crewName = "";

    /// <summary>One party of a group: who's here, who's coming, and who hasn't said. Whoever leads the quest can move people about.</summary>
    private float Party(List<CrewPerson> all, CrewPerson? lead, string title, List<CrewPerson> who, float x, float y, float w)
    {
        if (title != "")
        {
            using (Use(Small)) { Text(new Vector2(x + 6 * S, y), Fit(title, w - 80 * S), Teal); if (lead != null) TextRight(new Vector2(x + w - 6 * S, y), $"{who.Count(p => p.Says == "")} here of {who.Count}", Soft); }
            y += 21 * S;
        }
        var cols = who.Count > 8 ? 3 : 2;
        var cw = (w - 14 * S) / cols;
        for (var i = 0; i < who.Count; i++)
        {
            var p = who[i];
            var a = new Vector2(x + 14 * S + i % cols * cw, y + i / cols * 24 * S);
            var size = new Vector2(cw - 8 * S, 22 * S);
            if (p.Lead) Marks.Draw(Marks.Mark.Feather, a + new Vector2(7, 10) * S, 8 * S, corner: false);
            else if (p.PartyLead) Marks.Draw(Marks.Mark.Helm, a + new Vector2(7, 10) * S, 8 * S, corner: false);
            else Diamond(a + new Vector2(7, 10) * S, 4, p.Says switch { "yes" => Gold, "invite" => Orange, "no" => Dim, _ => p.Here ? Green : Dim });
            using (Use(Small)) Text(a + new Vector2(22, 1) * S, Fit(Disguise.Of(p.Display) + p.Says switch { "yes" => ", coming", "invite" => ", asked", "no" => ", can't", _ => "" }, size.X - 24 * S), p.Says != "" || !p.Here ? Soft : p.Lead ? Gold : White);
            if (!Crew.Lead) continue;
            RightClickMenu(a, a + size, p.Display, () =>
            {
                var m = new List<MenuItem> { new(p.PartyLead ? "Not a party lead" : "Make party lead", () => Crew.Mark(p.Id, !p.PartyLead)) };
                if (!p.PartyLead) foreach (var l in all.Where(l => l.PartyLead && l.Id != p.Team)) m.Add(new($"Put in {l.Display}'s party", () => Crew.Put(p.Id, l.Id)));
                if (p.Team != 0) m.Add(new("Take out of that party", () => Crew.Put(p.Id, 0)));
                if (p.Says == "" && !p.You) m.Add(new("Let them lead the quest", () => Crew.HandOver(p.Id), Gap: true));
                if (p.Says == "no") m.Add(new("Ask again", () => Crew.Invite(p.Name, p.World, p.PartyLead), Gap: true));
                if (!p.You) m.Add(new(p.Says == "" ? "Remove" : "Take back the invite", () => Crew.Remove(p.Id), Danger: true, Gap: p.Says is "yes" or "invite"));
                return m;
            });
        }
        return y + ((who.Count + cols - 1) / cols) * 24 * S + 6 * S;
    }

    private void QuestDetail(Vector2 pMin, Vector2 pMax, QuestProgress p)
    {
        var it = p.Quest!;
        var d = it.Data;
        var x = pMin.X + 30 * S;
        var right = pMax.X - 30 * S;
        using (Use(Blitz.Title)) Text(new Vector2(x, pMin.Y + 18 * S), Fit(it.Name, right - x), Gold);
        using (Use(Small))
            TextRight(new Vector2(right, pMin.Y + 28 * S), p.Done ? "Completed" : $"{(Following.Is(p) ? "" : "Paused, ")}{(Following.Is(p) ? "Step" : "step")} {p.Step + 1} of {d.Steps.Count}", p.Done ? Green : Following.Is(p) ? Aqua : Orange);
        VioletLine(x - 4 * S, right, pMin.Y + 60 * S);

        ImGui.SetCursorScreenPos(new Vector2(x, pMin.Y + 74 * S));
        if (Blitz.BeginChild("##questdetail", new Vector2(right - x, pMax.Y - pMin.Y - 90 * S)))
        {
            Blitz.TextScale(Blitz.Fs);
            var w = ImGui.GetContentRegionAvail().X - 10 * S;
            using (Use(Body))
            {
                Blitz.TextScale(Blitz.Fs * Cfg.ReadingScale / 1.25f);
                ImGui.PushTextWrapPos(w);
                if (Crew.Shares(p)) Together(w);
                if (Workshop.Runs(p) > 0) UText(Green, Workshop.RunsText(p));
                if (d.Campaign != "") UText(Aqua, d.Chapter > 0 ? $"{d.Campaign}, Chapter {d.Chapter}" : d.Campaign);
                if (d.Summary != "") UText(White, Workshop.Fill(d.Summary));
                if (it.Maker != "") ImGui.TextColored(Dim, Disguise.Of($"From {it.Maker} @ {it.MakerWorld}"));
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
                        Blitz.TextScale(Blitz.Fs);
                        if (current) Diamond(new Vector2(pos.X + 14 * S, pos.Y + 12 * S), 7, Gold);
                        else Diamond(new Vector2(pos.X + 14 * S, pos.Y + 12 * S), 5, Green);
                        ImGui.SetCursorScreenPos(new Vector2(pos.X + 46 * S, pos.Y));
                        ImGui.TextColored(current ? White : Soft, Workshop.Fill(st.Title == "" ? $"Step {i + 1}" : st.Title));
                    }
                    Blitz.TextScale(Blitz.Fs * Cfg.ReadingScale / 1.25f);
                    if (current)
                    {
                        ImGui.Indent(46 * S);
                        if (st.Text != "") Markup(Cues.Shape(st.Text, it), White);
                        if (Workshop.GoalText(st.Goal) is { Length: > 0 } goal) UText(Aqua, goal);
                        if (st.Optional) UText(Soft, "You can leave this one out.");
                        if (st.Goal?.Kind == "battle" && st.Fight?.Posts is 0 or 2) UText(st.Fight!.Posts == 2 ? Gold : Soft, CombatConfig.Posting[st.Fight.Posts]);
                        if (st.Goal?.Kind == "battle" && !Following.Is(p)) UText(Orange, "It's paused. Resume it for its battle to start.");
                        if (st.Goal?.Kind == "battle" && !Cfg.Combat.On) UText(Orange, "Battles are switched off in Settings, so you can skip it.");
                        if (Following.Is(p) && Following.Left is { } mins) UText(Orange, $"{Math.Ceiling(mins):0} min left.");
                        if (st.Hint != "") ImGui.TextColored(Teal, "Hint: " + Workshop.Fill(st.Hint));
                        if (st.Dialogue.Count > 0) ImGui.TextColored(Gold, "Press Talk to hear what they have to say.");
                        ImGui.Unindent(46 * S);
                    }
                    ImGui.Dummy(new Vector2(1, 8 * S));
                }
                if (Workshop.RewardText(d) is { Length: > 0 } rw) { ImGui.Dummy(new Vector2(1, 6 * S)); UText(Gold, "Reward: " + Workshop.Fill(rw) + (p.Due ? " (waiting for you)" : "")); }
                ImGui.PopTextWrapPos();
            }
        }
        Blitz.EndChild();
    }
}
