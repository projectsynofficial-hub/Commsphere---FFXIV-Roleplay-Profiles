using System.Numerics;
using Dalamud.Bindings.ImGui;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Someone's profile, full window, laid out like the Blitzball-era character info screen: a help strip,
/// the name bar with their icon in a round badge and what they're up to, then the portrait with their
/// In Character bar, mode, race and job, a grid of stat pills and At a Glance. The other sections (About,
/// Equipment, Inventory, Pets, Preferences, Notes) keep the name bar and swap the lower half for a section
/// bar and its contents. Tabs along the bottom, or the left and right arrow keys, change section; Esc goes back.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly Vector4 BarTop = new(0.20f, 0.46f, 0.92f, 0.95f);
    private static readonly Vector4 BarBottom = new(0.08f, 0.24f, 0.62f, 0.95f);
    private static readonly Vector4 BarEdge = new(0.62f, 0.90f, 1f, 0.95f);
    private static readonly Vector4 PillTop = new(0.55f, 0.28f, 0.88f, 0.95f);
    private static readonly Vector4 PillBottom = new(0.32f, 0.14f, 0.62f, 0.95f);
    private static readonly Vector4 PillEdge = new(0.86f, 0.74f, 1f, 0.9f);

    /// <summary>A profile is open full window (from Recently Seen, the Directory, Nearby, the map or the target card).</summary>
    private bool ProfileOpen => viewing != null && (Page == Page.TunedIn || (Page == Page.Directory && (dirTab == 0 || dirTab == 3)));

    private void ProfileScreen(Vector2 min, Vector2 max, float top)
    {
        var (name, world) = viewing!.Value;
        var key = Configuration.Key(name, world);
        if (key != lastProfileKey) { lastProfileKey = key; petOpen = null; bigPortrait = null; }   // someone else: start fresh
        var prof = Plugin.Cache.Get(name, world);
        var x0 = min.X + 40 * S;
        var x1 = max.X - 40 * S;
        // section tabs across the top; the help strip sits at the bottom, above the commands
        var helpY = max.Y - 94 * S;
        var tabsY = helpY;   // content stops above here

        // left and right arrows step through the sections (taken from the game in TakeKeys, so the camera stays put)
        if (pageStep != 0 && !Confirm.IsOpen)
        {
            show = (Show)(((int)show + pageStep + CardPanel.ShowNames.Length) % CardPanel.ShowNames.Length);
            petOpen = null;
            CardPanel.PetFocus = null;
            Sfx.Request(Sfx.Kind.Move);
        }
        pageStep = 0;

        // the big picture is up: one button over the whole window catches every click (and closes it),
        // so nothing underneath reacts
        if (bigPortrait != null)
        {
            ImGui.SetCursorScreenPos(min);
            if (ImGui.InvisibleButton("##bigclose", max - min)) { bigPortrait = null; Sfx.Request(Sfx.Kind.Back); }
        }
        TabBar(x0, x1, top - 14 * S);

        var y = top - 14 * S + 34 * S + 10 * S;
        HelpStrip(x0, x1, helpY, show == Show.Profile ? "View character info." : $"View character info: {CardPanel.ShowNames[(int)show]}.");

        // states where there's nothing to show yet
        string? message = null;
        if (Cfg.Ignored.Contains(key)) message = $"{name} is ignored. You won't see their Target bar or profile.";
        else if (prof == null) message = "Loading...";
        else if (!prof.Found) message = $"{name} isn't on the Commsphere network any more.";
        else if (prof.Card == null) message = $"{name} isn't using a profile.";
        else if (IsMatureHidden(key, prof.Card)) message = "This profile was flagged as mature, or contains words on your mature filter list.";
        if (message != null)
        {
            NameBar(x0, x1, y, null, null, name, world);
            using (Use(Menu))
                Text(new Vector2(x0 + 10 * S, y + 80 * S), message, Soft);
            if (Cfg.Ignored.Contains(key))
                Hints(new Vector2(x0, 0), max, ("I", "Stop ignoring", () => { Cfg.Ignored.Remove(key); Cfg.Save(); }));
            else if (prof?.Card != null && IsMatureHidden(key, prof.Card))
                Hints(new Vector2(x0, 0), max, ("S", "Show anyway", () => { Cfg.MatureAllowed.Add(key); Cfg.Save(); }));
            return;
        }

        var card = prof!.Card!;
        var status = prof.Status;
        ThemeSong.Shown(card.Id);
        var openPet = show == Show.Pets ? OpenPet(prof) : null;
        if (openPet != null)
            PetScreen(x0, x1, y, tabsY - 14 * S, openPet, prof);
        else
            y = NameBar(x0, x1, y, card, status, prof.Name, prof.World) + 10 * S;

        if (openPet != null) { }
        else if (show == Show.Profile)
            ProfileBody(x0, x1, y, tabsY - 14 * S, card, status, prof);
        else if (show == Show.Pets)
            PetList(x0, x1, SectionBar(x0, x1, y, "Pets"), prof);
        else if (show == Show.Equipment)
            EquipmentPage(x0, x1, y, tabsY - 14 * S, card, status, prof);
        else if (show == Show.Inventory)
            InventoryPage(x0, x1, SectionBar(x0, x1, y, "Inventory"), tabsY - 14 * S, prof);
        else
        {
            y = SectionBar(x0, x1, y, CardPanel.ShowNames[(int)show]);
            // the shared section pages, without their own name header, inside the space left
            var areaMin = new Vector2(x0 - 30 * S, y - 88 * S);
            var areaMax = new Vector2(x1 + 30 * S, tabsY - 10 * S);
            ImGui.PushClipRect(new Vector2(x0 - 10 * S, y), areaMax, true);
            CardPanel.NoHeader = true;
            try
            {
                CardPanel.Section(areaMin, areaMax, card, status, prof.Name, prof.World, show, key, prof.Pets);
            }
            finally
            {
                CardPanel.NoHeader = false;
                ImGui.PopClipRect();
            }
        }

        ChannelPopup(key);
        ReportPopup(prof);
        Hints(new Vector2(x0, 0), max,
            ("C", "Relationship", () => ImGui.OpenPopup("chanpop")),
            ("I", "Ignore", () => { Cfg.Ignored.Add(key); Cfg.Save(); }),
            ("M", Cfg.FlaggedMature.Contains(key) ? "Unflag mature" : "Flag mature", () =>
            {
                if (!Cfg.FlaggedMature.Remove(key)) { Cfg.FlaggedMature.Add(key); Cfg.MatureAllowed.Remove(key); }
                Cfg.Save();
            }),
            ("B", "Bond", () => { bondAsk = ""; ImGui.OpenPopup("bondpop"); }),
            ("T", "Thank", () => { thankText = ""; ImGui.OpenPopup("thankpop"); }),
            ("W", "Web link", () =>
            {
                ImGui.SetClipboardText(Plugin.Api.WebLink(prof.Name, prof.World));
                Ses.Note("Web link copied. Paste it in Discord or anywhere to share this profile.");
            }),
            ("L", "Link in chat", () =>
            {
                ImGui.SetClipboardText(ChatLinks.ProfileTag(card.DisplayName(prof.Name), prof.Name, prof.World));
                Ses.Note("Copied. Paste it into any chat line: Commsphere players can click it to open this profile.");
            }),
            ("R", "Report", () => ImGui.OpenPopup("reportpop")),
            ("F", "Refresh", () => Plugin.Cache.Forget()));
        ThankPopup(prof);
        BondPopup(prof);
        BigPortrait(min, max);
    }

    private string? bigPortrait;
    private string thankText = "";

    /// <summary>A thank-you note after a scene. They see it privately and can choose to show it on their profile.</summary>
    private void ThankPopup(PublicProfile prof)
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("thankpop"))
        {
            Options.VioletTitle($"Thank {prof.Card?.DisplayName(prof.Name) ?? prof.Name}");
            ImGui.TextColored(Soft, "For a good scene. Only they see it, unless they choose to show it on their profile.");
            ImGui.InputTextMultiline("##thanks", ref thankText, 300, new Vector2(460 * S, 80 * S));
            if (ImGui.Button("Send") && Ses.Current is { } c && thankText.Trim().Length >= 2)
            {
                var (cid, n, w, t) = (c.Id, prof.Name, prof.World, thankText.Trim());
                Ses.Act(api => api.Thank(cid, n, w, t), null, "Sent. That'll make their day.");
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    /// <summary>The picture, large, over the whole window. Click anywhere or press Esc to close it.</summary>
    private void BigPortrait(Vector2 min, Vector2 max)
    {
        if (bigPortrait == null) return;
        var dl = ImGui.GetForegroundDrawList();
        dl.AddRectFilled(min, max, U(0.01f, 0.03f, 0.1f, 0.82f));
        var tex = ImageCache.Get(bigPortrait);
        var room = (max - min) - new Vector2(120, 140) * S;
        var size = room;
        if (tex != null)
        {
            var aspect = (float)tex.Width / tex.Height;
            size = room.X / room.Y > aspect ? new Vector2(room.Y * aspect, room.Y) : new Vector2(room.X, room.X / aspect);
        }
        var p = (min + max) / 2 - size / 2;
        // silver bevel frame, like the small one
        dl.AddRectFilledMultiColor(p - new Vector2(7 * S), p + size + new Vector2(7 * S), U(0.95f, 0.97f, 1f, 1), U(0.6f, 0.66f, 0.78f, 1), U(0.92f, 0.95f, 1f, 1), U(0.6f, 0.66f, 0.78f, 1));
        if (tex != null) dl.AddImage(tex.Handle, p, p + size, Vector2.Zero, Vector2.One, U(1, 1, 1, 1));
        else dl.AddRectFilled(p, p + size, U(0.05f, 0.2f, 0.4f, 1));
        var hint = "Click anywhere or press Esc to close";
        using (Use(Small))
            dl.AddText(new Vector2((min.X + max.X) / 2 - Measure(hint).X / 2, p.Y + size.Y + 16 * S), U(Soft), hint);
    }

    private int pageStep;
    private bool leftHeld, rightHeld;
    private bool focusedLastFrame;

    /// <summary>
    /// Every game frame: while a profile is open and this window has focus, Left and Right turn its pages and
    /// are taken away from the game (so the camera doesn't turn). ImGui doesn't see these keys by itself.
    /// </summary>
    public void TakeKeys(Dalamud.Plugin.Services.IFramework _)
    {
        if (!IsOpen || !focusedLastFrame || !ProfileOpen || typingLastFrame)
        {
            leftHeld = rightHeld = false;
            return;
        }
        var keys = Plugin.Keys;
        var l = keys[Dalamud.Game.ClientState.Keys.VirtualKey.LEFT];
        var r = keys[Dalamud.Game.ClientState.Keys.VirtualKey.RIGHT];
        if (l) { if (!leftHeld) pageStep = -1; keys[Dalamud.Game.ClientState.Keys.VirtualKey.LEFT] = false; }
        if (r) { if (!rightHeld) pageStep = 1; keys[Dalamud.Game.ClientState.Keys.VirtualKey.RIGHT] = false; }
        leftHeld = l;
        rightHeld = r;
    }

    /// <summary>The navy help strip across the top: a small HELP tag, what this screen is, and the keys.</summary>
    private static float HelpStrip(float x0, float x1, float y, string text, string keys = "Left / Right  change page")
    {
        var h = 30 * S;
        DL.AddRectFilled(new Vector2(x0, y), new Vector2(x1, y + h), U(0.02f, 0.07f, 0.2f, 0.92f));
        DL.AddRect(new Vector2(x0, y), new Vector2(x1, y + h), U(BarEdge with { W = 0.6f }), 0, ImDrawFlags.None, 1.2f * S);
        // like the game: a small HELP tag sitting on the strip's top edge, the text inside it
        using (Use(Small))
        {
            var hs = Measure("HELP");
            DL.AddRectFilled(new Vector2(x0 + 8 * S, y - hs.Y * 0.55f), new Vector2(x0 + 16 * S + hs.X, y + hs.Y * 0.45f), U(0.02f, 0.07f, 0.2f, 1f));
            Text(new Vector2(x0 + 12 * S, y - hs.Y * 0.55f), "HELP", Gold);
            var kw = keys != "" ? Measure(keys).X + 24 * S : 0;
            if (keys != "") Text(new Vector2(x1 - 12 * S - Measure(keys).X, y + (h - Measure(keys).Y) / 2), keys, Soft);
            using (Use(Menu))
            {
                var t = Fit(text, x1 - x0 - 30 * S - kw);
                Text(new Vector2(x0 + 18 * S, y + (h - Measure(t).Y) / 2 + 2 * S), t, White);
            }
        }
        return y + h + 8 * S;
    }

    /// <summary>A blue menu bar with a bright edge, the building block of this screen.</summary>
    private static void BlueBar(Vector2 a, Vector2 b)
    {
        DL.AddRectFilledMultiColor(a, b, U(BarTop), U(BarTop with { W = 0.75f }), U(BarBottom with { W = 0.75f }), U(BarBottom));
        DL.AddRect(a, b, U(BarEdge), 0, ImDrawFlags.None, 1.4f * S);
        DL.AddLine(new Vector2(a.X + 2 * S, a.Y + 2 * S), new Vector2(b.X - 2 * S, a.Y + 2 * S), U(1, 1, 1, 0.35f), 1f);
    }

    /// <summary>The round black badge (where the game shows a level), holding the profile icon.</summary>
    private static void RoundBadge(Vector2 c, float r, Card? card)
    {
        DL.AddCircleFilled(c, r + 2 * S, U(0.55f, 0.6f, 0.7f, 1f), 32);
        DL.AddCircleFilled(c, r, U(0.02f, 0.02f, 0.04f, 1f), 32);
        if (card == null) return;
        var s = r * 1.3f;
        var p = c - new Vector2(s / 2);
        var own = card.Icon.StartsWith("/img/") ? ImageCache.Get(Plugin.Config.ServerUrl.Trim().TrimEnd('/') + card.Icon) : null;
        if (own != null) DL.AddImage(own.Handle, p, p + new Vector2(s), Vector2.Zero, Vector2.One, U(1, 1, 1, 1));
        else if (!card.Icon.StartsWith("/img/")) GameIcon(card.Characteristics.Icon, p, s);
    }

    /// <summary>
    /// The character-info bar, like the game's: a small lamp pressed into the bar (green In Character, red Out of
    /// Character, grey not online), the name, HP and MP, the level in the round badge, and Next (experience to the
    /// next level). The numbers are the real in-game ones when they're known, unless the profile sets its own.
    /// </summary>
    private static float NameBar(float x0, float x1, float y, Card? card, Status? status, string name, string world)
    {
        var h = 50 * S;
        var a = new Vector2(x0, y);
        var b = new Vector2(x1, y + h);
        // solid (not see-through) so the painted brush edge's blue matches it exactly: no seam where the picture starts
        DL.AddRectFilledMultiColor(a, b, U(BarTop with { W = 1f }), U(BarTop with { W = 1f }), U(BarBottom with { W = 1f }), U(BarBottom with { W = 1f }));
        DL.AddRect(a, b, U(BarEdge), 0, ImDrawFlags.None, 1.4f * S);
        DL.AddLine(new Vector2(a.X + 2 * S, a.Y + 2 * S), new Vector2(b.X - 2 * S, a.Y + 2 * S), U(1, 1, 1, 0.35f), 1f);
        var (hp, mp, lv, next) = BarNumbers(card, name, world);

        // the lamp
        var lc = new Vector2(x0 + 20 * S, y + h / 2);
        // red: an 18+ focused player; green: In Character; grey: Out of Character or not online
        var adult = card?.Misc.Adult == true;
        var lit = adult || status?.Ic == 1;
        var lamp = adult ? new Vector4(1f, 0.3f, 0.32f, 1f) : status?.Ic == 1 ? new Vector4(0.35f, 1f, 0.45f, 1f) : new Vector4(0.6f, 0.62f, 0.68f, 1f);
        if (lit) DL.AddCircleFilled(lc, 11 * S, U(lamp with { W = 0.22f }), 20);
        DL.AddCircleFilled(lc, 7.5f * S, U(0.02f, 0.05f, 0.15f, 0.95f), 20);                 // the socket
        DL.AddCircleFilled(lc, 5.5f * S, U(lamp), 20);
        DL.AddCircleFilled(lc - new Vector2(1.8f * S), 1.8f * S, U(1, 1, 1, lit ? 0.7f : 0.25f), 10);
        if (ImGui.IsMouseHoveringRect(lc - new Vector2(10 * S), lc + new Vector2(10 * S)))
            ImGui.SetTooltip((adult ? "18+ focused player. " : "") + (status == null ? "Not online" : status.Ic == 1 ? "In Character" : "Out of Character"));

        // laid out like the game's bar: the name on the blue part; a lighter plate from a slanted edge holding HP and MP;
        // the level badge; then Next, with "Next" on a dark band along the top and the number underneath
        var w = x1 - x0;
        var r = h * 0.58f;
        var nameEnd = x0 + w * 0.34f;
        var badgeX = x0 + w * 0.70f;
        var ink = new Vector4(0.06f, 0.08f, 0.2f, 1f);
        var lightTop = U(0.86f, 0.92f, 1f, 1f);
        var lightBot = U(0.58f, 0.7f, 0.9f, 1f);
        // the lighter plate, HP/MP through to the end; the blue ends over it in a painted dry-brush edge like the
        // game's (a picture: the blue with ragged, tapering strokes reaching into the light)
        // (the picture carries the light plate under its strokes, so the plate itself starts where the picture ends)
        var bw = (h - 4 * S) * 256f / 96f;
        DL.AddRectFilledMultiColor(new Vector2(nameEnd + bw * 0.55f - 2 * S, y + 2 * S), new Vector2(x1 - 2 * S, y + h - 2 * S), lightTop, lightTop, lightBot, lightBot);
        // (texture coordinates inset half a pixel: at the very edge the picture would blend with its opposite side
        // and draw a thin light line)
        DL.AddImage(BrushEdge, new Vector2(nameEnd - bw * 0.45f, y + 2 * S), new Vector2(nameEnd + bw * 0.55f, y + h - 2 * S),
            new Vector2(0.5f / 256f, 0.5f / 96f), new Vector2(1f - 0.5f / 256f, 1f - 0.5f / 96f), U(1, 1, 1, 1));
        // Next's dark band along the top, behind the badge to the end
        var band = h * 0.44f;
        DL.AddRectFilledMultiColor(new Vector2(badgeX, y + 2 * S), new Vector2(x1 - 2 * S, y + band), U(0.03f, 0.06f, 0.18f, 0.95f), U(0.06f, 0.1f, 0.26f, 0.95f), U(0.06f, 0.1f, 0.26f, 0.95f), U(0.03f, 0.06f, 0.18f, 0.95f));

        var display = card?.DisplayName(name) ?? name;
        var nx = x0 + 38 * S;
        using (Use(Blitz.Title))
        {
            var shown = Fit(display, nameEnd - (h - 4 * S) * 256f / 96f * 0.12f - nx);
            var ns = Measure(shown);
            Text(new Vector2(nx, y + (h - ns.Y) / 2), shown, card != null ? FromHex(card.Characteristics.NameColor, White) : White);
        }

        // HP and MP like the game's: the labels as big as the numbers, right up against them (HP over MP),
        // and the whole block clear of the brush strokes
        var hpCol = new Vector4(0.1f, 0.62f, 0.28f, 1f);
        var mpCol = new Vector4(0.55f, 0.22f, 0.8f, 1f);
        var clearX = nameEnd + (h - 4 * S) * 256f / 96f * 0.42f;   // where the strokes end
        using (Use(Menu))
        {
            var hpW = Measure(hp).X; var mpW = Measure(mp).X;
            var labW = Math.Max(Measure("HP").X, Measure("MP").X);
            var numR = clearX + labW + 14 * S + Math.Max(hpW, mpW);   // right after the tears, like the game
            foreach (var (i, label, val, col, vw) in new[] { (0, "HP", hp, hpCol, hpW), (1, "MP", mp, mpCol, mpW) })
            {
                var ly = y + 2 * S + i * (h / 2 - 2 * S);
                var nx0 = numR - vw;
                Text(new Vector2(nx0 - 8 * S - Measure(label).X, ly), label, col);   // with its shadow, like the game's
                Text(new Vector2(nx0, ly), val, ink, false);
            }
        }

        // Next: "Next" on the dark band, the number and XP below it, both right-aligned near the end
        using (Use(Small))
        {
            const string xp = "XP";
            var xw = Measure(xp).X;
            var right = x1 - 16 * S;
            Text(new Vector2(right - xw - 40 * S - Measure("Next").X, y + (band - Measure("Next").Y) / 2 + 1 * S), "Next", White);
            Text(new Vector2(right - xw, y + h - Measure(xp).Y - 5 * S), xp, Orange);   // with its shadow, so it reads on the light plate
            using (Use(Menu))
            {
                var v = Fit(next, right - xw - badgeX - r - 20 * S);
                var vs = Measure(v);
                Text(new Vector2(right - xw - 8 * S - vs.X, y + h - vs.Y - 2 * S), v, ink, false);
            }
        }

        // the level: "Lv" just before the badge, the number in the badge (drawn last, over the plate and band)
        var bc = new Vector2(badgeX, y + h / 2);
        using (Use(Small)) Text(new Vector2(bc.X - r - 6 * S - Measure("Lv").X, y + h - Measure("Lv").Y - 4 * S), "Lv", new Vector4(0.72f, 0.5f, 0.04f, 1f));
        DL.AddCircleFilled(bc, r + 2 * S, U(0.55f, 0.6f, 0.7f, 1f), 32);
        DL.AddCircleFilled(bc, r, U(0.02f, 0.02f, 0.04f, 1f), 32);
        DL.AddCircle(bc, r - 2 * S, U(1, 1, 1, 0.15f), 32, 1f);
        using (Use(Menu)) { var ls = Measure(lv); Text(bc - ls / 2, lv, White); }
        return y + h;
    }

    /// <summary>HP, MP, level and Next for the bar: the profile's own if it sets them, else the live in-game ones.</summary>
    private static (string Hp, string Mp, string Lv, string Next) BarNumbers(Card? card, string name, string world)
    {
        var c = card?.Characteristics;
        Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter? pc = null;
        var me = Plugin.Ot.LocalPlayer;
        var isMe = me != null && me.Name.TextValue == name && me.HomeWorld.Value.Name.ExtractText() == world;
        if (isMe) pc = me;
        else
            foreach (var o in Plugin.Ot)
                if (o is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter p && p.Name.TextValue == name && p.HomeWorld.Value.Name.ExtractText() == world) { pc = p; break; }
        static string Pair(string own) => own.Contains('/') ? own.Replace("/", "/ ").Replace("/  ", "/ ") : $"{own}/ {own}";
        var hp = c != null && c.Hp.Trim() != "" ? Pair(c.Hp.Trim()) : pc != null ? $"{pc.CurrentHp}/ {pc.MaxHp}" : "\u2014";
        var mp = c != null && c.Mp.Trim() != "" ? Pair(c.Mp.Trim()) : pc != null ? $"{pc.CurrentMp}/ {pc.MaxMp}" : "\u2014";
        var lv = c != null && c.Level.Trim() != "" ? c.Level.Trim() : pc != null ? pc.Level.ToString() : "\u2014";
        var next = c != null && c.Next.Trim() != "" ? c.Next.Trim() : isMe ? SelfNext(me!) : "\u2014";
        return (hp, mp, lv, next);
    }

    /// <summary>Your own experience to the next level, from the game.</summary>
    private static unsafe string SelfNext(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter me)
    {
        try
        {
            var ps = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance();
            if (ps == null) return "\u2014";
            var idx = me.ClassJob.Value.ExpArrayIndex;
            if (idx < 0) return "\u2014";
            var have = ps->ClassJobExperience[idx];
            var grow = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ParamGrow>().GetRowOrDefault(me.Level);
            if (grow == null || grow.Value.ExpToNext <= 0) return "\u2014";
            return Math.Max(0, grow.Value.ExpToNext - have).ToString();
        }
        catch { return "\u2014"; }
    }

    /// <summary>
    /// The title, beside the portrait and facing it: the profile icon as an emblem, the title in gold with the
    /// full title under it, and a gold rule that fades out to the right.
    /// </summary>
    private static void TitlePlate(float rx, float x1, float ry, float h, Card card, string world)
    {
        var c = card.Characteristics;
        var esz = h - 6 * S;
        var ep = new Vector2(rx, ry + 3 * S);
        var own = card.Icon.StartsWith("/img/") ? ImageCache.Get(Plugin.Config.ServerUrl.Trim().TrimEnd('/') + card.Icon) : null;
        DL.AddCircleFilled(ep + new Vector2(esz / 2), esz / 2 + 2 * S, U(0.55f, 0.6f, 0.7f, 1f), 28);
        DL.AddCircleFilled(ep + new Vector2(esz / 2), esz / 2, U(0.02f, 0.02f, 0.04f, 1f), 28);
        var isz = esz * 0.72f; var ip = ep + new Vector2((esz - isz) / 2);
        if (own != null) DL.AddImage(own.Handle, ip, ip + new Vector2(isz), Vector2.Zero, Vector2.One, U(1, 1, 1, 1));
        else if (!card.Icon.StartsWith("/img/")) GameIcon(c.Icon, ip, isz);
        var tx = rx + esz + 14 * S;
        var title = c.Title.Trim(); var full = c.FullTitle.Trim();
        if (title == "" && full == "") { title = world; }
        using (Use(Menu))
        {
            var t = Fit(title != "" ? title : full, x1 - tx - 10 * S);
            Text(new Vector2(tx, ry + (full != "" && title != "" ? 0 : (h - Measure(t).Y) / 2)), t, Gold);
        }
        if (full != "" && title != "")
            using (Use(Small)) Text(new Vector2(tx + 2 * S, ry + h - Measure(full).Y - 2 * S), Fit(full, x1 - tx - 10 * S), White with { W = 0.85f });
        DL.AddRectFilledMultiColor(new Vector2(tx, ry + h + 1 * S), new Vector2(x1, ry + h + 2.5f * S), U(Gold with { W = 0.8f }), U(Gold with { W = 0f }), U(Gold with { W = 0f }), U(Gold with { W = 0.8f }));
    }

    /// <summary>LIMIT (where the game shows Overdrive): three cells, lit up to the limit level; Disposition beside it.</summary>
    private static void LimitRow(float rx, float x1, float ry, float bh, Card card)
    {
        var c = card.Characteristics;
        var half = (x1 - rx - 12 * S) / 2;
        BlueBar(new Vector2(rx, ry), new Vector2(rx + half, ry + bh));
        using (Use(Small)) Text(new Vector2(rx + 12 * S, ry + 2 * S), "LIMIT", Orange);
        var lvl = Math.Clamp(c.Limit, 0, 3);
        var g0 = new Vector2(rx + 12 * S, ry + bh - 10 * S);
        var cellW = (half - 24 * S - 8 * S) / 3;
        for (var i = 0; i < 3; i++)
        {
            var a = new Vector2(g0.X + i * (cellW + 4 * S), g0.Y);
            var b = a + new Vector2(cellW, 5 * S);
            DL.AddRectFilled(a, b, U(0.02f, 0.05f, 0.12f, 0.9f));
            if (i < lvl) DL.AddRectFilledMultiColor(a, b, U(1f, 0.55f, 0.15f, 1f), U(1f, 0.8f, 0.3f, 1f), U(1f, 0.8f, 0.3f, 1f), U(1f, 0.55f, 0.15f, 1f));
        }
        using (Use(Menu))
        {
            var t = lvl == 0 ? "\u2014" : $"Lv {lvl}";
            Text(new Vector2(rx + half - 12 * S - Measure(t).X, ry + 1 * S), t, lvl == 0 ? Soft : White);
        }
        var mx = rx + half + 12 * S;
        BlueBar(new Vector2(mx, ry), new Vector2(x1, ry + bh));
        using (Use(Small)) Text(new Vector2(mx + 12 * S, ry + 4 * S), "Disposition", Gold);
        using (Use(Menu))
        {
            var d = c.Disposition.Trim() != "" ? c.Disposition.Trim() : "\u2014";
            d = Fit(d, x1 - mx - 130 * S);
            Text(new Vector2(x1 - 14 * S - Measure(d).X, ry + (bh - Measure(d).Y) / 2), d, c.Disposition.Trim() != "" ? White : Soft);
        }
    }

    /// <summary>A label on blue and a value on a gold-washed plate (Race, Job, Currently).</summary>
    private static void PlateRow(float rx, float x1, float ry, float bh, string label, string value, Vector4 col)
    {
        var lw = 110 * S;
        BlueBar(new Vector2(rx, ry), new Vector2(rx + lw, ry + bh));
        DL.AddRectFilledMultiColor(new Vector2(rx + lw + 6 * S, ry), new Vector2(x1, ry + bh),
            U(0.62f, 0.48f, 0.22f, 0.9f), U(0.62f, 0.48f, 0.22f, 0.35f), U(0.38f, 0.28f, 0.1f, 0.35f), U(0.38f, 0.28f, 0.1f, 0.9f));
        DL.AddRect(new Vector2(rx + lw + 6 * S, ry), new Vector2(x1, ry + bh), U(1f, 0.85f, 0.5f, 0.8f), 0, ImDrawFlags.None, 1.2f * S);
        using (Use(Menu))
        {
            Text(new Vector2(rx + 14 * S, ry + (bh - Measure(label).Y) / 2), label, White);
            var v = value.Trim() != "" ? value : "\u2014";
            Text(new Vector2(rx + lw + 20 * S, ry + (bh - Measure(v).Y) / 2), Fit(v, x1 - rx - lw - 34 * S), value.Trim() != "" ? col : Soft);
        }
    }

    /// <summary>The section title strip used on every page but Profile, with dots for which page this is.</summary>
    private float SectionBar(float x0, float x1, float y, string title)
    {
        var h = 34 * S;
        DL.AddRectFilled(new Vector2(x0, y), new Vector2(x1, y + h), U(0.02f, 0.07f, 0.2f, 0.9f));
        DL.AddRect(new Vector2(x0, y), new Vector2(x1, y + h), U(BarEdge with { W = 0.7f }), 0, ImDrawFlags.None, 1.2f * S);
        using (Use(Menu))
        {
            var ts = Measure(title);
            Text(new Vector2((x0 + x1) / 2 - ts.X / 2, y + (h - ts.Y) / 2), title, White);
            var n = CardPanel.ShowNames.Length;
            var dx = (x0 + x1) / 2 + ts.X / 2 + 20 * S;
            for (var i = 0; i < n; i++)
            {
                var c = new Vector2(dx + i * 14 * S, y + h / 2);
                if (i == (int)show) DL.AddCircleFilled(c, 4 * S, U(Gold), 12);
                else DL.AddCircle(c, 4 * S, U(Aqua with { W = 0.7f }), 12, 1.2f * S);
            }
        }
        return y + h + 12 * S;
    }

    /// <summary>The Profile page: portrait, the In Character bar and mode, race and job, then the stat pills.</summary>
    private void ProfileBody(float x0, float x1, float y, float bottom, Card card, Status status, PublicProfile prof)
    {
        var c = card.Characteristics;
        // like the game's info screen: a big face box, with the three rows beside it centred against it
        var bh = 34 * S;
        var gap = 12 * S;
        var ph = Math.Clamp((bottom - y) * 0.44f, 190 * S, 230 * S);
        var pw = ph * 0.8f;
        var pp = new Vector2(x0 + 6 * S, y + 4 * S);
        var url = ImageCache.PortraitUrl(status, card);
        CardPanel.Portrait(pp, new Vector2(pw, ph), url);
        // click the picture to see it bigger
        var (bigClick, bigHov) = Hit("##bigpic", pp, new Vector2(pw, ph));
        if (bigHov) { DL.AddRect(pp - new Vector2(6 * S), pp + new Vector2(pw, ph) + new Vector2(6 * S), U(Gold), 0, ImDrawFlags.None, 2f * S); ImGui.SetTooltip("Click to see it bigger"); }
        if (bigClick && url != "") { bigPortrait = url; Sfx.Request(Sfx.Kind.Open); }

        // beside the portrait, facing it: the title, then LIMIT and Disposition, Race, Job and Currently
        var rx = x0 + pw + 30 * S;
        var th = 40 * S;
        var rows = 4;
        var rgap = Math.Clamp((ph - th - 8 * S - rows * bh) / rows, 4 * S, 12 * S);
        var ry = y + 4 * S + Math.Max(0, (ph - (th + 8 * S + rows * bh + (rows - 1) * rgap)) / 2);
        TitlePlate(rx, x1, ry, th, card, prof.World);
        ry += th + 8 * S + rgap * 0.5f;
        LimitRow(rx, x1, ry, bh, card);
        ry += bh + rgap;
        PlateRow(rx, x1, ry, bh, "Race", c.Race, White);
        ry += bh + rgap;
        PlateRow(rx, x1, ry, bh, "Job", c.Job, c.JobColor != "" ? FromHex(c.JobColor, White) : White);
        ry += bh + rgap;
        PlateRow(rx, x1, ry, bh, "Currently", status.Currently, White);

        // a thick divider band, then the stats in a scrolling area below it (most of the screen)
        var divY = y + ph + 18 * S;
        DividerBand(x0, x1, divY);
        var childMin = new Vector2(x0 - 6 * S, divY + 14 * S);
        var childMax = new Vector2(x1 + 6 * S, bottom);
        if (childMax.Y - childMin.Y < 60 * S)
            return;

        var pills = new List<(string, string)>();
        void Add(string k, string v) { if (v.Trim() != "") pills.Add((k, v.Trim())); }
        Add("Age", c.Age);
        Add("Gender", c.Gender);
        Add("Pronouns", c.Pronouns);
        Add("Height", c.Height);
        Add("Build", c.Build);
        if (c.Heterochromia) { Add("Left eye", c.Eyes); Add("Right eye", c.EyesRight); }
        else Add("Eyes", c.Eyes);
        Add("Birthplace", c.Birthplace);
        Add("Residence", c.Residence);
        if (c.Relationship > 0 && c.Relationship < Labels.Relationship.Length) Add("Relationship", Labels.Relationship[c.Relationship]);
        var m = card.Misc;
        if (m.Proficiency > 0 && m.Proficiency < Labels.Proficiency.Length) Add("RP level", Labels.Proficiency[m.Proficiency]);
        foreach (var row in c.Rows) Add(row.Name, row.Value);

        ImGui.SetCursorScreenPos(childMin);
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##profstats", childMax - childMin))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var sx0 = childMin.X + 6 * S;
            var sx1 = childMin.X + ImGui.GetContentRegionAvail().X - 8 * S;
            var cy = ImGui.GetCursorScreenPos().Y + 6 * S;

            // their OOC note and teams, if any, as plain lines above the stats
            if (status.Ooc.Trim() != "")
            {
                using (Use(Small))
                {
                    Text(new Vector2(sx0, cy + 2 * S), "OOC", Gold);
                    ImGui.SetCursorScreenPos(new Vector2(sx0 + 42 * S, cy + 2 * S));
                    WrapAt(sx1);
                    UText(Soft, status.Ooc);
                    ImGui.PopTextWrapPos();
                    cy = Math.Max(cy + 24 * S, ImGui.GetItemRectMax().Y + 8 * S);
                }
            }
            if (prof.Teams.Count > 0)
            {
                TeamLine(prof, new Vector2(sx0 - 6 * S, 0), new Vector2(sx1, cy - 10 * S));
                cy += 30 * S;
            }

            // looking for RP, and conditions right now
            var auras = status.Auras.Where(a => a.Live).ToList();
            if (status.Lfrp || auras.Count > 0)
            {
                var ax = sx0;
                using (Use(Small))
                {
                    if (status.Lfrp)
                    {
                        const string lt = "LOOKING FOR RP";
                        var ls = Measure(lt);
                        DL.AddRectFilled(new Vector2(ax, cy), new Vector2(ax + ls.X + 16 * S, cy + 24 * S), U(0.1f, 0.4f, 0.14f, 0.95f), 10 * S);
                        Text(new Vector2(ax + 8 * S, cy + (24 * S - ls.Y) / 2), lt, Green, false);
                        ax += ls.X + 28 * S;
                    }
                    foreach (var a in auras)
                    {
                        var t = a.Name + (a.Left() != "" ? $"  {a.Left()}" : "");
                        var ts = Measure(t);
                        var iconW = a.Icon > 0 ? 22 * S : 0;
                        if (ax + ts.X + iconW + 20 * S > sx1) { ax = sx0; cy += 30 * S; }
                        var ca = new Vector2(ax, cy);
                        DL.AddRectFilled(ca, ca + new Vector2(ts.X + iconW + 16 * S, 24 * S), U(0.0f, 0.15f, 0.18f, 0.85f));
                        DL.AddRect(ca, ca + new Vector2(ts.X + iconW + 16 * S, 24 * S), U(FromHex(a.Color, Teal) with { W = 0.7f }), 0, ImDrawFlags.None, 1f * S);
                        if (a.Icon > 0) GameIcon(a.Icon, ca + new Vector2(6 * S, 2 * S), 20 * S);
                        Text(ca + new Vector2(8 * S + iconW, (24 * S - ts.Y) / 2), t, FromHex(a.Color, Teal), false);
                        if (a.Note != "" && ImGui.IsMouseHoveringRect(ca, ca + new Vector2(ts.X + iconW + 16 * S, 24 * S))) ImGui.SetTooltip(a.Note);
                        ax += ts.X + iconW + 28 * S;
                    }
                }
                cy += 36 * S;
            }

            // stat pills, two columns, filled down then across like the game's stat list
            var colW = (sx1 - sx0 - 28 * S) / 2;
            var pillH = 32 * S;
            var perCol = Math.Max(1, (int)Math.Ceiling(pills.Count / 2.0));
            for (var i = 0; i < pills.Count; i++)
            {
                var col = i / perCol;
                var row = i % perCol;
                StatPill(new Vector2(sx0 + col * (colW + 28 * S), cy + row * (pillH + 10 * S)), colW, pillH, pills[i].Item1, pills[i].Item2);
            }
            if (pills.Count == 0)
                using (Use(Small))
                    Text(new Vector2(sx0, cy), "No details filled in yet.", Soft);
            cy += Math.Max(1, perCol) * (pillH + 10 * S) + 10 * S;

            // stats: what they roll with. On your own profile a click rolls it
            var stats = c.ShownStats;
            if (stats.Count > 0)
            {
                cy = SubHeading(sx0, sx1, cy, "Stats");
                var own = Ses.Current is { } mc && mc.Name == prof.Name && mc.World == prof.World;
                // two columns, down the left then the right, like the game's
                var down = (stats.Count + 1) / 2;
                for (var i = 0; i < stats.Count; i++)
                {
                    var p = new Vector2(sx0 + i / down * (colW + 28 * S), cy + i % down * (pillH + 10 * S));
                    StatPill(p, colW, pillH, Fit(stats[i].Name.Trim(), colW * 0.62f), stats[i].Shown);
                    if (!own) continue;
                    var (roll, over) = Hit($"##stat{i}", p, new Vector2(colW, pillH));
                    if (over) { DL.AddRect(p, p + new Vector2(colW, pillH), U(Gold), 0, ImDrawFlags.None, 1.6f * S); ImGui.SetTooltip($"/roll {stats[i].Name.Trim()}   {stats[i].Expr}"); }
                    if (roll) RollCommand.Do(stats[i].Name);
                }
                cy += down * (pillH + 10 * S) + 10 * S;
            }

            // Blitzball: their team, position and record, and the next match
            var blitz = prof.Teams.Where(t => t.Kind == "blitzball").Take(3).ToList();
            if (blitz.Count > 0)
            {
                cy = SubHeading(sx0, sx1, cy, "Blitzball");
                foreach (var t in blitz)
                {
                    StatPill(new Vector2(sx0, cy), colW, pillH, Fit(t.Name, colW * 0.55f), t.Position == "" ? "On the roster" : TeamLabels.PositionName(t.Position));
                    StatPill(new Vector2(sx0 + colW + 28 * S, cy), colW, pillH, "Record", $"{t.Wins} - {t.Losses} - {t.Draws}");
                    cy += pillH + 10 * S;
                }
                if (prof.Match is { } nm)
                {
                    StatPill(new Vector2(sx0, cy), sx1 - sx0, pillH, "Next match", $"{nm.Home} vs {nm.Away}, {(nm.Status == "live" ? "playing now" : DateTimeOffset.FromUnixTimeMilliseconds(nm.Starts).ToLocalTime().ToString("ddd d MMM h:mm tt"))}");
                    cy += pillH + 10 * S;
                }
                cy += 10 * S;
            }

            // bonds: people who are something to them (both sides agreed)
            if (prof.Bonds.Count > 0)
            {
                cy = SubHeading(sx0, sx1, cy, "Bonds");
                for (var i = 0; i < prof.Bonds.Count; i++)
                {
                    var bd = prof.Bonds[i];
                    var p = new Vector2(sx0 + i % 2 * (colW + 28 * S), cy + i / 2 * (pillH + 10 * S));
                    StatPill(p, colW, pillH, Fit(bd.Label, colW * 0.5f), bd.Display);
                    var (go, over) = Hit($"##pbond{i}", p, new Vector2(colW, pillH));
                    if (over) DL.AddRect(p, p + new Vector2(colW, pillH), U(Gold), 0, ImDrawFlags.None, 1.6f * S);
                    if (go) { var back = profileReturn; ShowPlayer(bd.Name, bd.World); profileReturn = back; }
                }
                cy += (prof.Bonds.Count + 1) / 2 * (pillH + 10 * S) + 10 * S;
            }

            // personality meters
            var traits = c.Traits.Where(t => t.Left.Trim() != "" || t.Right.Trim() != "").ToList();
            if (traits.Count > 0)
            {
                cy = SubHeading(sx0, sx1, cy, "Personality");
                foreach (var t in traits)
                {
                    TraitMeter(sx0, sx1, cy, t);
                    cy += 36 * S;
                }
                cy += 8 * S;
            }

            // At a Glance: what people notice first, each with its icon
            var glances = card.Misc.Glances.Where(g => g.On && (g.Title.Trim() != "" || g.Text.Trim() != "")).ToList();
            if (glances.Count > 0)
            {
                cy = SubHeading(sx0, sx1, cy, "At a Glance");
                foreach (var g in glances)
                {
                    var ip = new Vector2(sx0 + 24 * S, cy);
                    DL.AddRectFilled(ip, ip + new Vector2(40 * S), U(0.1f, 0.35f, 0.55f, 1f), 4 * S);
                    GameIcon(g.Icon, ip, 40 * S);
                    DL.AddRect(ip, ip + new Vector2(40 * S), U(1, 1, 1, 0.3f), 4 * S);
                    using (Use(Menu)) Text(new Vector2(ip.X + 54 * S, cy), g.Title, Gold);
                    ImGui.SetCursorScreenPos(new Vector2(ip.X + 54 * S, cy + 26 * S));
                    WrapAt(sx1);
                    UText(White, g.Text);
                    ImGui.PopTextWrapPos();
                    cy = Math.Max(cy + 52 * S, ImGui.GetItemRectMax().Y + 12 * S);
                }
                cy += 6 * S;
            }

            // thank-you notes from people they've played with (the ones they chose to show)
            if (prof.Thanks.Count > 0)
            {
                cy = SubHeading(sx0, sx1, cy, "Thanks from others");
                foreach (var k in prof.Thanks)
                {
                    using (Use(Small)) Text(new Vector2(sx0 + 24 * S, cy), $"{k.From} @ {k.FromWorld}", Gold);
                    ImGui.SetCursorScreenPos(new Vector2(sx0 + 24 * S, cy + 20 * S));
                    WrapAt(sx1);
                    UText(White, "\u201C" + k.Text + "\u201D");
                    ImGui.PopTextWrapPos();
                    cy = ImGui.GetItemRectMax().Y + 12 * S;
                }
                cy += 6 * S;
            }

            ImGui.SetCursorScreenPos(new Vector2(sx0, cy));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();
        Options.PopFieldStyle();
    }

    // ---------- Equipment and Inventory: what they wear and what they carry openly ----------

    private string eqSel = "weapon";

    /// <summary>
    /// What they have equipped, laid out like the game's Equip screen: the portrait with the In Character bar
    /// and Mode beside it, then the Weapon and Armor rows; under the divider, the rest of their Equipment on
    /// the left and the Abilities of the picked piece on the right (purple bars, as in the game).
    /// Click a piece to see its abilities; click it again to look closer.
    /// </summary>
    private void EquipmentPage(float x0, float x1, float y, float bottom, Card card, Status status, PublicProfile prof)
    {
        var carried = Workshop.Carried(prof.Name, prof.World);
        var worn = carried == null ? new Dictionary<string, BagEntry>()
            : carried.Results.Where(e => e.Slot != "").GroupBy(e => e.Slot).ToDictionary(g => g.Key, g => g.First());
        if (!worn.ContainsKey(eqSel) && worn.Count > 0 && !worn.ContainsKey("weapon")) eqSel = Workshop.Slots.First(sl => worn.ContainsKey(sl.Key)).Key;

        // top: portrait, then three rows beside it
        var bh = 34 * S;
        var gap = 12 * S;
        var ph = Math.Clamp((bottom - y) * 0.36f, 130 * S, 190 * S);
        var pw = ph * 0.8f;
        var pp = new Vector2(x0 + 6 * S, y + 4 * S);
        CardPanel.Portrait(pp, new Vector2(pw, ph), ImageCache.PortraitUrl(status, card));
        var rx = x0 + pw + 30 * S;
        var ry = y + 4 * S + (ph - (bh * 3 + gap * 2)) / 2;
        LimitRow(rx, x1, ry, bh, card);
        ry += bh + gap;
        EquipRow(rx, x1, ry, bh, 110 * S, "weapon", "Weapon", worn, prof);
        ry += bh + gap;
        EquipRow(rx, x1, ry, bh, 110 * S, "body", "Armor", worn, prof);

        var divY = y + ph + 18 * S;
        DividerBand(x0, x1, divY);
        var top = divY + 22 * S;
        var colGap = 30 * S;
        var colW = (x1 - x0 - colGap) / 2;
        var lx0 = x0;
        var rx0 = x0 + colW + colGap;
        HeaderStrip(lx0, lx0 + colW, top, "Equipment");
        HeaderStrip(rx0, x1, top, "Abilities");
        var listTop = top + 40 * S;

        // left: everything but the weapon and armour
        var rest = Workshop.Slots.Where(sl => sl.Key != "weapon" && sl.Key != "body").ToArray();
        ImGui.SetCursorScreenPos(new Vector2(lx0, listTop));
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##eqlist", new Vector2(colW + 6 * S, MathF.Max(60 * S, bottom - listTop))))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var o = ImGui.GetCursorScreenPos();
            var rh = 30 * S;
            for (var i = 0; i < rest.Length; i++)
            {
                var label = rest[i].Label + (rest[i].Key == "ring2" ? " 2" : "");
                EquipRow(o.X, o.X + colW - 4 * S, o.Y + i * (rh + 6 * S), rh, 104 * S, rest[i].Key, label, worn, prof);
            }
            ImGui.SetCursorScreenPos(new Vector2(o.X, o.Y + rest.Length * (rh + 6 * S)));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();
        Options.PopFieldStyle();

        // right: what the picked piece does
        worn.TryGetValue(eqSel, out var sel);
        Abilities(rx0, x1, listTop, bottom, sel, carried == null ? "Loading..." : worn.Count == 0
            ? $"{card.DisplayName(prof.Name)} has nothing equipped."
            : $"Nothing in the {Workshop.SlotLabel(eqSel)} slot.");
    }

    /// <summary>One equipment row: the slot on blue, the piece on a gold-washed plate. Gold edge when it's the picked one.</summary>
    private void EquipRow(float x0, float x1, float y, float h, float lw, string key, string label, Dictionary<string, BagEntry> worn, PublicProfile prof)
    {
        worn.TryGetValue(key, out var e);
        var a = new Vector2(x0, y);
        var b = new Vector2(x1, y + h);
        var (clicked, hov) = Hit($"##eqrow{key}", a, b - a);
        BlueBar(a, new Vector2(x0 + lw, y + h));
        var va = new Vector2(x0 + lw + 6 * S, y);
        DL.AddRectFilledMultiColor(va, b, U(0.62f, 0.48f, 0.22f, 0.9f), U(0.62f, 0.48f, 0.22f, 0.35f), U(0.38f, 0.28f, 0.1f, 0.35f), U(0.38f, 0.28f, 0.1f, 0.9f));
        DL.AddRect(va, b, U(1f, 0.85f, 0.5f, 0.8f), 0, ImDrawFlags.None, 1.2f * S);
        if (eqSel == key || hov) DL.AddRect(a - new Vector2(3 * S), b + new Vector2(3 * S), U(eqSel == key ? Gold : Gold with { W = 0.5f }), 0, ImDrawFlags.None, 2f * S);
        using (Use(Menu))
        {
            Text(new Vector2(x0 + 14 * S, y + (h - Measure(label).Y) / 2), Fit(label, lw - 20 * S), White);
            var tx = va.X + 12 * S;
            if (e != null)
            {
                var isz = h - 10 * S;
                if (e.Item.Icon > 0) { GameIcon(e.Item.Icon, new Vector2(tx, y + 5 * S), isz); tx += isz + 8 * S; }
                var n = Fit(e.Item.Name, x1 - tx - 12 * S);
                Text(new Vector2(tx, y + (h - Measure(n).Y) / 2), n, Workshop.QualityColour(e.Item.Quality));
            }
            else
                Text(new Vector2(tx, y + (h - Measure("\u2014").Y) / 2), "\u2014", Soft);
        }
        if (hov && e != null) ImGui.SetTooltip(eqSel == key ? "Click to look closer." : "Click to see what it does.");
        if (!clicked) return;
        if (eqSel == key && e != null) { OpenTheirBag(prof.Name, prof.World, Page); theirOpen = e.Id; Sfx.Request(Sfx.Kind.Open); }
        else { eqSel = key; Sfx.Request(Sfx.Kind.Move); }
    }

    /// <summary>The dark title strips over the two columns ("Equipment", "Abilities"), fading at both ends.</summary>
    private static void HeaderStrip(float x0, float x1, float y, string title)
    {
        var h = 30 * S;
        var mid = U(0.01f, 0.02f, 0.06f, 0.92f);
        var edge = U(0.01f, 0.02f, 0.06f, 0.15f);
        var fade = 40 * S;
        DL.AddRectFilledMultiColor(new Vector2(x0, y), new Vector2(x0 + fade, y + h), edge, mid, mid, edge);
        DL.AddRectFilled(new Vector2(x0 + fade, y), new Vector2(x1 - fade, y + h), mid);
        DL.AddRectFilledMultiColor(new Vector2(x1 - fade, y), new Vector2(x1, y + h), mid, edge, edge, mid);
        DL.AddLine(new Vector2(x0, y + h), new Vector2(x1, y + h), U(BarEdge with { W = 0.35f }), 1f);
        using (Use(Menu))
        {
            var ts = Measure(title);
            Text(new Vector2((x0 + x1) / 2 - ts.X / 2, y + (h - ts.Y) / 2), title, White);
        }
    }

    /// <summary>What a piece of equipment does, as purple ability bars with a sphere mark, then its description.</summary>
    private static void Abilities(float x0, float x1, float y, float bottom, BagEntry? e, string empty)
    {
        if (e == null)
        {
            using (Use(Menu)) Text(new Vector2(x0 + 14 * S, y + 4 * S), empty, Soft);
            return;
        }
        var it = e.Item;
        var d = it.Data;
        var list = new List<string>();
        if (d.Aura is { } au && au.Name.Trim() != "") list.Add($"Grants {au.Name}" + (au.Minutes > 0 ? $" ({(au.Minutes >= 60 ? $"{au.Minutes / 60}h" : $"{au.Minutes}m")})" : ""));
        if (d.ClearAura.Trim() != "") list.Add($"Cures {d.ClearAura}");
        if (d.Dice.Trim() != "") list.Add($"Rolls {d.Dice}");
        if (d.Usable) list.Add(it.UseLabel);
        if (d.Category.Trim() != "") list.Add(d.Category);
        if (d.Value.Trim() != "") list.Add($"Worth {d.Value}");
        if (d.Weight.Trim() != "") list.Add($"Weight {d.Weight}");
        if (d.Unique) list.Add("Unique");
        if (list.Count == 0) list.Add("No special abilities");
        var rh = 30 * S;
        var cy = y;
        foreach (var t in list.Take(5))
        {
            if (cy + rh > bottom - 40 * S) break;
            var a = new Vector2(x0, cy);
            var b = new Vector2(x1, cy + rh);
            DL.AddRectFilledMultiColor(a, b, U(PillTop), U(PillTop with { W = 0.75f }), U(PillBottom with { W = 0.75f }), U(PillBottom));
            DL.AddRect(a, b, U(PillEdge), 0, ImDrawFlags.None, 1.2f * S);
            DL.AddLine(new Vector2(a.X + 2 * S, a.Y + 2 * S), new Vector2(b.X - 2 * S, a.Y + 2 * S), U(1, 1, 1, 0.3f), 1f);
            // the little sphere mark
            var c = new Vector2(a.X + 18 * S, cy + rh / 2);
            DL.AddCircleFilled(c, 8 * S, U(0.75f, 0.9f, 1f, 1f), 16);
            DL.AddCircle(c, 8 * S, U(0.2f, 0.3f, 0.6f, 1f), 16, 1.4f * S);
            DL.AddLine(c - new Vector2(5 * S, 0), c + new Vector2(5 * S, 0), U(0.2f, 0.3f, 0.6f, 1f), 1.6f * S);
            DL.AddLine(c - new Vector2(0, 5 * S), c + new Vector2(0, 5 * S), U(0.2f, 0.3f, 0.6f, 1f), 1.6f * S);
            using (Use(Menu))
                Text(new Vector2(a.X + 36 * S, cy + (rh - Measure(t).Y) / 2), Fit(t, x1 - a.X - 50 * S), White);
            cy += rh + 8 * S;
        }
        // the description, and who made it
        var desc = d.Description.Replace("\r", "").Trim();
        if (it.Maker != "") desc += (desc != "" ? "\n" : "") + $"Made by {it.Maker}";
        if (desc == "" || bottom - cy < 30 * S) return;
        ImGui.SetCursorScreenPos(new Vector2(x0 + 4 * S, cy + 4 * S));
        WrapAt(x1 - 4 * S);
        UText(Soft, desc.Length > 300 ? desc[..297] + "..." : desc);
        ImGui.PopTextWrapPos();
    }

    private int invTab;   // 0 items, 1 key items (documents and quests)

    /// <summary>
    /// What they carry openly, like the game's Items screen: Items and Key Items along the top, then the list
    /// in two columns with counts at the right, and the pointed-at item's description in the box below.
    /// Only the things they ticked "Show to others" on are here, unless they opened their whole bag.
    /// </summary>
    private void InventoryPage(float x0, float x1, float y, float bottom, PublicProfile prof)
    {
        var carried = Workshop.Carried(prof.Name, prof.World);
        if (carried == null) { using (Use(Menu)) Text(new Vector2(x0 + 10 * S, y), "Loading...", Soft); return; }
        var shown = carried.Results.Where(e => e.Shown).ToList();
        var items = shown.Where(e => e.Item.Kind == "item").ToList();
        var keys = shown.Where(e => e.Item.Kind != "item").ToList();

        // Items / Key Items, as gold-on-blue command words
        var tabH = 32 * S;
        BlueBar(new Vector2(x0, y), new Vector2(x1, y + tabH));
        using (Use(Menu))
        {
            var tx = x0 + 20 * S;
            foreach (var (i, label, n) in new[] { (0, "Items", items.Count), (1, "Key Items", keys.Count) })
            {
                var t = $"{label}  {n}";
                var ts = Measure(t);
                var a = new Vector2(tx - 8 * S, y + 3 * S);
                var (clicked, hov) = Hit($"##invtab{i}", a, new Vector2(ts.X + 16 * S, tabH - 6 * S));
                if (invTab == i) DL.AddRectFilled(new Vector2(tx, y + tabH - 6 * S), new Vector2(tx + ts.X, y + tabH - 4 * S), U(Gold with { W = Pulse }));
                if (hov) Cursor(new Vector2(tx - 22 * S, y + tabH / 2));
                Text(new Vector2(tx, y + (tabH - ts.Y) / 2), t, invTab == i ? White : hov ? Gold : LightAqua);
                if (clicked && invTab != i) { invTab = i; Sfx.Request(Sfx.Kind.Move); }
                tx += ts.X + 60 * S;
            }
            var note = carried.Open ? "Their whole bag" : "Only what they show";
            using (Use(Small))
                Text(new Vector2(x1 - 14 * S - Measure(note).X, y + (tabH - Measure(note).Y) / 2), note, Soft);
        }
        y += tabH + 12 * S;

        var list = invTab == 0 ? items : keys;
        var boxH = 96 * S;
        var listBottom = bottom - boxH - 10 * S;
        BagEntry? hovered = null;
        if (list.Count == 0)
            using (Use(Menu))
                Text(new Vector2(x0 + 12 * S, y + 6 * S), invTab == 0 ? "Nothing on show." : "No key items on show.", Soft);
        else
        {
            ImGui.SetCursorScreenPos(new Vector2(x0 - 6 * S, y));
            Options.PushFieldStyle();
            if (ImGui.BeginChild("##theirinv", new Vector2(x1 - x0 + 12 * S, MathF.Max(60 * S, listBottom - y))))
            {
                ImGui.SetWindowFontScale(Blitz.Fs);
                var o = ImGui.GetCursorScreenPos();
                var cw = (x1 - x0 - 30 * S) / 2;
                var rh = 40 * S;
                for (var i = 0; i < list.Count; i++)
                {
                    var e = list[i];
                    var a = new Vector2(o.X + 6 * S + (i % 2) * (cw + 18 * S), o.Y + (i / 2) * rh);
                    var b = a + new Vector2(cw, rh - 4 * S);
                    var (clicked, hov) = Hit($"##inv{e.Id}", a, b - a);
                    ItemRow(a, b, e.Item, e.Count, hov, false, e.Slot != "");
                    if (hov) hovered = e;
                    if (clicked) { OpenTheirBag(prof.Name, prof.World, Page); theirOpen = e.Id; Sfx.Request(Sfx.Kind.Open); }
                }
                ImGui.SetCursorScreenPos(new Vector2(o.X, o.Y + (list.Count + 1) / 2 * rh));
                ImGui.Dummy(new Vector2(1, 1));
            }
            ImGui.EndChild();
            Options.PopFieldStyle();
        }
        DetailBox(x0, x1, listBottom + 10 * S, bottom, hovered,
            shown.Count == 0 ? $"{prof.Card?.DisplayName(prof.Name) ?? prof.Name} isn't showing anything they carry." : "Point at something to read about it. Click to look closer.");
    }

    /// <summary>The description box under Equipment and Inventory: the pointed-at item, or a hint.</summary>
    private static void DetailBox(float x0, float x1, float y, float bottom, BagEntry? e, string hint)
    {
        if (bottom - y < 40 * S) return;
        var a = new Vector2(x0, y);
        var b = new Vector2(x1, bottom);
        DL.AddRectFilled(a, b, U(0.02f, 0.07f, 0.2f, 0.88f));
        DL.AddRect(a, b, U(BarEdge with { W = 0.6f }), 0, ImDrawFlags.None, 1.2f * S);
        if (e == null)
        {
            using (Use(Menu)) Text(new Vector2(x0 + 16 * S, y + 12 * S), hint, Soft);
            return;
        }
        var it = e.Item;
        var isz = MathF.Min(52 * S, bottom - y - 20 * S);
        var ip = new Vector2(x0 + 14 * S, y + 10 * S);
        DL.AddRectFilled(ip - new Vector2(1 * S), ip + new Vector2(isz + 1 * S), U(0.6f, 0.85f, 1f, 0.5f));
        if (it.Icon > 0) GameIcon(it.Icon, ip, isz);
        var tx = ip.X + isz + 14 * S;
        using (Use(Menu))
        {
            Text(new Vector2(tx, y + 8 * S), Fit(it.Name, x1 - tx - 200 * S), Workshop.QualityColour(it.Quality));
            var tags = string.Join("  \u00B7  ", new[] { e.Slot != "" ? $"Equipped: {Workshop.SlotLabel(e.Slot)}" : "", it.Data.Category, it.Maker != "" ? $"Made by {it.Maker}" : "" }.Where(t => t.Trim() != ""));
            using (Use(Small))
                if (tags != "") Text(new Vector2(x1 - 14 * S - Measure(Fit(tags, 360 * S)).X, y + 12 * S), Fit(tags, 360 * S), Teal);
        }
        var d = it.Data.Description.Replace("\r", "").Replace("\n", " ").Trim();
        if (d == "") d = it.IsDoc ? "A document. What it says stays private to them." : it.IsQuest ? "A quest they're on." : "No description.";
        ImGui.SetCursorScreenPos(new Vector2(tx, y + 38 * S));
        WrapAt(x1 - 16 * S);
        UText(White, d.Length > 260 ? d[..257] + "..." : d);
        ImGui.PopTextWrapPos();
    }

    /// <summary>The In Character bar (where the game has the Overdrive gauge) and Mode, side by side.</summary>
    private static void StatusModeRow(float rx, float x1, float ry, float bh, Status status)
    {
        var rw = x1 - rx;
        var half = (rw - 12 * S) / 2;
        var ic = status.Ic == 1;
        BlueBar(new Vector2(rx, ry), new Vector2(rx + half, ry + bh));
        using (Use(Small))
            Text(new Vector2(rx + 12 * S, ry + 2 * S), "STATUS", Gold);
        var g0 = new Vector2(rx + 12 * S, ry + bh - 9 * S);
        var g1 = new Vector2(rx + half - 12 * S, ry + bh - 5 * S);
        DL.AddRectFilled(g0, g1, U(0.02f, 0.05f, 0.12f, 0.9f));
        DL.AddRectFilled(g0, new Vector2(ic ? g1.X : g0.X + (g1.X - g0.X) * 0.25f, g1.Y), U(ic ? Green : new Vector4(0.6f, 0.62f, 0.68f, 1f)));
        using (Use(Menu))
        {
            var st = ic ? "In Character" : "Out of Character";
            Text(new Vector2(rx + half - 12 * S - Measure(st).X, ry + 1 * S), st, ic ? Green : Soft);
        }
        var mx = rx + half + 12 * S;
        BlueBar(new Vector2(mx, ry), new Vector2(x1, ry + bh));
        using (Use(Small))
            Text(new Vector2(mx + 12 * S, ry + 4 * S), "Mode", Gold);
        using (Use(Menu))
        {
            var mode = status.Pstatus > 0 && status.Pstatus < Labels.PlayerStatus.Length ? Labels.PlayerStatus[status.Pstatus] : "Available";
            Text(new Vector2(x1 - 14 * S - Measure(mode).X, ry + (bh - Measure(mode).Y) / 2), mode, White);
        }
    }

    /// <summary>The thick blue band that splits the top of the screen from the stats, as on the game's info screen.</summary>
    private static void DividerBand(float x0, float x1, float y)
    {
        var a = new Vector2(x0 - 6 * S, y);
        var b = new Vector2(x1 + 6 * S, y + 10 * S);
        DL.AddRectFilledMultiColor(a, b, U(BarTop), U(BarTop), U(BarBottom), U(BarBottom));
        DL.AddLine(a, new Vector2(b.X, a.Y), U(BarEdge), 1.5f * S);
        DL.AddLine(new Vector2(a.X, b.Y), b, U(BarEdge with { W = 0.5f }), 1f);
    }

    /// <summary>A small centred heading bar inside the stats area.</summary>
    private static float SubHeading(float x0, float x1, float y, string title)
    {
        var h = 28 * S;
        DL.AddRectFilled(new Vector2(x0, y), new Vector2(x1, y + h), U(0.02f, 0.07f, 0.2f, 0.85f));
        DL.AddRect(new Vector2(x0, y), new Vector2(x1, y + h), U(BarEdge with { W = 0.6f }), 0, ImDrawFlags.None, 1.2f * S);
        using (Use(Menu))
        {
            var ts = Measure(title);
            Text(new Vector2((x0 + x1) / 2 - ts.X / 2, y + (h - ts.Y) / 2), title, Gold);
        }
        return y + h + 12 * S;
    }

    /// <summary>
    /// A personality meter: the two sides' names at either end and a gauge between them, filled from each
    /// end in that side's colour up to where the character sits, with a diamond marking the spot.
    /// </summary>
    private static void TraitMeter(float x0, float x1, float y, Trait t)
    {
        var labelW = 170 * S;
        var lc = FromHex(t.LeftColor, Orange);
        var rc = FromHex(t.RightColor, Aqua);
        var leftWins = t.Value > 10;
        var rightWins = t.Value < 10;
        using (Use(Menu))
        {
            var l = Fit(t.Left, labelW - 30 * S);
            var r = Fit(t.Right, labelW - 30 * S);
            Text(new Vector2(x0 + labelW - Measure(l).X - 26 * S, y), l, leftWins ? lc : Soft);
            Text(new Vector2(x1 - labelW + 26 * S, y), r, rightWins ? rc : Soft);
        }
        GameIcon(t.LeftIcon, new Vector2(x0 + labelW - 22 * S, y), 20 * S);
        GameIcon(t.RightIcon, new Vector2(x1 - labelW + 2 * S, y), 20 * S);

        var g0 = new Vector2(x0 + labelW + 6 * S, y + 4 * S);
        var g1 = new Vector2(x1 - labelW - 6 * S, y + 20 * S);
        var mid = g0.X + (g1.X - g0.X) * Math.Clamp(t.Value, 0, 20) / 20f;   // Value counts toward the left side
        DL.AddRectFilled(g0, g1, U(0.02f, 0.03f, 0.08f, 1f), 8 * S);
        DL.AddRectFilled(g0 + new Vector2(2 * S), new Vector2(mid, g1.Y - 2 * S), U(lc with { W = 0.9f }), 6 * S);
        DL.AddRectFilled(new Vector2(mid, g0.Y + 2 * S), g1 - new Vector2(2 * S), U(rc with { W = 0.9f }), 6 * S);
        DL.AddLine(new Vector2(g0.X + 4 * S, g0.Y + 4 * S), new Vector2(g1.X - 4 * S, g0.Y + 4 * S), U(1, 1, 1, 0.25f), 1f);
        DL.AddRect(g0, g1, U(0.55f, 0.6f, 0.7f, 1f), 8 * S, ImDrawFlags.None, 1.5f * S);
        Diamond(new Vector2(mid, (g0.Y + g1.Y) / 2), 6, White);
    }

    /// <summary>A purple stat pill: label on the left, the value in a black capsule at the right end.</summary>
    private static void StatPill(Vector2 p, float w, float h, string label, string value)
    {
        var b = p + new Vector2(w, h);
        DL.AddRectFilledMultiColor(p, b, U(PillTop), U(PillTop with { W = 0.7f }), U(PillBottom with { W = 0.7f }), U(PillBottom));
        DL.AddRect(p, b, U(PillEdge), 0, ImDrawFlags.None, 1.2f * S);
        DL.AddLine(new Vector2(p.X + 2 * S, p.Y + 2 * S), new Vector2(b.X - 2 * S, p.Y + 2 * S), U(1, 1, 1, 0.3f), 1f);
        using (Use(Menu))
        {
            Text(new Vector2(p.X + 14 * S, p.Y + (h - Measure(label).Y) / 2), label, White);
            var labelW = Measure(label).X + 30 * S;
            var maxCap = w - labelW - 6 * S;
            var v = Fit(value, maxCap - 24 * S);
            var vs = Measure(v);
            var capW = Math.Min(maxCap, Math.Max(h * 1.4f, vs.X + 24 * S));
            var c0 = new Vector2(b.X - capW + 4 * S, p.Y - 3 * S);
            var c1 = new Vector2(b.X + 4 * S, b.Y + 3 * S);
            DL.AddRectFilled(c0, c1, U(0.02f, 0.02f, 0.04f, 1f), (c1.Y - c0.Y) / 2);
            DL.AddRect(c0, c1, U(0.55f, 0.6f, 0.7f, 1f), (c1.Y - c0.Y) / 2, ImDrawFlags.None, 1.5f * S);
            Text(new Vector2((c0.X + c1.X) / 2 - vs.X / 2, (c0.Y + c1.Y) / 2 - vs.Y / 2), v, White);
        }
    }

    /// <summary>The section tabs along the bottom; the open one is gold.</summary>
    private void TabBar(float x0, float x1, float y)
    {
        var h = 34 * S;
        BlueBar(new Vector2(x0, y), new Vector2(x1, y + h));
        var n = CardPanel.ShowNames.Length;
        var w = (x1 - x0 - 16 * S) / n;
        using (Use(Menu))
        {
            for (var i = 0; i < n; i++)
            {
                var a = new Vector2(x0 + 8 * S + i * w, y + 5 * S);
                var b = a + new Vector2(w - 6 * S, h - 10 * S);
                var (clicked, hov) = Hit($"##ptab{i}", a, b - a);
                var sel = (int)show == i;
                if (sel)
                {
                    DL.AddRectFilled(a, b, U(Gold));
                    DL.AddRect(a, b, U(1f, 0.95f, 0.7f, 1f), 0, ImDrawFlags.None, 1.2f * S);
                }
                else if (hov)
                    DL.AddRect(a, b, U(Gold), 0, ImDrawFlags.None, 1.4f * S);
                var t = Fit(CardPanel.ShowNames[i], w - 14 * S);
                var ts = Measure(t);
                Text(new Vector2((a.X + b.X) / 2 - ts.X / 2, (a.Y + b.Y) / 2 - ts.Y / 2), t, sel ? new Vector4(0.25f, 0.14f, 0.02f, 1f) : White);
                if (clicked && !sel)
                {
                    show = (Show)i;
                    petOpen = null;
                    CardPanel.PetFocus = null;
                    Sfx.Request(Sfx.Kind.Move);
                }
            }
        }
    }

    // ---------- Pets: each pet gets the same full-size treatment as a person ----------

    private string? petOpen;
    private string lastProfileKey = "";

    /// <summary>The pet whose own screen is open: one clicked in the list, or one opened from the world.</summary>
    private Pet? OpenPet(PublicProfile prof)
    {
        if (CardPanel.PetFocus != null) { petOpen = CardPanel.PetFocus; CardPanel.PetFocus = null; }
        return petOpen == null ? null : prof.Pets.FirstOrDefault(p => p.Id == petOpen && !p.Hidden);
    }

    /// <summary>Their pets as bars, like the party list: click one for its own screen.</summary>
    private void PetList(float x0, float x1, float y, PublicProfile prof)
    {
        var pets = prof.Pets.Where(p => !p.Hidden).ToList();
        if (pets.Count == 0)
        {
            using (Use(Menu)) Text(new Vector2(x0 + 6 * S, y + 6 * S), "No pet profiles.", Soft);
            return;
        }
        var h = 64 * S;
        foreach (var p in pets)
        {
            var a = new Vector2(x0, y);
            var b = new Vector2(x1, y + h);
            var (clicked, hov) = Hit($"##pet{p.Id}", a, b - a);
            BlueBar(a, b);
            if (hov) { DL.AddRect(a, b, U(Gold), 0, ImDrawFlags.None, 2f * S); Cursor(new Vector2(x0 - 6 * S, y + h / 2)); }
            var face = h - 14 * S;
            var fp = new Vector2(x0 + 40 * S, y + 7 * S);
            DL.AddRectFilled(fp - new Vector2(2 * S), fp + new Vector2(face + 2 * S), U(0.85f, 0.9f, 1f, 1f));
            DL.AddRectFilled(fp, fp + new Vector2(face), U(0.05f, 0.2f, 0.4f, 1));
            GameIcon(PetView.Icon(p), fp, face);
            using (Use(Blitz.Title))
                Text(new Vector2(fp.X + face + 16 * S, y + (h - Measure(PetView.DisplayName(p)).Y) / 2), Fit(PetView.DisplayName(p), (x1 - x0) * 0.45f), FromHex(p.Data.Color, White));
            using (Use(Small))
            {
                var l1 = string.Join(" \u00B7 ", new[] { PetView.TitleOf(p), PetView.KindLine(p) }.Where(t => t != ""));
                var l2 = PetView.KindName(p.Kind) + (PetView.GameName(p) is { Length: > 0 } g ? $"  \u00B7  {g}" : "");
                Text(new Vector2(x1 - 16 * S - Measure(l1).X, y + 12 * S), l1, Aqua);
                Text(new Vector2(x1 - 16 * S - Measure(l2).X, y + 34 * S), l2, Soft);
            }
            if (clicked) { petOpen = p.Id; Sfx.Request(Sfx.Kind.Open); }
            y += h + 8 * S;
        }
        using (Use(Small))
            Text(new Vector2(x0 + 6 * S, y + 4 * S), "Click a pet to open its profile.", Soft);
    }

    /// <summary>
    /// One pet's own screen, the same shape as a person's: its name bar, a big picture box with its kind,
    /// species and owner beside it, the divider, then its stats, At a Glance and About scrolling below.
    /// </summary>
    private void PetScreen(float x0, float x1, float y, float bottom, Pet pet, PublicProfile prof)
    {
        // name bar: name on the left, title and species stacked against the badge, kind and game name on the right
        var h = 50 * S;
        BlueBar(new Vector2(x0, y), new Vector2(x1, y + h));
        var r = h * 0.62f;
        var badgeX = x0 + (x1 - x0) * 0.6f;
        var boxA = new Vector2(badgeX + r * 0.4f, y + 6 * S);
        var boxB = new Vector2(x1 - 6 * S, y + h - 6 * S);
        DL.AddRectFilledMultiColor(boxA, boxB, U(0.02f, 0.08f, 0.25f, 0.75f), U(0.04f, 0.14f, 0.38f, 0.55f), U(0.04f, 0.14f, 0.38f, 0.55f), U(0.02f, 0.08f, 0.25f, 0.75f));
        DL.AddRect(boxA, boxB, U(BarEdge with { W = 0.55f }), 0, ImDrawFlags.None, 1f);
        using (Use(Small)) Text(new Vector2(badgeX + r + 12 * S, boxA.Y + 1 * S), PetView.KindName(pet.Kind), Gold);
        using (Use(Menu))
        {
            var g = Fit(PetView.GameName(pet) is { Length: > 0 } gn ? gn : "\u2014", boxB.X - badgeX - r - 26 * S);
            Text(new Vector2(boxB.X - 10 * S - Measure(g).X, boxB.Y - Measure(g).Y - 1 * S), g, White);
        }
        using (Use(Blitz.Title))
        {
            var n = Fit(PetView.DisplayName(pet), (badgeX - x0) * 0.5f);
            Text(new Vector2(x0 + 16 * S, y + (h - Measure(n).Y) / 2), n, FromHex(pet.Data.Color, White));
        }
        using (Use(Small))
        {
            var lines = new[] { PetView.TitleOf(pet), PetView.KindLine(pet) }.Where(l => l != "").ToArray();
            for (var i = 0; i < lines.Length; i++)
            {
                var l = Fit(lines[i], (badgeX - x0) * 0.35f);
                var ly = lines.Length == 1 ? y + (h - Measure(l).Y) / 2 : y + 6 * S + i * (h - 12 * S - Measure(l).Y);
                Text(new Vector2(badgeX - r - 14 * S - Measure(l).X, ly), l, i == 0 ? White : Aqua);
            }
        }
        var bc = new Vector2(badgeX, y + h / 2);
        DL.AddCircleFilled(bc, r + 2 * S, U(0.55f, 0.6f, 0.7f, 1f), 32);
        DL.AddCircleFilled(bc, r, U(0.02f, 0.02f, 0.04f, 1f), 32);
        GameIcon(PetView.Icon(pet), bc - new Vector2(r * 0.65f), r * 1.3f);
        y += h + 10 * S;

        // big picture box and three rows beside it, as on a person's screen
        var bh = 34 * S;
        var gap = 12 * S;
        var ph = Math.Clamp((bottom - y) * 0.36f, 130 * S, 180 * S);
        var pp = new Vector2(x0 + 6 * S, y + 4 * S);
        DL.AddRectFilledMultiColor(pp - new Vector2(5 * S), pp + new Vector2(ph) + new Vector2(5 * S), U(0.95f, 0.97f, 1f, 1), U(0.6f, 0.66f, 0.78f, 1), U(0.92f, 0.95f, 1f, 1), U(0.6f, 0.66f, 0.78f, 1));
        DL.AddRectFilledMultiColor(pp, pp + new Vector2(ph), U(0.1f, 0.45f, 0.78f, 1), U(0.1f, 0.45f, 0.78f, 1), U(0.02f, 0.12f, 0.32f, 1), U(0.02f, 0.12f, 0.32f, 1));
        GameIcon(PetView.Icon(pet), pp + new Vector2(ph * 0.08f), ph * 0.84f);
        var rx = x0 + ph + 30 * S;
        var ry = y + 4 * S + (ph - (bh * 3 + gap * 2)) / 2;
        var owner = prof.Card?.DisplayName(prof.Name) ?? prof.Name;
        foreach (var (label, value) in new[] { ("Kind", PetView.KindName(pet.Kind)), ("Species", PetView.KindLine(pet)), ("Owner", owner) })
        {
            var lw = 110 * S;
            BlueBar(new Vector2(rx, ry), new Vector2(rx + lw, ry + bh));
            DL.AddRectFilledMultiColor(new Vector2(rx + lw + 6 * S, ry), new Vector2(x1, ry + bh),
                U(0.62f, 0.48f, 0.22f, 0.9f), U(0.62f, 0.48f, 0.22f, 0.35f), U(0.38f, 0.28f, 0.1f, 0.35f), U(0.38f, 0.28f, 0.1f, 0.9f));
            DL.AddRect(new Vector2(rx + lw + 6 * S, ry), new Vector2(x1, ry + bh), U(1f, 0.85f, 0.5f, 0.8f), 0, ImDrawFlags.None, 1.2f * S);
            using (Use(Menu))
            {
                Text(new Vector2(rx + 14 * S, ry + (bh - Measure(label).Y) / 2), label, White);
                var v = value != "" ? value : "\u2014";
                Text(new Vector2(rx + lw + 20 * S, ry + (bh - Measure(v).Y) / 2), Fit(v, x1 - rx - lw - 34 * S), White);
            }
            ry += bh + gap;
        }
        var divY = y + ph + 18 * S;
        DividerBand(x0, x1, divY);

        // everything else scrolls: stat pills, At a Glance, About
        var childMin = new Vector2(x0 - 6 * S, divY + 14 * S);
        var childMax = new Vector2(x1 + 6 * S, bottom);
        if (childMax.Y - childMin.Y < 60 * S) return;
        ImGui.SetCursorScreenPos(childMin);
        Options.PushFieldStyle();
        if (ImGui.BeginChild("##petbody", childMax - childMin))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            var sx0 = childMin.X + 6 * S;
            var sx1 = childMin.X + ImGui.GetContentRegionAvail().X - 8 * S;
            var cy = ImGui.GetCursorScreenPos().Y + 6 * S;

            var pills = PetView.Facts(pet).Select(f => (f.Label, f.Value)).ToList();
            foreach (var row in pet.Data.Rows.Where(row => row.Name.Trim() != "" && row.Value.Trim() != ""))
                pills.Add((row.Name.Trim(), row.Value.Trim()));
            var colW = (sx1 - sx0 - 28 * S) / 2;
            var pillH = 32 * S;
            var perCol = Math.Max(1, (int)Math.Ceiling(pills.Count / 2.0));
            for (var i = 0; i < pills.Count; i++)
                StatPill(new Vector2(sx0 + i / perCol * (colW + 28 * S), cy + i % perCol * (pillH + 10 * S)), colW, pillH, Titled(pills[i].Item1), pills[i].Item2);
            if (pills.Count > 0) cy += perCol * (pillH + 10 * S) + 10 * S;

            var glances = PetView.ShownGlances(pet);
            if (glances.Count > 0)
            {
                cy = SubHeading(sx0, sx1, cy, "At a Glance");
                foreach (var gl in glances)
                {
                    var gp = new Vector2(sx0, cy);
                    var gs = 44 * S;
                    DL.AddRectFilled(gp, gp + new Vector2(gs), U(0.1f, 0.35f, 0.55f, 1f), 4 * S);
                    GameIcon(gl.Icon, gp, gs);
                    DL.AddRect(gp, gp + new Vector2(gs), U(1, 1, 1, 0.3f), 4 * S);
                    using (Use(Menu)) Text(new Vector2(sx0 + gs + 14 * S, cy), gl.Title, Gold);
                    ImGui.SetCursorScreenPos(new Vector2(sx0 + gs + 14 * S, cy + 28 * S));
                    WrapAt(sx1);
                    ImGui.SetWindowFontScale(Blitz.Fs * Cfg.ReadingScale);
                    UText(White, gl.Text);
                    ImGui.SetWindowFontScale(Blitz.Fs);
                    ImGui.PopTextWrapPos();
                    cy = Math.Max(cy + gs + 14 * S, ImGui.GetItemRectMax().Y + 14 * S);
                }
            }

            if (pet.Data.About.Trim() != "")
            {
                cy = SubHeading(sx0, sx1, cy, "About");
                ImGui.SetCursorScreenPos(new Vector2(sx0 + 4 * S, cy));
                WrapAt(sx1);
                ImGui.SetWindowFontScale(Blitz.Fs * Cfg.ReadingScale);
                Markup(pet.Data.About, White);
                ImGui.SetWindowFontScale(Blitz.Fs);
                ImGui.PopTextWrapPos();
                cy = ImGui.GetCursorScreenPos().Y + 10 * S;
            }
            ImGui.SetCursorScreenPos(new Vector2(sx0, cy));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImGui.EndChild();
        Options.PopFieldStyle();
    }

    // "AGE" -> "Age", for labels that come in capitals
    private static string Titled(string s) => s switch
    {
        "TEMPER" => "Temperament",
        "FOOD" => "Favourite food",
        _ when s.Length > 1 && s.All(ch => !char.IsLetter(ch) || char.IsUpper(ch)) => char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant(),
        _ => s,
    };
}
