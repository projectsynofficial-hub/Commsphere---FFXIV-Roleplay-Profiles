using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The LFRP board inside the Directory: recruiting, looking-for, adverts and events.
/// Draft players to a Blitzball team (a subsection of FCs), find an FC, advertise a venue, and so on.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly string[] KindFilter = ["All posts", .. BoardLabels.KindNames];
    private static readonly string[] SectionFilter = ["All sections", "FC (all)", .. BoardLabels.Sections.Select(x => x.Label)];
    private static readonly string[] KindPick = BoardLabels.KindNames;
    private static readonly string[] SectionPick = BoardLabels.Sections.Select(x => x.Label).ToArray();

    private int boardKind;
    private int boardSection;
    private string boardSearch = "";
    private readonly List<BoardPost> board = [];
    private bool boardMore, boardLoading, boardLoaded;
    private string boardError = "";
    private string boardQuery = "\u0001", boardTyped = "";
    private DateTime boardTypedAt = DateTime.MinValue;
    private BoardPost? boardSel;

    // Party Finder listings shared by Commsphere players
    private List<PfListing> pfList = [];
    private PfListing? pfSel;
    private string reportPfText = "";

    private static bool PfHidden(PfListing p)
    {
        var cfg = Plugin.Config;
        if (!cfg.MatureFilter || cfg.MatureAllowed.Contains("pf:" + p.Id))
            return false;
        return p.Mature || cfg.MatureWords.Any(w => w.Length > 1 && p.Description.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Does a world (and its data centre) pass the board's Where filter?</summary>
    private bool InWhere(string world, string dc)
    {
        var w = Cfg.BoardWhere;
        if (w == "") return true;
        if (w.StartsWith("w:")) return world.Equals(w[2..], StringComparison.OrdinalIgnoreCase);
        if (w.StartsWith("dc:"))
        {
            var d = dc != "" ? dc : PfWatch.DcOf(world, pfList);
            return d.Equals(w[3..], StringComparison.OrdinalIgnoreCase);
        }
        return true;
    }

    /// <summary>The Where choices: everywhere, then each data centre with its worlds under it.</summary>
    private List<(string Key, string Label)> WherePlaces()
    {
        var list = new List<(string, string)> { ("", "Everywhere") };
        var worlds = pfList.Select(p => (p.World, Dc: p.Dc != "" ? p.Dc : PfWatch.DcOf(p.World)))
            .Concat(board.Select(p => (World: p.HomeWorld, Dc: PfWatch.DcOf(p.HomeWorld, pfList))))
            .Where(x => x.World != "" && x.Dc != "")
            .Distinct().ToList();
        var mine = PfWatch.HomeDataCenter(pfList);
        foreach (var dc in worlds.Select(x => x.Dc).Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(d => d.Equals(mine, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(d => d))
        {
            list.Add(("dc:" + dc, dc + " (all worlds)"));
            foreach (var w in worlds.Where(x => x.Dc.Equals(dc, StringComparison.OrdinalIgnoreCase)).Select(x => x.World).Distinct().OrderBy(x => x))
                list.Add(("w:" + w, "    " + w));
        }
        // keep a saved choice listed even when nothing there is up right now
        if (Cfg.BoardWhere != "" && list.All(x => x.Item1 != Cfg.BoardWhere))
            list.Add((Cfg.BoardWhere, Cfg.BoardWhere[(Cfg.BoardWhere.IndexOf(':') + 1)..]));
        return list;
    }

    private static bool PfMature(PfListing p) =>
        p.Mature || p.Tags.Contains("nsfw", StringComparison.OrdinalIgnoreCase) || p.Tags.Contains("18+");

    private void LoadPf(string kind, string section, string sub, string q)
    {
        if (!Cfg.BoardShowPartyFinder)
        {
            pfList = [];
            return;
        }
        var dc = "";   // every data centre; grouped on the board, yours first
        Task.Run(async () =>
        {
            try
            {
                var res = await Plugin.Api.PartyFinder(dc, kind, section, sub, q);
                await Plugin.Framework.RunOnFrameworkThread(() =>
                {
                    pfList = res.Results;
                    foreach (var l in pfList) l.Description = PlainText.Clean(l.Description);   // listings shared by older versions
                    if (pfSel != null) pfSel = pfList.FirstOrDefault(x => x.Id == pfSel.Id) ?? pfSel;
                });
            }
            catch (Exception e)
            {
                Plugin.Log.Debug("Commsphere PF list: " + e.Message);
            }
        });
    }

    // editor
    private PostDraft? boardEdit;
    private string? boardEditId;
    private int editKind, editSection, editChar;
    private string reportPostText = "";

    // interest / applicants
    private readonly Dictionary<string, MyApplication> myApps = [];
    private string? applicantsFor;
    private List<Applicant> applicants = [];
    private string applyText = "";
    private int applyChar;
    private List<Team> myTeams = [];        // the ones you run
    private List<Team> joinedTeams = [];    // and every one you're in
    private int editTeam;
    private string editDate = "", editTime = "";
    private int editZone;   // 0 = my local time, 1 = server time (UTC)

    /// <summary>"Sat Dec 27, 2:00 PM your time  ·  20:00 ST  ·  in 3 days"</summary>
    public static string EventTime(long ms)
    {
        var utc = DateTimeOffset.FromUnixTimeMilliseconds(ms);
        var local = utc.ToLocalTime();
        var left = utc - DateTimeOffset.UtcNow;
        var rel = left.TotalMinutes < -60 ? "started" :
            left.TotalMinutes < 0 ? "happening now" :
            left.TotalHours < 1 ? $"in {(int)left.TotalMinutes} min" :
            left.TotalDays < 1 ? $"in {(int)left.TotalHours} h" :
            $"in {(int)left.TotalDays} day{((int)left.TotalDays == 1 ? "" : "s")}";
        return $"{local:ddd MMM d, h:mm tt} your time  \u00B7  {utc:HH:mm} ST  \u00B7  {rel}";
    }

    private long? ParseStart()
    {
        if (editDate.Trim() == "" && editTime.Trim() == "")
            return null;
        if (!DateTime.TryParseExact($"{editDate.Trim()} {editTime.Trim()}", ["yyyy-MM-dd H:mm", "yyyy-MM-dd HH:mm", "yyyy-M-d H:mm"],
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dt))
            return -1;
        var off = editZone == 1 ? TimeSpan.Zero : TimeZoneInfo.Local.GetUtcOffset(dt);
        return new DateTimeOffset(dt, off).ToUnixTimeMilliseconds();
    }

    private static bool PostHidden(BoardPost p)
    {
        var cfg = Plugin.Config;
        if (!cfg.MatureFilter || cfg.MatureAllowed.Contains("post:" + p.Id))
            return false;
        if (p.Mature)
            return true;
        var text = $"{p.Title} {p.Body} {p.Tags}";
        return cfg.MatureWords.Any(w => w.Length > 1 && text.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    private void LoadMyApplications()
    {
        if (!Ses.SignedIn)
            return;
        Task.Run(async () =>
        {
            try
            {
                var res = await Plugin.Api.MyApplications();
                await Plugin.Framework.RunOnFrameworkThread(() =>
                {
                    myApps.Clear();
                    foreach (var a in res.Results)
                        myApps[a.PostId] = a;
                });
            }
            catch (Exception e)
            {
                Plugin.Log.Debug("Commsphere: my applications: " + e.Message);
            }
        });
    }

    private void LoadMyTeams()
    {
        if (!Ses.SignedIn)
            return;
        Task.Run(async () =>
        {
            try
            {
                var res = await Plugin.Api.Teams("", "", false, true, 0);
                await Plugin.Framework.RunOnFrameworkThread(() => { myTeams = res.Results.Where(t => t.Mine).ToList(); joinedTeams = res.Results; });
            }
            catch (Exception e)
            {
                Plugin.Log.Debug("Commsphere: my teams: " + e.Message);
            }
        });
    }

    private void LoadApplicants(string postId)
    {
        applicantsFor = postId;
        applicants = [];
        Ses.Act(api => api.Applicants(postId), r => { if (applicantsFor == postId) applicants = r.Results; });
    }

    private static Vector4 KindColor(string kind) => kind switch
    {
        "recruiting" => Gold,
        "looking" => Aqua,
        "advert" => Orange,
        "event" => Green,
        _ => White,
    };

    private void LoadBoard(bool more)
    {
        if (boardLoading || string.IsNullOrEmpty(Cfg.ServerUrl))
            return;
        boardLoading = true;
        boardError = "";
        var offset = more ? board.Count : 0;
        var kind = boardKind == 0 ? "" : BoardLabels.Kinds[boardKind - 1];
        string section = "", sub = "";
        if (boardSection == 1) section = "fc";
        else if (boardSection >= 2) (section, sub, _) = BoardLabels.Sections[boardSection - 2];
        var q = boardSearch.Trim();
        if (!more) LoadPf(kind, section, sub, q);
        Task.Run(async () =>
        {
            try
            {
                var res = await Plugin.Api.Board(kind, section, sub, "", q, offset);
                await Plugin.Framework.RunOnFrameworkThread(() =>
                {
                    if (!more) board.Clear();
                    board.AddRange(res.Results);
                    boardMore = res.More;
                    if (boardOpenId != null) { boardSel = board.FirstOrDefault(p => p.Id == boardOpenId) ?? boardSel; boardOpenId = null; }
                    if (boardSel != null)
                        boardSel = board.FirstOrDefault(p => p.Id == boardSel.Id);
                });
                if (!more) LoadMyApplications();
            }
            catch (ApiException e)
            {
                boardError = e.Message;
            }
            catch (Exception e)
            {
                Plugin.Log.Error(e, "Commsphere board failed");
                boardError = "Couldn't load the board. Details are in /xllog.";
            }
            finally
            {
                boardLoading = false;
                boardLoaded = true;
            }
        });
    }

    private void BoardTab(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        Options.PushFieldStyle();
        ImGui.SetCursorScreenPos(new Vector2(lx, top - 6 * S));
        ImGui.SetNextItemWidth(lw);
        var enter = ImGui.InputTextWithHint("##boardsearch", "Search posts and tags", ref boardSearch, 40, ImGuiInputTextFlags.EnterReturnsTrue);
        Options.PopFieldStyle();

        var query = $"{boardSearch.Trim()}|{boardKind}|{boardSection}";
        if (query != boardTyped)
        {
            boardTyped = query;
            boardTypedAt = DateTime.UtcNow;
        }
        if (!boardLoading && (enter || !boardLoaded || (query != boardQuery && (DateTime.UtcNow - boardTypedAt).TotalSeconds > 0.7)))
        {
            boardQuery = query;
            LoadBoard(false);
        }

        var listH = FillList(top + 56 * S, pMax, 160 * S, 5);
        ColumnHeader(lx, lw, top + 30 * S, "Post", "Server", "Type", "Looking for");
        RowLine(lx, lx + lw, top + 50 * S);
        ImGui.SetCursorScreenPos(new Vector2(lx - 40 * S, top + 56 * S));
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##boardlist", new Vector2(lw + 40 * S + ImGui.GetStyle().ScrollbarSize + 4 * S, listH)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var y = ImGui.GetCursorScreenPos().Y;
            var shown = 0;
            foreach (var p in board)
            {
                if (Cfg.Ignored.Contains(Configuration.Key(p.Name, p.HomeWorld)))
                    continue;
                if ((Cfg.BoardHideMature && p.Mature) || !InWhere(p.HomeWorld, ""))
                    continue;
                shown++;
                if (ListRow($"##post{p.Id}", lx, lw, y, boardSel?.Id == p.Id && boardEdit == null, (PostHidden(p) ? "[Mature post]" : p.Title) + (p.Mine ? "  *" : "") + (myApps.ContainsKey(p.Id) ? "  +" : ""), PostHidden(p) ? Soft : White,
                        p.HomeWorld, Soft, BoardLabels.Kind(p.Kind), KindColor(p.Kind), "Looking for"))
                {
                    boardSel = p;
                    pfSel = null;
                    boardEdit = null;
                    applicantsFor = null;
                }
                y += 40 * S;
            }

            // then what's up in Party Finder right now, every data centre, yours first, each under its own heading
            // where you are now first (that's the Party Finder you can join), then your home data centre, then the rest
            var myDc = PfWatch.MyDataCenter(pfList);
            var homeDc = PfWatch.HomeDataCenter(pfList);
            bool Is(string a, string b) => b != "" && a.Equals(b, StringComparison.OrdinalIgnoreCase);
            var groups = pfList.Where(p => !Cfg.Ignored.Contains(Configuration.Key(p.Name, p.HomeWorld)))
                .Where(p => !(Cfg.BoardHideMature && PfMature(p)) && InWhere(p.World, p.Dc))
                .GroupBy(p => p.Dc == "" ? "Other" : p.Dc)
                .OrderBy(g => Is(g.Key, myDc) ? 0 : Is(g.Key, homeDc) ? 1 : 2).ThenBy(g => g.Key)
                .ToList();
            if (groups.Count > 0)
            {
                using (Use(Small))
                    Text(new Vector2(lx + 14 * S, y + 10 * S), $"In Party Finder now ({groups.Sum(g => g.Count())})", Teal);
                y += 30 * S;
            }
            foreach (var g in groups)
            {
                var here = Is(g.Key, myDc);
                var home = Is(g.Key, homeDc);
                // a band of its own, so each data centre clearly starts a new section
                var bandCol = here || home ? Gold : Aqua;
                y += 6 * S;
                var b0 = new Vector2(lx, y);
                var b1 = new Vector2(lx + lw, y + 34 * S);
                DL.AddRectFilledMultiColor(b0, b1, U(bandCol with { W = 0.30f }), U(bandCol with { W = 0.04f }), U(bandCol with { W = 0.04f }), U(bandCol with { W = 0.30f }));
                DL.AddRectFilled(b0, new Vector2(lx + 4 * S, b1.Y), U(bandCol));
                DL.AddLine(new Vector2(lx, b1.Y), new Vector2(lx + lw, b1.Y), U(bandCol with { W = 0.8f }), 1.5f * S);
                using (Use(Menu))
                {
                    var head = g.Key.ToUpperInvariant();
                    var hs = Measure(head);
                    Text(new Vector2(lx + 14 * S, y + (34 * S - hs.Y) / 2), head, bandCol);
                    var note = $"{g.Count()} listing{(g.Count() == 1 ? "" : "s")}" + (here && home ? "  \u00B7  your data centre"
                        : here ? "  \u00B7  you're visiting here"
                        : home ? "  \u00B7  your home data centre" : "");
                    using (Use(Small))
                        Text(new Vector2(lx + 24 * S + hs.X, y + (34 * S - Measure(note).Y) / 2 + 1 * S), note, here || home ? White : Soft);
                }
                y += 40 * S;
            foreach (var p in g)
            {
                shown++;
                var hidden = PfHidden(p);
                var mature = PfMature(p);
                if (ListRow($"##pf{p.Id}", lx, lw, y, pfSel?.Id == p.Id && boardEdit == null, hidden ? "[Mature listing]" : p.Title, hidden ? Soft : LightAqua,
                        (mature ? "18+ \u00B7 " : "") + p.World, mature ? Red : Soft, BoardLabels.Kind(p.Kind), KindColor(p.Kind), "Looking for"))
                {
                    pfSel = p;
                    boardSel = null;
                    boardEdit = null;
                    applicantsFor = null;
                }
                y += 40 * S;
            }
            }
            if (shown == 0)
                using (Use(Small))
                    Text(new Vector2(lx + 14 * S, y + 10 * S),
                        boardLoading ? "Loading..." : boardError != "" ? boardError : string.IsNullOrEmpty(Cfg.ServerUrl) ? "Add the server address in Settings first." : "No posts here yet. Be the first!",
                        boardError != "" ? Red : Soft);
            if (boardMore && !boardLoading)
            {
                ImGui.SetCursorScreenPos(new Vector2(lx + 14 * S, y + 6 * S));
                if (Options.Btn("Load more"))
                    LoadBoard(true);
                y += 40 * S;
            }
            ImGui.SetCursorScreenPos(new Vector2(lx, y));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();
        Options.PopFieldStyle();

        var by = top + 56 * S + listH + 14 * S;
        Options.PushFieldStyle();
        ImGui.SetCursorScreenPos(new Vector2(lx + 10 * S, by));
        Options.Dropdown("##boardkind", "Type", ref boardKind, KindFilter, 150 * S);
        ImGui.SameLine();
        Options.Dropdown("##boardsec", "Section", ref boardSection, SectionFilter, lw - 175 * S);
        // where: everywhere, one data centre, or one world (from what's on the board right now)
        by += 44 * S;
        var places = WherePlaces();
        var wi = Math.Max(0, places.FindIndex(x => x.Key == Cfg.BoardWhere));
        var names = places.Select(x => x.Label).ToArray();
        ImGui.SetCursorScreenPos(new Vector2(lx + 10 * S, by));
        if (Options.Dropdown("##boardwhere", "Where", ref wi, names, lw - 175 * S))
        {
            Cfg.BoardWhere = places[wi].Key;
            Cfg.Save();
        }
        Options.PopFieldStyle();
        if (TickBox("##hide18", "Hide 18+", Cfg.BoardHideMature, new Vector2(lx + lw - 150 * S, by + 2 * S), 150 * S))
        {
            Cfg.BoardHideMature = !Cfg.BoardHideMature;
            Cfg.Save();
        }
        by += 44 * S;
        if (Ses.Current != null && Options.Plate("+ New post", new Vector2(lx + 10 * S, by), 150 * S))
            StartEdit(null);
        if (Options.Plate("Refresh", new Vector2(lx + 175 * S, by), 110 * S))
            LoadBoard(false);
        var (pfc, pfh) = Hit("##showpf", new Vector2(lx + 300 * S, by), new Vector2(lw - 300 * S, 32 * S));
        if (pfc)
        {
            Cfg.BoardShowPartyFinder = !Cfg.BoardShowPartyFinder;
            Cfg.Save();
            LoadBoard(false);
        }
        // a real tick box, so it reads as on/off rather than a label
        var on = Cfg.BoardShowPartyFinder;
        var bp = new Vector2(lx + 304 * S, by + 9 * S);
        var bx = 14 * S;
        DL.AddRectFilled(bp, bp + new Vector2(bx), U(on ? new Vector4(0.36f, 0.2f, 0.85f, 1f) : new Vector4(0.02f, 0.08f, 0.2f, 0.9f)), 2 * S);
        DL.AddRect(bp, bp + new Vector2(bx), U(pfh ? Gold : new Vector4(0.55f, 0.9f, 1f, 0.8f)), 2 * S, ImDrawFlags.None, 1.2f * S);
        if (on)
        {
            DL.AddLine(bp + new Vector2(3, 7) * S, bp + new Vector2(6, 10) * S, U(Gold), 2 * S);
            DL.AddLine(bp + new Vector2(6, 10) * S, bp + new Vector2(11, 3.5f) * S, U(Gold), 2 * S);
        }
        using (Use(Small))
        {
            Text(new Vector2(bp.X + bx + 8 * S, by + 2 * S), "Show Party", pfh ? Gold : on ? White : Soft);
            Text(new Vector2(bp.X + bx + 8 * S, by + 17 * S), "Finder listings", pfh ? Gold : on ? White : Soft);
        }
        if (pfh) ImGui.SetTooltip(on ? "Party Finder listings shared by Commsphere players show on this board. Click to hide them."
                                     : "Party Finder listings are hidden. Click to show them on this board.");

        Panel(pMin, pMax);
        if (boardEdit != null)
        {
            PostEditor(pMin, pMax, max);
            return;
        }
        if (pfSel != null)
        {
            if (PfHidden(pfSel))
            {
                PanelText(pMin, "Mature listing", "This Party Finder listing looks mature, or has words on your mature filter list. Show it anyway?");
                if (Options.Plate("Show anyway", pMin + new Vector2(30, 140) * S, 180 * S))
                {
                    Cfg.MatureAllowed.Add("pf:" + pfSel.Id);
                    Cfg.Save();
                }
                return;
            }
            PfDetail(pfSel, pMin, pMax, max);
            return;
        }
        if (boardSel == null)
        {
            PanelText(pMin, "",
                "Recruiting, looking for, adverts and events. Draft players to your FC's Blitzball team, find an FC for your adventurer, " +
                "advertise a venue or a story, or look for RP partners. Posts come down on their own after the days you pick.\n\n" +
                (Ses.Current == null ? "Link a character in Characters to post." : "Press + New post to put one up."));
            return;
        }
        if (PostHidden(boardSel))
        {
            PanelText(pMin, "Mature post", "This post is marked mature, or has words on your mature filter list. Show it anyway?");
            if (Options.Plate("Show anyway", pMin + new Vector2(30, 140) * S, 180 * S))
            {
                Cfg.MatureAllowed.Add("post:" + boardSel.Id);
                Cfg.Save();
            }
            return;
        }
        if (applicantsFor == boardSel.Id && boardSel.Mine)
        {
            ApplicantsView(boardSel, pMin, pMax, max);
            return;
        }
        PostDetail(boardSel, pMin, pMax, max);
    }

    private void ApplicantsView(BoardPost p, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        var x = pMin.X + 30 * S;
        using (Use(Blitz.Title))
            Text(new Vector2(x, pMin.Y + 22 * S), p.Kind == "event" ? "Going" : "Interested", White);
        using (Use(Small))
            Text(new Vector2(x, pMin.Y + 58 * S), p.TeamName != "" ? $"\"{Short(p.Title, 40)}\"  \u00B7  accepting drafts them onto {p.TeamName}" : $"\"{Short(p.Title, 50)}\"", Teal);
        VioletLine(x - 4 * S, pMax.X - 26 * S, pMin.Y + 80 * S);

        ImGui.SetCursorScreenPos(new Vector2(x, pMin.Y + 92 * S));
        var w = pMax.X - x - 30 * S;
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##applicants", new Vector2(w, pMax.Y - pMin.Y - 110 * S)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            if (applicants.Count == 0)
                ImGui.TextColored(Soft, Ses.Busy ? "Loading..." : "Nobody yet. Bump the post to bring it back to the top.");
            foreach (var a in applicants)
            {
                var y = ImGui.GetCursorScreenPos().Y;
                var face = ImageCache.Get(a.Face);
                var fs = 44 * S;
                DL.AddRectFilled(new Vector2(x - 2 * S, y - 2 * S), new Vector2(x + fs + 2 * S, y + fs + 2 * S), U(0.8f, 0.85f, 0.95f, 1));
                if (face != null) DL.AddImage(face.Handle, new Vector2(x, y), new Vector2(x + fs, y + fs), Vector2.Zero, Vector2.One, U(1, 1, 1, 1));
                else DL.AddRectFilled(new Vector2(x, y), new Vector2(x + fs, y + fs), U(0.05f, 0.2f, 0.4f, 1));
                using (Use(Menu))
                    Text(new Vector2(x + fs + 14 * S, y), a.Name, White);
                var st = a.Status == "accepted" ? ("ACCEPTED", Green) : a.Status == "declined" ? ("DECLINED", Red) : (a.Ic == 1 ? "IN CHARACTER" : "", Green);
                using (Use(Small))
                {
                    Text(new Vector2(x + fs + 14 * S, y + 26 * S), Disguise.Home(a.World), Soft);
                    if (st.Item1 != "") TextRight(new Vector2(x + w - 10 * S, y + 4 * S), st.Item1, st.Item2);
                }
                ImGui.SetCursorScreenPos(new Vector2(x + fs + 14 * S, y + 48 * S));
                ImGui.PushTextWrapPos(w - 20 * S);
                UText(White, a.Message == "" ? "(no message)" : a.Message);
                ImGui.PopTextWrapPos();
                ImGui.SetCursorScreenPos(new Vector2(x + fs + 14 * S, ImGui.GetCursorScreenPos().Y + 4 * S));
                if (Options.SmallBtn($"View profile##v{a.Id}")) { dirTab = 0; ShowPlayerHere(a.Name, a.World); }
                ImGui.SameLine();
                if (Options.SmallBtn($"Copy /tell##t{a.Id}")) { ImGui.SetClipboardText($"/tell {a.Name}@{a.World} "); Ses.Note("Copied. Paste it in chat to send a tell."); }
                if (a.Status != "accepted")
                {
                    ImGui.SameLine();
                    if (Options.SmallBtn(p.TeamName != "" ? $"Draft##a{a.Id}" : $"Accept##a{a.Id}"))
                    {
                        if (p.TeamName != "") ImGui.OpenPopup($"draft{a.Id}");
                        else Decide(p, a, "accepted", "");
                    }
                }
                if (a.Status == "open")
                {
                    ImGui.SameLine();
                    if (Options.SmallBtn($"Decline##d{a.Id}")) Decide(p, a, "declined", "");
                }
                if (ImGui.BeginPopup($"draft{a.Id}"))
                {
                    Options.VioletTitle($"Draft {a.Name} to {p.TeamName} as");
                    for (var i = 0; i < TeamLabels.PositionNames.Length; i++)
                        if (ImGui.Selectable($"{TeamLabels.PositionNames[i]}##pos{i}"))
                            Decide(p, a, "accepted", TeamLabels.Positions[i]);
                    ImGui.EndPopup();
                }
                ImGui.Dummy(new Vector2(1, 10 * S));
                RowLine(x, x + w - 10 * S, ImGui.GetCursorScreenPos().Y - 5 * S);
            }
        }
        ImGui.EndChild();
        Options.PopFieldStyle();
        Hints(pMin, max, ("B", "Back to the post", () => applicantsFor = null), ("F", "Refresh", () => LoadApplicants(p.Id)));
    }

    private void Decide(BoardPost p, Applicant a, string status, string position) =>
        Ses.Act(api => api.Decide(a.Id, status, position), _ => LoadApplicants(p.Id),
            status == "declined" ? "Declined." : p.TeamName != "" ? $"Drafted onto {p.TeamName}!" : "Accepted.");

    private static string Short(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "\u2026";

    private void PostDetail(BoardPost p, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        var x = pMin.X + 30 * S;
        var w = pMax.X - x - 30 * S;
        var y = pMin.Y + 24 * S;

        // kind badge + section
        var kc = KindColor(p.Kind);
        using (Use(Small))
        {
            var kind = BoardLabels.Kind(p.Kind).ToUpperInvariant();
            var ks = Measure(kind);
            DL.AddRectFilled(new Vector2(x, y), new Vector2(x + ks.X + 16 * S, y + ks.Y + 6 * S), U(kc with { W = 0.25f }));
            DL.AddRect(new Vector2(x, y), new Vector2(x + ks.X + 16 * S, y + ks.Y + 6 * S), U(kc), 0, ImDrawFlags.None, 1.2f * S);
            Text(new Vector2(x + 8 * S, y + 3 * S), kind, kc);
            Text(new Vector2(x + ks.X + 30 * S, y + 3 * S), BoardLabels.Section(p.Section, p.Sub), Teal);
        }
        y += 34 * S;
        ImGui.SetCursorScreenPos(new Vector2(x, y));
        WrapAt(x + w);
        using (Use(Blitz.Title))
            UText(White, p.Title);
        ImGui.PopTextWrapPos();
        y = ImGui.GetCursorScreenPos().Y + 6 * S;
        VioletLine(x - 4 * S, pMax.X - 26 * S, y);
        y += 14 * S;

        // poster
        var face = ImageCache.Get(p.Face);
        var fs = 52 * S;
        DL.AddRectFilled(new Vector2(x - 3 * S, y - 3 * S), new Vector2(x + fs + 3 * S, y + fs + 3 * S), U(0.8f, 0.85f, 0.95f, 1));
        if (face != null) DL.AddImage(face.Handle, new Vector2(x, y), new Vector2(x + fs, y + fs), Vector2.Zero, Vector2.One, U(1, 1, 1, 1));
        else DL.AddRectFilled(new Vector2(x, y), new Vector2(x + fs, y + fs), U(0.05f, 0.2f, 0.4f, 1));
        using (Use(Menu))
            Text(new Vector2(x + fs + 16 * S, y + 2 * S), p.Name, White);
        using (Use(Small))
            Text(new Vector2(x + fs + 16 * S, y + 30 * S), $"{Disguise.Home(p.HomeWorld)}{(p.Ic == 1 ? "   \u00B7   ON AIR" : "")}", p.Ic == 1 ? Green : Soft);
        y += fs + 20 * S;

        // facts
        void Fact(string label, string value)
        {
            if (value == "") return;
            using (Use(Small)) Text(new Vector2(x, y + 2 * S), label, Teal);
            ImGui.SetCursorScreenPos(new Vector2(x + 72 * S, y));   // just past the widest label ("Starts")
            UText(Orange, value);
            y += 26 * S;
        }
        if (p.TeamName != "")
        {
            using (Use(Small)) Text(new Vector2(x, y + 2 * S), "For", Teal);
            var (tc, th) = Hit($"##postteam{p.Id}", new Vector2(x + 110 * S, y), new Vector2(Measure(p.TeamName).X + 10 * S, 22 * S));
            Text(new Vector2(x + 110 * S, y), p.TeamName + "  >", th ? Gold : Aqua);
            if (tc && p.TeamId != null) OpenTeam(p.TeamId);
            y += 26 * S;
        }
        if (p.Starts is long starts)
            Fact("Starts", EventTime(starts));
        if (p.Kind == "event")
            Fact("Going", p.Going.ToString());
        Fact("World", p.World);
        Fact("Where", p.Location);
        Fact("When", p.When);
        Fact("Tags", p.Tags);
        var left = DateTimeOffset.FromUnixTimeMilliseconds(p.Expires) - DateTimeOffset.UtcNow;
        Fact("Up for", left.TotalDays >= 1 ? $"{(int)left.TotalDays} more days" : $"{Math.Max(0, (int)left.TotalHours)} more hours");
        y += 8 * S;

        // body
        if (p.Body != "")
        {
            ImGui.SetCursorScreenPos(new Vector2(x, y));
            if (ImGui.BeginChild("##postbody", new Vector2(w, Math.Max(60 * S, pMax.Y - y - 20 * S))))
            {
                ImGui.SetWindowFontScale(Blitz.Fs);
                ImGui.PushTextWrapPos(w - 10 * S);
                UText(White, p.Body);
                ImGui.PopTextWrapPos();
            }
            ImGui.EndChild();
        }

        PostReportPopup(p);
        ApplyPopup(p);
        if (p.Mine)
        {
            var mine = new List<(string, string, Action)>
            {
                ("A", p.Kind == "event" ? $"Going ({p.Going})" : $"Interested ({p.Applicants})", () => LoadApplicants(p.Id)),
                ("E", "Edit", () => StartEdit(p)),
                ("B", "Bump", () => Ses.BumpPost(p.Id, () => LoadBoard(false))),
            };
            // events can be pinned to a spot: around their start time they show as a gold star on the map
            if (p.Kind == "event")
                mine.Add(("P", p.Pin == null ? "Pin to my spot" : "Unpin", () =>
                {
                    if (p.Pin != null) Ses.Act(api => api.UnpinEvent(p.Id), _ => LoadBoard(false), "Unpinned.");
                    else if (RpMap.Where() is { } here)
                        Ses.Act(api => api.PinEvent(p.Id, here), _ => LoadBoard(false), $"Pinned to {here.Zone}. From an hour before it starts, people scanning the map see a gold star there.");
                    else Ses.Note("Step into the world first.", true);
                }));
            mine.Add(("D", "Take down", () => Confirm.Ask("Take this post down?",
                $"\"{p.Title}\" comes off the board, with its replies and sign-ups.",
                "Take it down", () => Ses.DeletePost(p.Id, () => { boardSel = null; LoadBoard(false); }))));
            Hints(pMin, max, mine.ToArray());
        }
        else
        {
            Hints(pMin, max,
                ("V", "View profile", () => { dirTab = 0; ShowPlayerHere(p.Name, p.HomeWorld); }),
                ("I", p.Kind == "event"
                        ? (myApps.ContainsKey(p.Id) ? "Going (change)" : "I'm going")
                        : myApps.TryGetValue(p.Id, out var mine) ? $"Interested ({mine.Status switch { "accepted" => "accepted!", "declined" => "declined", _ => "sent" }})" : "I'm interested",
                    () => { applyText = ""; ImGui.OpenPopup("applypop"); }),
                ("T", "Copy /tell", () =>
                {
                    ImGui.SetClipboardText($"/tell {p.Name}@{p.HomeWorld} ");
                    Ses.Note("Copied. Paste it in chat to send a tell.");
                }),
                ("R", "Report", () => ImGui.OpenPopup("postreport")));
        }
    }

    private void ApplyPopup(BoardPost p)
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("applypop"))
        {
            var chars = Ses.Me?.Characters ?? [];
            if (chars.Count == 0)
            {
                ImGui.TextColored(White, "Link a character in Characters first.");
                ImGui.EndPopup();
                Options.PopFieldStyle();
                return;
            }
            Options.VioletTitle(p.Kind == "event" ? (myApps.ContainsKey(p.Id) ? "You're going" : "I'm going") : myApps.ContainsKey(p.Id) ? "Update your interest" : "I'm interested");
            ImGui.TextColored(White, "As");
            ImGui.SameLine();
            applyChar = Math.Clamp(applyChar, 0, chars.Count - 1);
            Options.Dropdown("##applychar", "Character", ref applyChar, chars.Select(c => $"{c.Name} @ {c.World}").ToArray(), 300 * S);
            ImGui.TextColored(White, "A short message (optional). They'll see your profile too.");
            ImGui.InputTextMultiline("##applytext", ref applyText, 500, new Vector2(460 * S, 80 * S));
            if (Options.Btn("Send"))
            {
                var ch = chars[applyChar];
                Ses.Act(api => api.Apply(p.Id, ch.Id, applyText), _ => LoadMyApplications(), "Sent! They'll see you on their list.");
                ImGui.CloseCurrentPopup();
            }
            if (myApps.ContainsKey(p.Id))
            {
                ImGui.SameLine();
                if (Options.Btn("Withdraw"))
                {
                    Ses.Act(api => api.Withdraw(p.Id), _ => { myApps.Remove(p.Id); }, "Withdrawn.");
                    ImGui.CloseCurrentPopup();
                }
            }
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    private void PfDetail(PfListing p, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        var x = pMin.X + 30 * S;
        var w = pMax.X - x - 30 * S;
        var y = pMin.Y + 24 * S;
        var kc = KindColor(p.Kind);
        using (Use(Small))
        {
            var kind = BoardLabels.Kind(p.Kind).ToUpperInvariant();
            var ks = Measure(kind);
            DL.AddRectFilled(new Vector2(x, y), new Vector2(x + ks.X + 16 * S, y + ks.Y + 6 * S), U(kc with { W = 0.25f }));
            DL.AddRect(new Vector2(x, y), new Vector2(x + ks.X + 16 * S, y + ks.Y + 6 * S), U(kc), 0, ImDrawFlags.None, 1.2f * S);
            Text(new Vector2(x + 8 * S, y + 3 * S), kind, kc);
            var tx = x + ks.X + 30 * S;
            if (PfMature(p))
            {
                // the rating is a badge of its own, not part of the name
                var ms = Measure("NSFW");
                var red = new Vector4(1f, 0.35f, 0.4f, 1f);
                DL.AddRectFilled(new Vector2(tx - 6 * S, y), new Vector2(tx + ms.X + 10 * S, y + ms.Y + 6 * S), U(red with { W = 0.25f }));
                DL.AddRect(new Vector2(tx - 6 * S, y), new Vector2(tx + ms.X + 10 * S, y + ms.Y + 6 * S), U(red), 0, ImDrawFlags.None, 1.2f * S);
                Text(new Vector2(tx + 2 * S, y + 3 * S), "NSFW", red);
                tx += ms.X + 30 * S;
            }
            Text(new Vector2(tx, y + 3 * S), $"PARTY FINDER  \u00B7  {BoardLabels.Section(p.Section, p.Sub)}", Teal);
        }
        y += 34 * S;
        ImGui.SetCursorScreenPos(new Vector2(x, y));
        WrapAt(x + w);
        using (Use(Blitz.Title))
            UText(White, p.Title);
        ImGui.PopTextWrapPos();
        y = ImGui.GetCursorScreenPos().Y + 6 * S;
        VioletLine(x - 4 * S, pMax.X - 26 * S, y);
        y += 14 * S;

        using (Use(Menu))
            Text(new Vector2(x, y), p.Name, White);
        using (Use(Small))
            Text(new Vector2(x, y + 28 * S), Everyone.On ? $"Listed in {p.Dc}" : $"{p.HomeWorld}  \u00B7  listed on {p.World} ({p.Dc})", Soft);
        y += 56 * S;

        void Fact(string label, string value)
        {
            if (value == "") return;
            using (Use(Small)) Text(new Vector2(x, y + 2 * S), label, Teal);
            ImGui.SetCursorScreenPos(new Vector2(x + 72 * S, y));   // just past the widest label ("Starts")
            UText(Orange, value);
            y += 26 * S;
        }
        Fact("Where", p.Location);
        Fact("Tags", p.Tags);
        var left = DateTimeOffset.FromUnixTimeMilliseconds(p.Expires) - DateTimeOffset.UtcNow;
        Fact("Up for", left.TotalMinutes < 1 ? "closing now" : left.TotalHours >= 1 ? $"about {(int)left.TotalHours} h {left.Minutes} min" : $"about {(int)left.TotalMinutes} min");
        y += 8 * S;

        ImGui.SetCursorScreenPos(new Vector2(x, y));
        if (ImGui.BeginChild("##pfbody", new Vector2(w, Math.Max(60 * S, pMax.Y - y - 40 * S))))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            ImGui.PushTextWrapPos(w - 10 * S);
            UText(White, p.Description);
            ImGui.PopTextWrapPos();
        }
        ImGui.EndChild();
        using (Use(Small))
            TextWrapped(new Vector2(x, pMax.Y - 44 * S), "Tags are a best guess from the listing's text. Join through the game's Party Finder.", Soft, pMax.X - 30 * S);

        Options.PushFieldStyle();
        if (ImGui.BeginPopup("pfreport"))
        {
            Options.VioletTitle("Report This Listing");
            ImGui.TextColored(White, "It's hidden from Commsphere if moderators agree. To report it to Square Enix, use the game's own report.");
            ImGui.InputTextMultiline("##pfreason", ref reportPfText, 500, new Vector2(460 * S, 90 * S));
            if (Options.Btn("Send report"))
            {
                Ses.Report(p.Name, p.HomeWorld, null, reportPfText, null, null, p.Id);
                reportPfText = "";
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();

        Hints(pMin, max,
            ("V", "View profile", () => { dirTab = 0; ShowPlayerHere(p.Name, p.HomeWorld); }),
            ("T", "Copy /tell", () =>
            {
                ImGui.SetClipboardText($"/tell {p.Name}@{p.HomeWorld} ");
                Ses.Note("Copied. Paste it in chat to send a tell.");
            }),
            ("R", "Report", () => ImGui.OpenPopup("pfreport")));
    }

    /// <summary>Show a player's card in the Directory's Players tab.</summary>
    private void ShowPlayerHere(string name, string world)
    {
        viewing = (name, world);
        show = Show.About;
    }

    private void PostReportPopup(BoardPost p)
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("postreport"))
        {
            Options.VioletTitle("Report This Post");
            ImGui.TextColored(White, "For posts that break the rules (harassment, real-life info, illegal content, spam).");
            ImGui.InputTextMultiline("##postreason", ref reportPostText, 500, new Vector2(460 * S, 90 * S));
            if (Options.Btn("Send report"))
            {
                Ses.Report(p.Name, p.HomeWorld, null, reportPostText, p.Id);
                reportPostText = "";
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    // ---------- editor ----------

    private void StartEdit(BoardPost? p)
    {
        var chars = Ses.Me?.Characters ?? [];
        if (chars.Count == 0)
            return;
        var current = Ses.Current ?? chars[0];
        boardEditId = p?.Id;
        boardEdit = p == null
            ? new PostDraft { CharacterId = current.Id, World = current.World }
            : new PostDraft
            {
                CharacterId = chars.FirstOrDefault(c => c.Name == p.Name && c.World == p.HomeWorld)?.Id ?? current.Id,
                Kind = p.Kind, Section = p.Section, Sub = p.Sub, Title = p.Title, Body = p.Body, Tags = p.Tags,
                World = p.World, Location = p.Location, When = p.When,
                Days = Math.Clamp((int)Math.Round((p.Expires - p.Created) / 86_400_000.0), 1, 30),
            };
        editKind = Math.Max(0, Array.IndexOf(BoardLabels.Kinds, boardEdit.Kind));
        editSection = BoardLabels.SectionIndex(boardEdit.Section, boardEdit.Sub);
        editChar = Math.Max(0, chars.FindIndex(c => c.Id == boardEdit.CharacterId));
        if (p != null) { boardEdit.Mature = p.Mature; boardEdit.TeamId = p.TeamId; boardEdit.Starts = p.Starts; }
        editZone = 0;
        if (boardEdit.Starts is long st)
        {
            var lt = DateTimeOffset.FromUnixTimeMilliseconds(st).ToLocalTime();
            editDate = lt.ToString("yyyy-MM-dd");
            editTime = lt.ToString("HH:mm");
        }
        else
        {
            editDate = "";
            editTime = "";
        }
        editTeam = Math.Max(0, myTeams.FindIndex(t => t.Id == boardEdit.TeamId) + 1);
        LoadMyTeams();
    }

    private void PostEditor(Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        var d = boardEdit!;
        var chars = Ses.Me?.Characters ?? [];
        if (chars.Count == 0)
        {
            boardEdit = null;
            return;
        }

        using (Use(Blitz.Title))
            Text(pMin + new Vector2(30, 22) * S, boardEditId == null ? "New post" : "Edit post", White);
        VioletLine(pMin.X + 26 * S, pMax.X - 26 * S, pMin.Y + 64 * S);

        // the form scrolls: every field explains itself underneath
        ImGui.SetCursorScreenPos(new Vector2(pMin.X + 4 * S, pMin.Y + 72 * S));
        Options.PushFieldStyle();
        ImGui.BeginChild("##postform", new Vector2(pMax.X - pMin.X - 8 * S, pMax.Y - pMin.Y - 78 * S));
        ImGui.SetWindowFontScale(Blitz.Fs);
        var o = Options.Fit(pMin, pMax, ImGui.GetCursorScreenPos().Y + 8 * S, 460);
        o.Choice("Kind", ref editKind, KindPick, "Recruiting: you're looking for people (draft players, FC members).\nLooking for: you want a team, FC or group.\nAdvert: a venue, shop or service.\nEvent: something happening at a set time.");
        o.Choice("Section", ref editSection, SectionPick, "Blitzball teams sit under Free Company: pick \"FC > Blitzball team\" to draft players or find a team.");
        var names = chars.Select(c => $"{c.Name} @ {c.World}").ToArray();
        o.Choice("Contact", ref editChar, names, "Which of your characters people should send tells to. Their profile is linked from the post.");
        var teamNames = new[] { "(none)" }.Concat(myTeams.Select(t => t.Kind == "blitzball" ? $"{(t.ParentName != "" ? t.ParentName + " > " : "Blitzball: ")}{t.Name}" : "FC: " + t.Name)).ToArray();
        editTeam = Math.Clamp(editTeam, 0, teamNames.Length - 1);
        o.Choice("FC / team", ref editTeam, teamNames, "Recruiting for your FC or one of its Blitzball teams? Pick it, and accepting someone who's interested drafts them onto its roster. Set these up in Directory > FCs.");
        var mature = d.Mature;
        o.Toggle("Mature", ref mature, "Mark posts with mature themes. People with the mature filter on see \"[Mature post]\" until they choose to show it.");
        d.Mature = mature;
        string title = d.Title, world = d.World, where = d.Location, when = d.When, tags = d.Tags;
        o.TextField("Title", ref title, 80, "A short headline, like \"Drafting strikers for our Blitzball team\".");
        o.TextField("World", ref world, 20, "Where it happens. Defaults to the contact character's world.");
        o.TextField("Where", ref where, 80, "Optional: a ward and plot, a city, or \"anywhere\".");
        if (editKind == 3)
        {
            o.TextField("Date", ref editDate, 10, "The event's date, like 2026-12-27.", "YYYY-MM-DD");
            o.TextField("Start", ref editTime, 5, "24-hour time, like 20:00.", "HH:MM");
            o.Choice("Time is in", ref editZone, ["My local time", "Server time (ST)"], "Everyone sees the start in their own time zone, plus ST.");
            var st = ParseStart();
            o.Note(st == null ? "Add a date and start time so it shows in everyone's own time." : st < 0 ? "That date or time doesn't read right." : EventTime(st.Value),
                st < 0 ? Red : Soft);
        }
        o.TextField("When", ref when, 80, editKind == 3 ? "Optional extra: \"doors open 30 min early\"..." : "Optional: \"Fridays 8pm ST\", \"Dec 28, 9pm Central\"...");
        o.TextField("Tags", ref tags, 120, "Optional words people can search, separated by commas.");
        var days = d.Days;
        o.Int("Days up", ref days, 1, 30, "The post comes down on its own after this many days. You can bump it once every 12 hours.");
        d.Title = title; d.World = world; d.Location = where; d.When = when; d.Tags = tags; d.Days = days;

        using (Use(Small)) Text(new Vector2(pMin.X + 40 * S, o.Y + 6 * S), "Details: what people should know (shown on the post)", Teal);
        ImGui.SetCursorScreenPos(new Vector2(pMin.X + 40 * S, o.Y + 28 * S));
        var body = d.Body;
        ImGui.InputTextMultiline("##postbodyedit", ref body, 2000, new Vector2(pMax.X - pMin.X - 90 * S, 180 * S));
        d.Body = body;
        ImGui.Dummy(new Vector2(1, 20 * S));
        ImGui.EndChild();
        Options.PopFieldStyle();

        d.Kind = BoardLabels.Kinds[Math.Clamp(editKind, 0, BoardLabels.Kinds.Length - 1)];
        (d.Section, d.Sub, _) = BoardLabels.Sections[Math.Clamp(editSection, 0, BoardLabels.Sections.Length - 1)];
        d.TeamId = editTeam > 0 && editTeam - 1 < myTeams.Count ? myTeams[editTeam - 1].Id : null;
        var start = d.Kind == "event" ? ParseStart() : null;
        var ch = chars[Math.Clamp(editChar, 0, chars.Count - 1)];
        if (d.CharacterId != ch.Id)
        {
            if (d.World == "" || chars.Any(c => c.Id == d.CharacterId && c.World == d.World)) d.World = ch.World;
            d.CharacterId = ch.Id;
        }

        Hints(pMin, max,
            ("S", boardEditId == null ? "Post it" : "Save", () =>
            {
                if (d.Title.Trim().Length < 3) { Ses.Note("Give the post a title.", true); return; }
                if (start < 0) { Ses.Note("Fix the event's date or time (YYYY-MM-DD and HH:MM).", true); return; }
                d.Starts = start;
                Ses.SavePost(boardEditId, d, saved => { boardEdit = null; boardSel = saved; LoadBoard(false); });
            }),
            ("B", "Cancel", () => boardEdit = null));
    }
}
