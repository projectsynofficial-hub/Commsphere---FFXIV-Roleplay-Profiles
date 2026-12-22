using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>Profile sections, in the order of the tabs. About and Stats are drawn by the main window (ProfileScreen).</summary>
public enum Show { About, Stats, Abilities, Equipment, Inventory, Pets, Rules, Notes }

/// <summary>The right-hand detail panel: a Sphere Card in the Blitzball player-stats style.</summary>
public static class CardPanel
{
    public static readonly string[] ShowNames = ["About", "Stats", "Abilities", "Equipment", "Inventory", "Pets", "Preferences", "Notes"];

    /// <summary>The sections your own profiles have (Equipment and Inventory belong to a character, Pets have their own page).</summary>
    public static readonly Show[] OwnSections = [Show.About, Show.Stats, Show.Abilities, Show.Rules];

    /// <param name="noteKey">Player key for private notes; null for your own cards.</param>
    public static void Draw(Vector2 min, Vector2 max, Card? card, Status status, string name, string world, Show show, string? noteKey, IReadOnlyList<Pet>? pets = null)
    {
        if (show == Show.Pets)
        {
            Panel(min, max);
            PetsSection(min, max, card, name, pets ?? []);
            return;
        }
        Panel(min, max);
        if (card == null)
        {
            using (Use(Menu))
                Text(min + new Vector2(30, 40) * S, $"{name} isn't using a profile.", Soft);
            return;
        }

        ThemeSong.Shown(card.Id);
        switch (show)
        {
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
            case Show.Rules: Rules(min, max, card, name); break;
            case Show.Pets: PetsSection(min, max, card, name, pets); break;
            case Show.Notes: Notes(min, max, card, name, noteKey); break;
        }
    }

    internal static void Header(Vector2 min, Vector2 max, Card card, string name, string sub)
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


    public static bool HasStory(Card card)
    {
        var a = card.About;
        return a.Template switch
        {
            2 => a.Frames.Any(f => f.Text.Trim() != "" || f.Icon != 0),
            3 => (a.Appearance + a.Personality + a.History).Trim() != "",
            _ => a.Text.Trim() != "",
        };
    }

    /// <summary>The About text itself, in whichever layout it was written, from the cursor down.</summary>
    public static void Story(Card card)
    {
        var a = card.About;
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
