using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Team pages in the Directory: Free Companies and Blitzball teams (a Blitzball team can sit under an FC),
/// with a roster laid out like the Blitzball team screens.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly string[] TeamKindFilter = ["All types", "Mine", .. TeamLabels.Types.Select(t => t.Label)];

    private string teamSearch = "";
    private int teamKind;
    private bool teamRecruiting;
    private readonly List<Team> teams = [];
    private bool teamsMore, teamsLoading, teamsLoaded;
    private string teamsError = "";
    private string teamsQuery = "\u0001", teamsTyped = "";
    private DateTime teamsTypedAt = DateTime.MinValue;
    private Team? teamSel;
    private string? teamLoadingId;

    // editor
    private TeamDraft? teamEdit;
    private string? teamEditId;
    private int teamEditKind, teamEditParent, teamEditCaptain;
    private long rosterPick = -1;
    private int rosterPos;
    private string reportTeamText = "";

    private void LoadTeams(bool more)
    {
        if (teamsLoading || string.IsNullOrEmpty(Cfg.ServerUrl))
            return;
        if (teamKind == 1 && !Ses.SignedIn)
        {
            teams.Clear();
            teamsLoaded = true;
            return;
        }
        teamsLoading = true;
        teamsError = "";
        var offset = more ? teams.Count : 0;
        var type = teamKind >= 2 ? TeamLabels.Types[teamKind - 2].Key : "";
        var kind = type == "blitzball" ? type : "";
        var focus = kind == "" ? type : "";
        var (q, rec, mine) = (teamSearch.Trim(), teamRecruiting, teamKind == 1);
        Task.Run(async () =>
        {
            try
            {
                var res = await Plugin.Api.Teams(q, kind, rec, mine, offset, focus);
                await Plugin.Framework.RunOnFrameworkThread(() =>
                {
                    if (!more) teams.Clear();
                    teams.AddRange(res.Results);
                    teamsMore = res.More;
                });
            }
            catch (ApiException e)
            {
                teamsError = e.Message;
            }
            catch (Exception e)
            {
                Plugin.Log.Error(e, "Commsphere teams failed");
                teamsError = "Couldn't load teams. Details are in /xllog.";
            }
            finally
            {
                teamsLoading = false;
                teamsLoaded = true;
            }
        });
    }

    /// <summary>The list in FC order, each FC followed by its Blitzball teams.</summary>
    private IEnumerable<(Team Team, bool Nested)> Grouped()
    {
        var ids = teams.Select(t => t.Id).ToHashSet();
        var done = new HashSet<string>();
        foreach (var t in teams)
        {
            if (t.ParentId != null && ids.Contains(t.ParentId))
                continue;   // shown under its FC
            if (done.Add(t.Id))
                yield return (t, false);
            foreach (var child in teams.Where(c => c.ParentId == t.Id))
                if (done.Add(child.Id))
                    yield return (child, true);
        }
    }

    /// <summary>Open a team page (from a post, a sub-team or the list).</summary>
    private void OpenTeam(string id)
    {
        dirTab = 2;
        teamEdit = null;
        rosterPick = -1;
        teamLoadingId = id;
        if (teamSel?.Id != id) teamSel = null;
        Ses.Act(api => api.Team(id), t => { if (teamLoadingId == id) teamSel = t; if (t.Kind == "blitzball" && Ses.SignedIn) Story.LoadMatches(t.Id); });
    }

    private void TeamsTab(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        Options.PushFieldStyle();
        ImGui.SetCursorScreenPos(new Vector2(lx, top - 6 * S));
        ImGui.SetNextItemWidth(lw);
        var enter = ImGui.InputTextWithHint("##teamsearch", "Search FCs, teams and tags", ref teamSearch, 40, ImGuiInputTextFlags.EnterReturnsTrue);
        Options.PopFieldStyle();

        var query = $"{teamSearch.Trim()}|{teamKind}|{teamRecruiting}";
        if (query != teamsTyped)
        {
            teamsTyped = query;
            teamsTypedAt = DateTime.UtcNow;
        }
        if (!teamsLoading && (enter || !teamsLoaded || (query != teamsQuery && (DateTime.UtcNow - teamsTypedAt).TotalSeconds > 0.7)))
        {
            teamsQuery = query;
            LoadTeams(false);
        }

        var listH = FillList(top + 56 * S, pMax, 116 * S, 5);
        ColumnHeader(lx, lw, top + 30 * S, "Name", "Roster", "Type", "Performers");
        RowLine(lx, lx + lw, top + 50 * S);
        ImGui.SetCursorScreenPos(new Vector2(lx - 40 * S, top + 56 * S));
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##teamlist", new Vector2(lw + 40 * S, listH)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var y = ImGui.GetCursorScreenPos().Y;
            foreach (var (t, nested) in Grouped())
            {
                var label = nested ? "   > " + t.Name : (t.Tag != "" ? $"<{t.Tag}> " : "") + t.Name;
                if (ListRow($"##team{t.Id}", lx, lw, y, teamSel?.Id == t.Id && teamEdit == null, Short(label, 24) + (t.Recruiting ? "  !" : ""), nested ? LightAqua : White,
                        t.Members.ToString(), Orange, TeamLabels.TypeShort(t), t.Kind == "blitzball" ? Aqua : Gold, "Performers"))
                    OpenTeam(t.Id);
                y += 40 * S;
            }
            if (teams.Count == 0)
                using (Use(Small))
                    Text(new Vector2(lx + 14 * S, y + 10 * S),
                        teamsLoading ? "Loading..." : teamsError != "" ? teamsError : teamKind == 1 ? "You're not in any FC or team yet." : "Nothing here yet.",
                        teamsError != "" ? Red : Soft);
            if (teamsMore && !teamsLoading)
            {
                ImGui.SetCursorScreenPos(new Vector2(lx + 14 * S, y + 6 * S));
                if (ImGui.Button("Load more"))
                    LoadTeams(true);
                y += 40 * S;
            }
            ImGui.SetCursorScreenPos(new Vector2(lx, y));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();

        var by = top + 56 * S + listH + 14 * S;
        ImGui.SetCursorScreenPos(new Vector2(lx + 10 * S, by));
        Options.Dropdown("##teamkind", "Show", ref teamKind, TeamKindFilter, 175 * S);
        Options.PopFieldStyle();
        if (TickBox("##teamrec", "Recruiting only", teamRecruiting, new Vector2(lx + 195 * S, by + 2 * S), 200 * S))
            teamRecruiting = !teamRecruiting;
        by += 44 * S;
        if (Ses.Current != null && Options.Plate("+ New FC", new Vector2(lx + 10 * S, by), 150 * S))
            StartTeamEdit(null);
        if (Options.Plate("Refresh", new Vector2(lx + 175 * S, by), 110 * S))
            LoadTeams(false);

        Panel(pMin, pMax);
        if (teamEdit != null)
        {
            TeamEditor(pMin, pMax, max);
            return;
        }
        if (teamSel == null)
        {
            PanelText(pMin, teamLoadingId != null && Ses.Busy ? "Loading..." : "",
                "Free Companies on Commsphere, each with its Blitzball teams listed underneath.\n\n" +
                "Make your FC with + New FC, then add a Blitzball team from its page. Recruit for either on the LFRP Board: accepting someone who's interested drafts them onto the roster, at the position you pick.");
            return;
        }
        TeamPage(teamSel, pMin, pMax, max);
    }

    private void TeamPage(Team t, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        var x = pMin.X + 30 * S;
        var w = pMax.X - x - 30 * S;
        var y = pMin.Y + 22 * S;
        var c1 = FromHex(t.Color1, Aqua);
        var c2 = FromHex(t.Color2, Gold);

        // emblem: team colours behind the game icon
        var es = 84 * S;
        DL.AddRectFilled(new Vector2(x - 4 * S, y - 4 * S), new Vector2(x + es + 4 * S, y + es + 4 * S), U(c2));
        DL.AddRectFilled(new Vector2(x, y), new Vector2(x + es, y + es), U(c1));
        if (t.Icon > 0) GameIcon(t.Icon, new Vector2(x + 10 * S, y + 10 * S), es - 20 * S);

        var hx = x + es + 22 * S;
        using (Use(Small))
            Text(new Vector2(hx, y), TeamLabels.TypeLine(t).ToUpperInvariant() + (t.Tag != "" ? $"   <{t.Tag}>" : "") + $"   \u00B7   {t.World}", Teal);
        using (Use(Blitz.Title))
            Text(new Vector2(hx, y + 20 * S), t.Name, White);
        if (t.ParentName != "" && t.ParentId != null)
        {
            var label = $"Part of {t.ParentName}  >";
            using (Use(Small))
            {
                var (pc, ph) = Hit($"##parent{t.Id}", new Vector2(hx, y + 58 * S), Measure(label) + new Vector2(6 * S, 4 * S));
                Text(new Vector2(hx, y + 58 * S), label, ph ? Gold : Aqua);
                if (pc) OpenTeam(t.ParentId);
            }
        }
        else if (t.Motto != "")
        {
            ImGui.SetCursorScreenPos(new Vector2(hx, y + 58 * S));
            using (Use(Small)) UText(Soft, t.Motto);
        }

        // record, like the league table
        if (t.Kind == "blitzball")
        {
            var rx = pMax.X - 40 * S;
            foreach (var (label, v) in new[] { ("D", t.Draws), ("L", t.Losses), ("W", t.Wins) })
            {
                using (Use(Small)) TextRight(new Vector2(rx, y + 44 * S), label, Teal);
                using (Use(Num)) TextRight(new Vector2(rx - 16 * S, y + 32 * S), v.ToString(), Orange);
                rx -= 70 * S;
            }
        }
        if (t.Recruiting)
            using (Use(Small))
                TextRight(new Vector2(pMax.X - 40 * S, y + 4 * S), "RECRUITING", Gold);

        y += es + 18 * S;
        VioletLine(x - 4 * S, pMax.X - 26 * S, y);
        y += 12 * S;

        // roster
        using (Use(Small))
        {
            Text(new Vector2(x + 6 * S, y), "Pos", Teal);
            Text(new Vector2(x + 70 * S, y), "Player", Teal);
            TextRight(new Vector2(x + w - 70 * S, y), "World", Teal);
            TextRight(new Vector2(x + w - 8 * S, y), "IC", Teal);
        }
        y += 22 * S;
        var subsH = t.SubTeams.Count > 0 ? 34 * S + t.SubTeams.Count * 30 * S : MatchesHeight(t);
        var rosterH = Math.Max(80 * S, pMax.Y - y - subsH - 24 * S);
        ImGui.SetCursorScreenPos(new Vector2(x, y));
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##roster", new Vector2(w, rosterH)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var ry = ImGui.GetCursorScreenPos().Y;
            foreach (var m in t.Roster)
            {
                var h = 34 * S;
                var (clicked, hov) = Hit($"##rm{m.Id}", new Vector2(x, ry), new Vector2(w - 12 * S, h));
                if (rosterPick == m.Id) GlowBar(new Vector2(x, ry), new Vector2(x + w - 12 * S, ry + h));
                using (Use(Small))
                    Text(new Vector2(x + 6 * S, ry + 9 * S), m.Position == "" ? "-" : m.Position, m.Position == "" ? Soft : Orange);
                using (Use(Menu))
                    Text(new Vector2(x + 70 * S, ry + 5 * S), m.Name + (m.Role == "captain" ? "  " + TeamLabels.LeadMark(t.Kind) : ""), hov ? Gold : White);
                using (Use(Small))
                {
                    TextRight(new Vector2(x + w - 70 * S, ry + 9 * S), m.World, Soft);
                    TextRight(new Vector2(x + w - 8 * S - 12 * S, ry + 9 * S), m.Ic == 1 ? "IC" : "-", m.Ic == 1 ? Green : Soft);
                }
                RowLine(x, x + w - 12 * S, ry + h);
                if (clicked)
                {
                    if (t.Mine || m.Me)
                    {
                        rosterPick = m.Id;
                        rosterPos = Math.Max(0, Array.IndexOf(TeamLabels.Positions, m.Position));
                        ImGui.OpenPopup("rosterpop");
                    }
                    else
                    {
                        dirTab = 0;
                        ShowPlayerHere(m.Name, m.World);
                    }
                }
                ry += h + 2 * S;
            }
            if (t.Roster.Count == 0)
                ImGui.TextColored(Soft, "Nobody on the roster yet.");
            RosterPopup(t);
            ImGui.SetCursorScreenPos(new Vector2(x, ry));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();
        Options.PopFieldStyle();

        // sub-teams (an FC's Blitzball teams)
        if (t.SubTeams.Count > 0)
        {
            var sy = y + rosterH + 10 * S;
            using (Use(Small)) Text(new Vector2(x, sy), "Blitzball teams", Teal);
            sy += 22 * S;
            foreach (var st in t.SubTeams)
            {
                var label = $"{st.Name}   {st.Wins}-{st.Losses}-{st.Draws}   ({st.Members})";
                using (Use(Menu))
                {
                    var (sc, sh) = Hit($"##sub{st.Id}", new Vector2(x, sy), new Vector2(w, 28 * S));
                    Diamond(new Vector2(x + 8 * S, sy + 13 * S), 5 * S, FromHex(st.Color1, Aqua));
                    Text(new Vector2(x + 24 * S, sy), label, sh ? Gold : White);
                    if (sc) OpenTeam(st.Id);
                }
                sy += 30 * S;
            }
        }

        else if (t.Kind == "blitzball") MatchRows(t, x, w, y + rosterH + 10 * S);

        TeamReportPopup(t);
        var hints = new List<(string, string, Action)>();
        if (t.About != "") hints.Add(("A", "About", () => ImGui.OpenPopup("teamabout")));
        if (t.Mine)
        {
            hints.Add(("E", "Edit", () => StartTeamEdit(t)));
            if (t.Kind == "fc")
                hints.Add(("T", "+ Blitzball team", () => StartTeamEdit(null, t)));
            var mineNotOn = (Ses.Me?.Characters ?? []).Where(c => t.Roster.All(r => r.Id != c.Id)).ToList();
            if (mineNotOn.Count > 0)
                hints.Add(("J", "Add my character", () => ImGui.OpenPopup("teamaddme")));
            hints.Add(("D", "Delete", () => Confirm.Ask($"Delete \"{t.Name}\"?",
                t.Kind == "fc" ? "This FC page and its roster are deleted. Its Blitzball teams and board posts stay up." : "This team and its roster are deleted. Its board posts stay up.",
                t.Kind == "fc" ? "Delete FC page" : "Delete team",
                () => Ses.Act(api => api.DeleteTeam(t.Id), _ => { teamSel = null; LoadTeams(false); }, t.Kind == "fc" ? "Free Company deleted." : "Team deleted."))));
        }
        else
        {
            hints.Add(("R", "Report", () => ImGui.OpenPopup("teamreport")));
        }
        if (t.Kind == "blitzball" && RunsTeam(t)) hints.Add(("M", "+ Match", () => StartMatch(t, null)));
        if (t.Mine || t.Roster.Any(r => r.Me))
            hints.Add(("K", "Team bank", () => OpenBank(t.Id, t.Name)));
        hints.Add(("F", "Refresh", () => OpenTeam(t.Id)));
        Hints(pMin, max, hints.ToArray());

        AboutPopup(t);
        AddMePopup(t);
        MatchPopup(t);
    }

    private void AboutPopup(Team t)
    {
        Options.PushFieldStyle();
        ImGui.SetNextWindowSize(new Vector2(560 * S, 0));
        if (ImGui.BeginPopup("teamabout"))
        {
            Options.VioletTitle(t.Name);
            if (t.Motto != "") { ImGui.PushTextWrapPos(530 * S); UText(Gold, t.Motto); ImGui.PopTextWrapPos(); }
            ImGui.PushTextWrapPos(530 * S);
            UText(White, t.About);
            ImGui.PopTextWrapPos();
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    private void AddMePopup(Team t)
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("teamaddme"))
        {
            Options.VioletTitle("Add One of Your Characters");
            foreach (var c in (Ses.Me?.Characters ?? []).Where(c => t.Roster.All(r => r.Id != c.Id)))
                if (ImGui.Selectable($"{c.Name} @ {c.World}##add{c.Id}"))
                    Ses.Act(api => api.AddOwnCharacter(t.Id, c.Id), r => teamSel = r, "Added to the roster.");
            ImGui.TextColored(Soft, "Other players join by answering one of your posts.");
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    private void RosterPopup(Team t)
    {
        if (!ImGui.BeginPopup("rosterpop"))
            return;
        var m = t.Roster.FirstOrDefault(r => r.Id == rosterPick);
        if (m == null)
        {
            ImGui.EndPopup();
            return;
        }
        Options.VioletTitle(m.Name);
        if (t.Mine)
        {
            ImGui.TextColored(White, "Position");
            for (var i = 0; i < TeamLabels.PositionNames.Length; i++)
            {
                if (ImGui.Selectable($"{(i == rosterPos ? "> " : "   ")}{TeamLabels.PositionNames[i]}##rp{i}", i == rosterPos))
                {
                    rosterPos = i;
                    var pos = TeamLabels.Positions[i];
                    Ses.Act(api => api.SetMember(t.Id, m.Id, pos, m.Role), r => teamSel = r, "Position set.");
                }
            }
            ImGui.Separator();
            if (ImGui.Selectable(t.Kind == "blitzball" ? (m.Role == "captain" ? "Not captain" : "Make captain") : m.Role == "captain" ? "Not a lead" : "Make a lead"))
                Ses.Act(api => api.SetMember(t.Id, m.Id, m.Position, m.Role == "captain" ? "member" : "captain"), r => teamSel = r);
        }
        if (ImGui.Selectable("View their profile"))
        {
            dirTab = 0;
            ShowPlayerHere(m.Name, m.World);
        }
        if (ImGui.Selectable(m.Me ? "Leave the team" : "Remove from roster"))
            Confirm.Ask(m.Me ? $"Leave {t.Name}?" : $"Remove {m.Name}?",
                m.Me ? "Your character comes off the roster. You can ask to join again later." : $"{m.Name} comes off {t.Name}'s roster.",
                m.Me ? "Leave" : "Remove",
                () => Ses.Act(api => api.RemoveMember(t.Id, m.Id), _ => OpenTeam(t.Id), m.Me ? "You left the team." : "Removed."));
        ImGui.EndPopup();
    }

    private void TeamReportPopup(Team t)
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("teamreport"))
        {
            Options.VioletTitle($"Report {t.Name}");
            ImGui.TextColored(White, "For FC or team pages that break the rules (harassment, real-life info, illegal content).");
            ImGui.InputTextMultiline("##teamreason", ref reportTeamText, 500, new Vector2(460 * S, 90 * S));
            if (ImGui.Button("Send report"))
            {
                var cap = t.Roster.FirstOrDefault(r => r.Role == "captain") ?? t.Roster.FirstOrDefault();
                Ses.Report(cap?.Name ?? "", cap?.World ?? "", null, reportTeamText, null, t.Id);
                reportTeamText = "";
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    // ---------- editor ----------

    private List<Team> MyFcs => myTeams.Where(x => x.Kind == "fc").ToList();

    private void StartTeamEdit(Team? t, Team? parentFc = null)
    {
        var chars = Ses.Me?.Characters ?? [];
        if (chars.Count == 0)
            return;
        LoadMyTeams();
        teamEditId = t?.Id;
        teamEdit = t == null
            ? new TeamDraft
            {
                World = parentFc?.World ?? (Ses.Current ?? chars[0]).World,
                Kind = parentFc != null ? "blitzball" : "fc",
                ParentId = parentFc?.Id,
                Tag = parentFc?.Tag ?? "",
                Color1 = parentFc?.Color1 ?? "#3aa0ff",
                Color2 = parentFc?.Color2 ?? "#ffc23a",
            }
            : new TeamDraft
            {
                Kind = t.Kind, Focus = t.Focus, Focus2 = t.Focus2, FocusOther = t.FocusOther, ParentId = t.ParentId, Name = t.Name, Tag = t.Tag, World = t.World, Motto = t.Motto, About = t.About,
                Color1 = t.Color1, Color2 = t.Color2, Icon = t.Icon, Recruiting = t.Recruiting, Wins = t.Wins, Losses = t.Losses, Draws = t.Draws,
            };
        teamEditKind = teamEdit.Kind == "blitzball" ? 1 : 0;
        teamEditParent = 0;
        teamEditCaptain = Math.Max(0, chars.FindIndex(c => c.Id == (Ses.Current ?? chars[0]).Id));
    }

    private void TeamEditor(Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        var d = teamEdit!;
        var chars = Ses.Me?.Characters ?? [];
        using (Use(Blitz.Title))
            Text(pMin + new Vector2(30, 22) * S, (teamEditId == null ? "New " : "Edit ") + (teamEditKind == 1 ? "Blitzball team" : "Free Company"), White);
        VioletLine(pMin.X + 26 * S, pMax.X - 26 * S, pMin.Y + 64 * S);

        ImGui.SetCursorScreenPos(new Vector2(pMin.X + 10 * S, pMin.Y + 74 * S));
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##teamedit", new Vector2(pMax.X - pMin.X - 20 * S, pMax.Y - pMin.Y - 84 * S)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var o = Options.Fit(pMin, pMax, ImGui.GetCursorScreenPos().Y + 4 * S);
            // what sort it is; a Blitzball team is a page of its own that can sit under an FC
            string[] none = ["Pick one"];
            var typeKeys = TeamLabels.Types.Select(t => t.Key).ToList();
            var now = d.Kind == "blitzball" ? "blitzball" : d.Focus;
            var ti = now == "" ? 0 : typeKeys.IndexOf(now) + 1;
            o.Choice("Type", ref ti, [.. none, .. TeamLabels.Types.Select(t => t.Label)], "");
            now = ti > 0 ? typeKeys[ti - 1] : "";
            teamEditKind = now == "blitzball" ? 1 : 0;
            d.Kind = teamEditKind == 1 ? "blitzball" : "fc";
            d.Focus = teamEditKind == 1 ? "" : now;
            if (teamEditKind == 0 && now != "")
            {
                var also = TeamLabels.Types.Where(t => t.Key != "blitzball" && t.Key != d.Focus).ToList();
                var ai = d.Focus2 == "" ? 0 : also.FindIndex(t => t.Key == d.Focus2) + 1;
                string[] nothing = ["Nothing else"];
                o.Choice("Also", ref ai, [.. nothing, .. also.Select(t => t.Label)], "");
                d.Focus2 = ai > 0 ? also[ai - 1].Key : "";
            }
            else d.Focus2 = "";
            if (d.Focus == "other" || d.Focus2 == "other") { var fo = d.FocusOther; o.TextField("In your words", ref fo, 30, "", "Beekeepers"); d.FocusOther = fo; }
            else d.FocusOther = "";
            if (d.Kind == "blitzball")
            {
                var fcs = MyFcs;
                var names = new[] { "(none)" }.Concat(fcs.Select(f => f.Name)).ToArray();
                if (teamEditParent == 0 && d.ParentId != null) teamEditParent = Math.Max(0, fcs.FindIndex(f => f.Id == d.ParentId) + 1);
                teamEditParent = Math.Clamp(teamEditParent, 0, names.Length - 1);
                o.Choice("Part of FC", ref teamEditParent, names, "The FC this team plays for. It shows under the FC in the list and on the FC's page.");
                d.ParentId = teamEditParent > 0 ? fcs[teamEditParent - 1].Id : null;
            }
            else d.ParentId = null;
            if (teamEditId == null && chars.Count > 0)
                o.Choice(teamEditKind == 1 ? "Captain" : "Led by", ref teamEditCaptain, chars.Select(c => $"{c.Name} @ {c.World}").ToArray(), "");
            string name = d.Name, tag = d.Tag, world = d.World, motto = d.Motto, col1 = d.Color1, col2 = d.Color2;
            o.TextField("Name", ref name, 40, "");
            o.TextField("Tag", ref tag, 5, "", "Optional");
            o.TextField("World", ref world, 20, "");
            o.TextField("Motto", ref motto, 120, "", "Optional");
            o.Color("Emblem colour", ref col1, "");
            o.Color("Emblem border", ref col2, "");
            var icon = d.Icon;
            o.Icon("Emblem icon", ref icon, "");
            var rec = d.Recruiting;
            o.Toggle("Recruiting", ref rec, "Shows RECRUITING on the page and puts it first in the list.");
            d.Name = name; d.Tag = tag; d.World = world; d.Motto = motto; d.Color1 = col1; d.Color2 = col2; d.Icon = icon; d.Recruiting = rec;
            if (d.Kind == "blitzball")
            {
                int wv = d.Wins, lv = d.Losses, dv = d.Draws;
                o.Int("Wins", ref wv, 0, 9999, "Your league record, kept by hand.");
                o.Int("Losses", ref lv, 0, 9999, "");
                o.Int("Draws", ref dv, 0, 9999, "");
                d.Wins = wv; d.Losses = lv; d.Draws = dv;
            }
            using (Use(Small)) Text(new Vector2(pMin.X + 40 * S, o.Y + 6 * S), teamEditKind == 1 ? "About the team" : "About the FC", Teal);
            ImGui.SetCursorScreenPos(new Vector2(pMin.X + 40 * S, o.Y + 28 * S));
            var about = d.About;
            ImGui.InputTextMultiline("##teamabout", ref about, 4000, new Vector2(pMax.X - pMin.X - 100 * S, 140 * S));
            d.About = about;
            ImGui.Dummy(new Vector2(1, 10 * S));
        }
        ImGui.EndChild();
        Options.PopFieldStyle();

        Hints(pMin, max,
            ("S", teamEditId == null ? (teamEditKind == 1 ? "Make team" : "Make FC") : "Save", () =>
            {
                if (d.Name.Trim().Length < 2) { Ses.Note("Give it a name.", true); return; }
                if (d.Kind == "fc" && d.Focus == "") { Ses.Note("Pick what type it is.", true); return; }
                if (teamEditId == null && chars.Count > 0) d.CaptainId = chars[Math.Clamp(teamEditCaptain, 0, chars.Count - 1)].Id;
                var id = teamEditId;
                Ses.Act(api => id == null ? api.CreateTeam(d) : api.UpdateTeam(id, d), t =>
                {
                    teamEdit = null;
                    teamSel = t;
                    LoadTeams(false);
                    LoadMyTeams();
                }, teamEditId == null ? (d.Kind == "fc" ? "Free Company page made!" : "Blitzball team made!") : "Saved.");
            }),
            ("B", "Cancel", () => teamEdit = null));
    }
}
