using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Moderation: only shown to accounts whose Lodestone ID is in the server's ADMINS list.
/// Review reports, hide a card, post or team, and suspend an account.
/// </summary>
public sealed partial class MainWindow
{
    private bool modClosed;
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
                if (c && modClosed != closed) { modClosed = closed; reportSel = -1; LoadReports(); }
                Text(new Vector2(tx, top - 6 * S), label, modClosed == closed ? Gold : h ? White : Dim);
                if (modClosed == closed) DL.AddRectFilled(new Vector2(tx, top + 20 * S), new Vector2(tx + sz.X, top + 22.5f * S), U(Gold));
                tx += sz.X + 34 * S;
            }
        }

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
            PanelText(pMin, "Moderation",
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
}
