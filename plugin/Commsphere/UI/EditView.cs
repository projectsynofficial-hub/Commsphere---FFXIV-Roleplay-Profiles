using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>"Edit Sphere Card": FF7 Remake Options layout inside the Blitzball frame.</summary>
public sealed class EditView
{
    public Card? Card;
    private string presetName = "";
    private int aboutField;            // template 3: which section is being edited


    private string savedJson = "";
    private static List<Stat> away = [];           // your own versions of what battles set: kept, and not shown while they're on

    /// <summary>Saves, unless something in it isn't allowed while battles are on.</summary>
    private static bool Keep(Card card)
    {
        if (BattleStats.Problem(card.Characteristics, away) is { Length: > 0 } why) { Plugin.Session.Note(why, true); return false; }
        // it may have been set up while this was open
        if (card.Characteristics.Kit == Kit.Unset) card.Characteristics.Kit = Plugin.Session.CardById(card.Id)?.Characteristics.Kit ?? Kit.Unset;
        BattleStats.Stamp(card.Characteristics);
        Plugin.Session.SaveCard(card);
        return true;
    }
    private void Close()
    {
        Card = null;
        Plugin.Session.Refresh();
    }

    public void Open(Card card, int on = 0)
    {
        Card = card.Clone();
        var ch = Card.Characteristics;
        if (!ch.Heterochromia && ch.EyeColor2 != "" && ch.EyeColor2 != ch.EyeColor)
            ch.Heterochromia = true;
        ch.StartStats();
        away = [.. ch.Stats.Where(s => BattleStats.Taken(s.Name))];
        tab = on;
        PictureRequested = false;
        IconPicker.UploadWanted = false;
        savedJson = Snapshot();
    }

    private string Snapshot() => Card == null ? "" : System.Text.Json.JsonSerializer.Serialize(Card, Json.Options);

    private bool Dirty => Card != null && Snapshot() != savedJson;

    /// <summary>Esc in the editor: close it, but with unsaved changes ask for a second Esc first.</summary>
    public bool Back()
    {
        if (Dirty)
        {
            var card = Card!;
            Confirm.Ask("Leave without saving?", $"You changed \"{card.Label}\" and haven't saved yet.",
                "Discard changes", Close, danger: true,
                alt: "Save and leave", onAlt: () => { if (Keep(card)) Close(); },
                no: "Keep editing");
            return true;
        }
        Close();
        return true;
    }

    /// <summary>Set when the editor wants the screenshot picker for this card (drawn by the main window).</summary>
    public bool PictureRequested;
    public bool PictureIsIcon;     // ...for the card's own icon rather than its picture
    public bool PictureRecrop;     // ...reopening the last screenshot and crop

    public void AskPicture(bool icon, bool recrop) { PictureRequested = true; PictureIsIcon = icon; PictureRecrop = recrop; }

    private static readonly string[] Tabs = ["Basics", "About", "Stats", "At a Glance", "Preferences"];
    private int tab;

    /// <summary>Returns false when the editor closes.</summary>
    public bool Draw(Vector2 min, Vector2 max, float top)
    {
        if (Card == null)
            return false;
        var card = Card;
        Options.Help = "";

        var x0 = min.X + 40 * S;
        var x1 = max.X - 40 * S;

        // tabs along the top, like TRP3's Characteristics / About / Miscellaneous
        var tx = x0;
        using (Use(Menu))
        {
            for (var i = 0; i < Tabs.Length; i++)
            {
                var sz = Measure(Tabs[i]);
                var (clicked, hov) = Hit($"##edtab{i}", new Vector2(tx - 6 * S, top - 8 * S), new Vector2(sz.X + 12 * S, 32 * S));
                if (clicked) tab = i;
                Text(new Vector2(tx, top - 4 * S), Tabs[i], tab == i ? Gold : hov ? White : Dim);
                if (tab == i) DL.AddRectFilled(new Vector2(tx, top + 22 * S), new Vector2(tx + sz.X, top + 24.5f * S), U(Gold));
                tx += sz.X + 30 * S;
            }
        }

        // card name and the main buttons at the top right, like TRP3's Save / Cancel
        var keep = true;
        Options.PushFieldStyle();
        var bx = x1 - 150 * S;
        if (Options.Plate("Save & close", new Vector2(bx, top - 10 * S), 150 * S))
        {
            if (Keep(card)) keep = false;
        }
        bx -= 110 * S;
        if (Options.Plate("Save", new Vector2(bx, top - 10 * S), 100 * S))
        {
            if (Keep(card)) savedJson = Snapshot();
        }
        using (Use(Small))
        {
            var dirty = Dirty;
            var st = dirty ? "Unsaved changes" : "All changes saved";
            var stW = Measure(st).X;
            Text(new Vector2(bx - stW - 14 * S, top + 26 * S), st, dirty ? Orange : Soft);
        }
        var nameW = Math.Min(220 * S, bx - tx - 110 * S);
        if (nameW > 80 * S)
        {
            using (Use(Small)) Text(new Vector2(bx - nameW - 96 * S, top - 2 * S), "Profile name", Teal);
            ImGui.SetCursorScreenPos(new Vector2(bx - nameW - 16 * S, top - 6 * S));
            ImGui.SetNextItemWidth(nameW);
            var lab = card.Label;
            if (ImGui.InputText("##cardname", ref lab, 40)) card.Label = lab;
        }

        // the page itself scrolls
        var areaMin = new Vector2(x0 - 10 * S, top + 36 * S);
        var areaMax = new Vector2(x1 + 10 * S, max.Y - 70 * S);
        ImGui.SetCursorScreenPos(areaMin);
        if (ImGui.BeginChild("##editArea", areaMax - areaMin))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var o0 = ImGui.GetCursorScreenPos() + new Vector2(10 * S, 6 * S);
            var w = areaMax.X - areaMin.X - 36 * S;
            float endY;
            if (tab == 0)
                endY = PlayerTab(card, o0, w);
            else if (tab == 2)
                endY = StatsTab(card.Characteristics, o0, w);
            else
            {
                var labelRight = o0.X + 300 * S;   // these sections draw a little left of their labels
                var o = new Options(labelRight, Math.Min(560 * S, w - (labelRight - o0.X) - 60 * S), o0.Y, o0.X);
                switch (tab)
                {
                    case 1: About(o, card.About); break;
                    case 3: Scouting(o, card.Misc); break;
                    default: Rules(o, card.Misc); break;
                }
                endY = o.Y;
            }
            ImGui.SetCursorScreenPos(new Vector2(o0.X, endY));
            ImGui.Dummy(new Vector2(1, 24 * S));
        }
        ImGui.EndChild();
        Options.PopFieldStyle();

        if (!keep)
            Card = null;
        return keep;
    }

    // ---------- TRP3-style form pieces: boxes with a title, labels above fields ----------

    private const float FieldH = 54f;   // label + box, per row

    private static void Pane(Vector2 a, Vector2 b, string title, string sub = "")
    {
        DL.AddRectFilled(a, b, U(0.02f, 0.08f, 0.2f, 0.55f), 6 * S);
        DL.AddRect(a, b, U(0.55f, 0.9f, 1f, 0.35f), 6 * S, ImDrawFlags.None, 1.2f * S);
        DL.AddRectFilled(a, new Vector2(b.X, a.Y + 30 * S), U(0.30f, 0.18f, 0.75f, 0.55f), 6 * S);
        using (Use(Menu))
        {
            ImGui.SetWindowFontScale(Blitz.Fs * 0.85f);
            Text(a + new Vector2(14 * S, 5 * S), title, Gold);
            var tw = Measure(title).X;
            ImGui.SetWindowFontScale(Blitz.Fs);
            if (sub != "")
                using (Use(Small)) Text(a + new Vector2(26 * S + tw, 8 * S), sub, new Vector4(0.85f, 0.88f, 1f, 0.75f));
        }
    }

    /// <summary>A small label with a text box under it. Hint shows in the empty box.</summary>
    private static void Field(string id, string label, ref string value, int max, Vector2 pos, float width, string hint = "")
    {
        using (Use(Small)) Text(pos, label, Teal);
        ImGui.SetCursorScreenPos(pos + new Vector2(0, 19 * S));
        ImGui.SetNextItemWidth(width);
        ImGui.InputTextWithHint($"##{id}", hint, ref value, max);
    }

    /// <summary>Small clickable text, underlined on hover.</summary>
    private static bool LinkText(string id, string label, Vector2 pos)
    {
        Vector2 ls;
        using (Use(Small)) ls = Measure(label);
        var (clicked, hov) = Hit(id, pos, ls);
        using (Use(Small)) Text(pos, label, hov ? Gold : Aqua);
        if (hov) DL.AddLine(pos + new Vector2(0, ls.Y), pos + ls, U(Gold), 1f * S);
        return clicked;
    }

    /// <summary>A small tick box + label that fits on a field's label line. Returns true when clicked.</summary>
    private static bool SmallToggle(string id, string label, bool on, Vector2 pos)
    {
        Vector2 ls;
        using (Use(Small)) ls = Measure(label);
        var box = 13 * S;
        var (clicked, hov) = Hit(id, pos - new Vector2(2 * S), new Vector2(box + 8 * S + ls.X + 4 * S, Math.Max(box, ls.Y) + 4 * S));
        var bp = new Vector2(pos.X, pos.Y + (ls.Y - box) / 2 + 1 * S);
        DL.AddRectFilled(bp, bp + new Vector2(box), U(on ? new Vector4(0.36f, 0.2f, 0.85f, 1f) : new Vector4(0.02f, 0.08f, 0.2f, 0.9f)), 2 * S);
        DL.AddRect(bp, bp + new Vector2(box), U(hov ? Gold : new Vector4(0.55f, 0.9f, 1f, 0.8f)), 2 * S, ImDrawFlags.None, 1.2f * S);
        if (on)
        {
            DL.AddLine(bp + new Vector2(3, 6.5f) * S, bp + new Vector2(5.5f, 9.5f) * S, U(Gold), 2 * S);
            DL.AddLine(bp + new Vector2(5.5f, 9.5f) * S, bp + new Vector2(10.5f, 3.5f) * S, U(Gold), 2 * S);
        }
        using (Use(Small)) Text(new Vector2(bp.X + box + 8 * S, pos.Y), label, hov ? Gold : on ? White : Soft);
        return clicked;
    }

    private static void Swatch(string id, ref string hex, Vector2 pos, float size, (string Name, string Hex)[] presets, string tip = "Click to pick a colour")
    {
        ImGui.SetCursorScreenPos(pos);
        Options.Swatch(id, ref hex, size, presets, tip);
    }

    // ---------- Player card tab ----------

    private float PlayerTab(Card card, Vector2 o, float w)
    {
        var c = card.Characteristics;
        var gap = 16 * S;
        var picW = 190 * S;
        var leftW = w - picW - gap;
        var y = o.Y;

        // Names and titles (icon on the left, like TRP3)
        var namesH = 32 * S + 2 * FieldH * S + 44 * S;
        Pane(new Vector2(o.X, y), new Vector2(o.X + leftW, y + namesH), "Names and Titles");
        var iconSize = 72 * S;
        ImGui.SetCursorScreenPos(new Vector2(o.X + 16 * S, y + 46 * S));
        // the card's icon: an uploaded one wins over the game icon
        var tileP = new Vector2(o.X + 16 * S, y + 46 * S);
        var icon = c.Icon;
        if (IconPicker.Button("cardicon", ref icon, iconSize, "Icon", allowUpload: true))
        {
            c.Icon = icon;
            if (card.Icon != "")
            {
                var cid = card.Id;
                Plugin.Session.Act(api => api.RemoveCardIcon(cid), _ => { if (Card?.Id == cid) Card.Icon = ""; Plugin.Session.Refresh(); }, "Using the game icon instead of your own.");
            }
        }
        if (IconPicker.UploadWanted) { IconPicker.UploadWanted = false; AskPicture(true, false); }
        if (card.Icon != "")
        {
            var itex = ImageCache.Get(Plugin.Config.ServerUrl.Trim().TrimEnd('/') + card.Icon);
            DL.AddRectFilled(tileP, tileP + new Vector2(iconSize), U(0.05f, 0.2f, 0.4f, 1));
            if (itex != null) DL.AddImage(itex.Handle, tileP, tileP + new Vector2(iconSize), Vector2.Zero, Vector2.One, U(1, 1, 1, 1));
        }
        var lx = tileP.X + iconSize / 2;
        var ly = tileP.Y + iconSize + 6 * S;
        using (Use(Small)) TextCentered(new Vector2(lx, ly), card.Icon != "" ? "Your own icon" : "Profile icon", Soft);
        if (card.Icon != "")
        {
            if (LinkText("##iconedit", "Edit", new Vector2(tileP.X, ly + 20 * S))) AskPicture(true, true);
            if (LinkText("##icondel", "Remove", new Vector2(tileP.X + 32 * S, ly + 20 * S)))
            {
                var cid = card.Id;
                Plugin.Session.Act(api => api.RemoveCardIcon(cid), _ => { if (Card?.Id == cid) Card.Icon = ""; Plugin.Session.Refresh(); }, "Your own icon removed.");
            }
        }
        else if (LinkText("##iconup", "Upload my own", new Vector2(tileP.X - 4 * S, ly + 20 * S)))
            AskPicture(true, false);

        var fx = o.X + 16 * S + iconSize + 20 * S;
        var fw = o.X + leftW - 16 * S - fx;
        var swatch = 30 * S;
        var titleW = fw * 0.24f;
        var nameW = (fw - titleW - swatch - 3 * 12 * S) / 2;
        var ry = y + 42 * S;
        string v;
        v = c.Title; Field("title", "Title", ref v, 40, new Vector2(fx, ry), titleW, "Captain"); c.Title = v;
        v = c.First; Field("first", "First name", ref v, 40, new Vector2(fx + titleW + 12 * S, ry), nameW); c.First = v;
        v = c.Last; Field("last", "Last name", ref v, 40, new Vector2(fx + titleW + nameW + 24 * S, ry), nameW); c.Last = v;
        using (Use(Small)) Text(new Vector2(fx + fw - swatch, ry), "Colour", Teal);
        v = c.NameColor; Swatch("name", ref v, new Vector2(fx + fw - swatch, ry + 19 * S), swatch, Labels.JobColors); c.NameColor = v;
        ry += FieldH * S;
        v = c.FullTitle; Field("full", "Full title (a line under your name)", ref v, 120, new Vector2(fx, ry), fw, "Striker of the Everkeep Encores"); c.FullTitle = v;

        // Basic information: two columns, labels above, like TRP3
        var by = y + namesH + gap;
        var basicH = 32 * S + 7 * FieldH * S + 14 * S;
        Pane(new Vector2(o.X, by), new Vector2(o.X + leftW, by + basicH), "Basic Information");
        var colW = (leftW - 3 * 16 * S) / 2;
        var cx0 = o.X + 16 * S;
        var cx1 = cx0 + colW + 16 * S;
        ry = by + 42 * S;
        v = c.Race; Field("race", "Race", ref v, 64, new Vector2(cx0, ry), colW, "Miqo'te, Garlean, Half-Au Ra..."); c.Race = v;
        v = c.Job; Field("job", "Job / role", ref v, 64, new Vector2(cx1, ry), colW - swatch - 10 * S, "Blitzer, bounty hunter..."); c.Job = v;
        v = c.JobColor; Swatch("job", ref v, new Vector2(cx1 + colW - swatch, ry + 19 * S), swatch, Labels.JobColors); c.JobColor = v;
        ry += FieldH * S;
        v = c.Gender; Field("gender", "Gender", ref v, 40, new Vector2(cx0, ry), colW, "Woman, man, nonbinary..."); c.Gender = v;
        v = c.Pronouns; Field("pronouns", "Pronouns", ref v, 40, new Vector2(cx1, ry), colW, "she/her, he/him, they/them..."); c.Pronouns = v;
        ry += FieldH * S;
        v = c.Age; Field("age", "Age", ref v, 32, new Vector2(cx0, ry), colW, "24, young, ageless"); c.Age = v;
        v = c.Residence; Field("home", "Home", ref v, 64, new Vector2(cx1, ry), colW, "Where they live now"); c.Residence = v;
        ry += FieldH * S;
        // eyes: one field and colour, or (heterochromia) a field and colour per eye.
        // The switch sits right beside the Eyes label so it's found where it's needed.
        if (!c.Heterochromia)
        {
            v = c.Eyes; Field("eyes", "Eyes", ref v, 64, new Vector2(cx0, ry), colW - swatch - 10 * S, "Sea green, pale gold..."); c.Eyes = v;
            v = c.EyeColor; Swatch("eyes", ref v, new Vector2(cx0 + colW - swatch, ry + 19 * S), swatch, Labels.EyeColors, "Eye colour"); c.EyeColor = v;
        }
        else
        {
            v = c.Eyes; Field("eyes", "Left eye", ref v, 64, new Vector2(cx0, ry), colW - swatch - 10 * S, "Sea green"); c.Eyes = v;
            v = c.EyeColor; Swatch("eyes", ref v, new Vector2(cx0 + colW - swatch, ry + 19 * S), swatch, Labels.EyeColors, "Left eye colour"); c.EyeColor = v;
            v = c.EyesRight; Field("eyesR", "Right eye", ref v, 64, new Vector2(cx1, ry), colW - swatch - 10 * S, "Pale gold"); c.EyesRight = v;
            v = c.EyeColor2; Swatch("eyes2", ref v, new Vector2(cx1 + colW - swatch, ry + 19 * S), swatch, Labels.EyeColors, "Right eye colour"); c.EyeColor2 = v;
        }
        float labW;
        using (Use(Small)) labW = Measure(c.Heterochromia ? "Left eye" : "Eyes").X;
        if (SmallToggle("##hetero", "Different colour in each eye", c.Heterochromia, new Vector2(cx0 + labW + 18 * S, ry)))
        {
            c.Heterochromia = !c.Heterochromia;
            if (c.Heterochromia && c.EyeColor2 == "") c.EyeColor2 = c.EyeColor;
        }
        ry += FieldH * S;
        v = c.Height; Field("height", "Height", ref v, 32, new Vector2(cx0, ry), colW, "5'2\", 158 cm, tall"); c.Height = v;
        v = c.Build; Field("build", "Build", ref v, 64, new Vector2(cx1, ry), colW, "Lean, broad-shouldered..."); c.Build = v;
        ry += FieldH * S;
        v = c.Birthplace; Field("born", "Birthplace", ref v, 64, new Vector2(cx0, ry), colW, "Where they were born"); c.Birthplace = v;
        using (Use(Small)) Text(new Vector2(cx1, ry), "Relationship status", Teal);
        ImGui.SetCursorScreenPos(new Vector2(cx1, ry + 19 * S));
        var rel = c.Relationship;
        Options.Dropdown("##rel", "Relationship status", ref rel, Labels.Relationship, colW);
        c.Relationship = rel;
        ry += FieldH * S;
        v = c.Disposition; Field("disp", "Disposition", ref v, 32, new Vector2(cx0, ry), colW, "Cheerful, wary, gruff..."); c.Disposition = v;

        // Picture, down the right side
        var picH = namesH + gap + basicH;
        var px = o.X + leftW + gap;
        Pane(new Vector2(px, y), new Vector2(px + picW, y + picH), "Picture");
        var imgW = picW - 28 * S;
        var ip = new Vector2(px + 14 * S, y + 44 * S);
        var imgH = imgW / 0.75f;
        var me = Plugin.Session.Current;
        var url = ImageCache.PortraitUrl(me?.Status ?? new Status(), card);
        var tex = ImageCache.GetSmall(url, (int)imgW, (int)imgH);
        PicStyle.Draw(DL, ip, new Vector2(imgW, imgH), c, tex, 5 * S);
        if (tex == null)
        {
            using (Use(Small)) TextCentered(ip + new Vector2(imgW / 2, imgH / 2 - 8 * S), "No picture yet", Soft);
        }
        var pby = ip.Y + imgH + 14 * S;
        using (Use(Small))
        {
            ImGui.SetCursorScreenPos(new Vector2(ip.X, pby));
            WrapAt(ip.X + imgW);
            UText(Soft, card.Picture != "" ? "This profile has its own picture." : "Using your character's picture.");
            ImGui.PopTextWrapPos();
        }
        pby = ImGui.GetCursorScreenPos().Y + 8 * S;
        if (Options.Plate("Frame and background", new Vector2(ip.X, pby), imgW)) ImGui.OpenPopup("##picstyle");
        PicStyle.Popup(c, url);
        pby += 40 * S;
        if (card.Picture != "")
        {
            if (Options.Plate("Edit picture", new Vector2(ip.X, pby), imgW))
                AskPicture(false, true);
            pby += 40 * S;
        }
        if (Options.Plate(card.Picture != "" ? "Use another screenshot" : "Upload a screenshot", new Vector2(ip.X, pby), imgW))
            AskPicture(false, false);
        if (card.Picture != "" && Options.Plate("Remove profile picture", new Vector2(ip.X, pby + 40 * S), imgW))
        {
            var id = card.Id;
            Plugin.Session.Act(api => api.RemoveCardPicture(id), _ => { if (Card?.Id == id) Card.Picture = ""; Plugin.Session.Refresh(); }, "Profile picture removed.");
        }

        y += picH + gap;
        y = StatRowsPane(c, new Vector2(o.X, y), w) + gap;
        y = TraitsPane(c, new Vector2(o.X, y), w);
        return y + 10 * S;
    }

    // Additional information (TRP3) = stat rows here: icon, label, value
    private static float StatRowsPane(Characteristics c, Vector2 o, float w)
    {
        var rowH = 44 * S;
        var h = 32 * S + Math.Max(1, c.Rows.Count) * rowH + 58 * S;
        Pane(o, o + new Vector2(w, h), "Extra Info", "extra facts: pronouns, nickname, motto...");
        var y = o.Y + 42 * S;
        if (c.Rows.Count == 0)
        {
            using (Use(Small)) Text(new Vector2(o.X + 16 * S, y + 8 * S), "No extra facts yet. Add one below.", Soft);
            y += rowH;
        }
        var labelW = Math.Min(200 * S, w * 0.24f);
        for (var i = 0; i < c.Rows.Count; i++)
        {
            var r = c.Rows[i];
            ImGui.PushID($"row{i}");
            var x = o.X + 16 * S;
            ImGui.SetCursorScreenPos(new Vector2(x, y));
            var ic = r.Icon;
            if (IconPicker.Button($"row{i}", ref ic, 32 * S, "+")) r.Icon = ic;
            x += 44 * S;
            ImGui.SetCursorScreenPos(new Vector2(x, y + 3 * S));
            ImGui.SetNextItemWidth(labelW);
            var n = r.Name;
            if (ImGui.InputTextWithHint("##n", "Label (Pronouns)", ref n, 40)) r.Name = n;
            x += labelW + 10 * S;
            var valueW = o.X + w - 16 * S - x - 250 * S;
            ImGui.SetCursorScreenPos(new Vector2(x, y + 3 * S));
            ImGui.SetNextItemWidth(valueW);
            var val = r.Value;
            if (ImGui.InputTextWithHint("##v", "What it says (she/her)", ref val, 160)) r.Value = val;
            x += valueW + 12 * S;
            ImGui.SetCursorScreenPos(new Vector2(x, y + 3 * S));
            var t = r.OnTarget;
            if (ImGui.Checkbox("Target bar", ref t)) r.OnTarget = t;
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Also show this on the strip people see when they target you.");
            ImGui.SetCursorScreenPos(new Vector2(o.X + w - 16 * S - 78 * S, y + 3 * S));
            if (ImGui.ArrowButton("##up", ImGuiDir.Up) && i > 0) (c.Rows[i - 1], c.Rows[i]) = (c.Rows[i], c.Rows[i - 1]);
            ImGui.SameLine();
            if (ImGui.ArrowButton("##dn", ImGuiDir.Down) && i < c.Rows.Count - 1) (c.Rows[i + 1], c.Rows[i]) = (c.Rows[i], c.Rows[i + 1]);
            ImGui.SameLine();
            if (Options.Btn("X"))
            {
                var row = r;
                if (row.Name == "" && row.Value == "") c.Rows.Remove(row);
                else Confirm.Ask("Remove this info row?", $"\"{(row.Name == "" ? "(no label)" : row.Name)}: {row.Value}\" comes off this profile when you save.", "Remove row", () => c.Rows.Remove(row));
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Remove this row");
            ImGui.PopID();
            y += rowH;
        }
        ImGui.SetCursorScreenPos(new Vector2(o.X + 16 * S, y + 6 * S));
        if (c.Rows.Count < 24 && Options.Plate("+ Add an info row", new Vector2(o.X + 16 * S, y + 6 * S), 220 * S))
            ImGui.OpenPopup("##addrow");
        if (ImGui.BeginPopup("##addrow"))
        {
            Options.VioletTitle("Add an Info Row");
            if (ImGui.Selectable("Your own (empty)")) c.Rows.Add(new InfoRow());
            ImGui.Separator();
            foreach (var preset in Labels.InfoPresets.Where(p => c.Rows.All(r => r.Name != p)))
                if (ImGui.Selectable(preset)) c.Rows.Add(new InfoRow { Name = preset });
            ImGui.EndPopup();
        }
        return o.Y + h;
    }

    // the Stats page: the numbers on the name bar, Overdrive or the limit break, Mode, then the stats themselves
    private static float StatsTab(Characteristics c, Vector2 o, float w)
    {
        var gap = 16 * S;
        o.Y = KitPane(c, o, w) + gap;
        var h = 32 * S + 2 * FieldH * S + 14 * S;
        Pane(o, o + new Vector2(w, h), "Character Bar", BattleStats.Set(c) ? "HP and MP are set for you" : "leave the numbers empty to show your real in-game ones");
        var colW = (w - 5 * 16 * S) / 4;
        float X(int i) => o.X + 16 * S + i * (colW + 16 * S);
        var ry = o.Y + 42 * S;
        var now = Now(c);
        string v;
        v = c.Level; Field("lvl", "Level", ref v, 8, new Vector2(X(0), ry), colW, "in-game"); c.Level = v;
        v = c.Next; Field("next", "Next (XP)", ref v, 16, new Vector2(X(1), ry), colW, "in-game"); c.Next = v;
        if (BattleStats.Set(c))
        {
            var (hp, mp) = BattleStats.Pools(now);
            Fixed("HP", hp.ToString(), new Vector2(X(2), ry));
            Fixed("MP", mp.ToString(), new Vector2(X(3), ry));
        }
        else
        {
        v = c.Hp; Field("hp", "HP", ref v, 24, new Vector2(X(2), ry), colW, "in-game, or 8818/8818"); c.Hp = v;
        v = c.Mp; Field("mp", "MP", ref v, 24, new Vector2(X(3), ry), colW, "in-game, or 370/370"); c.Mp = v;
        }
        ry += FieldH * S;
        if (c.Kit is Kit.InGame or Kit.Unset)
        {
            using (Use(Small)) Text(new Vector2(X(0), ry), "Limit level", Teal);
            ImGui.SetCursorScreenPos(new Vector2(X(0), ry + 19 * S));
            var lim = Math.Clamp(c.Limit, 0, 3);
            Options.Dropdown("##limit", "Limit level", ref lim, ["None", "Level 1", "Level 2", "Level 3"], colW);
            c.Limit = lim;
        }
        else Fixed("Overdrive", $"{Vitals.Mine.Od / 10}%", new Vector2(X(0), ry));
        v = c.Mode; Field("mode", "Mode", ref v, 32, new Vector2(X(1), ry), colW * 2 + 16 * S, "What charges them up: Stoic, Warrior, Comrade..."); c.Mode = v;
        return StatsPane(c, new Vector2(o.X, o.Y + h + gap), w) + 10 * S;
    }

    /// <summary>What the profile would have if it were saved now.</summary>
    private static Characteristics Now(Characteristics c)
    {
        var x = new Characteristics { Kit = c.Kit, Class = c.Class, ClassLevel = c.ClassLevel, Real = c.Real, Moves = c.Moves };
        BattleStats.Stamp(x);
        return x;
    }

    // where the stats and abilities come from: three to pick from, side by side
    private static float KitPane(Characteristics c, Vector2 o, float w)
    {
        var cw = (w - 4 * 16 * S) / 3;
        float tall;
        using (Use(Small)) tall = BattleStats.KitHelp.Max(t => MathF.Ceiling(Measure(t).X / (cw - 28 * S) + 0.4f)) * Measure("Ag").Y * 1.15f;
        var h = 32 * S + 42 * S + tall + 32 * S;
        Pane(o, o + new Vector2(w, h), "Stats & Abilities", "choose what your profile shows. Switching back and forth loses nothing");
        var at = c.Kit == Kit.Unset ? 2 : (int)c.Kit - 1;
        for (var i = 0; i < 3; i++)
        {
            var p = new Vector2(o.X + 16 * S + i * (cw + 16 * S), o.Y + 42 * S);
            var q = p + new Vector2(cw, 52 * S + tall);
            var (click, hov) = Hit($"##kit{i}", p, q - p);
            if (click) c.Kit = (Kit)(i + 1);
            var on = at == i;
            DL.AddRectFilled(p, q, on ? U(0.36f, 0.24f, 0.72f, 0.85f) : U(0.05f, 0.12f, 0.28f, hov ? 0.9f : 0.6f), 6 * S);
            DL.AddRect(p, q, on ? U(Gold) : U(0.55f, 0.9f, 1f, hov ? 0.7f : 0.3f), 6 * S, ImDrawFlags.None, (on ? 2.2f : 1.2f) * S);
            using (Use(Menu)) Text(p + new Vector2(14 * S, 9 * S), BattleStats.KitNames[i], on ? Gold : White);
            using (Use(Small)) TextWrapped(p + new Vector2(14 * S, 38 * S), BattleStats.KitHelp[i], on ? White : Soft, q.X - 14 * S);
        }
        return o.Y + h;
    }

    private static void Fixed(string label, string value, Vector2 at)
    {
        using (Use(Small)) Text(at, label, Teal);
        using (Use(Menu)) Text(at + new Vector2(0, 21 * S), value, Gold);
    }

    // Stats: names with a bonus, rolled with /roll and the name
    private static float StatsPane(Characteristics c, Vector2 o, float w)
    {
        var rowH = 42 * S;
        // the ones that come from the class or the game are set, and only what's extra is yours to change
        var set = BattleStats.Set(c) ? BattleStats.Of(Now(c)) : [];
        bool Hidden(Stat s) => set.Count > 0 && away.Contains(s);
        var yours = c.Stats.Count(s => !Hidden(s));
        var mine = c.Kit == Kit.Battle && set.Count == 8;     // battle stats: points can be moved between them
        var h = 32 * S + (Math.Max(1, (set.Count + 1) / 2 + yours) + (mine ? 1 : 0)) * rowH + 58 * S;
        Pane(o, o + new Vector2(w, h), "Stats", set.Count > 0 ? c.Kit == Kit.Battle ? "battles use these. Spend your points how you like, and add your own extras below" : "read from the game, and not used in battles. Add your own extras below" : "yours to write, and not used in battles. Rename them, untick the ones you don't want, or add more");
        var y = o.Y + 42 * S;
        for (var i = 0; i < set.Count; i++)
        {
            var p = new Vector2(o.X + 16 * S + i % 2 * (w / 2), y + i / 2 * rowH + 8 * S);
            if (mine)
            {
                var v = Points.Stats[i];
                using (Use(Menu)) { Text(p, set[i].Name, White); Text(p + new Vector2(224 * S - Measure(v.ToString()).X / 2, 0), v.ToString(), Points.Differs(i) ? Aqua : Gold); }
                if (ImGui.IsMouseHoveringRect(p, p + new Vector2(170, 26) * S)) ImGui.SetTooltip(BattleSetupWindow.HelpFor(i));
                ImGui.SetCursorScreenPos(p + new Vector2(182 * S, -2 * S)); BattleSetupWindow.StatStep(i, -1);
                ImGui.SetCursorScreenPos(p + new Vector2(246 * S, -2 * S)); BattleSetupWindow.StatStep(i, 1);
                using (Use(Small)) Text(p + new Vector2(290 * S, 3 * S), Fit(BattleSetupWindow.Worth(i, v), w / 2 - 310 * S), Soft);
                continue;
            }
            using (Use(Menu)) { Text(p, set[i].Name, White); Text(p + new Vector2(190 * S, 0), set[i].Real != "" ? set[i].Real : set[i].Bonus.ToString(), Gold); }
            using (Use(Small)) Text(p + new Vector2(280 * S, 3 * S), "rolls " + set[i].Expr, Soft);
        }
        y += (set.Count + 1) / 2 * rowH;
        if (mine)
        {
            using (Use(Small))
            {
                Text(new Vector2(o.X + 16 * S, y + 8 * S), BattleSetupWindow.PointsNote, Points.Spare > 0 ? Orange : Soft);
                ImGui.SetCursorScreenPos(new Vector2(o.X + 28 * S + Measure(BattleSetupWindow.PointsNote).X, y + 6 * S));
                if (Options.SmallBtn("Clear##points")) Points.Clear();
                if (Points.Changed) { ImGui.SameLine(0, 8 * S); if (Options.SmallBtn("Class's own##points")) Points.Reset(); }
            }
            y += rowH;
        }
        if (yours == 0 && set.Count == 0)
        {
            using (Use(Small)) Text(new Vector2(o.X + 16 * S, y + 8 * S), "No stats yet. Add one below.", Soft);
            y += rowH;
        }
        var nameW = Math.Min(260 * S, w * 0.3f);
        for (var i = 0; i < c.Stats.Count; i++)
        {
            var st = c.Stats[i];
            if (Hidden(st)) continue;
            var mustnt = set.Count > 0 && BattleStats.Taken(st.Name);
            ImGui.PushID($"stat{i}");
            var x = o.X + 16 * S;
            ImGui.SetCursorScreenPos(new Vector2(x, y + 3 * S));
            var on = !st.Off;
            if (ImGui.Checkbox("##on", ref on)) st.Off = !on;
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(on ? "On your profile, and /roll can use it" : "Switched off: not on your profile, can't be rolled");
            x += 38 * S;
            ImGui.PushStyleVar(ImGuiStyleVar.Alpha, on ? 1f : 0.45f);
            ImGui.SetCursorScreenPos(new Vector2(x, y + 3 * S));
            ImGui.SetNextItemWidth(nameW);
            var n = st.Name;
            if (ImGui.InputTextWithHint("##n", "Agility", ref n, 30)) st.Name = n;
            x += nameW + 16 * S;
            using (Use(Small)) { Text(new Vector2(x, y + 9 * S), "Bonus", Teal); x += Measure("Bonus").X + 10 * S; }
            ImGui.SetCursorScreenPos(new Vector2(x, y + 3 * S));
            ImGui.SetNextItemWidth(120 * S);
            var b = st.Bonus;
            if (ImGui.InputInt("##b", ref b, 1, 5)) st.Bonus = Math.Clamp(b, -999, 999);
            x += 136 * S;
            using (Use(Small)) { Text(new Vector2(x, y + 9 * S), "Dice", Teal); x += Measure("Dice").X + 10 * S; }
            ImGui.SetCursorScreenPos(new Vector2(x, y + 3 * S));
            ImGui.SetNextItemWidth(90 * S);
            var d = st.Dice;
            if (ImGui.InputTextWithHint("##d", "1d20", ref d, 20)) st.Dice = d;
            x += 106 * S;
            using (Use(Small))
            {
                var good = Dice.Make(st.Expr, out _) != null;
                Text(new Vector2(x, y + 9 * S), mustnt ? "already set for you" : !on ? "off" : good ? "rolls " + st.Expr : "that isn't dice", !mustnt && (good || !on) ? Soft : Orange);
            }
            ImGui.PopStyleVar();
            ImGui.SetCursorScreenPos(new Vector2(o.X + w - 16 * S - 78 * S, y + 3 * S));
            if (ImGui.ArrowButton("##up", ImGuiDir.Up) && i > 0) (c.Stats[i - 1], c.Stats[i]) = (c.Stats[i], c.Stats[i - 1]);
            ImGui.SameLine();
            if (ImGui.ArrowButton("##dn", ImGuiDir.Down) && i < c.Stats.Count - 1) (c.Stats[i + 1], c.Stats[i]) = (c.Stats[i], c.Stats[i + 1]);
            ImGui.SameLine();
            if (Options.Btn("X")) { c.Stats.RemoveAt(i); ImGui.PopID(); break; }
            ImGui.PopID();
            y += rowH;
        }
        var by = o.Y + h - 48 * S;
        if (c.Stats.Count < 30 && Options.Plate("+ Add a stat", new Vector2(o.X + 16 * S, by), 200 * S))
            ImGui.OpenPopup("##addstat");
        // on a hand-written sheet: the battle numbers to start from, or to go back to
        if (set.Count == 0 && BattleStats.Job != 0 && Options.Plate("Fill in my battle stats", new Vector2(o.X + 232 * S, by), 250 * S))
        {
            if (c.Hp.Trim() == "" && c.Mp.Trim() == "" && c.Stats.All(s => s.Bonus == 0 && s.Dice.Trim() == "" || !Labels.StatPresets.Contains(s.Name.Trim()))) BattleStats.Fill(c);
            else Confirm.Ask("Fill in your battle stats?", "HP, MP and the eight FFX stats change to the ones your class has in battle. Your other stats stay as they are, and nothing's final until you save.", "Fill them in", () => BattleStats.Fill(c), false);
        }
        if (ImGui.BeginPopup("##addstat"))
        {
            Options.VioletTitle("Add a Stat");
            if (set.Count == 0 && Labels.StatPresets.Count(n => c.Stats.All(s => s.Name != n)) > 1 && ImGui.Selectable("All eight"))
                foreach (var n in Labels.StatPresets.Where(n => c.Stats.All(s => s.Name != n)).ToList())
                    c.Stats.Add(new Stat { Name = n });
            foreach (var n in Labels.StatPresets.Where(n => set.Count == 0 && c.Stats.All(s => s.Name != n)))
                if (ImGui.Selectable(n)) c.Stats.Add(new Stat { Name = n });
            if (Labels.BlitzStatPresets.Any(n => c.Stats.All(s => s.Name != n)))
            {
                ImGui.Separator();
                if (ImGui.Selectable("All the Blitzball ones"))
                    foreach (var n in Labels.BlitzStatPresets.Where(n => c.Stats.All(s => s.Name != n)).ToList())
                        c.Stats.Add(new Stat { Name = n });
            }
            ImGui.Separator();
            if (ImGui.Selectable("Your own (empty)")) c.Stats.Add(new Stat());
            ImGui.EndPopup();
        }
        return o.Y + h;
    }

    // Personality traits (TRP3): two opposites with a bar between them
    private static float TraitsPane(Characteristics c, Vector2 o, float w)
    {
        var rowH = 46 * S;
        var h = 32 * S + Math.Max(1, c.Traits.Count) * rowH + 58 * S;
        Pane(o, o + new Vector2(w, h), "Personality Bars", "20 points shared between two opposites");
        var y = o.Y + 42 * S;
        if (c.Traits.Count == 0)
        {
            using (Use(Small)) Text(new Vector2(o.X + 16 * S, y + 8 * S), "No personality bars yet. Add one below.", Soft);
            y += rowH;
        }
        var nameW = Math.Min(170 * S, w * 0.18f);
        for (var i = 0; i < c.Traits.Count; i++)
        {
            var t = c.Traits[i];
            ImGui.PushID($"trait{i}");
            var x = o.X + 16 * S;
            ImGui.SetCursorScreenPos(new Vector2(x, y));
            var li = t.LeftIcon;
            if (IconPicker.Button($"tl{i}", ref li, 34 * S, "+")) t.LeftIcon = li;
            x += 44 * S;
            ImGui.SetCursorScreenPos(new Vector2(x, y + 4 * S));
            ImGui.SetNextItemWidth(nameW);
            var l = t.Left;
            if (ImGui.InputTextWithHint("##l", "Chaotic", ref l, 30)) t.Left = l;
            x += nameW + 8 * S;
            var lcol = t.LeftColor; Swatch($"lc{i}", ref lcol, new Vector2(x, y + 4 * S), 26 * S, Labels.JobColors); t.LeftColor = lcol;
            x += 36 * S;

            var barW = o.X + w - 16 * S - x - (nameW + 8 * S + 36 * S + 44 * S) - 120 * S;
            var bp = new Vector2(x, y + 8 * S);
            TraitBar(bp, barW, t);
            ImGui.SetCursorScreenPos(new Vector2(x, y + 4 * S));
            ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(0, 0, 0, 0));
            ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(1, 1, 1, 0.06f));
            ImGui.PushStyleColor(ImGuiCol.FrameBgActive, new Vector4(1, 1, 1, 0.1f));
            ImGui.SetNextItemWidth(barW);
            var val = t.Value;
            if (ImGui.SliderInt("##v", ref val, 0, 20, $"{val}  |  {20 - val}")) t.Value = val;
            ImGui.PopStyleColor(3);
            x += barW + 12 * S;

            var rcol = t.RightColor; Swatch($"rc{i}", ref rcol, new Vector2(x, y + 4 * S), 26 * S, Labels.JobColors); t.RightColor = rcol;
            x += 36 * S;
            ImGui.SetCursorScreenPos(new Vector2(x, y + 4 * S));
            ImGui.SetNextItemWidth(nameW);
            var r = t.Right;
            if (ImGui.InputTextWithHint("##r", "Lawful", ref r, 30)) t.Right = r;
            x += nameW + 8 * S;
            ImGui.SetCursorScreenPos(new Vector2(x, y));
            var ri = t.RightIcon;
            if (IconPicker.Button($"tr{i}", ref ri, 34 * S, "+")) t.RightIcon = ri;

            ImGui.SetCursorScreenPos(new Vector2(o.X + w - 16 * S - 78 * S, y + 4 * S));
            if (ImGui.ArrowButton("##up", ImGuiDir.Up) && i > 0) (c.Traits[i - 1], c.Traits[i]) = (c.Traits[i], c.Traits[i - 1]);
            ImGui.SameLine();
            if (ImGui.ArrowButton("##dn", ImGuiDir.Down) && i < c.Traits.Count - 1) (c.Traits[i + 1], c.Traits[i]) = (c.Traits[i], c.Traits[i + 1]);
            ImGui.SameLine();
            if (Options.Btn("X"))
            {
                var tr = t;
                if (tr.Left == "" && tr.Right == "") c.Traits.Remove(tr);
                else Confirm.Ask("Remove this personality bar?", $"\"{tr.Left} / {tr.Right}\" comes off this profile when you save.", "Remove bar", () => c.Traits.Remove(tr));
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Remove this bar");
            ImGui.PopID();
            y += rowH;
        }
        if (c.Traits.Count < 16 && Options.Plate("+ Add a personality bar", new Vector2(o.X + 16 * S, y + 6 * S), 260 * S))
            ImGui.OpenPopup("##addtrait");
        if (ImGui.BeginPopup("##addtrait"))
        {
            Options.VioletTitle("Add a Personality Bar");
            if (ImGui.Selectable("Your own (empty)")) c.Traits.Add(new Trait());
            ImGui.Separator();
            foreach (var (a, b) in Labels.TraitPresets.Where(p => c.Traits.All(t => t.Left != p.Left)))
                if (ImGui.Selectable($"{a}  /  {b}")) c.Traits.Add(new Trait { Left = a, Right = b });
            ImGui.EndPopup();
        }
        return o.Y + h;
    }

    private string themeSearch = "";

    /// <summary>Theme song: a game track (played through Orchestrion) and/or a link to the song on a music site.</summary>
    private void Theme(Options o, About a)
    {
        o.Heading("Theme Song");
        var orch = ThemeSong.Orchestrion;
        o.Begin("Game track", orch
            ? "One of the game's own songs. People who have the Orchestrion plugin can press Play on your About page and hear it."
            : "One of the game's own songs. Choosing one needs the Orchestrion plugin (install it from the Dalamud plugin list). People without it still see the name.");
        var start = ImGui.GetCursorScreenPos();
        var name = a.ThemeSong > 0 ? ThemeSong.NameOf(a.ThemeSong, a.ThemeSongName) : "None";
        using (Use(Small))
            Text(new Vector2(start.X, start.Y + 4 * S), FitName(name, 220 * S), a.ThemeSong > 0 ? White : Soft);
        var bx = start.X + 230 * S;
        var by = start.Y - 4 * S;
        if (orch)
        {
            if (Options.Plate("Choose", new Vector2(bx, by), 90 * S)) { themeSearch = ""; ImGui.OpenPopup("##themepick"); }
            bx += 100 * S;
            if (Options.Plate("Use what's playing", new Vector2(bx, by), 170 * S))
            {
                var now = ThemeSong.Current();
                if (now > 0) { a.ThemeSong = now; a.ThemeSongName = ThemeSong.NameOf(now); }
            }
            bx += 180 * S;
            if (a.ThemeSong > 0)
            {
                var playing = ThemeSong.IsPlaying("edit");
                if (Options.Plate(playing ? "Stop" : "Preview", new Vector2(bx, by), 90 * S))
                {
                    if (playing) ThemeSong.Stop();
                    else ThemeSong.Play("edit", a.ThemeSong);
                }
                ThemeSong.Shown("edit");
                bx += 100 * S;
            }
        }
        if (a.ThemeSong > 0 && Options.Plate("Clear", new Vector2(bx, by), 80 * S, danger: true))
        {
            if (ThemeSong.IsPlaying("edit")) ThemeSong.Stop();
            a.ThemeSong = 0; a.ThemeSongName = "";
        }

        ImGui.SetNextWindowSize(new Vector2(420, 460) * S);
        if (ImGui.BeginPopup("##themepick"))
        {
            ImGui.SetNextItemWidth(-1);
            if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
            ImGui.InputTextWithHint("##themesearch", "Search songs or places", ref themeSearch, 80);
            var list = ThemeSong.Tracks();
            if (list.Count == 0)
                ImGui.TextWrapped("Orchestrion didn't send its song list. Try again in a moment.");
            if (ImGui.BeginChild("##themelist", new Vector2(0, 0)))
            {
                ImGui.SetWindowFontScale(Blitz.Fs);
                var q = themeSearch.Trim();
                foreach (var t in list)
                {
                    if (q != "" && !t.Name.Contains(q, StringComparison.OrdinalIgnoreCase) && !t.Where.Contains(q, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (ImGui.Selectable($"{t.Name}##tr{t.Id}", t.Id == a.ThemeSong))
                    {
                        a.ThemeSong = t.Id;
                        a.ThemeSongName = t.Name;
                        ImGui.CloseCurrentPopup();
                    }
                    if (t.Where != "" && ImGui.IsItemHovered()) ImGui.SetTooltip(t.Where);
                }
            }
            ImGui.EndChild();
            ImGui.EndPopup();
        }
        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + 4 * S));
        ImGui.Dummy(new Vector2(1, 20 * S));
        o.Finish();

        var link = a.ThemeLink;
        o.TextField("Music link", ref link, 300,
            $"Optional: the song on {ThemeSong.SiteList}. Visitors get a button that opens it in their browser (after asking). It isn't played inside the game.",
            "https://");
        a.ThemeLink = link.Trim();
        if (a.ThemeLink != "" && ThemeSong.SiteOf(a.ThemeLink) == "")
            o.Note("That isn't an https link to one of those music sites, so it won't show on your profile.", Red);
    }

    private static string FitName(string text, float width)
    {
        if (Measure(text).X <= width) return text;
        var t = text;
        while (t.Length > 1 && Measure(t + "...").X > width) t = t[..^1];
        return t.TrimEnd() + "...";
    }

    private void About(Options o, About a)
    {
        Theme(o, a);
        o.Heading("About Page");
        var tpl = a.Template == 2 ? 1 : a.Template == 3 ? 2 : 0;
        o.Choice("Layout", ref tpl, Labels.Templates, "Free page: one text. Frames: stacked boxes with their own icon and background. Three sections: Appearance, Personality, History. Switching keeps everything you wrote.");
        a.Template = tpl == 1 ? 2 : tpl == 2 ? 3 : 1;
        var bg = a.Background;
        o.Choice("Background", ref bg, Backgrounds.Names, "Tint behind your About page.");
        a.Background = bg;

        // formatting toolbar: H1 H2 H3 P Image Icon Color Link (inserts at the end of the text being edited)
        ImGui.SetCursorScreenPos(new Vector2(o.LabelRight - 280 * S, o.Y + 4 * S));
        string? insert = null;
        foreach (var (label, snippet) in new[]
                 {
                     ("H1", "{h1:c}Title{/h1}"), ("H2", "{h2}Heading{/h2}"), ("H3", "{h3}Small heading{/h3}"), ("P", "{p:c}Centred line{/p}"),
                     ("Line", "{img:line:400:3}"), ("Icon", "{icon:60042:20}"), ("Color", "{col:ff9e33}text{/col}"), ("Link", "{link*https://*text}"),
                 })
        {
            if (Options.Btn(label)) insert = snippet;
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(label switch
            {
                "H1" => "Big centred title", "H2" => "Heading", "H3" => "Small heading", "P" => "A centred line",
                "Line" => "A divider line", "Icon" => "A game icon (change the number to pick another)",
                "Color" => "Coloured text (change ff9e33 to any colour)", _ => "A clickable link",
            } + "\nAdded to the end of your text.");
            ImGui.SameLine();
        }
        ImGui.NewLine();
        using (Use(Small))
            o.Y = TextWrapped(new Vector2(o.LabelRight - 280 * S, ImGui.GetItemRectMax().Y + 6 * S), "Write on the left; the right shows how it looks. The buttons add formatting to the end of your text.", Soft, o.ValueX + o.ValueW) + 10 * S;

        var x0 = o.LabelRight - 280 * S;
        var editW = (o.ValueX + o.ValueW - x0) * 0.5f;
        var previewX = x0 + editW + 16 * S;
        var previewW = o.ValueX + o.ValueW - previewX;
        var h = 320 * S;

        ImGui.SetCursorScreenPos(new Vector2(x0, o.Y));
        ImGui.BeginGroup();
        if (a.Template == 2)
        {
            for (var i = 0; i < a.Frames.Count; i++)
            {
                var f = a.Frames[i];
                ImGui.PushID($"frame{i}");
                var ic = f.Icon;
                if (IconPicker.Button($"frame{i}", ref ic, ImGui.GetFrameHeight() + 4 * S, "+")) f.Icon = ic;
                ImGui.SameLine();
                var fb = f.Background;
                Options.Dropdown("##fbg", "Background", ref fb, Backgrounds.Names, 150 * S);
                f.Background = fb;
                ImGui.SameLine();
                if (Options.SmallBtn("Up") && i > 0) (a.Frames[i - 1], a.Frames[i]) = (a.Frames[i], a.Frames[i - 1]);
                ImGui.SameLine();
                if (Options.SmallBtn("X")) { a.Frames.RemoveAt(i); ImGui.PopID(); break; }
                var t = f.Text;
                if (insert != null && i == a.Frames.Count - 1) { t += (t.EndsWith('\n') || t == "" ? "" : "\n") + insert; f.Text = t; insert = null; }
                if (ImGui.InputTextMultiline("##ft", ref t, 6000, new Vector2(editW, 110 * S))) f.Text = t;
                ImGui.PopID();
            }
            if (a.Frames.Count < 12 && Options.Btn("+ Add frame")) a.Frames.Add(new AboutFrame());
        }
        else if (a.Template == 3)
        {
            string[] names = ["Appearance", "Personality", "History"];
            for (var i = 0; i < 3; i++)
            {
                if (i > 0) ImGui.SameLine();
                if (ImGui.RadioButton(names[i], aboutField == i)) aboutField = i;
            }
            var t = aboutField switch { 0 => a.Appearance, 1 => a.Personality, _ => a.History };
            if (insert != null) { t += (t.EndsWith('\n') || t == "" ? "" : "\n") + insert; insert = null; }
            ImGui.InputTextMultiline("##t3", ref t, 12000, new Vector2(editW, h));
            switch (aboutField) { case 0: a.Appearance = t; break; case 1: a.Personality = t; break; default: a.History = t; break; }
        }
        else
        {
            var t = a.Text;
            if (insert != null) { t += (t.EndsWith('\n') || t == "" ? "" : "\n") + insert; insert = null; }
            ImGui.InputTextMultiline("##t1", ref t, 24000, new Vector2(editW, h));
            a.Text = t;
        }
        ImGui.EndGroup();
        var editBottom = ImGui.GetItemRectMax().Y;

        // live preview
        var pMin = new Vector2(previewX, o.Y);
        var pMax = new Vector2(previewX + previewW, o.Y + Math.Max(h, editBottom - o.Y));
        DL.AddRectFilled(pMin, pMax, U(Backgrounds.Tints[Math.Clamp(a.Background, 0, Backgrounds.Tints.Length - 1)]));
        DL.AddRect(pMin, pMax, U(0.45f, 0.9f, 1f, 0.45f));
        ImGui.SetCursorScreenPos(pMin + new Vector2(10 * S));
        if (ImGui.BeginChild("##preview", pMax - pMin - new Vector2(20 * S)))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            ImGui.PushTextWrapPos(ImGui.GetContentRegionAvail().X);
            if (a.Template == 2) foreach (var f in a.Frames) CardPanel.Frame(f);
            else if (a.Template == 3)
            {
                foreach (var (n, t) in new[] { ("Appearance", a.Appearance), ("Personality", a.Personality), ("History", a.History) })
                {
                    if (t == "") continue;
                    using (Use(Menu)) UText(Aqua, n);
                    Markup(t, White);
                    ImGui.Dummy(new Vector2(1, 8 * S));
                }
            }
            else Markup(a.Text, White);
            ImGui.PopTextWrapPos();
        }
        ImGui.EndChild();
        o.Y = pMax.Y + 16 * S;
        if (Options.Help == "")
            Options.Help = "Type on the left, see it on the right. Tags work like Total RP 3.";
    }

    private void Scouting(Options o, Misc m)
    {
        o.Note("Up to five things people notice at a glance. Keep each short; leave slots empty rather than repeat.");
        while (m.Glances.Count < 5) m.Glances.Add(new Glance());
        for (var i = 0; i < 5; i++)
        {
            var g = m.Glances[i];
            ImGui.PushID($"g{i}");
            ImGui.SetCursorScreenPos(new Vector2(o.LabelRight - 280 * S, o.Y));
            var on = g.On; if (ImGui.Checkbox("Show##on", ref on)) g.On = on;
            ImGui.SameLine();
            var ic = g.Icon;
            if (IconPicker.Button($"glance{i}", ref ic, ImGui.GetFrameHeight() + 4 * S, "+")) g.Icon = ic;
            ImGui.SameLine();
            var t = g.Title; ImGui.SetNextItemWidth(o.ValueW + 280 * S - 200 * S);
            if (ImGui.InputTextWithHint("##t", "Title, e.g. Smells of sea salt", ref t, 60)) g.Title = t;
            ImGui.SetCursorScreenPos(new Vector2(o.LabelRight - 280 * S + 40 * S, ImGui.GetItemRectMax().Y + 4 * S));
            var x = g.Text;
            if (ImGui.InputTextMultiline("##x", ref x, 400, new Vector2(o.ValueW + 240 * S, 46 * S))) g.Text = x;
            ImGui.PopID();
            o.Y = ImGui.GetItemRectMax().Y + 12 * S;
        }

        // glance presets
        ImGui.SetCursorScreenPos(new Vector2(o.LabelRight - 280 * S, o.Y + 4 * S));
        ImGui.SetNextItemWidth(200 * S);
        ImGui.InputTextWithHint("##preset", "Name for these five (e.g. In armour)", ref presetName, 40);
        ImGui.SameLine();
        if (Options.Btn("Save as preset") && presetName.Trim() != "")
        {
            var cfg = Plugin.Config;
            cfg.GlancePresets.RemoveAll(p => p.Name == presetName.Trim());
            cfg.GlancePresets.Add(new GlancePreset { Name = presetName.Trim(), Glances = m.Glances.Select(g => new Glance { On = g.On, Icon = g.Icon, Title = g.Title, Text = g.Text }).ToList() });
            cfg.Save();
            presetName = "";
        }
        ImGui.SameLine();
        if (Options.Btn("Load preset")) ImGui.OpenPopup("loadpreset");
        if (ImGui.BeginPopup("loadpreset"))
        {
            Options.VioletTitle("Glance Presets");
            if (Plugin.Config.GlancePresets.Count == 0) ImGui.TextColored(Soft, "No presets saved yet.");
            foreach (var p in Plugin.Config.GlancePresets.ToList())
            {
                if (ImGui.Selectable(p.Name))
                    m.Glances = p.Glances.Select(g => new Glance { On = g.On, Icon = g.Icon, Title = g.Title, Text = g.Text }).ToList();
                if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                {
                    Plugin.Config.GlancePresets.Remove(p);
                    Plugin.Config.Save();
                }
            }
            ImGui.TextColored(Soft, "Right-click a preset to delete it.");
            ImGui.EndPopup();
        }
        o.Y = ImGui.GetItemRectMax().Y + 20 * S;
        using (Use(Small))
            o.Y = TextWrapped(new Vector2(o.LabelRight - 280 * S, o.Y - 10 * S), "Presets keep a set of five you can swap back to (in armour, out of armour...). Right-click one in Load preset to delete it.", Soft, o.ValueX + o.ValueW) + 8 * S;
    }

    private static void Rules(Options o, Misc m)
    {
        var p = m.Proficiency; o.Choice("RP level", ref p, Labels.Proficiency, "Newcomer and Newcomer guide show a flag on your Target bar."); m.Proficiency = p;
        var w = m.Walkup; o.Choice("Walk-ups", ref w, Labels.Walkup, "Whether people can walk up and start RP with you unannounced."); m.Walkup = w;
        var g = m.Guild; o.Choice("Guild / FC", ref g, Labels.Guild, "Is your guild or Free Company something your character belongs to (IC) or just you (OOC)?"); m.Guild = g;
        var adult = m.Adult;
        o.Toggle("18+ / NSFW", ref adult, "Mark this profile as 18+. It gets an 18+ badge, shows red on the RP Map, and people who hide 18+ in their Mature Filter won't see you on their map.");
        m.Adult = adult;
        o.Heading("RP Preferences");
        foreach (var (key, label) in Labels.Rules)
        {
            m.Rules.TryGetValue(key, out var v);
            o.Choice(label, ref v, Labels.RuleAnswer, "\"Ask me first\" means check with the player OOC before it happens to their character.");
            m.Rules[key] = v;
        }
    }
}
