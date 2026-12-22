using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>Profile sections, in the order of the tabs. At a Glance lives on the Profile page.</summary>
public enum Show { Profile, About, Equipment, Inventory, Pets, Rules, Notes }

/// <summary>The right-hand detail panel: a Sphere Card in the Blitzball player-stats style.</summary>
public static class CardPanel
{
    public static readonly string[] ShowNames = ["Profile", "About", "Equipment", "Inventory", "Pets", "Preferences", "Notes"];

    /// <summary>The sections your own profiles have (Equipment and Inventory belong to a character, Pets have their own page).</summary>
    public static readonly Show[] OwnSections = [Show.Profile, Show.About, Show.Rules];

    /// <param name="noteKey">Player key for private notes; null for your own cards.</param>
    public static void Draw(Vector2 min, Vector2 max, Card? card, Status status, string name, string world, Show show, string? noteKey, IReadOnlyList<Pet>? pets = null)
    {
        if (show == Show.Pets)
        {
            Panel(min, max);
            PetsSection(min, max, card, name, pets ?? []);
            return;
        }
        Panel(min, max, show == Show.About && card != null ? Backgrounds.Tints[Math.Clamp(card.About.Background, 0, Backgrounds.Tints.Length - 1)] : null);
        if (card == null)
        {
            using (Use(Menu))
                Text(min + new Vector2(30, 40) * S, $"{name} isn't using a profile.", Soft);
            return;
        }

        ThemeSong.Shown(card.Id);
        switch (show)
        {
            case Show.Profile: Profile(min, max, card, status, name, world, noteKey); break;
            case Show.About: AboutPage(min, max, card, name); break;
            case Show.Rules: Rules(min, max, card, name); break;
            case Show.Notes: Notes(min, max, card, name, noteKey); break;
        }
    }

    /// <summary>Set by the full-window profile screen, which draws its own name bar above the section.</summary>
    public static bool NoHeader;

    /// <summary>One section's contents (About, Preferences, Pets, Notes) without the panel behind it.</summary>
    public static void Section(Vector2 min, Vector2 max, Card card, Status status, string name, string world, Show show, string? noteKey, IReadOnlyList<Pet> pets)
    {
        switch (show)
        {
            case Show.About: AboutPage(min, max, card, name); break;
            case Show.Rules: Rules(min, max, card, name); break;
            case Show.Pets: PetsSection(min, max, card, name, pets); break;
            case Show.Notes: Notes(min, max, card, name, noteKey); break;
        }
    }

    private static void Header(Vector2 min, Vector2 max, Card card, string name, string sub)
    {
        if (NoHeader)
            return;
        var x = min.X + 30 * S;
        var badgeW = 0f;
        if (card.Misc.Adult)
        {
            // the 18+ badge sits at the right end of the name line
            using (Use(Small))
            {
                var bs = Measure("18+");
                badgeW = bs.X + 26 * S;
                var b1 = new Vector2(max.X - 30 * S, min.Y + 24 * S);
                var b0 = b1 - new Vector2(bs.X + 14 * S, 0);
                var red = new Vector4(1f, 0.35f, 0.4f, 1f);
                DL.AddRectFilled(b0, b1 + new Vector2(0, bs.Y + 6 * S), U(red with { W = 0.25f }));
                DL.AddRect(b0, b1 + new Vector2(0, bs.Y + 6 * S), U(red), 0, ImDrawFlags.None, 1.2f * S);
                Text(b0 + new Vector2(7 * S, 3 * S), "18+", red);
            }
        }
        using (Use(Menu))
            Text(new Vector2(x, min.Y + 22 * S), Fit(card.DisplayName(name), max.X - 26 * S - x - badgeW), Blitz.FromHex(card.Characteristics.NameColor, White));
        using (Use(Small))
            Text(new Vector2(x + 2 * S, min.Y + 50 * S), sub, Teal);
        VioletLine(x - 4 * S, max.X - 26 * S, min.Y + 74 * S);
    }

    public static void Portrait(Vector2 p, Vector2 size, string url)
    {
        // silver bevel frame
        DL.AddRectFilledMultiColor(p - new Vector2(5 * S), p + size + new Vector2(5 * S), U(0.95f, 0.97f, 1f, 1), U(0.6f, 0.66f, 0.78f, 1), U(0.92f, 0.95f, 1f, 1), U(0.6f, 0.66f, 0.78f, 1));
        DL.AddRectFilledMultiColor(p, p + size, U(0.1f, 0.45f, 0.78f, 1), U(0.1f, 0.45f, 0.78f, 1), U(0.02f, 0.12f, 0.32f, 1), U(0.02f, 0.12f, 0.32f, 1));
        var tex = ImageCache.GetSmall(url, (int)size.X, (int)size.Y);   // smoothed small copy: no jagged edges
        if (tex != null)
        {
            // Lodestone portraits are 640x873; crop to fill the frame.
            var ta = (float)tex.Width / tex.Height;
            var fa = size.X / size.Y;
            Vector2 uv0 = Vector2.Zero, uv1 = Vector2.One;
            if (ta > fa) { var w = fa / ta; uv0.X = (1 - w) / 2; uv1.X = (1 + w) / 2; }
            else { var h = ta / fa; uv1.Y = h; }
            DL.AddImage(tex.Handle, p, p + size, uv0, uv1, U(1, 1, 1, 1));
        }
        else
        {
            using (Use(Small))
                Text(p + new Vector2(10 * S, size.Y - 24 * S), string.IsNullOrEmpty(url) ? "NO PORTRAIT YET" : "LOADING PORTRAIT", new Vector4(0.8f, 0.95f, 1f, 0.85f));
        }
    }

    private static void Profile(Vector2 min, Vector2 max, Card card, Status status, string name, string world, string? noteKey)
    {
        var c = card.Characteristics;
        var fp = min + new Vector2(22, 22) * S;
        var fs = new Vector2(200, 280) * S;
        Portrait(fp, fs, ImageCache.PortraitUrl(status, card));

        var ix = fp.X + fs.X + 24 * S;
        var right = max.X - 24 * S;
        var iconP = new Vector2(right - 40 * S, min.Y + 20 * S);
        var ownIcon = card.Icon.StartsWith("/img/") ? ImageCache.Get(Plugin.Config.ServerUrl.Trim().TrimEnd('/') + card.Icon) : null;
        if (ownIcon != null) DL.AddImage(ownIcon.Handle, iconP, iconP + new Vector2(40 * S), Vector2.Zero, Vector2.One, U(1, 1, 1, 1));
        else if (!card.Icon.StartsWith("/img/")) GameIcon(c.Icon, iconP, 40 * S);
        var nameW = right - 52 * S - ix;   // stop short of the icon
        if (card.Misc.Adult)
            using (Use(Small))
            {
                // 18+ badge under the profile icon
                var bs = Measure("18+");
                var b0 = new Vector2(iconP.X + 20 * S - (bs.X + 12 * S) / 2, iconP.Y + 46 * S);
                var b1 = b0 + bs + new Vector2(12, 6) * S;
                var red = new Vector4(1f, 0.35f, 0.4f, 1f);
                DL.AddRectFilled(b0, b1, U(red with { W = 0.25f }));
                DL.AddRect(b0, b1, U(red), 0, ImDrawFlags.None, 1.2f * S);
                Text(b0 + new Vector2(6, 3) * S, "18+", red);
            }
        using (Use(Blitz.Title))
            Text(new Vector2(ix, min.Y + 26 * S), Fit(card.DisplayName(name), nameW), FromHex(c.NameColor, White));
        using (Use(Small))
        {
            // title and full title share one line under the name
            var sub = string.Join("  \u00B7  ", new[] { c.Title, c.FullTitle }.Where(t => t.Trim() != ""));
            if (sub != "")
                Text(new Vector2(ix + 2 * S, min.Y + 62 * S), Fit(sub, nameW), Gold);
            var on = status.Ic == 1;
            Dot(new Vector2(ix + 6 * S, min.Y + 92 * S), 6, on ? Green : Soft);
            var st = on ? "IN CHARACTER" : "OUT OF CHARACTER";
            if (status.Pstatus == 1) st += "  \u00B7  AWAY";
            if (status.Pstatus == 2) st += "  \u00B7  DO NOT DISTURB";
            Text(new Vector2(ix + 18 * S, min.Y + 84 * S), st, on ? Green : Soft);
            Text(new Vector2(ix + 210 * S, min.Y + 84 * S), world, Soft);

            // private Channel tag
            if (noteKey != null && Plugin.Config.Channels.TryGetValue(noteKey, out var chId))
            {
                var ch = Plugin.Config.ChannelTypes.FirstOrDefault(t => t.Id == chId);
                if (ch != null)
                    Text(new Vector2(ix + 300 * S, min.Y + 84 * S), ch.Text.Replace("%p", "You").Replace("%t", card.Characteristics.First == "" ? name : card.Characteristics.First), FromHex(ch.Color, Aqua));
            }
        }
        VioletLine(ix - 4 * S, right, min.Y + 112 * S);

        // stat grid: value (orange) + label (teal), like "60 SPD  9999 HP"
        var stats = new List<(string V, string L, Vector4? Col)>();
        if (c.Age != "") stats.Add((c.Age, "AGE", null));
        if (c.Height != "") stats.Add((c.Height, "HGT", null));
        if (c.Race != "") stats.Add((c.Race, "RACE", null));
        if (c.Job != "") stats.Add((c.Job, "JOB", c.JobColor == "" ? null : FromHex(c.JobColor, Orange)));
        var colW = (right - ix) / 2;
        for (var i = 0; i < stats.Count; i++)
        {
            var x = ix + (i % 2) * colW;
            var y = min.Y + 128 * S + (i / 2) * 34 * S;
            using (Use(Num))
            {
                var w = Measure(stats[i].V).X;
                var vx = Math.Max(x, x + 120 * S - w);
                Text(new Vector2(vx, y), stats[i].V, stats[i].Col ?? Orange);
                using (Use(Small))
                    Text(new Vector2(vx + w + 6 * S, y + 8 * S), stats[i].L, Teal);
            }
        }

        // boxed info rows (FF7R simulator table)
        var rows = new List<(string K, string V, uint Icon, Vector4? Swatch, Vector4? Swatch2)>();
        if (c.Heterochromia)
        {
            if (c.Eyes != "" || c.EyeColor != "")
                rows.Add(("Left eye", c.Eyes, 0, c.EyeColor == "" ? null : FromHex(c.EyeColor, White), null));
            if (c.EyesRight != "" || c.EyeColor2 != "")
                rows.Add(("Right eye", c.EyesRight, 0, c.EyeColor2 == "" ? null : FromHex(c.EyeColor2, White), null));
        }
        else if (c.Eyes != "" || c.EyeColor != "")
            rows.Add(("Eyes", c.Eyes, 0, c.EyeColor == "" ? null : FromHex(c.EyeColor, White), null));
        if (c.Build != "") rows.Add(("Build", c.Build, 0, null, null));
        if (c.Birthplace != "") rows.Add(("Birthplace", c.Birthplace, 0, null, null));
        if (c.Residence != "") rows.Add(("Home", c.Residence, 0, null, null));
        if (c.Relationship > 0 && c.Relationship < Labels.Relationship.Length) rows.Add(("Relationship", Labels.Relationship[c.Relationship], 0, null, null));
        foreach (var r in c.Rows) rows.Add((r.Name, r.Value, r.Icon, null, null));

        var top = min.Y + 128 * S + ((stats.Count + 1) / 2) * 34 * S + 8 * S;
        var y0 = top;
        var used = 0;
        using (Use(null))
        {
            foreach (var (k, v, icon, sw, sw2) in rows)
            {
                // rows beside the portrait are narrower; below it they span the panel
                var x0 = y0 < fp.Y + fs.Y + 6 * S ? ix : min.X + 22 * S;
                var y = y0;
                DL.AddRectFilled(new Vector2(x0, y), new Vector2(right, y + 28 * S), U(0.35f, 0.65f, 1f, 0.10f));
                DL.AddRectFilled(new Vector2(x0, y + 28 * S), new Vector2(right, y + 29 * S), U(0.55f, 0.9f, 1f, 0.25f));
                var tx = x0 + 10 * S;
                if (icon != 0) { GameIcon(icon, new Vector2(tx, y + 4 * S), 20 * S); tx += 26 * S; }
                Text(new Vector2(tx, y + 6 * S), k, White);
                var vx = x0 + (x0 == ix ? 130 : 230) * S;
                if (sw != null) { DL.AddRectFilled(new Vector2(vx, y + 8 * S), new Vector2(vx + 12 * S, y + 20 * S), U(sw.Value)); vx += 18 * S; }
                if (sw2 != null) { DL.AddRectFilled(new Vector2(vx, y + 8 * S), new Vector2(vx + 12 * S, y + 20 * S), U(sw2.Value)); vx += 18 * S; }
                Text(new Vector2(vx, y + 6 * S), v, White);
                y0 += 30 * S;
                if (++used > 14 || y0 > max.Y - 160 * S) break;
            }
        }

        // stat bars
        var by = Math.Max(y0, fp.Y + fs.Y + 14 * S) + 8 * S;
        var bx = min.X + 22 * S;
        using (Use(Small))
        {
            foreach (var t in c.Traits.Take(6))
            {
                if (by > max.Y - 70 * S) break;
                var lw = Measure(t.Left).X;
                Text(new Vector2(bx + 120 * S - lw, by), t.Left, t.Value >= 10 ? FromHex(t.LeftColor, Orange) : Soft);
                GameIcon(t.LeftIcon, new Vector2(bx, by - 2 * S), 18 * S);
                TraitBar(new Vector2(bx + 130 * S, by + 4 * S), right - bx - 260 * S, t);
                Text(new Vector2(right - 120 * S, by), t.Right, t.Value <= 10 ? FromHex(t.RightColor, Aqua) : Soft);
                GameIcon(t.RightIcon, new Vector2(right - 20 * S, by - 2 * S), 18 * S);
                by += 26 * S;
            }
        }

        if (card.Misc.Glances.Any(g => g.On && (g.Title != "" || g.Text != "")))
            using (Use(Small)) Text(new Vector2(min.X + 22 * S, max.Y - 72 * S), "AT A GLANCE", Teal);
        GlanceRow(new Vector2(min.X + 22 * S, max.Y - 52 * S), card, 32 * S);
    }

    public static void GlanceRow(Vector2 p, Card card, float size)
    {
        var x = p.X;
        foreach (var g in card.Misc.Glances.Where(g => g.On && (g.Title != "" || g.Text != "")))
        {
            var pos = new Vector2(x, p.Y);
            DL.AddRectFilled(pos, pos + new Vector2(size), U(0.1f, 0.35f, 0.55f, 1f), 4 * S);
            GameIcon(g.Icon, pos, size);
            DL.AddRect(pos, pos + new Vector2(size), U(1, 1, 1, 0.3f), 4 * S);
            if (ImGui.IsMouseHoveringRect(pos, pos + new Vector2(size)))
            {
                ImGui.BeginTooltip();
                ImGui.PushTextWrapPos(340 * S);
                UText(Gold, g.Title);
                UText(White, g.Text);
                ImGui.PopTextWrapPos();
                ImGui.EndTooltip();
            }
            x += size + 8 * S;
        }
    }

    private static void AboutPage(Vector2 min, Vector2 max, Card card, string name)
    {
        Header(min, max, card, name, "About");
        var a = card.About;
        var area0 = new Vector2(min.X + 26 * S, min.Y + 92 * S);
        if (ThemeStrip(new Vector2(min.X + 30 * S, min.Y + 86 * S), max.X - 26 * S, card))
            area0.Y += 46 * S;
        var area1 = new Vector2(max.X - 18 * S, max.Y - 14 * S);
        ImGui.SetCursorScreenPos(area0);
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##about", area1 - area0))
        {
            ImGui.SetWindowFontScale(Blitz.Fs * Plugin.Config.ReadingScale);   // reading text a size up
            ImGui.PushTextWrapPos(ImGui.GetContentRegionAvail().X - 8 * S);
            switch (a.Template)
            {
                case 2:
                    foreach (var f in a.Frames)
                        Frame(f);
                    break;
                case 3:
                    Section("Appearance", a.Appearance);
                    Section("Personality", a.Personality);
                    Section("History", a.History);
                    break;
                default:
                    Markup(a.Text, White);
                    break;
            }
            ImGui.PopTextWrapPos();
        }
        ImGui.EndChild();
        Options.PopFieldStyle();
    }

    private static string autoPlayed = "";

    /// <summary>
    /// "Theme Song" under the About header: the game track with Play/Stop (through Orchestrion) and the
    /// music-site link, which asks before opening the browser. Returns false when the profile has neither.
    /// </summary>
    public static bool ThemeStrip(Vector2 p, float right, Card card)
    {
        var a = card.About;
        var site = ThemeSong.SiteOf(a.ThemeLink);
        if (a.ThemeSong <= 0 && site == "")
        {
            return false;
        }
        var h = 36 * S;
        DL.AddRectFilled(p, new Vector2(right, p.Y + h), U(0.02f, 0.1f, 0.25f, 0.55f));
        DL.AddRect(p, new Vector2(right, p.Y + h), U(0.45f, 0.9f, 1f, 0.35f));
        using (Use(Small))
            Text(new Vector2(p.X + 10 * S, p.Y + 10 * S), "THEME SONG", Gold);
        var x = p.X + 104 * S;
        var linkW = site != "" ? 150 * S : 0;

        if (a.ThemeSong > 0)
        {
            var orch = ThemeSong.Orchestrion;
            var playing = ThemeSong.IsPlaying(card.Id);
            var btnW = orch ? 84 * S : 0;
            var nameRight = right - 10 * S - linkW - btnW - (orch ? 10 * S : 0);
            var title = ThemeSong.NameOf(a.ThemeSong, a.ThemeSongName);
            using (Use(Small))
            {
                Text(new Vector2(x, p.Y + 10 * S), FitText(title, nameRight - x), playing ? Green : White);
                if (!orch && ImGui.IsMouseHoveringRect(new Vector2(x, p.Y), new Vector2(nameRight, p.Y + h)))
                    ImGui.SetTooltip("Install the Orchestrion plugin to hear theme songs.");
            }
            if (orch)
            {
                // auto-play once per profile you open, if that's switched on
                if (Plugin.Config.ThemeAutoPlay && autoPlayed != card.Id && !playing)
                {
                    autoPlayed = card.Id;
                    ThemeSong.Play(card.Id, a.ThemeSong);
                }
                if (Options.Plate(playing ? "Stop" : "Play", new Vector2(nameRight + 10 * S, p.Y + 2 * S), btnW))
                {
                    if (playing) ThemeSong.Stop();
                    else ThemeSong.Play(card.Id, a.ThemeSong);
                }
            }
        }
        if (site != "")
        {
            var url = a.ThemeLink.Trim();
            if (Options.Plate($"Open on {site}", new Vector2(right - 10 * S - linkW + (a.ThemeSong > 0 ? 0 : 0), p.Y + 2 * S), linkW))
                Confirm.Ask("Open this link?", $"This opens {site} in your web browser:\n\n{url}\n\nIt was added by the profile's owner.", "Open it",
                    () => Dalamud.Utility.Util.OpenLink(url), danger: false);
            if (a.ThemeSong <= 0)
                using (Use(Small))
                    Text(new Vector2(x, p.Y + 10 * S), "On " + site, Soft);
        }
        return true;
    }

    private static string FitText(string text, float width)
    {
        if (width <= 0) return "";
        if (Measure(text).X <= width) return text;
        var t = text;
        while (t.Length > 1 && Measure(t + "...").X > width) t = t[..^1];
        return t.TrimEnd() + "...";
    }

    private static void Section(string title, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        using (Use(Menu))
            UText(Aqua, title);
        var p = ImGui.GetCursorScreenPos();
        DL.AddRectFilled(p, p + new Vector2(220 * S, 1.5f * S), U(0.55f, 0.9f, 1f, 0.45f));
        ImGui.Dummy(new Vector2(1, 6 * S));
        Markup(text, White);
        ImGui.Dummy(new Vector2(1, 12 * S));
    }

    /// <summary>Template 2 frame: icon on the left, its own tinted background.</summary>
    public static void Frame(AboutFrame f)
    {
        var dl = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);
        ImGui.BeginGroup();
        ImGui.Dummy(new Vector2(1, 8 * S));
        ImGui.Indent(f.Icon != 0 ? 60 * S : 14 * S);
        Markup(f.Text, White);
        ImGui.Unindent(f.Icon != 0 ? 60 * S : 14 * S);
        ImGui.Dummy(new Vector2(1, 8 * S));
        ImGui.EndGroup();
        var end = new Vector2(start.X + width, ImGui.GetItemRectMax().Y);
        dl.ChannelsSetCurrent(0);
        var tint = Backgrounds.Tints[Math.Clamp(f.Background, 0, Backgrounds.Tints.Length - 1)];
        dl.AddRectFilled(start, end, U(tint.X + 0.05f, tint.Y + 0.05f, tint.Z + 0.08f, Math.Max(0.35f, tint.W)));
        dl.AddRect(start, end, U(0.45f, 0.9f, 1f, 0.45f));
        if (f.Icon != 0)
            GameIcon(f.Icon, start + new Vector2(10, 10) * S, 40 * S);
        dl.ChannelsMerge();
        ImGui.Dummy(new Vector2(1, 8 * S));
    }

    private static void Scouting(Vector2 min, Vector2 max, Card card, string name)
    {
        Header(min, max, card, name, "At a Glance: what people notice first");
        var y = min.Y + 96 * S;
        var any = false;
        foreach (var g in card.Misc.Glances.Where(g => g.On && (g.Title != "" || g.Text != "")))
        {
            any = true;
            var p = new Vector2(min.X + 30 * S, y);
            DL.AddRectFilled(p, p + new Vector2(44 * S), U(0.1f, 0.35f, 0.55f, 1f), 4 * S);
            GameIcon(g.Icon, p, 44 * S);
            using (Use(Menu))
                Text(new Vector2(p.X + 60 * S, y), g.Title, Gold);
            ImGui.SetCursorScreenPos(new Vector2(p.X + 60 * S, y + 28 * S));
            WrapAt(max.X - 30 * S);
            ImGui.SetWindowFontScale(Blitz.Fs * Plugin.Config.ReadingScale);
            UText(White, g.Text);
            ImGui.SetWindowFontScale(Blitz.Fs);
            ImGui.PopTextWrapPos();
            y = Math.Max(y + 70 * S, ImGui.GetItemRectMax().Y + 16 * S);
        }
        if (!any)
            using (Use(Menu))
                Text(new Vector2(min.X + 30 * S, y), "Nothing in the scouting report yet.", Soft);
    }

    private static void Rules(Vector2 min, Vector2 max, Card card, string name)
    {
        Header(min, max, card, name, "Preferences: what this player is open to");
        var m = card.Misc;
        var rows = new List<(string, string)>();
        if (m.Proficiency > 0 && m.Proficiency < Labels.Proficiency.Length) rows.Add(("RP level", Labels.Proficiency[m.Proficiency]));
        if (m.Walkup == 1) rows.Add(("Walk-ups", "Welcome"));
        if (m.Guild > 0 && m.Guild < Labels.Guild.Length) rows.Add(("Guild / FC membership", Labels.Guild[m.Guild]));
        foreach (var (key, label) in Labels.Rules)
            if (m.Rules.TryGetValue(key, out var v) && v > 0 && v < Labels.RuleAnswer.Length)
                rows.Add((label, Labels.RuleAnswer[v]));

        var y = min.Y + 100 * S;
        var x0 = min.X + 30 * S;
        var right = max.X - 30 * S;
        if (rows.Count == 0)
            using (Use(Menu))
                Text(new Vector2(x0, y), "No match rules shown.", Soft);
        foreach (var (k, v) in rows)
        {
            DL.AddRectFilled(new Vector2(x0, y), new Vector2(right, y + 30 * S), U(0.35f, 0.65f, 1f, 0.10f));
            DL.AddRectFilled(new Vector2(x0, y + 30 * S), new Vector2(right, y + 31 * S), U(0.55f, 0.9f, 1f, 0.25f));
            Text(new Vector2(x0 + 12 * S, y + 7 * S), k, White);
            var col = v switch { "Yes" or "Welcome" => Green, "No" => Red, "Ask me first" => Gold, _ => White };
            Text(new Vector2(x0 + 300 * S, y + 7 * S), v, col);
            y += 32 * S;
        }
    }

    /// <summary>When set, the Pets section shows just this pet (opened by clicking its card in the world).</summary>
    public static string? PetFocus;

    private static void PetsSection(Vector2 min, Vector2 max, Card? card, string name, IReadOnlyList<Pet> pets)
    {
        var x = min.X + 30 * S;
        using (Use(Menu))
            Text(new Vector2(x, min.Y + 22 * S), Fit(card?.DisplayName(name) ?? name, max.X - 26 * S - x), FromHex(card?.Characteristics.NameColor, White));
        using (Use(Small))
            Text(new Vector2(x + 2 * S, min.Y + 50 * S), "Pets", Teal);
        VioletLine(x - 4 * S, max.X - 26 * S, min.Y + 74 * S);
        var shown = pets.Where(p => !p.Hidden).ToList();
        var focus = PetFocus == null ? null : shown.FirstOrDefault(p => p.Id == PetFocus);
        if (focus != null)
        {
            // one pet's own profile, with a way to the rest
            if (shown.Count > 1)
            {
                var label = "See all their pets";
                Vector2 ls;
                using (Use(Small)) ls = Measure(label);
                var lp = new Vector2(max.X - 30 * S - ls.X, min.Y + 50 * S);
                var (all, hov) = Hit("##allpets", lp, ls);
                using (Use(Small)) Text(lp, label, hov ? Gold : Aqua);
                if (all) PetFocus = null;
            }
            shown = [focus];
        }
        if (shown.Count == 0)
        {
            using (Use(Small)) Text(new Vector2(x, min.Y + 92 * S), "No pet profiles.", Soft);
            return;
        }
        ImGui.SetCursorScreenPos(new Vector2(x, min.Y + 88 * S));
        if (ImGui.BeginChild("##petsec", max - new Vector2(x, min.Y + 88 * S) - new Vector2(16 * S)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var p0 = ImGui.GetCursorScreenPos();
            var y = p0.Y;
            var w = Math.Min(560 * S, max.X - x - 50 * S);
            foreach (var p in shown)
            {
                y += PetView.Draw(new Vector2(p0.X, y), w, p) + 18 * S;
                VioletLine(p0.X, p0.X + w, y - 9 * S);
            }
            ImGui.SetCursorScreenPos(new Vector2(p0.X, y));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();
    }

    private static void Notes(Vector2 min, Vector2 max, Card card, string name, string? noteKey)
    {
        Header(min, max, card, name, "Notes: private, kept only on this PC");
        var key = noteKey ?? "self:" + card.Id;
        var cfg = Plugin.Config;
        if (!cfg.Notes.TryGetValue(key, out var notes))
            notes = new PlayerNotes();

        var current = Plugin.Session.Current;
        var mine = Plugin.Session.CardById(current?.ActiveCard);
        var x0 = min.X + 30 * S;
        var w = max.X - x0 - 30 * S;
        var y = min.Y + 96 * S;
        var changed = false;

        Options.PushFieldStyle();
        using (Use(Small))
            Text(new Vector2(x0, y), mine != null ? $"From your profile \"{mine.Label}\"" : "From your profile (use one to keep per-profile notes)", Teal);
        ImGui.SetCursorScreenPos(new Vector2(x0, y + 22 * S));
        if (mine != null)
        {
            notes.PerCard.TryGetValue(mine.Id, out var perCard);
            perCard ??= "";
            if (ImGui.InputTextMultiline("##perCard", ref perCard, 4000, new Vector2(w, 130 * S)))
            {
                notes.PerCard[mine.Id] = perCard;
                changed = true;
            }
        }

        y += 170 * S;
        using (Use(Small))
            Text(new Vector2(x0, y), "Account-wide: seen from every profile", Teal);
        ImGui.SetCursorScreenPos(new Vector2(x0, y + 22 * S));
        var acct = notes.Account;
        if (ImGui.InputTextMultiline("##acct", ref acct, 4000, new Vector2(w, 130 * S)))
        {
            notes.Account = acct;
            changed = true;
        }
        Options.PopFieldStyle();

        if (changed)
        {
            if (notes.Account == "" && notes.PerCard.Values.All(v => v == ""))
                cfg.Notes.Remove(key);
            else
                cfg.Notes[key] = notes;
            cfg.Save();
        }
    }
}
