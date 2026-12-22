using System.Numerics;
using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>Pet profiles: the game's names and icons for them, and how a pet's card is drawn.</summary>
public static class PetView
{
    public static readonly string[] Kinds = ["chocobo", "minion", "mount"];
    public static readonly string[] KindNames = ["Chocobo companion", "Minion", "Mount"];

    // the chocobo companion's icon (the company chocobo mount's)
    private const uint ChocoboMountRow = 1;

    public static string KindName(string kind) => KindNames[Math.Max(0, Array.IndexOf(Kinds, kind))];

    /// <summary>The game's icon for this pet.</summary>
    public static uint Icon(Pet p)
    {
        try
        {
            return p.Kind switch
            {
                "minion" => Plugin.Dm.GetExcelSheet<Companion>().GetRowOrDefault(p.GameId)?.Icon ?? 0,
                "mount" => Plugin.Dm.GetExcelSheet<Mount>().GetRowOrDefault(p.GameId)?.Icon ?? 0,
                _ => Plugin.Dm.GetExcelSheet<Mount>().GetRowOrDefault(ChocoboMountRow)?.Icon ?? 0,
            };
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>The game's name for this minion or mount ("" for the chocobo or if unknown).</summary>
    public static string GameName(Pet p)
    {
        try
        {
            var n = p.Kind switch
            {
                "minion" => Plugin.Dm.GetExcelSheet<Companion>().GetRowOrDefault(p.GameId)?.Singular.ExtractText(),
                "mount" => Plugin.Dm.GetExcelSheet<Mount>().GetRowOrDefault(p.GameId)?.Singular.ExtractText(),
                _ => null,
            };
            return Capital(n ?? "");
        }
        catch
        {
            return "";
        }
    }

    public static string Capital(string s) =>
        string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.Length > 2 || w == s ? char.ToUpperInvariant(w[0]) + w[1..] : w));

    /// <summary>"Minion · Wind-up Moogle" or "Chocobo companion".</summary>
    /// <summary>The line under the name: their species as written on the card (nothing if left empty).</summary>
    public static string KindLine(Pet p) => p.Data.Species.Trim();

    public static List<Glance> ShownGlances(Pet p) => p.Data.Glances.Where(g => g.On && (g.Title != "" || g.Text != "")).ToList();

    private static float GlanceRow(Pet p, float x, float y)
    {
        var glances = ShownGlances(p);
        if (glances.Count == 0) return y;
        using (Use(Small)) Text(new Vector2(x, y), "AT A GLANCE", Teal);
        y += 18 * S;
        var gx = x;
        var gs = 28 * S;
        foreach (var g in glances)
        {
            var gp = new Vector2(gx, y);
            DL.AddRectFilled(gp, gp + new Vector2(gs), U(0.1f, 0.35f, 0.55f, 1f), 4 * S);
            GameIcon(g.Icon, gp, gs);
            DL.AddRect(gp, gp + new Vector2(gs), U(1, 1, 1, 0.3f), 4 * S);
            if (ImGui.IsMouseHoveringRect(gp, gp + new Vector2(gs)))
            {
                ImGui.BeginTooltip();
                ImGui.PushTextWrapPos(340 * S);
                UText(Gold, g.Title);
                UText(White, g.Text);
                ImGui.PopTextWrapPos();
                ImGui.EndTooltip();
            }
            gx += gs + 8 * S;
        }
        return y + gs + 10 * S;
    }

    /// <summary>The first few lines of About, for the small card (the rest is in their profile).</summary>
    public static string AboutStart(Pet p)
    {
        var t = p.Data.About.Trim().Replace("\r", "");
        var lines = t.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        t = string.Join(" ", lines.Take(3));
        return t.Length <= 160 ? t : t[..159].TrimEnd() + "\u2026";
    }

    /// <summary>How tall Draw(..., compact: true) comes out at this width, so a card can be sized before drawing.</summary>
    public static float CompactHeight(Pet p, float w)
    {
        var h = 58 * S + 10 * S;
        var facts = Facts(p).Count;
        if (facts > 0) h += ((facts + 1) / 2) * 22 * S + 6 * S;
        if (ShownGlances(p).Count > 0) h += 56 * S;   // heading + icons
        var rows = Math.Min(3, p.Data.Rows.Count(r => r.Name.Trim() != "" || r.Value.Trim() != ""));
        if (rows > 0) h += rows * 20 * S + 4 * S;
        if (p.Data.About.Trim() != "")
            using (Use(Small)) h += ImGui.CalcTextSize(AboutStart(p), false, w).Y + 4 * S;
        return h;
    }

    public static string TitleOf(Pet p) => p.Data.Title.Trim() != "" ? p.Data.Title.Trim() : p.Data.Subtitle.Trim();

    /// <summary>The filled-in basic information, in the editor's order.</summary>
    public static List<(string Label, string Value)> Facts(Pet p)
    {
        var d = p.Data;
        return new List<(string, string)>
        {
            ("AGE", d.Age), ("SEX", d.Sex), ("SIZE", d.Size), ("TEMPER", d.Temperament), ("FOOD", d.Diet),
        }.Where(f => f.Item2.Trim() != "").ToList();
    }

    public static string DisplayName(Pet p) => p.Data.Name.Trim() != "" ? p.Data.Name : GameName(p) is { Length: > 0 } g ? g : KindName(p.Kind);

    /// <summary>
    /// A pet's card, top-down from pos at this width: icon, name (in its colour), subtitle, kind line,
    /// info rows (label, value), then About. Returns the height it used.
    /// </summary>
    public static float Draw(Vector2 pos, float w, Pet p, bool compact = false)
    {
        var icon = 52 * S;
        DL.AddRectFilled(pos - new Vector2(2 * S), pos + new Vector2(icon + 2 * S), U(0.8f, 0.85f, 0.95f, 1));
        DL.AddRectFilled(pos, pos + new Vector2(icon), U(0.05f, 0.2f, 0.4f, 1));
        GameIcon(Icon(p), pos, icon);

        var nx = pos.X + icon + 14 * S;
        var right = pos.X + w;
        var title = TitleOf(p);
        using (Use(Menu))
            Text(new Vector2(nx, pos.Y), Fit(DisplayName(p), right - nx), FromHex(p.Data.Color, White));
        using (Use(Small))
        {
            var ly = pos.Y + 25 * S;
            if (title != "") { Text(new Vector2(nx + 1 * S, ly), Fit(title, right - nx), Gold); ly += 17 * S; }
            if (KindLine(p) != "") Text(new Vector2(nx + 1 * S, ly), Fit(KindLine(p), right - nx), Teal);
        }
        var y = pos.Y + Math.Max(icon, 58 * S) + 10 * S;

        // basic information, Blitzball style: teal label, value, two to a row
        var facts = Facts(p);
        if (facts.Count > 0)
        {
            var colW = w / 2;
            using (Use(Small))
            {
                for (var i = 0; i < facts.Count; i++)
                {
                    var (l, v) = facts[i];
                    var cx = pos.X + (i % 2) * colW;
                    var ry = y + (i / 2) * 22 * S;
                    Text(new Vector2(cx, ry), l, Teal);
                    var lw = Measure(l).X;
                    Text(new Vector2(cx + lw + 8 * S, ry), Fit(v, colW - lw - 16 * S), White);
                }
            }
            y += ((facts.Count + 1) / 2) * 22 * S + 6 * S;
        }

        // their At a Glance icons: hover to read (on the small card they go last, under About)
        if (!compact) y = GlanceRow(p, pos.X, y);

        var rows = p.Data.Rows.Where(r => r.Name.Trim() != "" || r.Value.Trim() != "").ToList();
        if (rows.Count > 0)
        {
            using (Use(Small))
            {
                var labelW = Math.Min(120 * S, w * 0.32f);
                foreach (var r in compact ? rows.Take(3) : rows)
                {
                    Text(new Vector2(pos.X, y), Fit(r.Name, labelW - 6 * S), Teal);
                    y = TextWrapped(new Vector2(pos.X + labelW, y), r.Value, White, right) + 4 * S;
                }
            }
            y += 4 * S;
        }
        if (compact && p.Data.About.Trim() != "")
        {
            using (Use(Small))
                y = TextWrapped(new Vector2(pos.X, y), AboutStart(p), Soft, right) + 4 * S;
        }
        if (compact) y = GlanceRow(p, pos.X, y);
        if (!compact && p.Data.About.Trim() != "")
        {
            VioletLine(pos.X, right, y);
            y += 10 * S;
            using (Use(Small))
                y = TextWrapped(new Vector2(pos.X, y), p.Data.About, White, right) + 6 * S;
        }
        return y - pos.Y;
    }

    // ---- the list of minions / mounts to pick from ----

    public record struct Choice(uint Id, string Name, uint Icon);
    private static List<Choice>? minions, mounts;

    public static List<Choice> Choices(string kind)
    {
        try
        {
            if (kind == "minion")
                return minions ??= Plugin.Dm.GetExcelSheet<Companion>()
                    .Where(c => c.Icon != 0 && c.Singular.ExtractText().Trim() != "")
                    .Select(c => new Choice(c.RowId, Capital(c.Singular.ExtractText()), c.Icon)).OrderBy(c => c.Name).ToList();
            if (kind == "mount")
                return mounts ??= Plugin.Dm.GetExcelSheet<Mount>()
                    .Where(m => m.Icon != 0 && m.Singular.ExtractText().Trim() != "")
                    .Select(m => new Choice(m.RowId, Capital(m.Singular.ExtractText()), m.Icon)).OrderBy(c => c.Name).ToList();
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Commsphere: couldn't list minions/mounts");
        }
        return [];
    }

    private static string pickSearch = "";
    private static bool ownedOnly = true;

    /// <summary>Whether you have this minion or mount (the game's own unlock check).</summary>
    public static unsafe bool Owned(string kind, uint id)
    {
        try
        {
            if (kind == "minion") { var ui = FFXIVClientStructs.FFXIV.Client.Game.UI.UIState.Instance(); return ui != null && ui->IsCompanionUnlocked(id); }
            if (kind == "mount") { var ps = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance(); return ps != null && ps->IsMountUnlocked(id); }
        }
        catch { }
        return true;
    }

    /// <summary>What you have out right now: (kind, id) of your summoned minion, else your mount, else none.</summary>
    public static (string Kind, uint Id)? Out()
    {
        var me = Plugin.Ot.LocalPlayer;
        if (me == null) return null;
        try
        {
            var mount = me.CurrentMount?.RowId ?? 0;
            if (mount != 0) return ("mount", mount);
            var minion = me.CurrentMinion?.RowId ?? 0;
            if (minion != 0) return ("minion", minion);
        }
        catch { }
        return null;
    }

    /// <summary>A button showing the chosen minion/mount; click to search and pick. Returns true when changed.</summary>
    public static bool Picker(string id, string kind, ref uint gameId, float width)
    {
        var list = Choices(kind);
        var chosen = gameId;
        var current = list.FirstOrDefault(c => c.Id == chosen);
        var p = ImGui.GetCursorScreenPos();
        var h = 34 * S;
        var (clicked, hov) = Hit($"##pick{id}", p, new Vector2(width, h));
        DL.AddRectFilled(p, p + new Vector2(width, h), U(0.02f, 0.10f, 0.25f, hov ? 0.7f : 0.45f), 3 * S);
        DL.AddRect(p, p + new Vector2(width, h), U(hov ? Gold : new Vector4(0.55f, 0.9f, 1f, 0.5f)), 3 * S);
        if (current.Id != 0) GameIcon(current.Icon, p + new Vector2(4 * S), h - 8 * S);
        using (Use(Small))
            Text(p + new Vector2(h + 4 * S, 9 * S), current.Id != 0 ? current.Name : kind == "mount" ? "Pick which mount..." : "Pick which minion...", current.Id != 0 ? White : Soft);
        if (clicked)
        {
            pickSearch = "";
            ImGui.OpenPopup($"##pickpop{id}");
        }
        var changed = false;
        ImGui.SetNextWindowSize(new Vector2(380 * S, 420 * S));
        if (ImGui.BeginPopup($"##pickpop{id}"))
        {
            Options.VioletTitle(kind == "mount" ? "Which Mount?" : "Which Minion?");
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##picksearch", "Search by name", ref pickSearch, 40);
            ImGui.Checkbox(kind == "mount" ? "Only mounts I have" : "Only minions I have", ref ownedOnly);
            if (ImGui.BeginChild("##picklist", new Vector2(-1, -1)))
            {
                ImGui.SetWindowFontScale(Blitz.Fs);
                var q = pickSearch.Trim();
                foreach (var c in list.Where(c => (q == "" || c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) && (!ownedOnly || Owned(kind, c.Id))).Take(400))
                {
                    var rp = ImGui.GetCursorScreenPos();
                    var rw = ImGui.GetContentRegionAvail().X;
                    var (pick, ph) = Hit($"##c{c.Id}", rp, new Vector2(rw, 30 * S));
                    if (pick)
                    {
                        gameId = c.Id;
                        changed = true;
                        ImGui.CloseCurrentPopup();
                    }
                    if (ImGui.IsRectVisible(rp, rp + new Vector2(rw, 30 * S)))
                    {
                        if (ph || c.Id == gameId) DL.AddRectFilled(rp, rp + new Vector2(rw, 30 * S), U(0.25f, 0.55f, 1f, ph ? 0.45f : 0.3f));
                        GameIcon(c.Icon, rp + new Vector2(2 * S), 26 * S);
                        Text(rp + new Vector2(36 * S, 6 * S), c.Name, ph ? Gold : White, false);
                    }
                    ImGui.SetCursorScreenPos(rp + new Vector2(0, 32 * S));
                }
            }
            ImGui.EndChild();
            ImGui.EndPopup();
        }
        return changed;
    }
}
