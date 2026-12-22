using System.Numerics;
using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Pick a game icon by searching names (items, skills, emotes, mounts, minions, statuses, jobs),
/// like TRP3's icon browser. Nobody has to know an icon number.
/// </summary>
public static class IconPicker
{
    private record struct Entry(string Name, uint Icon, int Kind);

    private static readonly string[] Kinds = ["All", "Jobs", "Items", "Skills", "Emotes", "Mounts", "Minions", "Status"];
    private static List<Entry>? all;
    private static bool building;
    private static string search = "";
    private static int kind;
    private static List<Entry> shown = [];
    private static string shownFor = "\u0001";
    private static bool scrollTop;

    private static void Build()
    {
        if (all != null || building)
            return;
        building = true;
        Task.Run(() =>
        {
            var list = new List<Entry>();
            var seen = new HashSet<uint>();
            void Add(string name, uint icon, int k)
            {
                if (icon == 0 || string.IsNullOrWhiteSpace(name) || !seen.Add(icon)) return;
                list.Add(new Entry(name, icon, k));
            }
            try
            {
                foreach (var j in Plugin.Dm.GetExcelSheet<ClassJob>())
                    if (j.RowId > 0) Add(j.Name.ExtractText(), 62100 + j.RowId, 1);
                foreach (var e in Plugin.Dm.GetExcelSheet<Emote>()) Add(e.Name.ExtractText(), e.Icon, 4);
                foreach (var m in Plugin.Dm.GetExcelSheet<Mount>()) Add(m.Singular.ExtractText(), m.Icon, 5);
                foreach (var c in Plugin.Dm.GetExcelSheet<Companion>()) Add(c.Singular.ExtractText(), c.Icon, 6);
                foreach (var a in Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.Action>()) Add(a.Name.ExtractText(), a.Icon, 3);
                foreach (var s in Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.Status>()) Add(s.Name.ExtractText(), s.Icon, 7);
                foreach (var i in Plugin.Dm.GetExcelSheet<Item>()) Add(i.Name.ExtractText(), i.Icon, 2);
            }
            catch (Exception e)
            {
                Plugin.Log.Warning(e, "Commsphere: couldn't list game icons");
            }
            all = list.OrderBy(e => e.Kind switch { 1 => 0, 4 => 1, 5 => 2, 6 => 3, 3 => 4, 7 => 5, _ => 6 }).ToList();
            building = false;
        });
    }

    /// <summary>An icon tile you click to change. Returns true when a new icon was picked.</summary>
    /// <summary>Set when "Upload my own" was clicked in a picker opened with allowUpload. The caller clears it.</summary>
    public static bool UploadWanted;

    public static bool Button(string id, ref uint icon, float size, string emptyLabel = "Icon", bool allowUpload = false)
    {
        var p = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton($"##iconbtn{id}", new Vector2(size));
        var hover = ImGui.IsItemHovered();
        DL.AddRectFilled(p - new Vector2(2 * S), p + new Vector2(size + 2 * S), U(hover ? Gold : new Vector4(0.8f, 0.85f, 0.95f, 0.9f)));
        if (icon > 0)
            GameIcon(icon, p, size);
        else
        {
            DL.AddRectFilled(p, p + new Vector2(size), U(0.05f, 0.2f, 0.4f, 1));
            using (Use(Small))
            {
                var sz = Measure(emptyLabel);
                Text(p + (new Vector2(size) - sz) / 2, emptyLabel, Soft);
            }
        }
        if (hover)
            ImGui.SetTooltip(icon > 0 ? "Click to change the icon" : "Click to choose an icon");
        if (clicked)
        {
            Sfx.Request(Sfx.Kind.Move);
            Build();
            ImGui.OpenPopup($"##iconpick{id}");
        }
        return Popup(id, ref icon, allowUpload);
    }

    private static bool Popup(string id, ref uint icon, bool allowUpload)
    {
        var picked = false;
        ImGui.SetNextWindowSize(new Vector2(600 * S, 500 * S));
        if (!ImGui.BeginPopup($"##iconpick{id}"))
            return false;

        Options.VioletTitle("Choose an Icon");
        // categories in a strip that scrolls sideways (mouse wheel or the bar) when they don't all fit
        var stripH = ImGui.GetFrameHeight() + ImGui.GetStyle().ScrollbarSize + 6 * S;
        if (ImGui.BeginChild("##iconkinds", new Vector2(-1, stripH), false, ImGuiWindowFlags.HorizontalScrollbar))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            for (var i = 0; i < Kinds.Length; i++)
            {
                if (i > 0) ImGui.SameLine();
                if (ImGui.RadioButton($"{Kinds[i]}##k{i}", kind == i))
                    kind = i;
            }
            if (ImGui.IsWindowHovered() && ImGui.GetIO().MouseWheel != 0)
                ImGui.SetScrollX(ImGui.GetScrollX() - ImGui.GetIO().MouseWheel * 40 * S);
        }
        ImGui.EndChild();
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##iconsearch", "Search by name: rose, sword, chocobo, dance...", ref search, 40);

        if (all == null)
        {
            ImGui.TextColored(Soft, "Gathering icons...");
            ImGui.EndPopup();
            return false;
        }

        var key = $"{kind}|{search.Trim().ToLowerInvariant()}";
        if (key != shownFor)
        {
            shownFor = key;
            scrollTop = true;
            var q = search.Trim();
            shown = all.Where(e => (kind == 0 || e.Kind == kind) && (q == "" || e.Name.Contains(q, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        var cell = 44 * S;
        if (ImGui.BeginChild("##icongrid", new Vector2(-1, -34 * S)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            if (scrollTop) { ImGui.SetScrollY(0); scrollTop = false; }   // a new search starts at the top
            var cols = Math.Max(1, (int)(ImGui.GetContentRegionAvail().X / (cell + 6 * S)));
            var rowH = cell + 6 * S;
            var rows = (shown.Count + cols - 1) / cols;
            // thousands of icons: only lay out the rows in view, keep the scroll height for the rest
            var first = Math.Max(0, (int)(ImGui.GetScrollY() / rowH) - 1);
            var last = Math.Min(rows, first + (int)(ImGui.GetWindowHeight() / rowH) + 3);
            var origin = ImGui.GetCursorScreenPos();   // top of the grid content, already scrolled
            for (var r = first; r < last; r++)
            {
                for (var col = 0; col < cols; col++)
                {
                    var i = r * cols + col;
                    if (i >= shown.Count) break;
                    var e = shown[i];
                    ImGui.SetCursorScreenPos(origin + new Vector2(col * (cell + 6 * S), r * rowH));
                    var p = ImGui.GetCursorScreenPos();
                    if (ImGui.InvisibleButton($"##ic{i}", new Vector2(cell)))
                    {
                        icon = e.Icon;
                        picked = true;
                        Sfx.Request(Sfx.Kind.Move);
                        ImGui.CloseCurrentPopup();
                    }
                    var hov = ImGui.IsItemHovered();
                    GameIcon(e.Icon, p, cell);
                    if (e.Icon == icon) DL.AddRect(p, p + new Vector2(cell), U(Gold), 0, ImDrawFlags.None, 2 * S);
                    if (hov) ImGui.SetTooltip($"{e.Name}\n{Kinds[e.Kind]}");
                }
            }
            ImGui.SetCursorScreenPos(origin + new Vector2(0, rows * rowH));
            ImGui.Dummy(new Vector2(1, 1));
            if (shown.Count == 0)
                ImGui.TextColored(Soft, "Nothing by that name. Try another word.");
        }
        ImGui.EndChild();
        if (ImGui.Button("No icon"))
        {
            icon = 0;
            picked = true;
            ImGui.CloseCurrentPopup();
        }
        if (allowUpload)
        {
            ImGui.SameLine();
            if (ImGui.Button("Upload my own..."))
            {
                UploadWanted = true;
                ImGui.CloseCurrentPopup();
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Use a picture of your own: crop a square from any image on your PC.");
        }
        ImGui.SameLine();
        ImGui.TextColored(Soft, $"{shown.Count:N0} icons" + (search.Trim() == "" ? " - type a name to narrow it down" : ""));
        ImGui.EndPopup();
        return picked;
    }
}
