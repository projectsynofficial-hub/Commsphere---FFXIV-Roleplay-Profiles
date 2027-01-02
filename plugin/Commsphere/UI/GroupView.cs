using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// A group's own page, full window: a Free Company or a Blitzball team. Across the top its banner, logo and name;
/// below that About, Members, Board and Blitzball. Laid out like the Blitzball team screens: panes with thin aqua
/// edges over the water, the group's emblem faint behind everything, and on Members the roster on the left with
/// whoever's picked on the right.
/// </summary>
public sealed partial class MainWindow
{
    private bool GroupOpen => Page == Page.Directory && dirTab == 2 && teamSel != null && teamEdit == null;

    private enum GroupTab { About, Members, Board, Blitzball }
    private GroupTab groupTab;
    private string groupShown = "";
    private long memberPick = -1;
    private int memberStep;                         // Up / Down, taken from the game in TakeKeys
    private string inviteName = "", joinNote = "";
    private int joinAs;
    private string memberTitle = "";

    private void GroupScreen(Vector2 min, Vector2 max, float top)
    {
        var t = teamSel!;
        var x0 = min.X + 40 * S;
        var x1 = max.X - 40 * S;
        var bottom = max.Y - 74 * S;
        if (groupShown != t.Id)
        {
            (groupShown, groupTab, memberPick) = (t.Id, GroupTab.About, -1);
            FreshCrest(t);
        }

        var y = GroupTabs(t, x0, x1, top - 14 * S) + 10 * S;
        HelpStrip(x0, x1, y, groupTab switch
        {
            GroupTab.Members => t.Kind == "blitzball" ? "View the team." : "View members.",
            GroupTab.Board => $"What {t.Name} has on the board.",
            GroupTab.Blitzball => t.Kind == "blitzball" ? "Matches." : "Blitzball teams.",
            _ => t.Kind == "blitzball" ? "View team info." : "View Free Company info.",
        });
        y = GroupHeader(t, x0, x1, y) + 12 * S;

        // its emblem behind the page, the way the Blitzball menus have theirs
        var ws = Math.Min(bottom - y, 460 * S);
        Emblem2(t, new Vector2((x0 + x1 - ws) / 2, y + (bottom - y - ws) / 2), ws, 0.07f);

        switch (groupTab)
        {
            case GroupTab.Members: GroupMembers(t, x0, x1, y, bottom); break;
            case GroupTab.Board: GroupBoard(t, x0, x1, y, bottom); break;
            case GroupTab.Blitzball: GroupBlitz(t, x0, x1, y, bottom); break;
            default: GroupAbout(t, x0, x1, y, bottom); break;
        }
        memberStep = 0;

        GroupHints(t, x0, max);
        InvitePopup(t);
        JoinPopup(t);
        MemberPopup(t);
        AddMePopup(t);
        TeamReportPopup(t);
        MatchPopup(t);
    }

    // ---------- the top ----------

    private float GroupTabs(Team t, float x0, float x1, float y)
    {
        var asking = t.Lead ? t.Asks.Count(a => a.Kind == "ask") : 0;
        string[] names = ["About", $"Members  {t.Roster.Count}{(asking > 0 ? $"  (+{asking})" : "")}", $"Board{(t.Posts.Count > 0 ? $"  {t.Posts.Count}" : "")}", t.Kind == "blitzball" ? "Matches" : "Blitzball"];
        if (pageStep != 0 && !Confirm.IsOpen)
        {
            groupTab = (GroupTab)(((int)groupTab + pageStep + names.Length) % names.Length);
            Sfx.Request(Sfx.Kind.Move);
        }
        pageStep = 0;
        var h = 34 * S;
        BlueBar(new Vector2(x0, y), new Vector2(x1, y + h));
        var w = (x1 - x0 - 16 * S) / names.Length;
        using (Use(Menu))
            for (var i = 0; i < names.Length; i++)
            {
                var a = new Vector2(x0 + 8 * S + i * w, y + 5 * S);
                var b = a + new Vector2(w - 6 * S, h - 10 * S);
                var (clicked, hov) = Hit($"##gtab{i}", a, b - a);
                var sel = (int)groupTab == i;
                if (sel)
                {
                    DL.AddRectFilled(a, b, U(Gold));
                    DL.AddRect(a, b, U(1f, 0.95f, 0.7f, 1f), 0, ImDrawFlags.None, 1.2f * S);
                }
                else if (hov) DL.AddRect(a, b, U(Gold), 0, ImDrawFlags.None, 1.4f * S);
                var ts = Measure(names[i]);
                Text((a + b) / 2 - ts / 2, names[i], sel ? new Vector4(0.25f, 0.14f, 0.02f, 1f) : i == 1 && asking > 0 ? Gold : White);
                if (clicked && !sel) { groupTab = (GroupTab)i; Sfx.Request(Sfx.Kind.Move); }
            }
        return y + h;
    }

    private static string ServerImage(string path) => path.StartsWith("/img/") ? Plugin.Config.ServerUrl.Trim().TrimEnd('/') + path : "";

    private float GroupHeader(Team t, float x0, float x1, float y)
    {
        var c1 = FromHex(t.Color1, Aqua);
        var c2 = FromHex(t.Color2, Gold);
        var banner = ImageCache.Get(ServerImage(t.Banner));
        var h = (t.Banner != "" ? 220 : 122) * S;
        var wide = banner != null && (float)banner.Width / banner.Height >= 5f;   // cut to fill the header; anything else shows whole
        var (a, b) = (new Vector2(x0, y), new Vector2(x1, y + h));
        // their first colour, going into the navy
        var tint = new Vector4(c1.X * 0.45f, c1.Y * 0.45f, c1.Z * 0.45f, 0.85f);
        var navy = new Vector4(0.02f, 0.08f, 0.24f, 0.85f);
        DL.AddRectFilledMultiColor(a, b, U(tint), U(navy), U(navy), U(tint));
        if (banner != null && wide)
        {
            // fills the strip, whatever shape the picture is
            var (iw, ih) = ((float)banner.Width, (float)banner.Height);
            var want = (x1 - x0) / h;
            var (uw, uh) = iw / ih > want ? (want * ih / iw, 1f) : (1f, iw / ih / want);
            DL.AddImage(banner.Handle, a, b, new Vector2((1 - uw) / 2, (1 - uh) / 2), new Vector2((1 + uw) / 2, (1 + uh) / 2), U(1, 1, 1, 1));
            var mid = b.Y - 118 * S;
            var (clear, dark) = (U(0.01f, 0.04f, 0.14f, 0f), U(0.01f, 0.04f, 0.14f, 0.92f));
            DL.AddRectFilledMultiColor(new Vector2(a.X, mid), b, clear, clear, dark, dark);
        }
        DL.AddRect(a, b, U(BarEdge with { W = 0.8f }), 0, ImDrawFlags.None, 1.4f * S);
        DL.AddRectFilled(new Vector2(a.X, b.Y - 3 * S), b, U(c2));

        var es = 96 * S;
        var ep = new Vector2(x0 + 16 * S, b.Y - es - 13 * S);
        Emblem2(t, ep, es, 1f);
        var hx = ep.X + es + 20 * S;
        var hy = b.Y - 112 * S;
        using (Use(Small))
            Text(new Vector2(hx, hy), TeamLabels.TypeLine(t).ToUpperInvariant() + (t.Tag != "" ? $"   <{t.Tag}>" : ""), Teal);
        using (Use(Blitz.Title))
            Text(new Vector2(hx, hy + 20 * S), Fit(t.Name, x1 - hx - 260 * S), White);
        if (t.ParentId != null && t.ParentName != "")
            using (Use(Small))
            {
                var label = $"Part of {t.ParentName}  >";
                var (pc, ph) = Hit($"##parent{t.Id}", new Vector2(hx, hy + 60 * S), Measure(label) + new Vector2(6 * S, 4 * S));
                Text(new Vector2(hx, hy + 60 * S), label, ph ? Gold : Aqua);
                if (pc) OpenTeam(t.ParentId);
            }
        if (t.Motto != "")
            using (Use(Small))
                Text(new Vector2(hx, hy + (t.ParentId != null && t.ParentName != "" ? 80 : 62) * S), Fit(t.Motto, x1 - hx - 260 * S), Soft);

        if (banner != null && !wide)
        {
            // the whole picture, in the room between the name and what's on the right
            float nw;
            using (Use(Blitz.Title)) nw = Measure(t.Name).X;
            using (Use(Small)) nw = Math.Max(nw, Measure(t.Motto).X);
            var left = hx + Math.Min(nw, x1 - hx - 260 * S) + 24 * S;
            var right = x1 - (t.Kind == "blitzball" ? 230 : 150) * S;
            var k = Math.Min((right - left) / banner.Width, (h - 20 * S) / banner.Height);
            if (k > 0)
            {
                var sz = new Vector2(banner.Width, banner.Height) * k;
                // in the middle of the page when it fits there
                var bx = Math.Clamp((x0 + x1 - sz.X) / 2, left, Math.Max(left, right - sz.X));
                var at = new Vector2(bx, y + (h - 3 * S - sz.Y) / 2);
                DL.AddImage(banner.Handle, at, at + sz, Vector2.Zero, Vector2.One, U(1, 1, 1, 1));
            }
        }

        // on the right: what matters if you're thinking of walking in
        var rx = x1 - 20 * S;
        using (Use(Small))
        {
            var ry = hy;
            if (t.Recruiting) { TextRight(new Vector2(rx, ry), "RECRUITING", Gold); ry += 20 * S; }
            if (t.Adult) { TextRight(new Vector2(rx, ry), "18+", Red); ry += 20 * S; }
        }
        if (t.Kind == "blitzball")
            foreach (var (label, v) in new[] { ("D", t.Draws), ("L", t.Losses), ("W", t.Wins) })
            {
                using (Use(Small)) TextRight(new Vector2(rx, hy + 66 * S), label, Teal);
                using (Use(Num)) TextRight(new Vector2(rx - 16 * S, hy + 54 * S), v.ToString(), Orange);
                rx -= 66 * S;
            }
        else
        {
            var on = t.Roster.Count(m => m.Online);
            using (Use(Small)) TextRight(new Vector2(rx, hy + 66 * S), "online", Teal);
            float ow;
            using (Use(Small)) ow = Measure("online").X;
            using (Use(Num)) TextRight(new Vector2(rx - ow - 8 * S, hy + 54 * S), on.ToString(), Orange);
        }
        return b.Y;
    }

    /// <summary>
    /// What stands for the group: its own logo, else its Free Company's crest from the Lodestone, else the icon on its
    /// colours. The whole picture always shows, whatever shape it is. Alpha under 1 is for the faint one behind the page.
    /// </summary>
    private static void Emblem2(Team t, Vector2 p, float size, float alpha)
    {
        var tint = U(1, 1, 1, alpha);
        var url = ServerImage(t.Logo);
        if (url != "")
        {
            var full = ImageCache.Get(url);
            if (full == null || full.Width < 1) return;
            var k = Math.Min(size / full.Width, size / full.Height);
            var sz = new Vector2(full.Width, full.Height) * k;
            var tex = alpha < 1f ? full : ImageCache.GetSmall(url, (int)sz.X, (int)sz.Y) ?? full;
            var at = p + (new Vector2(size) - sz) / 2;
            DL.AddImage(tex.Handle, at, at + sz, Vector2.Zero, Vector2.One, tint);
            return;
        }
        if (!t.Emblem && t.Crest.Count > 0)
        {
            foreach (var layer in t.Crest)
                if (ImageCache.Get(layer) is { } tex)
                    DL.AddImage(tex.Handle, p, p + new Vector2(size), Vector2.Zero, Vector2.One, tint);
            return;
        }
        if (alpha < 1f) return;   // a plain square behind the page would only be in the way
        DL.AddRectFilled(p, p + new Vector2(size), U(FromHex(t.Color2, Gold)));
        DL.AddRectFilled(p + new Vector2(4 * S), p + new Vector2(size - 4 * S), U(FromHex(t.Color1, Aqua)));
        if (t.Icon > 0) GameIcon(t.Icon, p + new Vector2(size * 0.12f), size * 0.76f);
    }

    /// <summary>On your own page: the crest again from the Lodestone every few days, in case it changed.</summary>
    private void FreshCrest(Team t)
    {
        if (!t.Mine || t.Kind != "fc" || t.Logo != "" || t.Emblem || !t.Roster.Any(m => m.Me)) return;
        if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - t.CrestAt < 3L * 24 * 3600 * 1000) return;
        Ses.Act(api => api.ReadCrest(t.Id), r => { if (teamSel?.Id == r.Id) teamSel = r; });
    }

    /// <summary>A pane like the Blitzball menus': dark water with a thin aqua edge.</summary>
    private static void Pane(Vector2 a, Vector2 b, string title = "")
    {
        DL.AddRectFilledMultiColor(a, b, U(0.01f, 0.07f, 0.24f, 0.55f), U(0.01f, 0.07f, 0.24f, 0.55f), U(0.01f, 0.13f, 0.26f, 0.45f), U(0.01f, 0.13f, 0.26f, 0.45f));
        DL.AddRect(a, b, U(0.16f, 0.72f, 0.84f, 0.85f), 0, ImDrawFlags.None, 1.6f * S);
        if (title != "") using (Use(Menu)) Text(a + new Vector2(16, 9) * S, title, Gold);
    }

    /// <summary>A pane of writing that scrolls when there's more than fits.</summary>
    private static void TextPane(string id, Vector2 a, Vector2 b, string title, string text)
    {
        Pane(a, b, title);
        ImGui.SetCursorScreenPos(a + new Vector2(16, 40) * S);
        Options.PushFieldStyle();
        if (ImGui.BeginChild(id, b - a - new Vector2(24, 50) * S))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            ImGui.PushTextWrapPos(b.X - a.X - 44 * S);
            UText(White, text);
            ImGui.PopTextWrapPos();
        }
        ImGui.EndChild();
        Options.PopFieldStyle();
    }

    // ---------- About ----------

    private void GroupAbout(Team t, float x0, float x1, float y, float bottom)
    {
        var gap = 12 * S;
        var side = 380 * S;
        var lx = x0 + side;

        // where, when, who: what you need before walking in
        var facts = new List<(string Label, string Value, Action? Do)>();
        if (t.Base != "") facts.Add(("Base", t.Base, null));
        if (t.World != "") facts.Add(("World", t.World, null));
        if (t.Hours != "") facts.Add(("Open", t.Hours, null));
        var fh = 46 * S + facts.Count * 27 * S + 8 * S;
        var leads = t.Roster.Where(m => m.Role == "captain").Take(5).ToList();
        if (leads.Count > 0) fh += leads.Count * 27 * S;
        if (t.Link != "") fh += 27 * S;
        Pane(new Vector2(x0, y), new Vector2(lx, y + fh), t.Kind == "blitzball" ? "The team" : "The company");
        var fy = y + 42 * S;
        foreach (var (label, value, _) in facts)
        {
            using (Use(Small)) Text(new Vector2(x0 + 16 * S, fy + 3 * S), label, Teal);
            var shown = Fit(value, side - 110 * S);
            Text(new Vector2(x0 + 92 * S, fy), shown, White);
            if (shown != value && ImGui.IsMouseHoveringRect(new Vector2(x0, fy), new Vector2(lx, fy + 26 * S))) ImGui.SetTooltip(value);
            fy += 27 * S;
        }
        for (var i = 0; i < leads.Count; i++)
        {
            var m = leads[i];
            if (i == 0) using (Use(Small)) Text(new Vector2(x0 + 16 * S, fy + 3 * S), t.Kind == "blitzball" ? "Captain" : "Led by", Teal);
            var (clicked, hov) = Hit($"##glead{m.Id}", new Vector2(x0 + 88 * S, fy), new Vector2(side - 104 * S, 26 * S));
            Text(new Vector2(x0 + 92 * S, fy), Fit(m.Shown, side - 190 * S), hov ? Gold : White);
            using (Use(Small)) TextRight(new Vector2(lx - 16 * S, fy + 3 * S), StatusWord(m), StatusColour(m));
            if (clicked) MemberProfile(m.Name, m.World);
            fy += 27 * S;
        }
        if (t.Link != "")
        {
            using (Use(Small)) Text(new Vector2(x0 + 16 * S, fy + 3 * S), "Link", Teal);
            var (clicked, hov) = Hit("##glink", new Vector2(x0 + 88 * S, fy), new Vector2(side - 104 * S, 26 * S));
            Text(new Vector2(x0 + 92 * S, fy), Fit(t.Link.Replace("https://", ""), side - 110 * S), hov ? Gold : Aqua);
            if (hov) ImGui.SetTooltip(t.Link + "\nClick to copy it.");
            if (clicked) { ImGui.SetClipboardText(t.Link); Ses.Note("Link copied."); }
        }

        // joining
        var jy = y + fh + gap;
        var join = t.Join != "" ? t.Join : t.Recruiting ? "They're looking for people." : "They haven't said how to join.";
        TextPane("##gjoin", new Vector2(x0, jy), new Vector2(lx, bottom), "Joining", join);

        // the story on the right, with what people say and the OOC notes under it when there are any
        var rx = lx + gap;
        var low = t.Known != "" || t.Ooc != "";
        var ay = low ? y + (bottom - y) * 0.58f : bottom;
        TextPane("##gabout", new Vector2(rx, y), new Vector2(x1, ay), "About", t.About != "" ? t.About : "Nothing written yet.");
        if (!low) return;
        ay += gap;
        var both = t.Known != "" && t.Ooc != "";
        var midX = both ? (rx + x1 - gap) / 2 : x1;
        if (t.Known != "") TextPane("##gknown", new Vector2(rx, ay), new Vector2(midX, bottom), "What people say", t.Known);
        if (t.Ooc != "") TextPane("##gooc", new Vector2(both ? midX + gap : rx, ay), new Vector2(x1, bottom), "Out of Character", t.Ooc);
    }

    private static string StatusWord(TeamMember m) => !m.Online ? "Offline" : m.Ic == 1 ? "IC" : "OOC";
    private static Vector4 StatusColour(TeamMember m) => !m.Online ? Soft with { W = 0.6f } : m.Ic == 1 ? Green : White;

    /// <summary>Someone's profile, with Back coming back to this page.</summary>
    private void MemberProfile(string name, string world, Show section = Show.About)
    {
        Sfx.Request(Sfx.Kind.Open);
        ShowPlayer(name, world, section);
        profileReturn = Page.Directory;
    }

    // ---------- Members ----------

    private static string RankName(Team t, TeamMember m) =>
        t.Kind == "blitzball" && m.Position != "" ? m.Position : t.Ranks.FirstOrDefault(r => r.Id == m.Rank)?.Name ?? "";

    /// <summary>In the order of the group's own ranks (or positions), then whoever runs it, then by name.</summary>
    private static List<TeamMember> InOrder(Team t)
    {
        int Place(TeamMember m)
        {
            var i = t.Kind == "blitzball" ? Array.IndexOf(TeamLabels.Positions, m.Position) : t.Ranks.FindIndex(r => r.Id == m.Rank) + 1;
            return i <= 0 ? 999 : i;
        }
        return t.Roster.OrderBy(Place).ThenByDescending(m => m.Role == "captain").ThenBy(m => m.Shown, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void GroupMembers(Team t, float x0, float x1, float y, float bottom)
    {
        var gap = 12 * S;
        var lw = (x1 - x0) * 0.46f;
        var (a, b) = (new Vector2(x0, y), new Vector2(x0 + lw, bottom));
        Pane(a, b);
        var list = InOrder(t);
        if (list.Count > 0 && list.All(m => m.Id != memberPick)) memberPick = list[0].Id;
        var at = list.FindIndex(m => m.Id == memberPick);
        var moved = false;
        if (memberStep != 0 && list.Count > 0 && !Confirm.IsOpen)
        {
            at = (at + memberStep + list.Count) % list.Count;
            memberPick = list[at].Id;
            moved = true;
            Sfx.Request(Sfx.Kind.Move);
        }

        var rankX = x0 + 34 * S;
        var nameX = x0 + (t.Kind == "blitzball" ? 100 : 176) * S;
        using (Use(Small))
        {
            Text(new Vector2(rankX, y + 10 * S), t.Kind == "blitzball" ? "Pos" : "Rank", Teal);
            Text(new Vector2(nameX, y + 10 * S), "Name", Teal);
            TextRight(new Vector2(b.X - 24 * S, y + 10 * S), "Status", Teal);
        }
        RowLine(a.X + 10 * S, b.X - 10 * S, y + 32 * S);

        ImGui.SetCursorScreenPos(new Vector2(x0 + 6 * S, y + 36 * S));
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##gmembers", new Vector2(lw - 12 * S, bottom - y - 44 * S)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var ry = ImGui.GetCursorScreenPos().Y;
            var h = 32 * S;
            // people waiting for an answer come first, for whoever runs it
            foreach (var ask in t.Asks.Where(k => k.Kind == "ask" || t.Lead).OrderBy(k => k.Kind == "ask" ? 0 : 1))
            {
                AskRow(t, ask, x0 + 12 * S, b.X - 20 * S, ry, nameX, rankX);
                ry += h + 2 * S;
            }
            foreach (var m in list)
            {
                var (ra, rb) = (new Vector2(x0 + 26 * S, ry), new Vector2(b.X - 20 * S, ry + h));
                var sel = m.Id == memberPick;
                var (clicked, hov) = Hit($"##gm{m.Id}", ra, rb - ra);
                if (sel)
                {
                    GlowBar(ra, rb);
                    Cursor(new Vector2(ra.X - 16 * S, ry + h / 2));
                    if (moved) ImGui.SetScrollHereY(0.5f);
                }
                else if (hov) DL.AddRect(ra, rb, U(Gold with { W = 0.6f }), 0, ImDrawFlags.None, 1.4f * S);
                using (Use(Small)) Text(new Vector2(rankX, ry + 8 * S), Fit(RankName(t, m), nameX - rankX - 10 * S), Orange);
                using (Use(Menu)) Text(new Vector2(nameX, ry + 4 * S), Fit(m.Shown, rb.X - nameX - 80 * S), sel ? White : m.Online ? White : White with { W = 0.6f });
                using (Use(Small)) TextRight(new Vector2(rb.X - 6 * S, ry + 8 * S), StatusWord(m), StatusColour(m));
                if (clicked)
                {
                    if (sel) MemberProfile(m.Name, m.World);
                    else { memberPick = m.Id; Sfx.Request(Sfx.Kind.Move); }
                }
                if (hov && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) memberPick = m.Id;
                RightClickMenu(ra, rb, m.Shown, () => MemberMenu(t, m));
                ry += h + 2 * S;
            }
            if (t.Roster.Count == 0) ImGui.TextColored(Soft, "Nobody yet.");
            ImGui.SetCursorScreenPos(new Vector2(x0 + 12 * S, ry));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();
        Options.PopFieldStyle();

        var pick = list.FirstOrDefault(m => m.Id == memberPick);
        MemberCard(t, pick, new Vector2(b.X + gap, y), new Vector2(x1, bottom), at, list.Count);
    }

    private void AskRow(Team t, TeamAsk ask, float left, float right, float y, float nameX, float rankX)
    {
        var h = 32 * S;
        DL.AddRectFilled(new Vector2(left, y), new Vector2(right, y + h), U(Gold with { W = 0.10f }));
        using (Use(Small)) Text(new Vector2(rankX, y + 8 * S), ask.Kind == "ask" ? "Asking" : "Invited", Gold);
        var answer = ask.Kind == "ask" ? t.Lead : ask.Me;
        var back = ask.Kind == "ask" ? ask.Me : t.Lead;
        var room = right - nameX - (answer ? 150 : back ? 90 : 10) * S;
        using (Use(Menu)) Text(new Vector2(nameX, y + 4 * S), Fit(ask.Display, room), White);
        if (ask.Message != "" && ImGui.IsMouseHoveringRect(new Vector2(nameX, y), new Vector2(nameX + room, y + h))) ImGui.SetTooltip($"\"{ask.Message}\"");
        var (clicked, _) = Hit($"##ask{ask.Id}", new Vector2(nameX, y), new Vector2(Math.Max(10 * S, room), h));
        if (clicked) MemberProfile(ask.Name, ask.World);
        void Answer(bool yes) => Ses.Act(api => api.AnswerAsk(t.Id, ask.Id, yes), r => { teamSel = r; Story.GroupAnswered(ask.Kind == "invite"); }, yes ? "On the roster." : "Answered.");
        var bx = right - (answer ? 140 : 82) * S;
        ImGui.SetCursorScreenPos(new Vector2(bx, y + 4 * S));
        if (answer)
        {
            if (Options.Btn($"Accept##ay{ask.Id}")) Answer(true);
            ImGui.SameLine();
            if (Options.Btn($"No##an{ask.Id}")) Answer(false);
        }
        else if (back && Options.Btn($"Take back##ab{ask.Id}")) Ses.Act(api => api.TakeBackAsk(t.Id, ask.Id), r => teamSel = r);
    }

    private List<MenuItem> MemberMenu(Team t, TeamMember m)
    {
        var l = new List<MenuItem> { new("Profile", () => MemberProfile(m.Name, m.World)) };
        if (t.Lead || m.Me) l.Add(new MenuItem(t.Lead ? "Rank and Title" : "My Title", () => AskMember(m)));
        if (t.Mine) l.Add(new MenuItem(m.Role == "captain" ? (t.Kind == "blitzball" ? "Not Captain" : "Not a Lead") : t.Kind == "blitzball" ? "Make Captain" : "Make a Lead",
            () => Ses.Act(api => api.SetMember(t.Id, m.Id, new { role = m.Role == "captain" ? "member" : "captain" }), r => teamSel = r)));
        if (m.Me || t.Mine || (t.Lead && m.Role != "captain"))
            l.Add(new MenuItem(m.Me ? "Leave" : "Remove", () => Confirm.Ask(m.Me ? $"Leave {t.Name}?" : $"Remove {m.Shown}?",
                m.Me ? "Your character comes off the roster. You can ask to join again later." : $"{m.Shown} comes off {t.Name}'s roster.",
                m.Me ? "Leave" : "Remove",
                () => Ses.Act(api => api.RemoveMember(t.Id, m.Id), _ => OpenTeam(t.Id), m.Me ? "You left." : "Removed.")), Danger: true));
        if (!m.Me)
        {
            var more = GameMenu.For(m.Name, m.World);
            for (var i = 0; i < more.Count; i++) l.Add(i == 0 ? more[i] with { Gap = true } : more[i]);
        }
        return l;
    }

    /// <summary>Whoever's picked: their picture, what they do here, and a few lines from their profile.</summary>
    private void MemberCard(Team t, TeamMember? m, Vector2 a, Vector2 b, int at, int count)
    {
        Pane(a, b);
        if (m == null) return;
        var prof = Plugin.Cache.Get(m.Name, m.World);
        var card = prof?.Card;
        if (card != null && IsMatureHidden(Configuration.Key(m.Name, m.World), card)) card = null;
        var x = a.X + 24 * S;
        var y = a.Y + 20 * S;
        var pic = new Vector2(168, 224) * S;
        CardPanel.Portrait(new Vector2(x, y), pic, prof != null ? ImageCache.PortraitUrl(prof.Status, card) : "", card);
        var (clicked, over) = Hit("##gmpic", new Vector2(x, y), pic);
        if (over) DL.AddRect(new Vector2(x, y) - new Vector2(6 * S), new Vector2(x, y) + pic + new Vector2(6 * S), U(Gold), 0, ImDrawFlags.None, 2 * S);
        if (clicked) MemberProfile(m.Name, m.World);

        var tx = x + pic.X + 28 * S;
        var room = b.X - tx - 20 * S;
        using (Use(Blitz.Title)) Text(new Vector2(tx, y - 4 * S), Fit(m.Shown, room - 70 * S), card != null ? FromHex(card.Characteristics.NameColor, White) : White);
        // step through them, like the game's team screens (Up and Down do the same)
        using (Use(Small)) TextRight(new Vector2(b.X - 20 * S, y + 6 * S), $"{at + 1} / {count}", Soft);
        var full = card?.Characteristics.FullTitle ?? "";
        if (full != "") using (Use(Small)) Text(new Vector2(tx, y + 34 * S), Fit(full, room), Soft);
        VioletLine(tx, b.X - 20 * S, y + 58 * S);

        var fy = y + 76 * S;
        void Fact(string label, string value, Vector4 col)
        {
            if (value.Trim() == "") return;
            using (Use(Small)) Text(new Vector2(tx, fy + 3 * S), label, Teal);
            Text(new Vector2(tx + 92 * S, fy), Fit(value, room - 96 * S), col);
            fy += 27 * S;
        }
        Fact(t.Kind == "blitzball" ? "Position" : "Rank", t.Kind == "blitzball" ? TeamLabels.PositionName(m.Position) : RankName(t, m), Orange);
        Fact("Title", m.Title, Orange);
        if (m.Role == "captain") Fact("", t.Kind == "blitzball" ? "Captain" : "Runs the page", Gold);
        Fact("Status", !m.Online ? "Offline" : m.Ic == 1 ? "In Character" : "Out of Character", StatusColour(m));
        if (card != null)
        {
            Fact("Race", card.Characteristics.Race, White);
            Fact("Job", card.Characteristics.Job, White);
        }
        if (m.Online && prof?.Status.Currently is { Length: > 0 } now) Fact("Currently", now, White);

        // At a Glance underneath: the quickest read on somebody
        var gy = Math.Max(fy, y + pic.Y) + 22 * S;
        if (card != null && card.Misc.Glances.Any(g => g.On && (g.Title != "" || g.Text != "")))
        {
            using (Use(Menu)) Text(new Vector2(x, gy), "At a Glance", Gold);
            ImGui.SetCursorScreenPos(new Vector2(x, gy + 30 * S));
            Options.PushFieldStyle();
            if (ImGui.BeginChild("##gmglance", new Vector2(b.X - x - 16 * S, Math.Max(40 * S, b.Y - gy - 44 * S))))
            {
                ImGui.SetWindowFontScale(Blitz.Fs);
                ImGui.PushTextWrapPos(b.X - x - 40 * S);
                foreach (var g in card.Misc.Glances.Where(g => g.On && (g.Title != "" || g.Text != "")))
                {
                    if (g.Title != "") UText(Aqua, g.Title);
                    if (g.Text != "") UText(White, g.Text);
                    ImGui.Dummy(new Vector2(1, 5 * S));
                }
                ImGui.PopTextWrapPos();
            }
            ImGui.EndChild();
            Options.PopFieldStyle();
        }
        else if (prof is { Found: true } && card == null)
            using (Use(Small)) Text(new Vector2(x, gy), "No profile to show.", Soft);
    }

    // ---------- Board, Blitzball ----------

    private void GroupBoard(Team t, float x0, float x1, float y, float bottom)
    {
        Pane(new Vector2(x0, y), new Vector2(x1, bottom));
        if (t.Posts.Count == 0)
        {
            Text(new Vector2(x0 + 24 * S, y + 22 * S), t.Mine ? "Nothing up. Posts and events you make for this group on the LFRP board show here." : "Nothing up right now.", Soft);
            return;
        }
        ImGui.SetCursorScreenPos(new Vector2(x0 + 14 * S, y + 12 * S));
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##gposts", new Vector2(x1 - x0 - 28 * S, bottom - y - 24 * S)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var ry = ImGui.GetCursorScreenPos().Y;
            foreach (var p in t.Posts)
            {
                var (a, b) = (new Vector2(x0 + 18 * S, ry), new Vector2(x1 - 32 * S, ry + 46 * S));
                var (clicked, hov) = Hit($"##gp{p.Id}", a, b - a);
                if (hov) GlowBar(a, b);
                using (Use(Small)) Text(a + new Vector2(8, 5) * S, p.Kind == "event" && p.Starts is long s ? EventTime(s) : p.When != "" ? p.When : BoardLabels.Kind(p.Kind), Orange);
                using (Use(Menu)) Text(a + new Vector2(8, 21) * S, Fit(p.Title, b.X - a.X - 260 * S), hov ? Gold : White);
                using (Use(Small)) TextRight(new Vector2(b.X - 8 * S, a.Y + 25 * S), Fit(p.Location != "" ? p.Location : Disguise.Home(p.World), 230 * S), Soft);
                RowLine(a.X, b.X, b.Y);
                if (clicked) { dirTab = 1; boardEdit = null; applicantsFor = null; pfSel = null; boardSel = p; Sfx.Request(Sfx.Kind.Open); }
                ry += 50 * S;
            }
            ImGui.SetCursorScreenPos(new Vector2(x0 + 18 * S, ry));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();
        Options.PopFieldStyle();
    }

    private void GroupBlitz(Team t, float x0, float x1, float y, float bottom)
    {
        Pane(new Vector2(x0, y), new Vector2(x1, bottom));
        if (t.Kind == "blitzball") { MatchRows(t, x0 + 24 * S, x1 - x0 - 40 * S, y + 16 * S); return; }
        if (t.SubTeams.Count == 0) { Text(new Vector2(x0 + 24 * S, y + 22 * S), "No Blitzball team.", Soft); return; }
        var ry = y + 16 * S;
        foreach (var st in t.SubTeams)
        {
            if (ry + 62 * S > bottom) break;
            var (a, b) = (new Vector2(x0 + 18 * S, ry), new Vector2(x1 - 18 * S, ry + 58 * S));
            var (clicked, hov) = Hit($"##gsub{st.Id}", a, b - a);
            if (hov) GlowBar(a, b);
            Emblem2(st, a + new Vector2(6, 6) * S, 46 * S, 1f);
            using (Use(Menu)) Text(a + new Vector2(68, 8) * S, st.Name, hov ? Gold : White);
            using (Use(Small)) Text(a + new Vector2(68, 34) * S, $"{st.Members} on the roster", Soft);
            var rx = b.X - 14 * S;
            foreach (var (label, v) in new[] { ("D", st.Draws), ("L", st.Losses), ("W", st.Wins) })
            {
                using (Use(Small)) TextRight(new Vector2(rx, a.Y + 26 * S), label, Teal);
                using (Use(Num)) TextRight(new Vector2(rx - 16 * S, a.Y + 14 * S), v.ToString(), Orange);
                rx -= 66 * S;
            }
            RowLine(a.X, b.X, b.Y);
            if (clicked) { Sfx.Request(Sfx.Kind.Open); OpenTeam(st.Id); }
            ry += 62 * S;
        }
    }

    // ---------- what you can do ----------

    private void GroupHints(Team t, float x0, Vector2 max)
    {
        var hints = new List<(string, string, Action)>();
        var invited = t.Asks.FirstOrDefault(k => k.Me && k.Kind == "invite");
        if (invited != null)
        {
            hints.Add(("Y", "Accept invite", () => Ses.Act(api => api.AnswerAsk(t.Id, invited.Id, true), r => { teamSel = r; Story.GroupAnswered(true); LoadMyTeams(); }, $"You're with {t.Name}.")));
            hints.Add(("N", "Decline", () => Ses.Act(api => api.AnswerAsk(t.Id, invited.Id, false), r => { teamSel = r; Story.GroupAnswered(true); LoadMyTeams(); }, "Declined.")));
        }
        if (t.Mine)
        {
            hints.Add(("E", "Edit", () => StartTeamEdit(t)));
        }
        if (t.Lead) hints.Add(("I", "Invite", () => { inviteName = ""; LoadFcMembers(); ImGui.OpenPopup("ginvite"); }));
        var free = (Ses.Me?.Characters ?? []).Where(c => t.Roster.All(r => r.Id != c.Id) && t.Asks.All(k => k.Id != c.Id)).ToList();
        if (free.Count > 0 && t.Mine) hints.Add(("J", "Add my character", () => ImGui.OpenPopup("teamaddme")));
        else if (free.Count > 0 && invited == null && !t.Roster.Any(r => r.Me))
            hints.Add(("J", "Ask to join", () => { joinNote = ""; joinAs = Math.Max(0, free.FindIndex(c => c.Id == Ses.Current?.Id)); ImGui.OpenPopup("gjoinpop"); }));
        if (t.Mine && t.Kind == "fc") hints.Add(("T", "+ Blitzball team", () => StartTeamEdit(null, t)));
        if (t.Kind == "blitzball" && RunsTeam(t)) hints.Add(("M", "+ Match", () => StartMatch(t, null)));
        if (t.Mine || t.Roster.Any(r => r.Me)) hints.Add(("K", t.Kind == "blitzball" ? "Team bank" : "FC bank", () => OpenBank(t.Id, t.Name)));
        if (!t.Mine) hints.Add(("R", "Report", () => ImGui.OpenPopup("teamreport")));
        hints.Add(("F", "Refresh", () => OpenTeam(t.Id)));
        if (t.Mine)
            hints.Add(("D", "Delete", () => Confirm.Ask($"Delete \"{t.Name}\"?",
                t.Kind == "fc" ? "This FC page and its roster are deleted. Its Blitzball teams and board posts stay up." : "This team and its roster are deleted. Its board posts stay up.",
                t.Kind == "fc" ? "Delete FC page" : "Delete team",
                () => Ses.Act(api => api.DeleteTeam(t.Id), _ => { teamSel = null; LoadTeams(false); LoadMyTeams(); }, t.Kind == "fc" ? "Free Company deleted." : "Team deleted."))));
        Hints(new Vector2(x0, 0), max, hints.ToArray());
    }

    private void JoinPopup(Team t)
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("gjoinpop"))
        {
            Options.VioletTitle($"Join {t.Name}");
            var free = (Ses.Me?.Characters ?? []).Where(c => t.Roster.All(r => r.Id != c.Id) && t.Asks.All(k => k.Id != c.Id)).ToList();
            joinAs = Math.Clamp(joinAs, 0, Math.Max(0, free.Count - 1));
            if (free.Count > 1) Options.Dropdown("##gjoinas", "As", ref joinAs, free.Select(c => $"{c.Name} @ {c.World}").ToArray(), 340 * S);
            ImGui.SetNextItemWidth(340 * S);
            ImGui.InputTextWithHint("##gjoinnote", "A word to whoever runs it (optional)", ref joinNote, 200);
            if (free.Count > 0 && Options.Btn("Ask"))
            {
                var (cid, note) = (free[joinAs].Id, joinNote.Trim());
                Ses.Act(api => api.AskToJoin(t.Id, cid, note), r => teamSel = r, r => r.Roster.Any(m => m.Id == cid) ? $"You're with {t.Name}." : "Asked. They'll see it on their page.");
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    // ---------- inviting: your in-game FC list, checked against who's on Commsphere ----------

    private List<(string Name, string World)> fcFound = [];
    private int fcSize;
    private bool fcAsked, fcChecked;
    private DateTime fcSince;

    /// <summary>Asks the game for your FC's member list, the same as opening it in the Free Company window.</summary>
    private unsafe void LoadFcMembers()
    {
        (fcFound, fcSize, fcAsked, fcChecked, fcSince) = ([], 0, true, false, DateTime.UtcNow);
        var list = InfoProxyFreeCompanyMember.Instance();
        if (list != null && list->CharDataSpan.Length == 0) list->RequestData();
    }

    private unsafe void CheckFcMembers()
    {
        if (!fcAsked || (DateTime.UtcNow - fcSince).TotalSeconds < 1) return;
        var list = InfoProxyFreeCompanyMember.Instance();
        if (list == null || list->CharDataSpan.Length == 0)
        {
            if ((DateTime.UtcNow - fcSince).TotalSeconds > 8) (fcAsked, fcChecked) = (false, true);
            return;
        }
        fcAsked = false;
        var worlds = new Dictionary<ushort, string>();
        var sheet = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.World>();
        var people = new List<(string Name, string World)>();
        foreach (ref readonly var c in list->CharDataSpan)
        {
            var (name, id) = (c.NameString, c.HomeWorld);
            if (name == "" || id == 0) continue;
            if (!worlds.TryGetValue(id, out var w)) worlds[id] = w = sheet.FirstOrDefault(s => s.RowId == id).Name.ExtractText();
            if (w != "") people.Add((name, w));
        }
        fcSize = people.Count;
        AskWhoIsHere(people);
    }

    /// <summary>Only asks which of them are on Commsphere: the list itself isn't kept anywhere.</summary>
    private void AskWhoIsHere(List<(string Name, string World)> people) => Task.Run(async () =>
    {
        var found = new List<(string Name, string World)>();
        try
        {
            foreach (var part in people.Chunk(48))
            {
                var r = (await Plugin.Api.Versions(part)).Results;
                for (var i = 0; i < part.Length && i < r.Count; i++) if (r[i].Found) found.Add(part[i]);
            }
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere: checking FC members failed: " + e.Message); }
        await Plugin.Framework.RunOnFrameworkThread(() => { fcFound = found.OrderBy(p => p.Name).ToList(); fcChecked = true; });
    });

    private void InvitePopup(Team t)
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("ginvite"))
        {
            CheckFcMembers();
            Options.VioletTitle("Invite");
            void Send(string name, string world) =>
                Ses.Act(api => api.InviteToTeam(t.Id, name, world), r => teamSel = r, r => r.Roster.Any(m => m.Name == name && m.World == world) ? $"{name} is on the roster." : $"Invited {name}.");
            ImGui.SetNextItemWidth(260 * S);
            var enter = ImGui.InputTextWithHint("##ginvname", "First Last @ World", ref inviteName, 60, ImGuiInputTextFlags.EnterReturnsTrue);
            ImGui.SameLine();
            if (Options.Btn("Invite") || enter)
            {
                var at = inviteName.Split('@');
                var world = at.Length > 1 ? at[1].Trim() : t.World;
                if (at[0].Trim().Contains(' ')) { Send(at[0].Trim(), world); inviteName = ""; }
                else Ses.Note("Their full character name, and @ World if it's another one.", true);
            }
            bool Out((string Name, string World) p) => t.Roster.All(m => !(m.Name == p.Name && m.World == p.World)) && t.Asks.All(k => !(k.Name == p.Name && k.World == p.World));
            void Group(string title, List<(string Name, string World)> people)
            {
                if (people.Count == 0) return;
                ImGui.Dummy(new Vector2(1, 4 * S));
                ImGui.TextColored(Gold, title);
                foreach (var p in people)
                    if (ImGui.Selectable($"{Disguise.Of($"{p.Name} @ {p.World}")}##inv{p.Name}{p.World}", false, ImGuiSelectableFlags.DontClosePopups)) Send(p.Name, p.World);
            }
            if (ImGui.BeginChild("##ginvlist", new Vector2(360 * S, 260 * S)))
            {
                ImGui.SetWindowFontScale(Blitz.Fs);
                var ours = fcFound.Where(Out).ToList();
                if (ours.Count > 0 && Options.Btn($"Invite Whole FC ({ours.Count})"))
                    Ses.Act(api => api.InviteMany(t.Id, ours), r => teamSel = r, r => r.Sent == 0 ? "Nobody new to invite." : r.Sent == 1 ? "Invited 1 person." : $"Invited {r.Sent} people.");
                Group("In your Free Company, on Commsphere", ours);
                if (!fcChecked) ImGui.TextColored(Soft, "Checking your Free Company...");
                else if (ours.Count == 0)
                    ImGui.TextColored(Soft, fcSize == 0 ? "You're not in a Free Company, or its list hasn't loaded." : "Everyone in your FC who's on Commsphere is here already.");
                Group("Near you", nearby.Where(p => p.Found).Select(p => (p.Name, p.World)).Where(Out).ToList());
            }
            ImGui.EndChild();
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    // ---------- someone's rank and title ----------

    private bool memberAsk;

    private void AskMember(TeamMember m) { memberPick = m.Id; memberTitle = m.Title; memberAsk = true; }

    private void MemberPopup(Team t)
    {
        if (memberAsk) { memberAsk = false; ImGui.OpenPopup("gmember"); }
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("gmember"))
        {
            var m = t.Roster.FirstOrDefault(r => r.Id == memberPick);
            if (m == null) ImGui.CloseCurrentPopup();
            else
            {
                Options.VioletTitle(m.Shown);
                void Set(object change) => Ses.Act(api => api.SetMember(t.Id, m.Id, change), r => teamSel = r, "Saved.");
                if (t.Lead && t.Kind == "blitzball")
                {
                    var i = Math.Max(0, Array.IndexOf(TeamLabels.Positions, m.Position));
                    if (Options.Dropdown("##gmpos", "Position", ref i, TeamLabels.PositionNames, 280 * S)) Set(new { position = TeamLabels.Positions[i] });
                }
                else if (t.Lead)
                {
                    if (t.Ranks.Count == 0) ImGui.TextColored(Soft, "No ranks yet. Add them with Edit.");
                    else
                    {
                        var i = t.Ranks.FindIndex(r => r.Id == m.Rank) + 1;
                        string[] none = ["(no rank)"];
                        if (Options.Dropdown("##gmrank", "Rank", ref i, [.. none, .. t.Ranks.Select(r => r.Name)], 280 * S)) Set(new { rank = i > 0 ? t.Ranks[i - 1].Id : 0 });
                    }
                }
                ImGui.SetNextItemWidth(280 * S);
                var enter = ImGui.InputTextWithHint("##gmtitle", "Title, like Quartermaster", ref memberTitle, 40, ImGuiInputTextFlags.EnterReturnsTrue);
                if (Options.Btn("Save") || enter) { Set(new { title = memberTitle.Trim() }); ImGui.CloseCurrentPopup(); }
            }
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    // ---------- the list page: what's waiting for you ----------

    private float GroupNews(Vector2 pMin, Vector2 pMax)
    {
        var y = pMin.Y + 26 * S;
        foreach (var t in myTeams.Where(t => t.Invited || t.Waiting > 0).Take(8))
        {
            var (a, b) = (new Vector2(pMin.X + 26 * S, y), new Vector2(pMax.X - 26 * S, y + 58 * S));
            var (clicked, hov) = Hit($"##gnews{t.Id}", a, b - a - new Vector2(t.Invited ? 170 * S : 0, 0));
            if (hov) GlowBar(a, b);
            Emblem2(t, a + new Vector2(6, 6) * S, 46 * S, 1f);
            using (Use(Menu)) Text(a + new Vector2(66, 7) * S, t.Name, hov ? Gold : White);
            using (Use(Small)) Text(a + new Vector2(66, 34) * S, t.Invited ? "Invited you" : t.Waiting == 1 ? "Someone is asking to join" : $"{t.Waiting} people are asking to join", Gold);
            if (t.Invited)
            {
                ImGui.SetCursorScreenPos(new Vector2(b.X - 158 * S, a.Y + 15 * S));
                if (Options.Btn($"Accept##gy{t.Id}")) AnswerInvite(t, true);
                ImGui.SameLine();
                if (Options.Btn($"No##gn{t.Id}")) AnswerInvite(t, false);
            }
            RowLine(a.X, b.X, b.Y);
            if (clicked) { OpenTeam(t.Id); wantMembers = !t.Invited; }
            y += 62 * S;
        }
        return y;
    }

    private bool wantMembers;

    /// <summary>Straight from the list, without opening the page first.</summary>
    private void AnswerInvite(Team t, bool yes) =>
        Ses.Act(async api =>
        {
            var full = await api.Team(t.Id);
            var mine = full.Asks.FirstOrDefault(k => k.Me && k.Kind == "invite");
            return mine == null ? full : await api.AnswerAsk(t.Id, mine.Id, yes);
        }, r => { Story.GroupAnswered(true); LoadMyTeams(); if (yes) { teamSel = r; Sfx.Request(Sfx.Kind.Open); } }, yes ? $"You're with {t.Name}." : "Declined.");

    /// <summary>From the chat line or the menu on Home: whatever is waiting for an answer.</summary>
    public void OpenNews(string what)
    {
        if (what == "parts") { Plugin.Parts.List(); return; }
        viewing = null; show = Show.About;
        IsOpen = true;
        if (what == "bonds") { Page = Page.Bonds; Story.LoadBonds(); return; }
        (Page, dirTab, teamSel, teamEdit) = (Page.Directory, 2, null, null);
        Story.NewsFresh = true;
    }

    // ---------- editing: the logo and banner ----------

    private const string NewGroup = "new";

    /// <summary>A picture chosen in the editor. It goes up when the page is saved, so Cancel really cancels.</summary>
    private sealed record PagePicture(byte[] Bytes, PictureSource Source, float Aspect);

    private string teamEditLogo = "", teamEditBanner = "";   // what's up now; "" once it's been taken off here
    private PagePicture? newLogo, newBanner;
    private bool HasOwnLogo => teamEditLogo != "" || newLogo != null;
    private bool PagePicking => teamEdit != null && picTeam != null;

    /// <summary>Draws a picture that's been chosen but isn't up yet, whole, in the middle of the box.</summary>
    private static void Chosen(PagePicture n, Vector2 p, Vector2 box)
    {
        var tex = Plugin.Tp.GetFromFile(n.Source.Path).GetWrapOrEmpty();
        if (tex.Width <= 1) return;
        var (cx, cy, cw, ch) = CropRectFor(tex.Width, tex.Height, n.Source.Zoom, n.Source.Left, n.Source.Top, n.Aspect);
        var h = Math.Min(box.Y, box.X / n.Aspect);
        var sz = new Vector2(h * n.Aspect, h);
        var at = p + (box - sz) / 2;
        DL.AddImage(tex.Handle, at, at + sz, new Vector2((float)cx / tex.Width, (float)cy / tex.Height), new Vector2((float)(cx + cw) / tex.Width, (float)(cy + ch) / tex.Height), U(1, 1, 1, 1));
    }

    /// <summary>Like a profile's icon: click it for a game icon, or upload a picture of your own, which wins over it.</summary>
    private void LogoRow(Options o, TeamDraft d)
    {
        o.Begin("Logo", "");
        var size = 72 * S;
        var p = new Vector2(o.ValueX, o.Y + 5 * S);
        ImGui.SetCursorScreenPos(p);
        var icon = d.Icon;
        if (IconPicker.Button("teamlogo", ref icon, size, "Logo", allowUpload: true))
        {
            d.Icon = icon;
            d.Emblem = icon > 0;
            (teamEditLogo, newLogo) = ("", null);
        }
        if (IconPicker.UploadWanted) { IconPicker.UploadWanted = false; StartPagePicture(false); }
        var crest = !HasOwnLogo && !d.Emblem && d.Kind == "fc" && teamEditId != null && teamSel?.Id == teamEditId && teamSel.Crest.Count > 0;
        if (HasOwnLogo || crest)
        {
            DL.AddRectFilled(p, p + new Vector2(size), U(0.05f, 0.2f, 0.4f, 1));
            if (newLogo != null) Chosen(newLogo, p, new Vector2(size));
            else Emblem2(new Team { Logo = teamEditLogo, Crest = crest ? teamSel!.Crest : [] }, p, size, 1f);
        }
        ImGui.SetCursorScreenPos(p + new Vector2(size + 16 * S, 4 * S));
        if (Options.Btn(HasOwnLogo ? "Change##logo" : "Upload my own##logo")) StartPagePicture(false);
        if (HasOwnLogo)
        {
            ImGui.SameLine();
            if (Options.Btn("Edit##logo")) StartPagePicture(false, true);
            ImGui.SameLine();
            if (Options.Btn("Remove##logo")) (teamEditLogo, newLogo) = ("", null);
        }
        else if (d.Kind == "fc" && !d.Emblem && teamEditId is { } id)
        {
            ImGui.SameLine();
            if (Options.Btn("Read the crest again##logo")) Ses.Act(api => api.ReadCrest(id), r => { if (teamSel?.Id == r.Id) teamSel = r; }, "Crest read from the Lodestone.");
        }
        using (Use(Small))
            Text(p + new Vector2(size + 16 * S, 46 * S), HasOwnLogo ? "Your own logo" : d.Icon > 0 && (d.Emblem || d.Kind == "blitzball") ? "A game icon" : d.Kind == "fc" ? "Your in-game FC crest" : "None yet", Soft);
        o.Y += size + 10 * S - o.RowH;
        o.Finish();
    }

    private void BannerRow(Options o)
    {
        o.Begin("Banner", "");
        var has = teamEditBanner != "" || newBanner != null;
        var box = new Vector2(Math.Min(o.ValueW, 380 * S), has ? 100 * S : 0);
        var p = new Vector2(o.ValueX, o.Y + 5 * S);
        if (has)
        {
            DL.AddRectFilled(p, p + box, U(0.05f, 0.2f, 0.4f, 0.8f));
            if (newBanner != null) Chosen(newBanner, p, box);
            else if (ImageCache.Get(ServerImage(teamEditBanner)) is { Width: > 1 } tex)
            {
                var k = Math.Min(box.X / tex.Width, box.Y / tex.Height);
                var sz = new Vector2(tex.Width, tex.Height) * k;
                var at = p + (box - sz) / 2;
                DL.AddImage(tex.Handle, at, at + sz, Vector2.Zero, Vector2.One, U(1, 1, 1, 1));
            }
            DL.AddRect(p, p + box, U(BarEdge with { W = 0.6f }), 0, ImDrawFlags.None, 1.2f * S);
        }
        ImGui.SetCursorScreenPos(p + new Vector2(0, has ? box.Y + 8 * S : 0));
        if (Options.Btn(has ? "Change##banner" : "Upload a banner##banner")) StartPagePicture(true);
        if (has)
        {
            ImGui.SameLine();
            if (Options.Btn("Edit##banner")) StartPagePicture(true, true);
            ImGui.SameLine();
            if (Options.Btn("Remove##banner")) (teamEditBanner, newBanner) = ("", null);
            o.Y += box.Y + 12 * S;
        }
        o.Finish();
    }

    /// <summary>Saves the page, then its pictures: ones chosen go up, ones taken off come down.</summary>
    private async Task<Team> SaveGroup(Api api, string? id, TeamDraft d, PagePicture? logo, PagePicture? banner, bool noLogo, bool noBanner)
    {
        var t = id == null ? await api.CreateTeam(d) : await api.UpdateTeam(id, d);
        try
        {
            foreach (var (pic, off, isBanner) in new[] { (logo, noLogo, false), (banner, noBanner, true) })
            {
                if (pic != null)
                {
                    t = await api.UploadTeamPicture(t.Id, isBanner, pic.Bytes);
                    var key = $"team:{t.Id}:{(isBanner ? "banner" : "logo")}";
                    await Plugin.Framework.RunOnFrameworkThread(() => { Cfg.PictureSources[key] = pic.Source; Cfg.Save(); });
                }
                else if (off && (isBanner ? t.Banner : t.Logo) != "") t = await api.RemoveTeamPicture(t.Id, isBanner);
            }
        }
        catch (Exception e)
        {
            // the page itself is saved either way
            Plugin.Log.Warning(e, "Commsphere: a group's picture didn't upload");
            Plugin.Chat.Print($"[Commsphere] The page is saved, but a picture didn't go up: {e.Message}");
        }
        return t;
    }

    // ---------- editing: ranks ----------

    private static void RanksRow(Options o, TeamDraft d)
    {
        var r = d.Ranks;
        for (var i = 0; i < r.Count; i++)
        {
            o.Begin(i == 0 ? "Ranks" : "", "");
            ImGui.PushID($"rank{r[i].Id}");
            var name = r[i].Name;
            ImGui.SetNextItemWidth(o.ValueW - 120 * S);
            if (ImGui.InputTextWithHint("##rn", "Rank name", ref name, 24)) r[i].Name = name;
            ImGui.SameLine();
            if (ImGui.ArrowButton("##ru", ImGuiDir.Up) && i > 0) (r[i - 1], r[i]) = (r[i], r[i - 1]);
            ImGui.SameLine();
            if (ImGui.ArrowButton("##rd", ImGuiDir.Down) && i < r.Count - 1) (r[i + 1], r[i]) = (r[i], r[i + 1]);
            ImGui.SameLine();
            var gone = Options.Btn("X");
            ImGui.PopID();
            if (gone) { r.RemoveAt(i); o.Finish(); break; }
            o.Finish();
        }
        o.Begin(r.Count == 0 ? "Ranks" : "", "");
        void Add(string name) { if (r.Count < 16) r.Add(new TeamRank { Id = r.Count == 0 ? 1 : r.Max(k => k.Id) + 1, Name = name }); }
        if (r.Count < 16 && Options.Btn("+ Rank")) Add("");
        ImGui.SameLine();
        if (Options.Btn("Use our in-game ranks"))
        {
            var names = GameRanks();
            if (names.Count == 0) Ses.Note("Open your Free Company window in game once, then press it again.", true);
            foreach (var n in names.Where(n => r.All(k => !k.Name.Equals(n, StringComparison.OrdinalIgnoreCase)))) Add(n);
        }
        o.Finish();
    }

    private static unsafe List<string> GameRanks()
    {
        var names = new List<(byte Place, string Name)>();
        var fc = InfoProxyFreeCompany.Instance();
        if (fc == null || fc->Id == 0) return [];
        foreach (ref var k in fc->Ranks)
            if (k.NameString.Trim() != "") names.Add((k.RankNumber, k.NameString.Trim()));
        return names.OrderBy(n => n.Place).Select(n => n.Name).Distinct().ToList();
    }

    private static void AreaRow(Options o, string label, string hint, Func<string> get, Action<string> set, int max, float h)
    {
        o.Begin(label, hint);
        ImGui.SetCursorScreenPos(new Vector2(o.ValueX, o.Y + 5 * S));
        var v = get();
        if (ImGui.InputTextMultiline($"##ga{label}", ref v, max, new Vector2(o.ValueW, h))) set(v);
        o.Y += h + 10 * S - o.RowH;
        o.Finish();
    }
}
