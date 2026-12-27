using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Moderation: only shown to the server's owner (whose Lodestone ID is in its ADMINS list) and the moderators they've picked.
/// Review reports, hide a card, post or team, and suspend an account.
/// </summary>
public sealed partial class MainWindow
{
    private bool modClosed, modTeam, modTools;
    private int teamAt = -1;
    private string modName = "", modWorld = "";
    private List<AdminReport> reports = [];
    private bool reportsLoaded;
    private long reportSel = -1;
    private string modNote = "";

    private void LoadReports()
    {
        reportsLoaded = true;
        var closed = modClosed;
        Ses.Act(api => api.AdminReports(closed), r =>
        {
            reports = r.Results;
            if (reports.All(x => x.Id != reportSel)) reportSel = -1;
        });
    }

    private void ModerationPage(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        if (Ses.Me?.Admin != true)
        {
            Page = Page.Broadcast;
            return;
        }
        if (!reportsLoaded && !Ses.Busy)
            LoadReports();

        // open / closed
        var tx = lx + 14 * S;
        using (Use(Menu))
        {
            foreach (var (label, closed) in new[] { ("Open", false), ("Closed", true) })
            {
                var sz = Measure(label);
                var (c, h) = Hit($"##modtab{label}", new Vector2(tx - 6 * S, top - 8 * S), new Vector2(sz.X + 12 * S, 30 * S));
                if (c && (modTeam || modTools || modClosed != closed)) { modTeam = modTools = false; modClosed = closed; reportSel = -1; LoadReports(); }
                var here = !modTeam && !modTools && modClosed == closed;
                Text(new Vector2(tx, top - 6 * S), label, here ? Gold : h ? White : Dim);
                if (here) DL.AddRectFilled(new Vector2(tx, top + 20 * S), new Vector2(tx + sz.X, top + 22.5f * S), U(Gold));
                tx += sz.X + 34 * S;
            }
            var ts = Measure("Team");
            var (tc, th) = Hit("##modtabTeam", new Vector2(tx - 6 * S, top - 8 * S), new Vector2(ts.X + 12 * S, 30 * S));
            if (tc && !modTeam) { modTeam = true; modTools = false; reportSel = -1; teamAt = -1; Moderators.Load(); }
            Text(new Vector2(tx, top - 6 * S), "Team", modTeam ? Gold : th ? White : Dim);
            if (modTeam) DL.AddRectFilled(new Vector2(tx, top + 20 * S), new Vector2(tx + ts.X, top + 22.5f * S), U(Gold));
            tx += ts.X + 34 * S;
            var ls = Measure("Tools");
            var (lc, lh) = Hit("##modtabTools", new Vector2(tx - 6 * S, top - 8 * S), new Vector2(ls.X + 12 * S, 30 * S));
            if (lc) { modTools = true; modTeam = false; reportSel = -1; }
            Text(new Vector2(tx, top - 6 * S), "Tools", modTools ? Gold : lh ? White : Dim);
            if (modTools) DL.AddRectFilled(new Vector2(tx, top + 20 * S), new Vector2(tx + ls.X, top + 22.5f * S), U(Gold));
        }
        if (modTools) { ToolsPage(lx, lw, top, pMin, pMax, max); return; }
        if (modTeam) { TeamPage(lx, lw, top, pMin, pMax, max); return; }

        var listTop = top + 40 * S;
        var listH = FillList(listTop + 2 * S, pMax, 24 * S, 7);
        ColumnHeader(lx, lw, listTop - 10 * S, "Reported", "What", "Count");
        ImGui.SetCursorScreenPos(new Vector2(lx - 40 * S, listTop + 2 * S));
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##reports", new Vector2(lw + 40 * S, listH)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var y = ImGui.GetCursorScreenPos().Y;
            foreach (var r in reports)
            {
                var who = r.Name != "" ? r.Name : r.NameKey;
                if (ListRow($"##rep{r.Id}", lx, lw, y, reportSel == r.Id, Short(who, 22) + (r.Banned ? "  (suspended)" : ""), r.Banned ? Red : White,
                        r.What, r.Hidden ? Soft : Aqua, r.ReportsOnThem.ToString(), r.ReportsOnThem > 2 ? Red : Orange))
                {
                    reportSel = r.Id;
                    modNote = r.Note;
                }
                y += 40 * S;
            }
            if (reports.Count == 0)
                using (Use(Small))
                    Text(new Vector2(lx + 14 * S, y + 10 * S), Ses.Busy ? "Loading..." : modClosed ? "No closed reports." : "No open reports. All quiet in the stands.", Soft);
            ImGui.SetCursorScreenPos(new Vector2(lx, y));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();
        Options.PopFieldStyle();

        Panel(pMin, pMax);
        var rep = reports.FirstOrDefault(r => r.Id == reportSel);
        if (rep == null)
        {
            PanelText(pMin, "",
                "Reports people sent about profiles, posts and teams. Pick one to review it.\n\n" +
                "Hide takes the profile, post or team off the network (the owner keeps it, and you can unhide it). " +
                "Suspend signs the account out, hides everything it owns and stops it linking characters again.");
            Hints(pMin, max, ("F", "Refresh", LoadReports));
            return;
        }

        var x = pMin.X + 30 * S;
        var w = pMax.X - x - 30 * S;
        var yy = pMin.Y + 22 * S;
        using (Use(Small))
            Text(new Vector2(x, yy), $"REPORT #{rep.Id}   \u00B7   {DateTimeOffset.FromUnixTimeMilliseconds(rep.Created).ToLocalTime():MMM d, h:mm tt}   \u00B7   {(rep.ByAccount ? "from a Commsphere user" : "from someone signed out")}", Teal);
        using (Use(Blitz.Title))
            Text(new Vector2(x, yy + 20 * S), rep.Name != "" ? $"{rep.Name} @ {rep.World}" : rep.NameKey, White);
        VioletLine(x - 4 * S, pMax.X - 26 * S, yy + 62 * S);
        yy += 76 * S;

        void Row(string label, string value, Vector4 col)
        {
            using (Use(Small)) Text(new Vector2(x, yy + 2 * S), label, Teal);
            ImGui.SetCursorScreenPos(new Vector2(x + 140 * S, yy));
            UText(col, value);
            yy += 26 * S;
        }
        Row("Reported", rep.What switch { "post" => "A board post", "team" => "An FC or team page", "pf" => "A Party Finder listing", "card" => "A profile", "item" => "A Workshop item, document or quest", "stash" => "A stash", "sphere" => "A memory sphere", _ => "The character" }, White);
        if (rep.Title != "") Row("Title", rep.Title, Orange);
        Row("State", rep.Hidden ? "Hidden" : "Visible", rep.Hidden ? Soft : Green);
        Row("Account", rep.Account == "" ? "(character not found)" : rep.Banned ? "Suspended" : "Active", rep.Banned ? Red : White);
        Row("Reports", $"{rep.ReportsOnThem} about this character in total", rep.ReportsOnThem > 2 ? Red : White);
        yy += 6 * S;
        using (Use(Small)) Text(new Vector2(x, yy), "Reason given", Teal);
        ImGui.SetCursorScreenPos(new Vector2(x, yy + 22 * S));
        WrapAt(x + w);
        UText(White, rep.Reason);
        ImGui.PopTextWrapPos();
        yy = ImGui.GetCursorScreenPos().Y + 14 * S;

        using (Use(Small)) Text(new Vector2(x, yy), "Moderator note (only moderators see it)", Teal);
        Options.PushFieldStyle();
        ImGui.SetCursorScreenPos(new Vector2(x, yy + 22 * S));
        ImGui.SetNextItemWidth(w);
        ImGui.InputText("##modnote", ref modNote, 500);
        Options.PopFieldStyle();
        yy += 66 * S;

        var bx = x;
        if (rep.What != "character" && rep.TargetId != "")
        {
            if (Options.Plate(rep.Hidden ? "Unhide" : "Hide " + (rep.What == "pf" ? "listing" : rep.What), new Vector2(bx, yy), 150 * S, danger: !rep.Hidden))
                Ses.Act(api => api.AdminHide(rep.What, rep.TargetId, !rep.Hidden), _ => LoadReports(), rep.Hidden ? "Visible again." : "Hidden.");
            bx += 165 * S;
        }
        if (rep.Picture != "" && rep.CharId is long picChar)
        {
            if (Options.Plate(rep.PictureHidden ? "Unhide picture" : "Hide picture", new Vector2(bx, yy), 150 * S, danger: !rep.PictureHidden))
                Ses.Act(api => api.AdminHide("picture", picChar.ToString(), !rep.PictureHidden), _ => LoadReports(), rep.PictureHidden ? "Picture visible again." : "Picture hidden.");
            bx += 165 * S;
        }
        if (rep.CardPicture != "" || rep.CardIcon != "")
        {
            // one switch covers the card's uploaded picture and its uploaded icon
            if (Options.Plate(rep.CardPictureHidden ? "Unhide profile images" : "Hide profile images", new Vector2(bx, yy), 190 * S, danger: !rep.CardPictureHidden))
                Ses.Act(api => api.AdminHide("cardpicture", rep.TargetId, !rep.CardPictureHidden), _ => LoadReports(), "Done.");
            bx += 205 * S;
        }
        if (rep.Name != "" && Options.Plate("View profile", new Vector2(bx, yy), 130 * S))
        {
            Page = Page.Directory;
            dirTab = 0;
            ShowPlayerHere(rep.Name, rep.World);
        }
        bx += 145 * S;
        if (rep.Account != "" && Options.Plate(rep.Banned ? "Unsuspend" : "Suspend", new Vector2(bx, yy), 170 * S, danger: !rep.Banned))
            Confirm.Ask(rep.Banned ? $"Unsuspend {rep.Name}?" : $"Suspend {rep.Name}?",
                rep.Banned ? "Their account can sign in and post again." : "Their whole account is signed out and can't sign in, post or link characters until you unsuspend it.",
                rep.Banned ? "Unsuspend" : "Suspend account",
                () => Ses.Act(api => api.AdminBan(rep.Account, !rep.Banned), _ => LoadReports(), rep.Banned ? "Account unsuspended." : "Account suspended."),
                danger: !rep.Banned);

        Hints(pMin, max,
            (rep.Status == "open" ? "C" : "O", rep.Status == "open" ? "Close report" : "Reopen", () =>
                Ses.Act(api => api.AdminSetReport(rep.Id, rep.Status == "open", modNote), _ => LoadReports(), rep.Status == "open" ? "Report closed." : "Report reopened.")),
            ("N", "Save note", () => Ses.Act(api => api.AdminSetReport(rep.Id, rep.Status != "open", modNote), _ => LoadReports(), "Note saved.")),
            ("F", "Refresh", LoadReports));
    }

    /// <summary>Who moderates. Everyone on the team can see it; the owner adds and removes people.</summary>
    private void TeamPage(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        var owner = Ses.Me?.Owner == true;
        var listTop = top + 40 * S;
        ColumnHeader(lx, lw, listTop - 10 * S, "Moderator", "World", "");
        ImGui.SetCursorScreenPos(new Vector2(lx - 40 * S, listTop + 2 * S));
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##modteam", new Vector2(lw + 40 * S, FillList(listTop + 2 * S, pMax, 24 * S, 7))))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var y = ImGui.GetCursorScreenPos().Y;
            for (var i = 0; i < Moderators.All.Count; i++)
            {
                var t = Moderators.All[i];
                if (ListRow($"##mt{i}", lx, lw, y, teamAt == i, Short(t.Name, 24), t.Online ? White : Soft, t.World, Aqua, t.Owner ? "Owner" : t.Online ? "Online" : "", t.Owner ? Gold : Green)) teamAt = i;
                var (n, w0, o) = (t.Name, t.World, t.Owner);
                RightClickMenu(new Vector2(lx, y), new Vector2(lx + lw, y + 38 * S), n, () =>
                {
                    var l = new List<MenuItem> { new("View profile", () => SeeModerator(n, w0)) };
                    if (owner && !o) l.Add(new MenuItem("Remove Moderator", () => Moderators.Ask(n, w0, false), Danger: true, Gap: true));
                    return l;
                });
                y += 40 * S;
            }
            if (Moderators.All.Count == 0)
                using (Use(Small)) Text(new Vector2(lx + 14 * S, y + 10 * S), Ses.Busy ? "Loading..." : "Nobody yet.", Soft);
            ImGui.SetCursorScreenPos(new Vector2(lx, y));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();

        Panel(pMin, pMax);
        var x = pMin.X + 30 * S;
        var yy = pMin.Y + 24 * S;
        ImGui.SetCursorScreenPos(new Vector2(x, yy));
        WrapAt(pMax.X - 30 * S);
        UText(White, "Moderators review reports, hide things and suspend accounts, and can give items and change stats under Tools." + (owner ? "" : " The server's owner picks them."));
        ImGui.PopTextWrapPos();
        yy = ImGui.GetCursorScreenPos().Y + 20 * S;
        if (owner)
        {
            using (Use(Small)) { Text(new Vector2(x, yy), "Name", Teal); Text(new Vector2(x + 270 * S, yy), "Home world", Teal); }
            ImGui.SetCursorScreenPos(new Vector2(x, yy + 22 * S)); ImGui.SetNextItemWidth(250 * S); ImGui.InputText("##modname", ref modName, 40);
            ImGui.SetCursorScreenPos(new Vector2(x + 270 * S, yy + 22 * S)); ImGui.SetNextItemWidth(170 * S); ImGui.InputText("##modworld", ref modWorld, 24);
            if (Options.Plate("Make moderator", new Vector2(x, yy + 66 * S), 190 * S) && modName.Trim() != "" && modWorld.Trim() != "")
                Moderators.Ask(modName.Trim(), modWorld.Trim(), true);
            yy += 130 * S;
        }
        Options.PopFieldStyle();
        if (teamAt < 0 || teamAt >= Moderators.All.Count) return;
        var m = Moderators.All[teamAt];
        VioletLine(x - 4 * S, pMax.X - 26 * S, yy);
        using (Use(Blitz.Title)) Text(new Vector2(x, yy + 12 * S), m.Name, White);
        using (Use(Small)) Text(new Vector2(x, yy + 52 * S), m.World + (m.Owner ? "   \u00B7   Owner" : $"   \u00B7   Moderator since {DateTimeOffset.FromUnixTimeMilliseconds(m.Since).ToLocalTime():MMM d, yyyy}"), Teal);
        if (Options.Plate("View profile", new Vector2(x, yy + 82 * S), 150 * S)) SeeModerator(m.Name, m.World);
        if (owner && !m.Owner && Options.Plate("Remove moderator", new Vector2(x + 165 * S, yy + 82 * S), 200 * S, danger: true)) Moderators.Ask(m.Name, m.World, false);
    }

    private void SeeModerator(string name, string world)
    {
        Page = Page.Directory;
        dirTab = 0;
        ShowPlayerHere(name, world);
    }
}

/// <summary>The moderation team, as the server has it, and the owner's way of changing it.</summary>
public static class Moderators
{
    public static List<Moderator> All { get; private set; } = [];
    private static bool asked;

    /// <summary>Once, for the owner: their right-click menus say Make or Remove going by it.</summary>
    public static void Ensure()
    {
        if (asked || Plugin.Session.Me?.Owner != true) return;
        Load();
    }

    public static void Load()
    {
        asked = true;
        Plugin.Session.Act(api => api.AdminTeam(), r => All = r.Results);
    }

    /// <summary>Whether the owner could make them one (true), take it away (false), or neither (null): not the owner, yourself, or somebody who isn't on Commsphere.</summary>
    public static bool? Offer(string name, string world)
    {
        if (Plugin.Session.Me is not { Owner: true } me || me.Characters.Any(c => c.Name == name && c.World == world)) return null;
        if (All.FirstOrDefault(m => m.Name == name && m.World == world) is { } on) return on.Owner ? null : false;
        return Plugin.Cache.GetGentle(name, world) is { Found: true } ? true : null;
    }

    public static void Ask(string name, string world, bool on)
    {
        if (!Plugin.Main.IsOpen) Plugin.Main.IsOpen = true;     // the question's asked in the main window
        Confirm.Ask(on ? $"Make {name} a moderator?" : $"Remove {name} from the team?",
            on ? "Are you sure? They'll see every report, can hide profiles, posts and pictures and suspend accounts, and can give people items and change their battle stats. It starts the next time they log in."
                : "Are you sure? They lose the Moderation page and the battle test tools. What they've already done stays as it is.",
            on ? "Make moderator" : "Remove",
            () => Plugin.Session.Act(api => api.AdminTeam(name, world, on), r => All = r.Results, on ? $"{name} is a moderator." : $"{name} is off the team."), danger: !on);
    }
}
