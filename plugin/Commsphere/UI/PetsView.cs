using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Pets: profiles for your chocobo companion, minions and mounts (TRP3's companion profiles).
/// They belong to the character you're on. Others see them in your profile's Pets section,
/// and on your target card while that pet is out.
/// </summary>
public sealed partial class MainWindow
{
    private string? petSel;
    private Pet? petEdit;
    private string petSaved = "";

    private void StartPetEdit(Pet p)
    {
        petEdit = p.Clone();
        petSaved = System.Text.Json.JsonSerializer.Serialize(petEdit, Json.Options);
    }

    private bool PetDirty => petEdit != null && System.Text.Json.JsonSerializer.Serialize(petEdit, Json.Options) != petSaved;

    private static string KindShort(string kind) => kind switch { "chocobo" => "Chocobo", "mount" => "Mount", _ => "Minion" };

    private void PetsPage(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        var c = Ses.Current;
        ColumnHeader(lx, lw, top, "Pet Profiles", null, "Kind");
        Panel(pMin, pMax);
        if (c == null || Ses.Me == null)
        {
            PanelText(pMin, "Link this character first", "Pet profiles belong to the character you're playing. Link it in Characters, then come back here.");
            return;
        }

        var mine = Ses.Me.Pets.Where(p => p.CharacterId == c.Id).ToList();
        var y = top + 12 * S;
        foreach (var p in mine)
        {
            if (ListRow($"##pet{p.Id}", lx, lw, y, petSel == p.Id && petEdit == null, Fit(PetView.DisplayName(p), lw - 110 * S), White, null, null, KindShort(p.Kind), Aqua))
            {
                petSel = p.Id;
                petEdit = null;
            }
            y += 40 * S;
        }
        if (mine.Count == 0)
        {
            using (Use(Small)) Text(new Vector2(lx + 14 * S, y + 6 * S), "No pet profiles yet.", Soft);
            y += 34 * S;
        }
        // what the game says you have out right now, and whether one of your pet profiles matches it
        {
            var now = PetView.Out();
            var me = Plugin.Ot.LocalPlayer;
            string line;
            Vector4 col;
            if (now is { } o)
            {
                var probe = new Pet { Kind = o.Kind, GameId = o.Id };
                var match = mine.FirstOrDefault(x => x.Kind == o.Kind && x.GameId == o.Id);
                line = (o.Kind == "mount" ? "Riding: " : "Out now: ") + PetView.GameName(probe) + (match != null ? $"  (shows as {PetView.DisplayName(match)})" : "  (no pet profile for it)");
                col = match != null ? Green : Soft;
            }
            else
            {
                line = me == null ? "" : "No minion out and not mounted.";
                col = Soft;
            }
            if (line != "")
                using (Use(Small)) y = TextWrapped(new Vector2(lx + 14 * S, y + 8 * S), line, col, lx + lw) + 4 * S;
        }
        if (mine.Count < 30 && petEdit == null && Options.Plate("+ New pet profile", new Vector2(lx + 10 * S, y + 12 * S), 220 * S))
        {
            petSel = null;
            // start from what you have out: your minion, or the mount you're on
            var fresh = new Pet { CharacterId = c.Id, Kind = "minion" };
            if (PetView.Out() is { } now) { fresh.Kind = now.Kind; fresh.GameId = now.Id; }
            StartPetEdit(fresh);
        }

        if (petEdit != null)
        {
            PetEditor(pMin, pMax);
            return;
        }

        var sel = mine.FirstOrDefault(p => p.Id == petSel);
        if (sel == null)
        {
            PanelText(pMin, "Pet Profiles",
                "Give your chocobo companion, minions and mounts profiles of their own: a name, what they are, a few facts and an About.\n\n" +
                "People see them in the Pets section of your profile, and on your target card while that pet is out. Pick one on the left, or make a new one.");
            return;
        }

        var x = pMin.X + 30 * S;
        ImGui.SetCursorScreenPos(new Vector2(x, pMin.Y + 24 * S));
        if (ImGui.BeginChild("##petview", new Vector2(pMax.X - x - 20 * S, pMax.Y - pMin.Y - 40 * S)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var start = ImGui.GetCursorScreenPos();
            var h = PetView.Draw(start, pMax.X - x - 44 * S, sel);
            if (sel.Hidden)
                using (Use(Small)) Text(new Vector2(start.X, start.Y + h + 8 * S), "A moderator has hidden this pet profile from others.", Red);
            ImGui.SetCursorScreenPos(start + new Vector2(0, h + 30 * S));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();

        Hints(pMin, max,
            ("E", "Edit", () => StartPetEdit(sel)),
            ("D", "Delete", () => Confirm.Ask($"Delete {PetView.DisplayName(sel)}?", "This pet profile is deleted for good.", "Delete pet profile",
                () => Ses.Act(api => api.DeletePet(sel.Id), _ => { petSel = null; Ses.Refresh(); }, "Pet profile deleted."))));
    }

    // ---- the editor: TRP3-style panels, labels above fields (same look as the profile editor) ----

    private static void PetPane(Vector2 a, Vector2 b, string title)
    {
        DL.AddRectFilled(a, b, U(0.02f, 0.08f, 0.2f, 0.55f), 6 * S);
        DL.AddRect(a, b, U(0.55f, 0.9f, 1f, 0.35f), 6 * S, ImDrawFlags.None, 1.2f * S);
        DL.AddRectFilled(a, new Vector2(b.X, a.Y + 30 * S), U(0.30f, 0.18f, 0.75f, 0.55f), 6 * S);
        using (Use(Menu))
        {
            ImGui.SetWindowFontScale(Blitz.Fs * 0.85f);
            Text(a + new Vector2(14 * S, 5 * S), title, Gold);
            ImGui.SetWindowFontScale(Blitz.Fs);
        }
    }

    private static string PetField(string id, string label, string value, int max, Vector2 pos, float width, string hint)
    {
        using (Use(Small)) Text(pos, label, Teal);
        ImGui.SetCursorScreenPos(pos + new Vector2(0, 19 * S));
        ImGui.SetNextItemWidth(width);
        ImGui.InputTextWithHint($"##pet{id}", hint, ref value, max);
        return value;
    }

    private void PetEditor(Vector2 pMin, Vector2 pMax)
    {
        var p = petEdit!;
        var d = p.Data;
        if (d.Title == "" && d.Subtitle != "") { d.Title = d.Subtitle; d.Subtitle = ""; }   // older pets
        const float fieldH = 54;
        var gap = 16 * S;
        Options.PushFieldStyle();
        ImGui.SetCursorScreenPos(new Vector2(pMin.X + 4 * S, pMin.Y + 4 * S));
        if (ImGui.BeginChild("##petedit", new Vector2(pMax.X - pMin.X - 8 * S, pMax.Y - pMin.Y - 64 * S)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var o = ImGui.GetCursorScreenPos() + new Vector2(22 * S, 10 * S);
            var w = pMax.X - pMin.X - 70 * S;
            using (Use(Blitz.Title)) Text(o, p.Id == "" ? "New Pet Profile" : $"Edit: {PetView.DisplayName(p)}", White);
            var y = o.Y + 48 * S;
            var sideW = Math.Min(300 * S, w * 0.4f);
            var leftW = w - sideW - gap;
            var sx = o.X + leftW + gap;

            // ---- Name and Title (left) ----
            var namesH = 32 * S + 2 * fieldH * S + 14 * S;
            PetPane(new Vector2(o.X, y), new Vector2(o.X + leftW, y + namesH), "Name and Title");
            var icon = 72 * S;
            var ip = new Vector2(o.X + 16 * S, y + 44 * S);
            DL.AddRectFilled(ip - new Vector2(2 * S), ip + new Vector2(icon + 2 * S), U(0.8f, 0.85f, 0.95f, 0.9f));
            DL.AddRectFilled(ip, ip + new Vector2(icon), U(0.05f, 0.2f, 0.4f, 1));
            GameIcon(PetView.Icon(p), ip, icon);
            var fx = ip.X + icon + 18 * S;
            var fw = o.X + leftW - 16 * S - fx;
            var sw = 30 * S;
            var gameName = PetView.GameName(p);
            d.Name = PetField("name", "Name", d.Name, 40, new Vector2(fx, y + 40 * S), fw - sw - 12 * S, gameName != "" ? gameName : "Boko");
            using (Use(Small)) Text(new Vector2(fx + fw - sw, y + 40 * S), "Colour", Teal);
            ImGui.SetCursorScreenPos(new Vector2(fx + fw - sw, y + 59 * S));
            var col = d.Color;
            Options.Swatch("petcol", ref col, sw, Labels.JobColors, "The colour of their name");
            d.Color = col;
            d.Title = PetField("title", "Title", d.Title, 80, new Vector2(fx, y + 40 * S + fieldH * S), fw, p.Kind == "mount" ? "Swiftest steed in Gridania" : "Loyal companion");

            // ---- Basic Information (left, two columns) ----
            var by = y + namesH + gap;
            var basicH = 32 * S + 3 * fieldH * S + 12 * S;
            PetPane(new Vector2(o.X, by), new Vector2(o.X + leftW, by + basicH), "Basic Information");
            var colW = (leftW - 3 * 16 * S) / 2;
            var c0 = o.X + 16 * S;
            var c1 = c0 + colW + 16 * S;
            var ry = by + 42 * S;
            d.Species = PetField("species", "Species / breed", d.Species, 60, new Vector2(c0, ry), colW, p.Kind == "minion" ? "Wind-up moogle, hatchling..." : "Racing chocobo, wolf...");
            d.Age = PetField("age", "Age", d.Age, 32, new Vector2(c1, ry), colW, "Three summers, ancient...");
            ry += fieldH * S;
            d.Sex = PetField("sex", "Sex", d.Sex, 32, new Vector2(c0, ry), colW, "Hen, cock, unknown...");
            d.Size = PetField("size", "Size", d.Size, 32, new Vector2(c1, ry), colW, "Pocket-sized, towering...");
            ry += fieldH * S;
            d.Temperament = PetField("temper", "Temperament", d.Temperament, 60, new Vector2(c0, ry), colW, "Skittish, proud, gentle...");
            d.Diet = PetField("diet", "Favourite food", d.Diet, 60, new Vector2(c1, ry), colW, "Gysahl greens");

            // ---- Which Pet (right), with the preview under it ----
            var whichH = namesH + gap + basicH;
            PetPane(new Vector2(sx, y), new Vector2(sx + sideW, y + whichH), "Which Pet");
            var wx = sx + 14 * S;
            var ww = sideW - 28 * S;
            var wy = y + 42 * S;
            using (Use(Small)) Text(new Vector2(wx, wy), "Kind", Teal);
            ImGui.SetCursorScreenPos(new Vector2(wx, wy + 19 * S));
            var kind = Math.Max(0, Array.IndexOf(PetView.Kinds, p.Kind));
            Options.Dropdown("##petkind", "Kind", ref kind, PetView.KindNames, ww);
            if (PetView.Kinds[kind] != p.Kind) { p.Kind = PetView.Kinds[kind]; p.GameId = 0; }
            wy += fieldH * S;
            if (p.Kind != "chocobo")
            {
                using (Use(Small)) Text(new Vector2(wx, wy), p.Kind == "mount" ? "Which mount (yours only)" : "Which minion (yours only)", Teal);
                ImGui.SetCursorScreenPos(new Vector2(wx, wy + 19 * S));
                var gid = p.GameId;
                if (PetView.Picker("pet", p.Kind, ref gid, ww)) p.GameId = gid;
                wy += 19 * S + 40 * S;
                var outNow = PetView.Out();
                if (outNow is { } on && on.Kind == p.Kind && on.Id != p.GameId)
                {
                    if (Options.Plate(p.Kind == "mount" ? "Use the mount I'm on" : "Use my minion that's out", new Vector2(wx, wy), ww))
                        p.GameId = on.Id;
                    wy += 42 * S;
                }
                else if (p.GameId == 0)
                {
                    using (Use(Small)) wy = TextWrapped(new Vector2(wx, wy), p.Kind == "mount" ? "Pick one, or ride it and come back here." : "Pick one, or summon it and come back here.", Soft, wx + ww) + 8 * S;
                }
            }
            else
            {
                using (Use(Small)) wy = TextWrapped(new Vector2(wx, wy), "Your chocobo companion. It shows when people target it.", Soft, wx + ww) + 8 * S;
            }
            using (Use(Small)) Text(new Vector2(wx, wy + 6 * S), "How it looks", Teal);
            wy += 28 * S;
            PetView.Draw(new Vector2(wx, wy), ww, p, compact: true);

            // ---- At a Glance (full width): up to five things people notice, hover to read ----
            var gy = y + whichH + gap;
            while (d.Glances.Count < 5) d.Glances.Add(new Glance());
            var slotH = 44 * S;
            var glanceH = 32 * S + 5 * slotH + 10 * S;
            PetPane(new Vector2(o.X, gy), new Vector2(o.X + w, gy + glanceH), "At a Glance");
            using (Use(Small)) Text(new Vector2(o.X + 130 * S, gy + 8 * S), "what people notice first; tick Show to use a slot", new Vector4(0.85f, 0.88f, 1f, 0.75f));
            var titleW = Math.Min(220 * S, w * 0.3f);
            for (var i = 0; i < 5; i++)
            {
                var g = d.Glances[i];
                var sy = gy + 40 * S + i * slotH;
                ImGui.PushID($"petglance{i}");
                ImGui.SetCursorScreenPos(new Vector2(o.X + 16 * S, sy + 6 * S));
                var on = g.On; if (ImGui.Checkbox("Show", ref on)) g.On = on;
                ImGui.SetCursorScreenPos(new Vector2(o.X + 92 * S, sy));
                var ic = g.Icon;
                if (IconPicker.Button($"petglance{i}", ref ic, 34 * S, "+")) g.Icon = ic;
                ImGui.SetCursorScreenPos(new Vector2(o.X + 136 * S, sy + 4 * S));
                ImGui.SetNextItemWidth(titleW);
                var gt = g.Title; if (ImGui.InputTextWithHint("##t", "Title (Muddy paws)", ref gt, 60)) { g.Title = gt; if (gt != "") g.On = true; }
                ImGui.SetCursorScreenPos(new Vector2(o.X + 136 * S + titleW + 10 * S, sy + 4 * S));
                ImGui.SetNextItemWidth(o.X + w - 16 * S - (o.X + 136 * S + titleW + 10 * S));
                var gx = g.Text; if (ImGui.InputTextWithHint("##x", "What they see (Leaves little prints everywhere)", ref gx, 400)) g.Text = gx;
                ImGui.PopID();
            }

            // ---- About (full width) ----
            var ay = gy + glanceH + gap;
            var aboutH = 32 * S + 140 * S;
            PetPane(new Vector2(o.X, ay), new Vector2(o.X + w, ay + aboutH), "About");
            ImGui.SetCursorScreenPos(new Vector2(o.X + 16 * S, ay + 42 * S));
            var about = d.About;
            ImGui.InputTextMultiline("##petabout", ref about, 4000, new Vector2(w - 32 * S, 118 * S));
            d.About = about;

            // ---- Extra Info (full width) ----
            var ey = ay + aboutH + gap;
            var rowH = 40 * S;
            var extraH = 32 * S + Math.Max(1, d.Rows.Count) * rowH + 54 * S;
            PetPane(new Vector2(o.X, ey), new Vector2(o.X + w, ey + extraH), "Extra Info");
            var ry2 = ey + 42 * S;
            if (d.Rows.Count == 0)
            {
                using (Use(Small)) Text(new Vector2(o.X + 16 * S, ry2 + 8 * S), "Anything the boxes above don't cover: tricks, quirks, where they were found...", Soft);
                ry2 += rowH;
            }
            var lw = Math.Min(200 * S, w * 0.28f);
            for (var i = 0; i < d.Rows.Count; i++)
            {
                var r = d.Rows[i];
                ImGui.PushID($"petrow{i}");
                ImGui.SetCursorScreenPos(new Vector2(o.X + 16 * S, ry2));
                ImGui.SetNextItemWidth(lw);
                var n = r.Name; if (ImGui.InputTextWithHint("##n", "Label (Tricks)", ref n, 40)) r.Name = n;
                ImGui.SetCursorScreenPos(new Vector2(o.X + 16 * S + lw + 10 * S, ry2));
                ImGui.SetNextItemWidth(w - 32 * S - lw - 10 * S - 40 * S);
                var val = r.Value; if (ImGui.InputTextWithHint("##v", "What it says (Plays dead on command)", ref val, 160)) r.Value = val;
                ImGui.SameLine();
                var remove = ImGui.Button("X");
                if (ImGui.IsItemHovered()) ImGui.SetTooltip("Remove this row");
                ImGui.PopID();
                if (remove) { d.Rows.RemoveAt(i); break; }
                ry2 += rowH;
            }
            if (d.Rows.Count < 8 && Options.Plate("+ Add a row", new Vector2(o.X + 16 * S, ry2 + 4 * S), 180 * S))
                d.Rows.Add(new PetRow());

            ImGui.SetCursorScreenPos(new Vector2(o.X, ey + extraH + 20 * S));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();
        Options.PopFieldStyle();

        var bx = pMin.X + 30 * S;
        var by2 = pMax.Y - 50 * S;
        var canSave = p.Kind == "chocobo" || p.GameId != 0;
        if (canSave && Options.Plate(p.Id == "" ? "Make pet profile" : "Save", new Vector2(bx, by2), 180 * S))
        {
            var draft = p.Clone();
            if (draft.Id == "")
                Ses.Act(api => api.CreatePet(draft), made => { petSel = made.Id; petEdit = null; Ses.Refresh(); }, "Pet profile made.");
            else
                Ses.Act(api => api.SavePet(draft), saved => { petSel = saved.Id; petEdit = null; Ses.Refresh(); }, "Pet profile saved.");
        }
        if (!canSave)
            using (Use(Small)) Text(new Vector2(bx, by2 + 8 * S), p.Kind == "mount" ? "Pick which mount first." : "Pick which minion first.", Orange);
        if (Options.Plate("Cancel", new Vector2(bx + 196 * S, by2), 130 * S))
            PetBack();
    }

    /// <summary>Leave the pet editor, asking first if there are unsaved changes.</summary>
    private void PetBack()
    {
        if (PetDirty)
            Confirm.Ask("Leave without saving?", "This pet profile has changes you haven't saved.", "Discard changes", () => petEdit = null, no: "Keep editing");
        else
            petEdit = null;
    }
}
