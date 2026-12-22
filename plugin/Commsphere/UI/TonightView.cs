using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Tonight: when you're on your own, Home shows what's going on across your data centre. People looking for RP and
/// open scenes on the left, events and Blitzball matches on the right.
/// </summary>
public sealed partial class MainWindow
{
    private string? boardOpenId;    // an event picked from Tonight: opened once the board has loaded

    private static string Soon(long ms)
    {
        var at = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime();
        var left = at - DateTimeOffset.Now;
        return left.TotalMinutes < 0 ? "now" : left.TotalMinutes < 60 ? $"in {Math.Max(1, (int)left.TotalMinutes)} min" : at.Date == DateTime.Today ? at.ToString("h:mm tt") : at.ToString("ddd h:mm tt");
    }

    private void TonightBlock(float x0, float x1, float y0, float y1)
    {
        Story.EnsureTonight();
        var t = Story.Tonight;
        SoloBand(x0, x1, y0, false, "Tonight", t == null ? "Looking around..." : $"on {t.Dc}");
        var y = y0 + 42 * S;
        if (t == null) return;
        var people = t.Lfrp.Where(p => !(p.Adult && Cfg.MatureFilter) && !Cfg.Ignored.Contains(Configuration.Key(p.Name, p.World))).ToList();
        var events = t.Events.Where(e => !(e.Mature && (Cfg.MatureFilter || Cfg.BoardHideMature))).ToList();
        var mid = (x0 + x1) / 2;
        var rh = 42 * S;

        bool Row(string id, float a, float b, ref float ry, Vector4 dot, string title, Vector4 col, string sub, string right, Vector4 rc, string help)
        {
            if (ry + rh > y1) return false;
            var (clicked, hov) = Hit(id, new Vector2(a, ry), new Vector2(b - a, rh - 4 * S));
            DL.AddRectFilledMultiColor(new Vector2(a, ry), new Vector2(b, ry + rh - 4 * S), U(0.02f, 0.2f, 0.28f, 0.75f), U(0.02f, 0.2f, 0.28f, 0.3f), U(0.01f, 0.1f, 0.17f, 0.3f), U(0.01f, 0.1f, 0.17f, 0.75f));
            if (hov) { PickedRow(new Vector2(a, ry), new Vector2(b, ry + rh - 4 * S)); Cursor(new Vector2(a - 4 * S, ry + rh / 2 - 2 * S)); homeHelp = help; }
            Diamond(new Vector2(a + 30 * S, ry + rh / 2 - 2 * S), 4, dot);
            float rw;
            using (Use(Small)) { rw = Measure(right).X; TextRight(new Vector2(b - 10 * S, ry + (rh - 4 * S - Measure(right).Y) / 2), right, rc); }
            using (Use(Menu)) Text(new Vector2(a + 46 * S, ry + (sub == "" ? 8 : 0) * S), Fit(title, b - a - rw - 76 * S), col);
            if (sub != "") using (Use(Small)) Text(new Vector2(a + 46 * S, ry + 20 * S), Fit(sub, b - a - rw - 76 * S), Soft);
            ry += rh;
            return clicked;
        }
        void Head(string s, float a, ref float ry)
        {
            using (Use(Small)) Text(new Vector2(a + 6 * S, ry), s, Gold);
            ry += 22 * S;
        }

        var (la, lb) = (x0, mid - 10 * S);
        var (ra, rb) = (mid + 10 * S, x1);
        var ly = y;
        var ry = y;

        Head("Looking for RP", la, ref ly);
        // leave the scenes some room when there are any
        var roomForScenes = t.Scenes.Count > 0 ? Math.Min(2, t.Scenes.Count) * rh + 30 * S : 0;
        foreach (var p in people)
        {
            if (ly + rh > y1 - roomForScenes) break;
            var where = p.Zone != "" ? p.Zone + (p.Ward > 0 ? $" W{p.Ward}" : "") : "";
            if (Row($"##tl{p.Name}{p.World}", la, lb, ref ly, p.Ic ? Green : Soft, p.Display, FromHex(p.Color, White), p.Currently, where, Aqua, $"{p.Display}'s character info."))
            { ShowPlayer(p.Name, p.World); profileReturn = Page.Party; }
        }
        if (people.Count == 0)
        {
            var on = Ses.Current?.Status.Lfrp == true;
            if (Row("##tlme", la, lb, ref ly, Soft, on ? "Just you so far" : "Nobody right now", White, on ? "People can see you're open to walk-ups." : "Be the first: switch LFRP on.", "", White, on ? "You're looking for RP." : "Show you're looking for RP.") && !on && Ses.Current is { } c)
                Ses.Act(api => api.SetLfrp(c.Id, true), _ => Ses.Refresh(), "Looking for RP. People can see you're open to walk-ups.");
        }
        if (t.Scenes.Count > 0 || ly + rh + 28 * S < y1)
        {
            ly += 6 * S;
            Head("Open scenes", la, ref ly);
            foreach (var s in t.Scenes)
                if (Row($"##ts{s.Id}", la, lb, ref ly, Aqua, s.Title, White, $"{s.Zone}{(s.Ward > 0 ? $", Ward {s.Ward}" : "")}, {s.World}", s.Count == 1 ? "1 person" : $"{s.Count} people", Aqua, $"Started by {s.Owner}. Click to join it."))
                    Confirm.Ask($"Join \"{s.Title}\"?", $"It's in {s.Zone}{(s.Ward > 0 ? $", Ward {s.Ward}" : "")} on {s.World}, started by {s.Owner}. Joining puts you on its list; getting there is up to you.", "Join",
                        () => { Scenes.Act("join", s.Id); Plugin.SceneWin.IsOpen = true; }, false);
            if (t.Scenes.Count == 0 && Row("##tsnew", la, lb, ref ly, Soft, "None listed", White, "Start one, and tick it to show up here.", "", White, "Start a scene.")) Plugin.SceneWin.IsOpen = true;
        }

        Head("Coming up", ra, ref ry);
        foreach (var m in t.Matches.Where(m => m.Status == "live"))
            if (Row($"##tm{m.Id}", ra, rb, ref ry, Red, $"{m.Home} vs {m.Away}", White, m.Stage == "" ? "Blitzball" : $"Blitzball, {m.Stage}", $"LIVE  {m.HomeScore}\u2013{m.AwayScore}", Red, "The scoreboard."))
                Plugin.Score.Show(m);
        foreach (var x in events.Select(e => (At: e.Starts, E: (TonightEvent?)e, M: (BlitzMatch?)null)).Concat(t.Matches.Where(m => m.Status != "live").Select(m => (At: m.Starts, E: (TonightEvent?)null, M: (BlitzMatch?)m))).OrderBy(x => x.At))
        {
            if (x.E is { } e)
            {
                if (Row($"##te{e.Id}", ra, rb, ref ry, Gold, e.Title, White, string.Join(", ", new[] { e.Location, e.World }.Where(s => s != "")), Soon(e.Starts), Aqua, $"An event by {e.Host}."))
                { boardOpenId = e.Id; boardEdit = null; dirTab = 1; Page = Page.Directory; LoadBoard(false); }
            }
            else if (x.M is { } m && Row($"##tm{m.Id}", ra, rb, ref ry, Orange, $"{m.Home} vs {m.Away}", White, string.Join(", ", new[] { "Blitzball", m.Stage, m.Place }.Where(s => s != "")), Soon(m.Starts), Aqua, "A Blitzball match."))
            { Page = Page.Directory; OpenTeam(m.HomeTeam); }
        }
        if (events.Count == 0 && t.Matches.Count == 0 && Row("##tenew", ra, rb, ref ry, Soft, "Nothing on the board", White, "Post an event, and it shows here for everyone.", "", White, "The LFRP board."))
        { dirTab = 1; Page = Page.Directory; }
    }
}
