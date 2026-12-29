using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// FF7 Remake Options-style rows (right-aligned label, diamond, value) and Blitzball violet dropdowns,
/// laid out top-down from a start point. Hovering a row sets the help line shown at the bottom of the window.
/// </summary>
public sealed class Options
{
    public float LabelRight;   // screen x where labels end
    public float ValueX;       // screen x where values start
    public float ValueW;       // width of value controls
    public float Y;            // next row top (screen)
    public float Left;         // screen x of the panel's inner left edge (headings and highlights stay right of it)
    public float Right;        // screen x nothing may pass: notes and explanations wrap here
    public float RowH => 33 * S;
    public static string Help = "";

    public Options(float labelRight, float valueW, float y, float? left = null)
    {
        Left = left ?? labelRight - 240 * S;
        LabelRight = labelRight;
        ValueX = labelRight + 44 * S;
        ValueW = valueW;
        Y = y;
        Right = ValueX + Math.Max(valueW, 260 * S);
    }

    /// <summary>
    /// Lay rows out to fit a panel: the label column takes about a third (never more than 260 px),
    /// values get the rest, and every line of text wraps before the panel's right edge.
    /// </summary>
    public static Options Fit(Vector2 pMin, Vector2 pMax, float y, float maxValueW = 520)
    {
        var w = pMax.X - pMin.X;
        var labelRight = pMin.X + Math.Clamp(w * 0.32f, 150 * S, 260 * S);
        var right = pMax.X - 34 * S;
        var valueW = Math.Max(120 * S, Math.Min(maxValueW * S, right - (labelRight + 44 * S)));
        return new Options(labelRight, valueW, y, pMin.X + 24 * S) { Right = right };
    }

    private string rowHelp = "";

    private bool Row(string label, string help, string id)
    {
        rowHelp = help;
        var min = new Vector2(Math.Max(Left, LabelRight - 300 * S), Y);
        var max = new Vector2(ValueX + ValueW, Y + RowH - 1);
        ImGui.SetCursorScreenPos(min);
        ImGui.Dummy(max - min);
        var hovered = ImGui.IsMouseHoveringRect(min, max);
        if (hovered)
            GlowBar(min, max);
        using (Use(Menu))
        {
            ImGui.SetWindowFontScale(Blitz.Fs * 0.95f);
            var sz = Measure(label);
            Text(new Vector2(LabelRight - sz.X, Y + (RowH - sz.Y) / 2), label, hovered ? White : new Vector4(0.85f, 0.93f, 1f, 0.9f));
            ImGui.SetWindowFontScale(Blitz.Fs);
        }
        Diamond(new Vector2(LabelRight + 22 * S, Y + RowH / 2), 4, hovered ? Gold : new Vector4(0.6f, 0.9f, 1f, 0.7f));
        ImGui.SetCursorScreenPos(new Vector2(ValueX, Y + (RowH - ImGui.GetFrameHeight()) / 2));
        return hovered;
    }

    /// <summary>A row for your own control: draws the label, leaves the cursor in the value column. Close it with Finish().</summary>
    public void Begin(string label, string help) => Row(label, help, label);

    /// <summary>Ends a row started with Begin(): moves down, writing its explanation underneath.</summary>
    public void Finish() => End();

    /// <summary>Ends a row: its explanation is written right under it, always visible (not only on hover).</summary>
    private void End()
    {
        Y += RowH;
        if (rowHelp == "")
            return;
        ImGui.SetCursorScreenPos(new Vector2(ValueX, Y - 4 * S));
        WrapAt(Right);
        using (Use(Small))
            UText(new Vector4(0.75f, 0.86f, 0.95f, 0.85f), rowHelp);
        ImGui.PopTextWrapPos();
        Y = ImGui.GetCursorScreenPos().Y + 8 * S;
        rowHelp = "";
    }

    public static void PushFieldStyle()
    {
        ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(0.02f, 0.10f, 0.25f, 0.45f));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(0.25f, 0.55f, 1f, 0.30f));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, new Vector4(0.25f, 0.55f, 1f, 0.45f));
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1, 1, 1, 1));
        ImGui.PushStyleColor(ImGuiCol.TextSelectedBg, new Vector4(0.55f, 0.42f, 1f, 0.6f));
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, Orange);
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, Gold);
        ImGui.PushStyleColor(ImGuiCol.CheckMark, Gold);
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.31f, 0.15f, 0.78f, 0.93f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.45f, 0.3f, 0.95f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.95f, 0.6f, 0.2f, 1f));
        ImGui.PushStyleColor(ImGuiCol.PopupBg, new Vector4(0.30f, 0.15f, 0.78f, 0.96f));
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.8f, 0.75f, 1f, 0.5f));
        ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0.25f, 0.55f, 1f, 0.45f));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(0.25f, 0.55f, 1f, 0.6f));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(0.95f, 0.6f, 0.2f, 0.8f));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarBg, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrab, new Vector4(0.55f, 0.9f, 1f, 0.5f));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 0f);    // square, like the game's windows
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupBorderSize, 1f);
    }

    public static void PopFieldStyle()
    {
        ImGui.PopStyleVar(3);
        ImGui.PopStyleColor(19);
    }

    public void TextField(string label, ref string value, int max, string help, string? hint = null)
    {
        Row(label, help, label);
        ImGui.SetNextItemWidth(ValueW);
        if (hint != null) ImGui.InputTextWithHint(Id(label), hint, ref value, max);
        else ImGui.InputText(Id(label), ref value, max);
        End();
    }

    public void Choice(string label, ref int value, string[] options, string help)
    {
        Row(label, help, label);
        Dropdown(Id(label), label, ref value, options, ValueW);
        End();
    }

    // several sections have a "Show" of their own: without the heading in it, only the first of them would hear a click
    private string section = "";
    private string Id(string label) => $"##{section}/{label}";

    public void Toggle(string label, ref bool value, string help)
    {
        Row(label, help, label);
        ImGui.Checkbox(Id(label), ref value);
        ImGui.SameLine();
        ImGui.TextColored(value ? Green : Soft, value ? "On" : "Off");
        End();
    }

    public void Int(string label, ref int value, int min, int max, string help)
    {
        Row(label, help, label);
        ImGui.SetNextItemWidth(Math.Min(ValueW, 180 * S));
        if (ImGui.InputInt(Id(label), ref value, 10, 50))
            value = Math.Clamp(value, min, max);
        End();
    }

    /// <summary>True while the last Slider drawn is being dragged.</summary>
    public bool SliderHeld { get; private set; }

    /// <summary>Returns true on the frame the slider is let go after a change.</summary>
    public bool Slider(string label, ref float value, float min, float max, string format, string help)
    {
        Row(label, help, label);
        ImGui.SetNextItemWidth(Math.Min(ValueW, 260 * S));
        ImGui.SliderFloat(Id(label), ref value, min, max, format);
        var released = ImGui.IsItemDeactivatedAfterEdit();
        SliderHeld = ImGui.IsItemActive();
        End();
        return released;
    }

    public void Color(string label, ref string hex, string help, (string Name, string Hex)[]? presets = null)
    {
        Row(label, help, label);
        Swatch(label, ref hex, ImGui.GetFrameHeight(), presets ?? Labels.JobColors);
        ImGui.SameLine();
        ImGui.TextColored(FromHex(hex, Aqua), hex.TrimStart('#').Length == 6 ? "#" + hex.TrimStart('#').ToUpperInvariant() : "default");
        End();
    }

    private static readonly Dictionary<string, string> Drafts = [];

    /// <summary>
    /// A colour swatch at the cursor. Clicking opens presets and a picker; nothing changes until you press
    /// Use this colour (Cancel leaves it as it was).
    /// </summary>
    public static void Swatch(string id, ref string hex, float size, (string Name, string Hex)[] presets, string tip = "Click to pick a colour")
    {
        var pos = ImGui.GetCursorScreenPos();
        var col = FromHex(hex, Aqua);
        var clicked = ImGui.InvisibleButton($"##sw{id}", new Vector2(size));
        var hov = ImGui.IsItemHovered();
        if (hex == "")
        {
            // "default": a striped box, so it doesn't look like a chosen colour
            DL.AddRectFilled(pos, pos + new Vector2(size), U(0.05f, 0.2f, 0.4f, 1), 4 * S);
            DL.AddLine(pos + new Vector2(3 * S, size - 3 * S), pos + new Vector2(size - 3 * S, 3 * S), U(0.6f, 0.75f, 0.9f, 0.7f), 1.5f * S);
        }
        else
            DL.AddRectFilled(pos, pos + new Vector2(size), U(col), 4 * S);
        DL.AddRect(pos, pos + new Vector2(size), U(hov ? Gold : White), 4 * S, ImDrawFlags.None, 1.5f * S);
        if (hov) ImGui.SetTooltip(tip);
        if (clicked)
        {
            Drafts[id] = hex;
            ImGui.OpenPopup($"##swp{id}");
        }
        if (!ImGui.BeginPopup($"##swp{id}"))
            return;
        var draft = Drafts.GetValueOrDefault(id, hex);
        VioletTitle("Pick a Colour");
        var i = 0;
        foreach (var (n, h) in presets)
        {
            if (i++ % 6 != 0) ImGui.SameLine();
            var p = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton($"##pre{id}{h}", new Vector2(30 * S)))
                draft = h;
            DL.AddRectFilled(p, p + new Vector2(30 * S), U(FromHex(h, Aqua)), 4 * S);
            if (draft == h) DL.AddRect(p, p + new Vector2(30 * S), U(White), 4 * S, ImDrawFlags.None, 2 * S);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(n);
        }
        var dc = FromHex(draft, Aqua);
        var rgb = new Vector3(dc.X, dc.Y, dc.Z);
        ImGui.TextColored(White, "Or pick your own:");
        ImGui.SetNextItemWidth(220 * S);
        if (ImGui.ColorPicker3($"##own{id}", ref rgb, ImGuiColorEditFlags.NoSidePreview))
            draft = ToHex(rgb);
        Drafts[id] = draft;

        // before / after, then the buttons
        var pp = ImGui.GetCursorScreenPos();
        DL.AddRectFilled(pp, pp + new Vector2(40 * S, 22 * S), U(FromHex(hex, Aqua)), 3 * S);
        DL.AddRectFilled(pp + new Vector2(44 * S, 0), pp + new Vector2(84 * S, 22 * S), U(dc), 3 * S);
        ImGui.Dummy(new Vector2(90 * S, 22 * S));
        ImGui.SameLine();
        ImGui.TextColored(new Vector4(0.75f, 0.86f, 0.95f, 0.85f), "before / after");
        if (Btn("Use this colour"))
        {
            hex = draft;
            Sfx.Request(Sfx.Kind.Move);
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (Btn("Cancel"))
        {
            Sfx.Request(Sfx.Kind.Back);
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (Btn("Default"))
        {
            hex = "";
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    public void Icon(string label, ref uint icon, string help)
    {
        Row(label, help, label);
        // pick by name from a grid of game icons, never by number
        var ic = icon;
        if (IconPicker.Button($"opt{label}", ref ic, ImGui.GetFrameHeight() + 4 * S, "+"))
            icon = ic;
        ImGui.SameLine();
        if (icon == 0) ImGui.TextColored(new Vector4(0.75f, 0.86f, 0.95f, 0.85f), "Click to choose an icon"); else ImGui.NewLine();
        End();
    }

    public void Note(string text, Vector4? col = null)
    {
        ImGui.SetCursorScreenPos(new Vector2(ValueX, Y + 6 * S));
        WrapAt(Right);
        using (Use(Small))
            UText(col ?? Soft, text);
        ImGui.PopTextWrapPos();
        Y = ImGui.GetCursorScreenPos().Y + 8 * S;
    }

    public void Heading(string text)
    {
        section = text;
        Y += 6 * S;
        using (Use(Menu))
            Text(new Vector2(Math.Max(Left + 8 * S, LabelRight - 260 * S), Y), text, Aqua);
        Y += 34 * S;
    }

    // ---------- violet dropdown ----------

    public static void VioletTitle(string title)
    {
        using (Use(Menu))
        {
            ImGui.SetWindowFontScale(Blitz.Fs * 0.95f);
            UText(Gold, title);
            ImGui.SetWindowFontScale(Blitz.Fs);
        }
        ImGui.Separator();
    }

    /// <summary>A button that sits in a line with other things, looking like Plate does: violet, square, gold words.</summary>
    public static bool Btn(string label, Vector2 size = default) => Dressed(() => ImGui.Button(label, size));

    /// <summary>The same, no taller than the text beside it.</summary>
    public static bool SmallBtn(string label) => Dressed(() => ImGui.SmallButton(label));

    private static bool Dressed(Func<bool> button)
    {
        var dl = DL;
        dl.ChannelsSplit(2);
        dl.ChannelsSetCurrent(1);
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.95f, 0.6f, 0.2f, 0.5f));
        ImGui.PushStyleColor(ImGuiCol.Text, Gold);
        var clicked = button();
        ImGui.PopStyleColor(4);
        dl.ChannelsSetCurrent(0);
        var (a, b) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        VioletBox(a, b);
        if (ImGui.IsItemHovered()) dl.AddRect(a, b, U(Gold), 0, ImDrawFlags.None, 1.5f);
        dl.ChannelsMerge();
        return clicked;
    }

    /// <summary>A value that opens a Blitzball violet list when clicked. The value is a plain field, like the ones you
    /// type in: in the game only the window that opens is violet.</summary>
    public static bool Dropdown(string id, string title, ref int value, string[] options, float width)
    {
        var changed = false;
        var preview = Disguise.Of(value >= 0 && value < options.Length ? options[value] : options[0]);
        var room = width - 34 * S;
        if (ImGui.CalcTextSize(preview).X > room)
        {
            while (preview.Length > 1 && ImGui.CalcTextSize(preview + "...").X > room) preview = preview[..^1];
            preview += "...";
        }
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.02f, 0.10f, 0.25f, 0.45f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.25f, 0.55f, 1f, 0.30f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.25f, 0.55f, 1f, 0.45f));
        ImGui.PushStyleVar(ImGuiStyleVar.ButtonTextAlign, new Vector2(0f, 0.5f));
        if (ImGui.Button($"{preview}{id}", new Vector2(width, 0)))
            ImGui.OpenPopup($"dd{id}");
        ImGui.PopStyleVar();
        ImGui.PopStyleColor(3);
        var (fa, fb) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var tip = new Vector2(fb.X - 15 * S, (fa.Y + fb.Y) / 2 + 3 * S);
        DL.AddTriangleFilled(tip, tip + new Vector2(-5.5f * S, -7 * S), tip + new Vector2(5.5f * S, -7 * S), U(Gold));
        if (ImGui.BeginPopup($"dd{id}"))
        {
            VioletTitle(title);
            for (var i = 0; i < options.Length; i++)
            {
                if (ImGui.Selectable($"{(i == value ? "> " : "   ")}{Disguise.Of(options[i])}##{i}", i == value))
                {
                    value = i;
                    changed = true;
                }
            }
            ImGui.EndPopup();
        }
        return changed;
    }

    /// <summary>A violet plate button.</summary>
    public static bool Plate(string label, Vector2 pos, float minWidth = 0, bool danger = false)
    {
        Vector2 sz;
        using (Use(Menu))
        {
            ImGui.SetWindowFontScale(Blitz.Fs * 0.8f);
            sz = Measure(label);
            ImGui.SetWindowFontScale(Blitz.Fs);
        }
        var size = new Vector2(Math.Max(minWidth, sz.X + 28 * S), 32 * S);
        var (clicked, hovered) = Hit($"plate{label}{pos}", pos, size);
        if (danger)
            DL.AddRectFilled(pos, pos + size, U(0.6f, 0.12f, 0.2f, hovered ? 1f : 0.85f));
        else
            VioletBox(pos, pos + size);
        if (hovered)
            DL.AddRect(pos, pos + size, U(Gold), 0, ImDrawFlags.None, 1.5f);
        using (Use(Menu))
        {
            ImGui.SetWindowFontScale(Blitz.Fs * 0.8f);
            Text(pos + (size - sz) / 2, label, Gold);
            ImGui.SetWindowFontScale(Blitz.Fs);
        }
        return clicked;
    }
}
