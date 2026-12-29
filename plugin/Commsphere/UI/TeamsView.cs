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
    private int teamEditKind, teamEditCaptain;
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
        teamLoadingId = id;
        if (teamSel?.Id != id) teamSel = null;
        Ses.Act(api => api.Team(id), t => { if (teamLoadingId == id) { teamSel = t; if (wantMembers) { (groupShown, groupTab, memberPick) = (t.Id, GroupTab.Members, -1); } } wantMembers = false; teamLoadingId = null; if (t.Kind == "blitzball" && Ses.SignedIn) Story.LoadMatches(t.Id); });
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
                if (Options.Btn("Load more"))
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
        if (PagePicking)
        {
            HelpStrip(lx, pMax.X, top, picBanner ? "Choose a banner." : "Choose a logo.");
            PicturePanel(pMin, pMax);
            Hints(pMin, max, ("F", "Refresh list", ScanShots));
            return;
        }
        if (teamEdit != null)
        {
            TeamEditor(pMin, pMax, max);
            return;
        }
        if (Story.NewsFresh && Ses.SignedIn) { Story.NewsFresh = false; LoadMyTeams(); }
        var news = myTeams.Any(t => t.Invited || t.Waiting > 0);
        var ny = news ? GroupNews(pMin, pMax) : pMin.Y;
        PanelText(new Vector2(pMin.X, ny), teamLoadingId != null && Ses.Busy ? "Loading..." : "",
            "Free Companies and Blitzball teams, each with a page of its own. Yours goes up with + New FC.");
    }

    private void AddMePopup(Team t)
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("teamaddme"))
        {
            Options.VioletTitle("Add One of Your Characters");
            foreach (var c in (Ses.Me?.Characters ?? []).Where(c => t.Roster.All(r => r.Id != c.Id)))
                if (ImGui.Selectable($"{Disguise.Of($"{c.Name} @ {c.World}")}##add{c.Id}"))
                    Ses.Act(api => api.AddOwnCharacter(t.Id, c.Id), r => teamSel = r, "Added to the roster.");
            ImGui.TextColored(Soft, "Other players join by answering one of your posts.");
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    private void TeamReportPopup(Team t)
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("teamreport"))
        {
            Options.VioletTitle($"Report {t.Name}");
            ImGui.TextColored(White, "For FC or team pages that break the rules (harassment, real-life info, illegal content).");
            ImGui.InputTextMultiline("##teamreason", ref reportTeamText, 500, new Vector2(460 * S, 90 * S));
            if (Options.Btn("Send report"))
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

    private void StartTeamEdit(Team? t, Team? parentFc = null)
    {
        var chars = Ses.Me?.Characters ?? [];
        if (chars.Count == 0)
            return;
        LoadMyTeams();
        teamEditId = t?.Id;
        (teamEditLogo, teamEditBanner, newLogo, newBanner, picTeam) = (t?.Logo ?? "", t?.Banner ?? "", null, null, null);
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
                Base = t.Base, Hours = t.Hours, Join = t.Join, Known = t.Known, Ooc = t.Ooc, Link = t.Link, Adult = t.Adult, Emblem = t.Emblem,
                Ranks = t.Ranks.Select(r => new TeamRank { Id = r.Id, Name = r.Name }).ToList(),
            };
        teamEditKind = teamEdit.Kind == "blitzball" ? 1 : 0;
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
            // (a Blitzball team made from an FC's page stays under that FC)
            if (d.Kind != "blitzball") d.ParentId = null;
            if (teamEditId == null && chars.Count > 0)
                o.Choice(teamEditKind == 1 ? "Captain" : "Led by", ref teamEditCaptain, chars.Select(c => $"{c.Name} @ {c.World}").ToArray(), "");
            string name = d.Name, tag = d.Tag, world = d.World, motto = d.Motto, col1 = d.Color1, col2 = d.Color2;
            o.TextField("Name", ref name, 40, "");
            o.TextField("Tag", ref tag, 5, "", "Optional");
            o.TextField("World", ref world, 20, "");
            o.TextField("Motto", ref motto, 120, "", "Optional");
            string bs = d.Base, hr = d.Hours, ln = d.Link;
            o.TextField("Base", ref bs, 80, "", "Where to find you");
            o.TextField("Open", ref hr, 100, "", d.Kind == "blitzball" ? "Practice and match nights" : "When you're around");
            o.TextField("Link", ref ln, 200, "", "https://");
            d.Base = bs; d.Hours = hr; d.Link = ln;
            LogoRow(o, d);
            BannerRow(o);
            if (d.Kind == "fc" && !HasOwnLogo && d.Icon > 0)
            {
                var mark = d.Emblem ? 1 : 0;
                o.Choice("Emblem", ref mark, ["Your in-game FC crest", "The icon above"], "");
                d.Emblem = mark == 1;
            }
            o.Color("Colour", ref col1, "");
            o.Color("Border colour", ref col2, "");
            var rec = d.Recruiting;
            o.Toggle("Recruiting", ref rec, "Shows RECRUITING on the page and puts it first in the list.");
            d.Name = name; d.Tag = tag; d.World = world; d.Motto = motto; d.Color1 = col1; d.Color2 = col2; d.Recruiting = rec;
            if (d.Kind == "blitzball")
            {
                int wv = d.Wins, lv = d.Losses, dv = d.Draws;
                o.Int("Wins", ref wv, 0, 9999, "Your league record, kept by hand.");
                o.Int("Losses", ref lv, 0, 9999, "");
                o.Int("Draws", ref dv, 0, 9999, "");
                d.Wins = wv; d.Losses = lv; d.Draws = dv;
            }
            var ad = d.Adult;
            o.Toggle("18+", ref ad, "");
            d.Adult = ad;
            if (d.Kind == "fc") RanksRow(o, d);
            AreaRow(o, "Joining", "", () => d.Join, v => d.Join = v, 600, 70 * S);
            AreaRow(o, "What people say", "Rumours and reputation: what someone might have heard about you.", () => d.Known, v => d.Known = v, 800, 70 * S);
            AreaRow(o, "Out of Character", "", () => d.Ooc, v => d.Ooc = v, 800, 70 * S);
            using (Use(Small)) Text(new Vector2(pMin.X + 40 * S, o.Y + 6 * S), "About", Teal);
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
                d.Ranks.RemoveAll(r => r.Name.Trim() == "");
                if (d.Link.Trim() != "" && !d.Link.Trim().StartsWith("https://")) { Ses.Note("The link should start with https://", true); return; }
                if (d.Kind == "fc" && d.Focus == "") { Ses.Note("Pick what type it is.", true); return; }
                if (teamEditId == null && chars.Count > 0) d.CaptainId = chars[Math.Clamp(teamEditCaptain, 0, chars.Count - 1)].Id;
                var id = teamEditId;
                var (logo, banner, noLogo, noBanner) = (newLogo, newBanner, teamEditLogo == "", teamEditBanner == "");
                Ses.Act(api => SaveGroup(api, id, d, logo, banner, noLogo, noBanner), t =>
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
