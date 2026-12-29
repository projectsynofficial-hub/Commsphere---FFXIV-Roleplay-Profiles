using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// A Blitzball team's matches, on its page: set one up, agree it with the other team, keep the score, and have both
/// sides confirm the result (then it counts on their records and goes in the players' Journals). The score is kept
/// by hand: however a league plays its matches, this only writes down what happened.
/// </summary>
public sealed partial class MainWindow
{
    private string matchDate = "", matchTime = "", matchPlace = "", matchStage = "", matchAway = "";
    private string? matchEditId;
    private Team? matchTeam;
    private string matchFind = "\u0001";
    private DateTime matchTyped;
    private List<Team> matchFound = [];

    private static bool RunsTeam(Team t) => t.Mine || t.Roster.Any(r => r.Me && r.Role == "captain");

    private float MatchesHeight(Team t) => t.Kind != "blitzball" ? 0 : 34 * S + Math.Clamp(Story.Matches.GetValueOrDefault(t.Id)?.Results.Count ?? 0, 1, 5) * 34 * S;

    private void MatchRows(Team t, float x, float w, float y)
    {
        if (!Story.Matches.TryGetValue(t.Id, out var list)) { using (Use(Small)) Text(new Vector2(x, y), "Matches", Teal); return; }
        using (Use(Small)) Text(new Vector2(x, y), "Matches", Teal);
        y += 24 * S;
        if (list.Results.Count == 0) { using (Use(Small)) Text(new Vector2(x + 6 * S, y + 4 * S), "None yet.", Soft); return; }
        foreach (var m in list.Results.Take(5))
        {
            var home = m.HomeTeam == t.Id;
            var (us, them) = home ? (m.HomeScore, m.AwayScore) : (m.AwayScore, m.HomeScore);
            var a = new Vector2(x, y);
            var b = new Vector2(x + w - 12 * S, y + 30 * S);
            var (clicked, hov) = Hit($"##match{m.Id}", a, b - a);
            if (hov) GlowBar(a, b);
            var mine = m.Side != "" && m.WaitingOn == m.Side;
            var (state, col) = m.Status switch
            {
                "live" => ($"LIVE  {us}\u2013{them}", Red),
                "done" => ($"{(us > them ? "Won" : us < them ? "Lost" : "Drew")}  {us}\u2013{them}", us > them ? Green : us < them ? Soft : Gold),
                "final" => (mine ? $"{us}\u2013{them}  Confirm?" : $"{us}\u2013{them}  to confirm", mine ? Gold : Soft),
                "asked" => (mine ? "Accept?" : "Waiting for them", mine ? Gold : Soft),
                _ => (Soon(m.Starts) == "now" ? "Ready to play" : "", Aqua),
            };
            float sw;
            using (Use(Small))
            {
                Text(new Vector2(x + 6 * S, y + 7 * S), m.Status is "planned" or "asked" ? Soon(m.Starts) == "now" ? "today" : DateTimeOffset.FromUnixTimeMilliseconds(m.Starts).ToLocalTime().ToString("d MMM h:mm tt") : Day(m.Starts), Orange);
                sw = Measure(state).X;
                TextRight(new Vector2(b.X - 8 * S, y + 7 * S), state, col);
            }
            using (Use(Menu)) Text(new Vector2(x + 140 * S, y + 3 * S), Fit($"vs {(home ? m.Away : m.Home)}{(m.Stage != "" ? $"  \u00B7  {m.Stage}" : "")}", w - 180 * S - sw), hov ? Gold : White);
            RowLine(a.X, b.X, b.Y);
            if (clicked) Plugin.Menu.Open($"vs {(home ? m.Away : m.Home)}", MatchMenu(t, m), ImGui.GetMousePos());
            y += 34 * S;
        }
    }

    private List<MenuItem> MatchMenu(Team t, BlitzMatch m)
    {
        void Do(string action, string ok) => Ses.Act(api => api.MatchAction(m.Id, action), _ => { Story.LoadMatches(t.Id); if (action == "confirm") OpenTeam(t.Id); }, ok);
        var mine = m.Side != "" && m.WaitingOn == m.Side;
        var l = new List<MenuItem>();
        if (m.Status == "asked" && mine) l.Add(new MenuItem("Accept the match", () => Do("accept", "It's on.")));
        if (m.Status == "final" && mine) l.Add(new MenuItem($"Confirm {m.HomeScore}\u2013{m.AwayScore}", () => Do("confirm", "Confirmed. It's on both teams' records.")));
        if (m.Status != "asked") l.Add(new MenuItem("Scoreboard", () => Plugin.Score.Show(m)));
        if (m.Side != "" && m.Status is "asked" or "planned" && m.Side != "") l.Add(new MenuItem("Change the time or place", () => StartMatch(t, m)));
        var other = m.HomeTeam == t.Id ? m.AwayTeam : m.HomeTeam;
        if (other != "") l.Add(new MenuItem("Their team page", () => OpenTeam(other)));
        if (m.Side != "" && m.Status != "done")
            l.Add(new MenuItem(m.Status == "asked" && mine ? "No thanks" : "Call it off", () => Confirm.Ask("Call off this match?", $"{m.Home} vs {m.Away} is taken down for both teams.", "Call it off",
                () => Ses.Act(api => api.CancelMatch(m.Id), _ => Story.LoadMatches(t.Id), "Called off.")), Danger: true, Gap: true));
        return l;
    }

    private bool openMatchPop;

    private void StartMatch(Team t, BlitzMatch? m)
    {
        matchEditId = m?.Id;
        matchTeam = null;
        var at = m != null ? DateTimeOffset.FromUnixTimeMilliseconds(m.Starts).LocalDateTime : DateTime.Today.AddDays(1).AddHours(20);
        matchDate = at.ToString("yyyy-MM-dd");
        matchTime = at.ToString("HH:mm");
        matchPlace = m?.Place ?? "";
        matchStage = m?.Stage ?? "";
        matchAway = m == null ? "" : m.HomeTeam == t.Id ? m.Away : m.Home;
        matchFound = [];
        openMatchPop = true;
    }

    private void MatchPopup(Team t)
    {
        if (openMatchPop) { ImGui.OpenPopup("matchpop"); openMatchPop = false; }
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("matchpop"))
        {
            Options.VioletTitle(matchEditId == null ? "New match" : $"vs {matchAway}");
            if (matchEditId == null)
            {
                ImGui.TextColored(White, "Against");
                ImGui.SetNextItemWidth(420 * S);
                if (ImGui.InputTextWithHint("##maway", "The other team's name", ref matchAway, 40)) { matchTeam = null; matchTyped = DateTime.UtcNow; }
                var q = matchAway.Trim();
                if (matchTeam == null && q.Length >= 2 && q != matchFind && (DateTime.UtcNow - matchTyped).TotalSeconds > 0.5)
                {
                    matchFind = q;
                    Task.Run(async () =>
                    {
                        try { var r = await Plugin.Api.Teams(q, "blitzball", false, false, 0); await Plugin.Framework.RunOnFrameworkThread(() => matchFound = r.Results.Where(x => x.Id != t.Id).Take(5).ToList()); }
                        catch (Exception e) { Plugin.Log.Debug("Commsphere match search: " + e.Message); }
                    });
                }
                if (matchTeam != null) ImGui.TextColored(Green, $"{matchTeam.Name} is on Commsphere: they'll be asked to accept.");
                else if (q.Length >= 2)
                {
                    foreach (var f in matchFound) if (ImGui.Selectable($"{Disguise.Of($"{f.Name}  ({f.World})")}##mf{f.Id}", false, ImGuiSelectableFlags.DontClosePopups)) { matchTeam = f; matchAway = f.Name; }
                    ImGui.TextColored(Soft, matchFound.Count > 0 ? "Pick them here, or leave it as typed if they aren't on Commsphere." : "Not on Commsphere, so the result is yours to keep.");
                }
            }
            ImGui.TextColored(White, "When (your time)");
            ImGui.SetNextItemWidth(150 * S);
            ImGui.InputTextWithHint("##mdate", "YYYY-MM-DD", ref matchDate, 10);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(90 * S);
            ImGui.InputTextWithHint("##mtime", "HH:MM", ref matchTime, 5);
            ImGui.TextColored(White, "Stage");
            ImGui.SetNextItemWidth(420 * S);
            ImGui.InputTextWithHint("##mstage", "Season 5 week 2, Friendly...", ref matchStage, 40);
            ImGui.TextColored(White, "Where");
            ImGui.SetNextItemWidth(420 * S);
            ImGui.InputTextWithHint("##mplace", "The Goblet, Ward 4 Plot 12", ref matchPlace, 80);
            if (Options.Btn(matchEditId == null ? "Set it up" : "Save"))
            {
                if (!DateTime.TryParseExact($"{matchDate.Trim()} {matchTime.Trim()}", ["yyyy-MM-dd H:mm", "yyyy-MM-dd HH:mm", "yyyy-M-d H:mm"],
                        System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dt))
                    Ses.Note("Fix the date or time (YYYY-MM-DD and HH:MM).", true);
                else if (matchEditId == null && matchAway.Trim().Length < 2) Ses.Note("Who are they playing?", true);
                else
                {
                    var at = new DateTimeOffset(dt, TimeZoneInfo.Local.GetUtcOffset(dt)).ToUnixTimeMilliseconds();
                    var (id, away, awayId, place, stage) = (matchEditId, matchAway.Trim(), matchTeam?.Id ?? "", matchPlace.Trim(), matchStage.Trim());
                    if (id == null) Ses.Act(api => api.NewMatch(t.Id, awayId, away, at, place, stage), _ => Story.LoadMatches(t.Id), awayId == "" ? "Match added." : "Asked. It shows for everyone once they accept.");
                    else Ses.Act(api => api.MatchAction(id, "edit", starts: at, place: place, stage: stage), _ => Story.LoadMatches(t.Id), "Saved.");
                    ImGui.CloseCurrentPopup();
                }
            }
            if (Ses.MessageIsError) ImGui.TextColored(Red, Ses.Message);
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }
}

/// <summary>The scoreboard: anyone can keep it open to follow a match; whoever runs one of the teams keeps the score.</summary>
public sealed class ScoreWindow : Window
{
    private BlitzMatch? match;
    private DateTime next = DateTime.MinValue;
    private bool asking;
    private string note = "";

    public ScoreWindow() : base("Scoreboard###CommsphereScore", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar)
    {
        Size = new Vector2(520, 250);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(420, 170), MaximumSize = new Vector2(1100, 500) };
        RespectCloseHotkey = false;   // it stays up while you play and chat
    }

    public void Show(BlitzMatch m) { match = m; note = m.Note; next = DateTime.MinValue; IsOpen = true; BringToFront(); }

    private void Refresh()
    {
        if (match == null || asking) return;
        asking = true;
        next = DateTime.UtcNow.AddSeconds(match.Status == "live" ? 8 : 30);
        var id = match.Id;
        Task.Run(async () =>
        {
            try { var m = await Plugin.Api.Match(id); await Plugin.Framework.RunOnFrameworkThread(() => { if (match?.Id == id) match = m; }); }
            catch (Exception e) { Plugin.Log.Debug("Commsphere match: " + e.Message); }
            finally { asking = false; }
        });
    }

    private void Do(string action, int h, int a, string ok)
    {
        var id = match!.Id;
        Plugin.Session.Act(api => api.MatchAction(id, action, h, a, note.Trim()), m =>
        {
            match = m;
            Story.LoadMatches(m.HomeTeam);
            if (m.AwayTeam != "") Story.LoadMatches(m.AwayTeam);
            if (m.Status == "done") Story.SceneOver();
        }, ok == "" ? null : ok);
    }

    public override void Draw()
    {
        GameCursor.Mark();
        S = ImGuiHelpers.GlobalScale;
        if (match is not { } m) { IsOpen = false; return; }
        if (DateTime.UtcNow >= next && m.Status != "done") Refresh();
        Options.PushFieldStyle();
        var p = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        MainWindow.ScoreLine(p.X, p.X + w, p.Y, m.Home, m.Away, m.HomeScore, m.AwayScore, FromHex(m.HomeColor, Aqua), FromHex(m.AwayColor, Soft));
        ImGui.SetCursorScreenPos(p + new Vector2(0, 74 * S));
        var state = m.Status switch { "live" => "Live", "final" => "Final, waiting to be confirmed", "done" => "Final", _ => DateTimeOffset.FromUnixTimeMilliseconds(m.Starts).ToLocalTime().ToString("ddd d MMM, h:mm tt") };
        ImGui.TextColored(m.Status == "live" ? Red : Soft, string.Join("  \u00B7  ", new[] { state, m.Stage, m.Place }.Where(s => s != "")));
        if (m.Side != "" && m.Status is "planned" or "live" or "final" && m.Side != "")
        {
            ImGui.Dummy(new Vector2(1, 2 * S));
            var (h, a) = (m.HomeScore, m.AwayScore);
            var busy = Plugin.Session.Busy;
            if (Options.Btn($"+1 {m.Home}##hp") && !busy) Do("score", h + 1, a, "");
            ImGui.SameLine();
            if (Options.Btn("-1##hm") && h > 0 && !busy) Do("score", h - 1, a, "");
            ImGui.SameLine(0, 24 * S);
            if (Options.Btn($"+1 {m.Away}##ap") && !busy) Do("score", h, a + 1, "");
            ImGui.SameLine();
            if (Options.Btn("-1##am") && a > 0 && !busy) Do("score", h, a - 1, "");
            ImGui.SetNextItemWidth(w - 130 * S);
            ImGui.InputTextWithHint("##mnote", "A line about how it went (optional)", ref note, 400);
            ImGui.SameLine();
            if (m.Status == "final" && m.WaitingOn == m.Side)
            {
                if (Options.Btn("Confirm")) Do("confirm", h, a, "Confirmed. It's on both teams' records.");
            }
            else if (m.Status != "final" && Options.Btn("Final score")) ImGui.OpenPopup("finalpop");
            if (ImGui.BeginPopup("finalpop"))
            {
                ImGui.TextColored(White, $"{m.Home} {h}, {m.Away} {a}. {(m.AwayTeam == "" ? "It goes on your record." : "The other team confirms it, then it counts for both.")}");
                if (Options.Btn("That's the final score")) { Do("final", h, a, "Final score in."); ImGui.CloseCurrentPopup(); }
                ImGui.EndPopup();
            }
        }
        else if (m.Note != "") { ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + w); UText(White, m.Note); ImGui.PopTextWrapPos(); }
        if (Plugin.Session.MessageIsError) ImGui.TextColored(Red, Plugin.Session.Message);
        Options.PopFieldStyle();
    }
}
