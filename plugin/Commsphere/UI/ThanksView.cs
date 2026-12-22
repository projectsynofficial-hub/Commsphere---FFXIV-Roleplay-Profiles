using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Thanks: notes people sent this character after a scene. Private by default; tick up to six to show
/// on your profile under "Thanks from others".
/// </summary>
public sealed partial class MainWindow
{
    private List<ThanksNote>? thanks;
    private long thanksFor = -1;

    private void LoadThanks()
    {
        if (Ses.Current is not { } c) return;
        thanksFor = c.Id;
        Ses.Act(api => api.MyThanks(c.Id), r => thanks = r.Results);
    }

    private void ThanksPage(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        var c = Ses.Current;
        Panel(pMin, pMax);
        if (c == null) { PanelText(pMin, "Thanks", "Link this character first."); return; }
        if (thanksFor != c.Id) { thanks = null; LoadThanks(); }
        ColumnHeader(lx, lw, top, "Thank-you notes", null, "Shown");
        PanelText(pMin, "Thanks from other players",
            "After a good scene, people can thank your character from your profile (Thank). Only you see these, unless you tick one to show on your profile. You can show six.");
        var y = top + 12 * S;
        if (thanks == null) { using (Use(Small)) Text(new Vector2(lx + 14 * S, y + 8 * S), "Loading...", Soft); return; }
        if (thanks.Count == 0) using (Use(Small)) TextWrapped(new Vector2(lx + 14 * S, y + 8 * S), "None yet. They'll come.", Soft, lx + lw);
        var rx = pMin.X + 30 * S;
        var ry = pMin.Y + 150 * S;
        foreach (var k in thanks)
        {
            if (ry > pMax.Y - 60 * S) break;
            using (Use(Menu)) Text(new Vector2(rx, ry), $"{k.From} @ {k.FromWorld}", Gold);
            using (Use(Small)) TextRight(new Vector2(pMax.X - 30 * S, ry + 4 * S), DateTimeOffset.FromUnixTimeMilliseconds(k.Created).ToLocalTime().ToString("d MMM"), Soft);
            ry = TextWrapped(new Vector2(rx, ry + 28 * S), "\u201C" + k.Text + "\u201D", White, pMax.X - 30 * S) + 4 * S;
            if (TickBox($"##thx{k.Id}", "Show on my profile", k.Shown, new Vector2(rx, ry), 240 * S))
            {
                var (id, on) = (k.Id, !k.Shown);
                Ses.Act(api => api.ShowThanks(id, on), _ => { LoadThanks(); Plugin.Cache.Forget(); }, on ? "Shown on your profile." : "Hidden from your profile.");
            }
            var kk = k;
            if (Options.Plate("Delete", new Vector2(rx + 260 * S, ry - 4 * S), 100 * S, true))
                Confirm.Ask("Delete this note?", "It's gone for good.", "Delete", () => Ses.Act(api => api.DeleteThanks(kk.Id), _ => LoadThanks(), "Deleted."));
            ry += 44 * S;
            RowLine(rx, pMax.X - 30 * S, ry - 8 * S);
        }
        Hints(pMin, max, ("F", "Refresh", LoadThanks));
    }
}
