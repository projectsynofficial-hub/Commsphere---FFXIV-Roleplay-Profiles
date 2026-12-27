using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The target card: a compact Blitzball match-HUD panel for the player you target.
/// Portrait (their chosen profile picture), name, IC/OOC tag, Race · Job, a stat row in the
/// Blitzball style (teal label, orange value, even columns), At a Glance icons you hover to read,
/// and Currently when they've set it. Click it to open their profile, drag it to move it.
/// </summary>
public sealed class TargetStrip : Window
{
    private string name = "";
    private string world = "";
    private bool chocobo;      // you targeted their chocobo companion
    private Pet? outPet;       // their pet profile for what's out (chocobo, mount or minion)
    private static bool dragged;
    private static float petLineY = float.MaxValue;   // where the "with" line was last drawn, for clicks
    private const float CardW = 330;
    private static ulong closed;                      // the one you closed it for: it's back when you target somebody else
    private static bool sizing;
    private static Vector2 sizeFrom;
    private static float sizeWas;

    public TargetStrip() : base("##CommsphereTarget",
        ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.AlwaysAutoResize)
    {
        IsOpen = true;
        RespectCloseHotkey = false;
    }

    public override bool DrawConditions()
    {
        var cfg = Plugin.Config;
        if (CombatStage.Busy || !cfg.ShowTargetCard || string.IsNullOrEmpty(cfg.ServerUrl))
            return false;
        // a player, or someone's chocobo companion (then the card is the chocobo's pet profile)
        chocobo = false;
        var t = Plugin.Tm.Target;
        if (closed != 0 && t?.GameObjectId != closed) closed = 0;
        if (closed != 0) return false;
        IPlayerCharacter? target = t as IPlayerCharacter;
        // you targeted a pet: someone's minion or chocobo companion; its card shows, found through its owner
        uint targetMinion = 0;
        if (target == null && t != null &&
            (t.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Companion ||
             (t.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.BattleNpc && t.SubKind == 3)))
        {
            target = NamePlates.PetOwner(t);
            chocobo = target != null;   // "pet mode"
            if (t.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Companion)
                try { targetMinion = target?.CurrentMinion?.RowId ?? 0; } catch { }
        }
        if (target == null)
            return false;
        uint minion = 0, mount = 0;
        try
        {
            name = target.Name.TextValue;
            world = target.HomeWorld.Value.Name.ExtractText();
            minion = target.CurrentMinion?.RowId ?? 0;
            mount = target.CurrentMount?.RowId ?? 0;
        }
        catch
        {
            return false;
        }

        var key = Configuration.Key(name, world);
        if (cfg.Ignored.Contains(key))
            return false;
        var p = Plugin.Cache.Get(name, world);
        if (p is not { Found: true })
            return false;
        // the pet that's out: their chocobo when you target it, else the mount they ride or the minion beside them
        // yourself: your own up-to-date pet list (the fetched copy of your profile can be a couple of minutes old)
        var meNow = Plugin.Ot.LocalPlayer;
        var myChar = Plugin.Session.Current;
        var pets = meNow != null && target.GameObjectId == meNow.GameObjectId && myChar != null && Plugin.Session.Me != null
            ? Plugin.Session.Me.Pets.Where(x => x.CharacterId == myChar.Id && !x.Hidden).ToList()
            : p.Pets.Where(x => !x.Hidden).ToList();
        outPet = !chocobo ? null
            : targetMinion != 0 ? pets.FirstOrDefault(x => x.Kind == "minion" && x.GameId == targetMinion)
            : pets.FirstOrDefault(x => x.Kind == "chocobo");
        if (chocobo && outPet == null)
            return false;
        return !cfg.TargetCardOnlyBroadcasting || p.Status.Ic == 1;
    }

    public override void PreDraw()
    {
        Position = new Vector2(Plugin.Config.TargetCardX, Plugin.Config.TargetCardY);
        PositionCondition = ImGuiCond.Always;
    }

    public override void Draw()
    {
        GameCursor.Mark();
        var p = Plugin.Cache.Get(name, world);
        if (p == null)
            return;
        var scale = Math.Clamp(Plugin.Config.TargetCardScale, 0.6f, 2f);
        S = ImGuiHelpers.GlobalScale * scale;
        ImGui.SetWindowFontScale(scale);
        var key = Configuration.Key(name, world);
        var hidden = MainWindow.IsMatureHidden(key, p.Card);
        var pos = ImGui.GetCursorScreenPos();
        Vector2 size;
        if (chocobo && outPet != null)
            size = DrawPetCard(pos, outPet, p.Card?.DisplayName(p.Name) ?? p.Name, p.Name, p.World);
        else
        {
            size = Draw(pos, p.Name, p.World, p.Status, hidden ? null : p.Card, live: true);

        }
        ImGui.SetCursorScreenPos(pos);
        ImGui.Dummy(size);
        ImGui.SetWindowFontScale(1);
    }

    /// <summary>The X in the corner and the grip in the other, there while you're pointing at the card. True if the mouse is busy with one of them.</summary>
    private static bool Corners(Vector2 min, Vector2 max, bool hover, bool active, bool clicked)
    {
        var cfg = Plugin.Config;
        var mouse = ImGui.GetMousePos();
        var x = new Vector2(max.X - 14 * S, min.Y + 14 * S);
        var onX = hover && !sizing && Vector2.Distance(mouse, x) < 11 * S;
        var onGrip = hover && mouse.X > max.X - 22 * S && mouse.Y > max.Y - 22 * S;
        if (onGrip && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) { sizing = true; sizeFrom = mouse; sizeWas = cfg.TargetCardScale; }
        if (onGrip && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) { sizing = false; cfg.TargetCardScale = 1; cfg.Save(); }
        var held = sizing;
        if (sizing)
        {
            var wide = Math.Max(120, CardW * ImGuiHelpers.GlobalScale * sizeWas);
            cfg.TargetCardScale = Math.Clamp(sizeWas * (1 + (mouse.X - sizeFrom.X + mouse.Y - sizeFrom.Y) / wide), 0.6f, 2f);
            if (!active) { sizing = false; cfg.Save(); }
        }
        if (clicked && onX) { closed = Plugin.Tm.Target?.GameObjectId ?? 0; Sfx.Request(Sfx.Kind.Back); }
        if (hover || held)
        {
            var c = U(onX ? Gold : new Vector4(0.8f, 0.95f, 1f, 0.9f));
            DL.AddCircleFilled(x, 9 * S, U(0.02f, 0.05f, 0.15f, 0.95f), 24);
            DL.AddCircle(x, 9 * S, U(onX ? Gold : new Vector4(0.45f, 0.9f, 1f, 0.7f)), 24, 1.2f * S);
            DL.AddLine(x - new Vector2(3.5f * S), x + new Vector2(3.5f * S), c, 1.8f * S);
            DL.AddLine(x + new Vector2(-3.5f, 3.5f) * S, x + new Vector2(3.5f, -3.5f) * S, c, 1.8f * S);
            for (var i = 1; i <= 3; i++)
                DL.AddLine(new Vector2(max.X - 4 * S, max.Y - (4 + i * 5) * S), new Vector2(max.X - (4 + i * 5) * S, max.Y - 4 * S), U(onGrip || held ? Gold : new Vector4(0.55f, 0.88f, 1f, 0.85f)), 1.6f * S);
            if (onGrip || held) ImGui.SetTooltip("Drag to resize. Double-click for the usual size.");
            else if (onX) ImGui.SetTooltip("Close. It's back when you target someone else.");
        }
        return onX || onGrip || held;
    }

    /// <summary>The card as others see you (on the My Status page).</summary>
    public static Vector2 DrawPreview(Vector2 pos, string name, string world, Status status, Card? card) =>
        Draw(pos, name, world, status, card, live: false);

    private static bool OnCorner(Vector2 min, Vector2 max)
    {
        var m = ImGui.GetMousePos();
        return sizing || Vector2.Distance(m, new Vector2(max.X - 14 * S, min.Y + 14 * S)) < 11 * S || m.X > max.X - 22 * S && m.Y > max.Y - 22 * S;
    }

    /// <summary>The card's width, for laying pages out around it.</summary>
    public static float Width => CardW * S;

    /// <summary>Their chocobo's card: its pet profile, and whose it is. Click opens the owner's Pets section; drag moves it.</summary>
    private static Vector2 DrawPetCard(Vector2 pos, Pet pet, string ownerDisplay, string name, string world)
    {
        var cfg = Plugin.Config;
        var w = CardW * S;
        var pad = 12 * S;
        var h = pad + PetView.CompactHeight(pet, w - 2 * pad) + pad;
        var min = pos;
        var max = pos + new Vector2(w, h);

        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton($"##petcard{pet.Id}", max - min);
        var hover = ImGui.IsItemHovered();
        var active = ImGui.IsItemActive();
        if (active && !sizing && !cfg.TargetCardLocked && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
        {
            var d = ImGui.GetIO().MouseDelta;
            if (d != Vector2.Zero) { dragged = true; cfg.TargetCardX += (int)d.X; cfg.TargetCardY += (int)d.Y; }
        }
        if (clicked && !dragged && !OnCorner(min, max)) { Sfx.Request(Sfx.Kind.Open); Plugin.Main.ShowPlayer(name, world, Show.Pets, pet.Id); }
        if (!active && dragged) { dragged = false; cfg.Save(); }

        DL.AddRectFilledMultiColor(min, max, U(0.03f, 0.13f, 0.34f, 0.92f), U(0.02f, 0.09f, 0.25f, 0.92f), U(0.01f, 0.05f, 0.16f, 0.92f), U(0.02f, 0.08f, 0.22f, 0.92f));
        DL.AddRect(min, max, U(hover ? Gold : new Vector4(0.45f, 0.9f, 1f, 0.55f)), 0, ImDrawFlags.None, 1.2f * S);
        Brackets(min - new Vector2(3 * S), max + new Vector2(3 * S));
        PetView.Draw(min + new Vector2(pad), w - 2 * pad, pet, compact: true);
        if (!Corners(min, max, hover, active, clicked) && hover && ImGui.IsMouseHoveringRect(min, new Vector2(max.X, min.Y + 70 * S)))   // over the name, not the icons
            ImGui.SetTooltip($"Click to open {PetView.DisplayName(pet)}'s profile. Drag to move this card.");
        return max - min;
    }

    private static Vector2 Draw(Vector2 pos, string name, string world, Status status, Card? card, bool live, Pet? pet = null)
    {
        var cfg = Plugin.Config;
        var w = CardW * S;
        var pad = 12 * S;
        var c = card?.Characteristics;

        // ---- measure everything first, so the panel is drawn once at the right height ----
        var glances = cfg.TargetShowGlances && card != null ? card.Misc.Glances.Where(g => g.On && (g.Title != "" || g.Text != "")).ToList() : [];
        var rows = card?.Characteristics.Rows.Where(r => r.OnTarget && r.Value != "").ToList() ?? [];
        var stats = new List<(string L, string V, Vector4 Col)>();
        if (cfg.TargetShowStats && c != null)
        {
            if (c.Age != "") stats.Add(("AGE", c.Age, Orange));
            if (c.Pronouns != "") stats.Add(("PRO", c.Pronouns, Orange));
            if (c.Height != "") stats.Add(("HGT", c.Height, Orange));
            if (c.Job != "") stats.Add(("JOB", c.Job, c.JobColor == "" ? Orange : Legible(FromHex(c.JobColor, Orange))));
        }
        var prof = card?.Misc.Proficiency ?? 0;
        var playing = cfg.TargetShowNowPlaying ? status.Currently.Trim() : "";
        var ooc = cfg.TargetShowNowPlaying ? status.Ooc.Trim() : "";
        float playH = 0, oocH = 0;
        var textW = w - 2 * pad;
        using (Use(Small))
        {
            if (playing != "") playH = ImGui.CalcTextSize(playing, false, textW).Y + 22 * S;
            if (ooc != "") oocH = ImGui.CalcTextSize(ooc, false, textW - 40 * S).Y + 6 * S;
        }

        // top block: the portrait at its own 3:4 shape down the left; name, details and stats beside it
        var picW = 72 * S;
        var picH = picW / 0.75f;
        // two to a row, all in the same size of letters; one too long even for the smaller size gets a row to itself
        var statCol = (w - pad - (pad + picW + 14 * S)) / 2;
        float StatW((string L, string V, Vector4 Col) s, bool large) { float l; using (Use(Small)) l = Measure(s.L).X; using (Use(large ? Menu : Small)) return l + Measure(Disguise.Of(s.V)).X + (large ? 12 : 6) * S; }
        var bigStats = stats.All(s => StatW(s, true) <= statCol);
        var spots = new List<(int Row, int Col, bool Whole)>();
        int statRow = 0, statAt = 0;
        foreach (var s in stats)
        {
            var whole = !bigStats && StatW(s, false) > statCol;
            if (whole && statAt == 1) { statRow++; statAt = 0; }
            spots.Add((statRow, statAt, whole));
            if (whole || statAt == 1) { statRow++; statAt = 0; } else statAt = 1;
        }
        var statRows = statRow + statAt;
        var headH = Math.Max(picH / S + 20, 68 + 28 * Math.Max(2, statRows));
        var h = headH * S;
        h += rows.Count * 20 * S;
        if (glances.Count > 0) h += 56 * S;   // heading + icons
        if (pet != null) h += 32 * S;
        var auras = status.Auras.Where(a => a.Live).Take(6).ToList();
        if (auras.Count > 0) h += 26 * S;
        h += playH + oocH;
        h += 8 * S;

        var min = pos;
        var max = pos + new Vector2(w, h);

        // ---- whole card: click opens the profile, drag moves it (live card only) ----
        bool hover = false, active = false, clicked = false;
        if (live)
        {
            ImGui.SetCursorScreenPos(min);
            clicked = ImGui.InvisibleButton("##targetcard", max - min);
            hover = ImGui.IsItemHovered();
            active = ImGui.IsItemActive();
            if (active && !sizing && !cfg.TargetCardLocked && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            {
                var d = ImGui.GetIO().MouseDelta;
                if (d != Vector2.Zero)
                {
                    dragged = true;
                    cfg.TargetCardX += (int)d.X;
                    cfg.TargetCardY += (int)d.Y;
                }
            }
            if (clicked && !dragged && !OnCorner(min, max))
            {
                Sfx.Request(Sfx.Kind.Open);
                // a click on the "with" line opens their Pets section
                var m = ImGui.GetIO().MousePos;
                Plugin.Main.ShowPlayer(name, world, pet != null && m.Y >= petLineY && m.Y < petLineY + 32 * S ? Show.Pets : Show.About);
            }
            if (!active && dragged)
            {
                dragged = false;
                cfg.Save();
            }
        }

        // ---- the panel: Blitzball match-HUD glass with corner brackets ----
        DL.AddRectFilledMultiColor(min, max, U(0.03f, 0.13f, 0.34f, 0.92f), U(0.02f, 0.09f, 0.25f, 0.92f), U(0.01f, 0.05f, 0.16f, 0.92f), U(0.02f, 0.08f, 0.22f, 0.92f));
        DL.AddRect(min, max, U(hover ? Gold : new Vector4(0.45f, 0.9f, 1f, 0.55f)), 0, ImDrawFlags.None, 1.2f * S);
        Brackets(min - new Vector2(3 * S), max + new Vector2(3 * S));

        // portrait: the picture they chose (profile's, then character's, then Lodestone), whole, at its own shape
        var pp = min + new Vector2(pad, 10 * S);
        // a properly smoothed small copy, already cropped to this shape (a big picture squeezed this small looks jagged)
        var tex = ImageCache.GetSmall(ImageCache.PortraitUrl(status, card), (int)Math.Round(picW), (int)Math.Round(picH));
        PicStyle.Draw(DL, pp, new Vector2(picW, picH), card?.Characteristics, tex, 2 * S);

        // IC / OOC tag, top right
        var on = status.Ic == 1;
        var tag = on ? "IC" : "OOC";
        Vector2 ts;
        using (Use(Small)) ts = Measure(tag);
        var tagCol = on ? Green : Soft;
        var tp = new Vector2(max.X - pad - ts.X - 12 * S - (hover ? 18 * S : 0), min.Y + 10 * S);     // beside the X while that's there
        DL.AddRectFilled(tp, tp + ts + new Vector2(12, 4) * S, U(tagCol with { W = 0.18f }));
        DL.AddRect(tp, tp + ts + new Vector2(12, 4) * S, U(tagCol), 0, ImDrawFlags.None, 1f * S);
        using (Use(Small)) Text(tp + new Vector2(6, 2) * S, tag, tagCol);

        // name and the line under it, both on fixed baselines beside the portrait
        var nx = pp.X + picW + 14 * S;
        var nameRight = tp.X - 8 * S;
        using (Use(Menu))
            Text(new Vector2(nx, min.Y + 12 * S), Fit(card?.DisplayName(name) ?? name, nameRight - nx), Legible(FromHex(c?.NameColor, White)));
        var sub = c == null || c.Race.Trim() == "" ? world : c.Race;   // job has its own stat slot
        using (Use(Small))
            Text(new Vector2(nx + 1 * S, min.Y + 40 * S), Fit(sub, max.X - pad - nx), Teal);

        VioletLine(nx - 2 * S, max.X - pad, min.Y + 62 * S);

        // stat rows beside the portrait: Blitzball style, label then value, two to a row
        {
            var sy = min.Y + 68 * S;
            var colW = (max.X - pad - nx) / 2;
            var i = statRow * 2 + statAt;
            for (var n = 0; n < stats.Count; n++)
            {
                var (l, v, col) = stats[n];
                var cx = nx + spots[n].Col * colW;
                var ry = sy + spots[n].Row * 28 * S;
                float lw;
                using (Use(Small)) { lw = Measure(l).X; Text(new Vector2(cx, ry + 6 * S), l, Teal); }
                using (Use(bigStats ? Menu : Small)) Text(new Vector2(cx + lw + 6 * S, ry + (bigStats ? 0 : 6 * S)), Fit(v, (spots[n].Whole ? colW * 2 : colW) - lw - 6 * S), col);
            }
            // badges (NEWCOMER, AWAY...) fill the next free stat slot
            using (Use(Small))
                foreach (var (flag, fcol) in Flags(prof, status.Pstatus, status.Lfrp))
                {
                    if (i >= Math.Max(4, statRows * 2)) break;
                    Text(new Vector2(nx + (i % 2) * colW, sy + (i / 2) * 28 * S + 6 * S), flag, fcol);
                    i++;
                }
        }
        var y = min.Y + headH * S;
        // their "show on target" extra info
        foreach (var r in rows)
        {
            using (Use(Small))
            {
                Text(new Vector2(min.X + pad, y), Fit(r.Name.ToUpperInvariant(), 90 * S), Teal);
                Text(new Vector2(min.X + pad + 96 * S, y), Fit(r.Value, w - 2 * pad - 96 * S), White);
            }
            y += 20 * S;
        }

        // the pet that's out with them: "WITH [icon] Boko  Racing chocobo"
        if (pet != null)
        {
            petLineY = y;
            var px = min.X + pad;
            using (Use(Small)) Text(new Vector2(px, y + 8 * S), "WITH", Teal);
            px += 44 * S;
            GameIcon(PetView.Icon(pet), new Vector2(px, y + 3 * S), 24 * S);
            px += 32 * S;
            float nw;
            using (Use(Menu)) { var pn = Fit(PetView.DisplayName(pet), max.X - pad - px); nw = Measure(pn).X; Text(new Vector2(px, y + 3 * S), pn, FromHex(pet.Data.Color, White)); }
            var petSub = PetView.TitleOf(pet) is { Length: > 0 } pt ? pt : pet.Data.Species.Trim() != "" ? pet.Data.Species : PetView.KindName(pet.Kind);
            using (Use(Small)) Text(new Vector2(px + nw + 10 * S, y + 8 * S), Fit(petSub, max.X - pad - px - nw - 10 * S), Soft);
            y += 32 * S;
        }

        // conditions right now (Injured, Drunk...): hover one for its note
        if (auras.Count > 0)
        {
            var ax = min.X + pad;
            using (Use(Small))
            {
                Text(new Vector2(ax, y + 5 * S), "NOW", Teal);
                ax += 40 * S;
                foreach (var a in auras)
                {
                    var t = a.Name + (a.Left() != "" ? " " + a.Left() : "");
                    var tsz = Measure(t);
                    var iconW = a.Icon > 0 ? 20 * S : 0;
                    if (ax + tsz.X + iconW > max.X - pad) break;
                    var ca = new Vector2(ax, y + 3 * S);
                    DL.AddRectFilled(ca - new Vector2(3 * S, 0), ca + new Vector2(tsz.X + iconW + 3 * S, 20 * S), U(0.0f, 0.15f, 0.18f, 0.8f));
                    if (a.Icon > 0) GameIcon(a.Icon, ca, 18 * S);
                    Text(ca + new Vector2(iconW, 2 * S), t, FromHex(a.Color, Teal));
                    if (a.Note != "" && ImGui.IsMouseHoveringRect(ca, ca + new Vector2(tsz.X + iconW, 20 * S))) ImGui.SetTooltip(a.Note);
                    ax += tsz.X + iconW + 12 * S;
                }
            }
            y += 26 * S;
        }

        // At a Glance icons: hover to read
        var overGlance = false;
        if (glances.Count > 0)
        {
            overGlance = ImGui.IsMouseHoveringRect(new Vector2(min.X, y), new Vector2(max.X, y + 56 * S));
            using (Use(Small)) Text(new Vector2(min.X + pad, y + 2 * S), "AT A GLANCE", Teal);
            y += 18 * S;
            CardPanel.GlanceRow(new Vector2(min.X + pad, y + 4 * S), card!, 28 * S);
            y += 38 * S;
        }

        // Currently and OOC note
        if (playing != "")
        {
            using (Use(Small))
            {
                Text(new Vector2(min.X + pad, y + 2 * S), "CURRENTLY", Gold);
                ImGui.SetCursorScreenPos(new Vector2(min.X + pad, y + 18 * S));
                WrapAt(max.X - pad);
                UText(White, playing);
                ImGui.PopTextWrapPos();
            }
            y += playH;
        }
        if (ooc != "")
        {
            using (Use(Small))
            {
                Text(new Vector2(min.X + pad, y), "OOC", Teal);
                ImGui.SetCursorScreenPos(new Vector2(min.X + pad + 40 * S, y));
                WrapAt(max.X - pad);
                UText(Soft, ooc);
                ImGui.PopTextWrapPos();
            }
        }

        if (live && Corners(min, max, hover, active, clicked)) return max - min;
        if (hover && !overGlance)   // the icons show their own text
            ImGui.SetTooltip(cfg.TargetCardLocked ? "Click to open their profile." : "Click to open their profile. Drag to move this card.");
        return max - min;
    }

    private static IEnumerable<(string, Vector4)> Flags(int prof, int pstatus, bool lfrp = false)
    {
        if (lfrp) yield return ("LFRP", Green);
        if (prof == 1) yield return ("NEWCOMER", Gold);
        if (prof == 4) yield return ("GUIDE", Gold);
        if (pstatus == 1) yield return ("AWAY", Gold);
        if (pstatus == 2) yield return ("DND", Red);
    }
}

/// <summary>The toolbar (like TRP3's): a small violet plate that stays on screen.</summary>
public sealed class Toolbar : Window
{
    public Toolbar() : base("##CommsphereToolbar",
        ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.AlwaysAutoResize)
    {
        IsOpen = true;
        RespectCloseHotkey = false;
    }

    public override bool DrawConditions()
    {
        var cfg = Plugin.Config;
        if (CombatStage.Busy || !cfg.ShowToolbar || Plugin.Ot.LocalPlayer == null)
            return false;
        if (cfg.ToolbarOnlyBroadcasting && Plugin.Session.Current?.Status.Ic != 1)
            return false;
        return true;
    }

    public override void PreDraw()
    {
        Position = new Vector2(Plugin.Config.ToolbarX, Plugin.Config.ToolbarY);
        PositionCondition = ImGuiCond.Always;
    }

    private static bool tbDragged;

    public override void Draw()
    {
        GameCursor.Mark();
        var cfg = Plugin.Config;
        S = ImGuiHelpers.GlobalScale * cfg.ToolbarScale;
        ImGui.SetWindowFontScale(cfg.ToolbarScale);
        var pos = ImGui.GetCursorScreenPos();
        var ses = Plugin.Session;
        var c = ses.Current;
        var on = c?.Status.Ic == 1;

        // measure first: the plate is as wide as its text needs, so nothing runs into the buttons
        var status = c == null ? "NOT LINKED" : on ? "IN CHARACTER" : "OUT OF CHARACTER";
        var using_ = ses.CardById(c?.ActiveCard);
        var sub = c == null ? "/commsphere" : $"{using_?.Label ?? "no profile"}  \u00B7  {Labels.PlayerStatus[Math.Clamp(c.Status.Pstatus, 0, 2)]}";
        float statusW, subW;
        using (Use(Menu)) { ImGui.SetWindowFontScale(cfg.ToolbarScale * 0.85f); statusW = Measure(status).X; ImGui.SetWindowFontScale(cfg.ToolbarScale); }
        using (Use(Small)) subW = Measure(sub).X;
        var textX = 58 * S;
        var textW = Math.Max(statusW + 22 * S, subW + 8 * S);
        var btnW = 66 * S;
        var size = new Vector2(textX + textW + 16 * S + (Plugin.Session.Moderator && Plugin.Config.ModBattle ? 4 : 3) * btnW + 8 * S + 10 * S, 56 * S);
        VioletBox(pos, pos + size);

        // crest: open / close the main window
        var (open, oh) = Hit("##tb_open", pos + new Vector2(6 * S), new Vector2(44 * S));
        DL.AddImage(Emblem, pos + new Vector2(6 * S), pos + new Vector2(50 * S), Vector2.Zero, Vector2.One, U(1, 1, 1, oh ? 1f : 0.9f));
        if (oh) ImGui.SetTooltip("Open Commsphere");
        if (open) Plugin.Main.IsOpen = !Plugin.Main.IsOpen;

        // In / Out of Character light
        var (toggle, th) = Hit("##tb_air", pos + new Vector2(textX, 6 * S), new Vector2(statusW + 22 * S, 22 * S));
        Dot(pos + new Vector2(textX + 8 * S, 18 * S), 6, c == null ? Soft : on ? Green : Soft);
        using (Use(Menu))
        {
            ImGui.SetWindowFontScale(cfg.ToolbarScale * 0.85f);
            Text(pos + new Vector2(textX + 20 * S, 6 * S), status, c == null ? Soft : on ? Green : th ? Gold : Soft);
            ImGui.SetWindowFontScale(cfg.ToolbarScale);
        }
        if (th) ImGui.SetTooltip(c == null ? "Link this character in Commsphere first" : on ? "Go Out of Character" : "Go In Character");
        if (toggle && c != null) Plugin.SetOnAir(!on);

        using (Use(Small))
            Text(pos + new Vector2(textX + 6 * S, 33 * S), sub, Soft);

        // Now / Profile plates
        var bx = pos.X + textX + textW + 16 * S;
        var buttons = new List<(string, string, Action)>
                 {
                     ("Status", "Open My Status: set what your character is up to and your OOC note.", () => { Plugin.Main.Page = Page.Broadcast; Plugin.Main.IsOpen = true; }),
                     ("Profile", "Switch which profile this character uses.", () => ImGui.OpenPopup("tb_wear")),
                     ("NPC", "NPC speech: voice an NPC in a scene (also /sphere npc).", () => Plugin.Npc.IsOpen = !Plugin.Npc.IsOpen),
                 };
        if (Plugin.Session.Moderator && Plugin.Config.ModBattle) buttons.Add(("Battle", "The battle test menu: set up a battle with your target.", Plugin.OpenFight));
        foreach (var (label, tip, act) in buttons)
        {
            var p0 = new Vector2(bx, pos.Y + 12 * S);
            var bs = new Vector2(btnW - 6 * S, 32 * S);
            var (clicked, hovered) = Hit($"##tb_{label}", p0, bs);
            DL.AddRectFilled(p0, p0 + bs, U(0.2f, 0.1f, 0.5f, hovered ? 1f : 0.9f));
            DL.AddRect(p0, p0 + bs, U(hovered ? Gold : new Vector4(0.8f, 0.75f, 1f, 0.5f)));
            using (Use(Small))
                TextCentered(p0 + new Vector2(bs.X / 2, 8 * S), label, Gold);
            if (hovered) ImGui.SetTooltip(tip);
            if (clicked) act();
            bx += btnW;
        }

        // drag by any empty part of the plate (submitted last, so the buttons above keep their clicks)
        ImGui.SetCursorScreenPos(pos);
        ImGui.InvisibleButton("##tb_drag", size);
        if (!cfg.ToolbarLocked)
        {
            var active = ImGui.IsItemActive();
            if (active && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            {
                var d = ImGui.GetIO().MouseDelta;
                if (d != Vector2.Zero) { tbDragged = true; cfg.ToolbarX += (int)d.X; cfg.ToolbarY += (int)d.Y; }
            }
            if (!active && tbDragged) { tbDragged = false; cfg.Save(); }
        }

        Options.PushFieldStyle();
        if (ImGui.BeginPopup("tb_wear"))
        {
            Options.VioletTitle("Use a Profile");
            if (c == null || ses.Me == null)
                ImGui.TextColored(Soft, "Link this character first.");
            else
            {
                if (ImGui.Selectable("(none)")) ses.Wear(c, null);
                foreach (var card in ses.Me.Cards)
                    if (ImGui.Selectable($"{(card.Id == c.ActiveCard ? "> " : "   ")}{Disguise.Of(card.Label)}##{card.Id}"))
                        ses.Wear(c, card.Id);
            }
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }
}
