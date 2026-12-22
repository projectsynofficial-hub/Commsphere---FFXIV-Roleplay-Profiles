using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Home: your party, laid out like the game's main menu. You're the gold-edged bar on top, with your In or
/// Out of Character badge (click it to switch) and your Currently line (click to edit). Party members are
/// under you; with no party, Commsphere players near you fill the space instead. Click a bar to pick it,
/// click it again to open their profile. The command box on the right is for whoever's picked, and says
/// whose commands they are: yours (Items, Quests, Status...) or theirs (their Items, Status, Give item...).
/// </summary>
public sealed partial class MainWindow
{
    private string partySel = "";
    private string homeHelp = "";
    private string currentlyEdit = "";
    private bool editCurrently;
    private static (Vector2 Min, Vector2 Max) myLine;   // the Currently line in your own bar, as last drawn
    private DateTime homeNearbyAt = DateTime.MinValue;

    private readonly record struct Member(string Name, string World, string Job, int Level, Dalamud.Game.ClientState.Objects.Types.IGameObject? Obj, float Distance = -1);

    private static List<Member> PartyMembers()
    {
        var list = new List<Member>();
        try
        {
            var party = Plugin.Party;
            for (var i = 0; i < party.Length; i++)
            {
                var m = party[i];
                if (m == null) continue;
                var name = m.Name.TextValue;
                if (name == "") continue;
                list.Add(new Member(name, m.World.Value.Name.ExtractText(), m.ClassJob.Value.Abbreviation.ExtractText(), m.Level, m.GameObject));
            }
        }
        catch
        {
            // party list not ready
        }
        // you always come first
        if (Plugin.Ot.LocalPlayer is { } me)
        {
            var myName = me.Name.TextValue;
            var mine = list.FindIndex(x => x.Name == myName);
            var self = mine >= 0 ? list[mine] : new Member(myName, me.HomeWorld.Value.Name.ExtractText(), me.ClassJob.Value.Abbreviation.ExtractText(), me.Level, me);
            if (mine >= 0) list.RemoveAt(mine);
            list.Insert(0, self);
        }
        return list;
    }

    /// <summary>Commsphere players around you (for Home when you're not in a party), closest first.</summary>
    private List<Member> NearbyMembers(int max)
    {
        if ((DateTime.UtcNow - homeNearbyAt).TotalSeconds > 2)
        {
            homeNearbyAt = DateTime.UtcNow;
            ScanNearby();
            if ((DateTime.UtcNow - nearbyAsked).TotalSeconds > 20) AskNearby();
        }
        var list = new List<Member>();
        var me = Plugin.Ot.LocalPlayer;
        if (me == null) return list;
        foreach (var p in nearby.Where(p => p.Found && !Cfg.Ignored.Contains(Configuration.Key(p.Name, p.World))).Take(max))
        {
            var obj = Plugin.Ot.FirstOrDefault(o => o is IPlayerCharacter pc && pc.Name.TextValue == p.Name) as IPlayerCharacter;
            list.Add(new Member(p.Name, p.World, obj?.ClassJob.Value.Abbreviation.ExtractText() ?? "", obj?.Level ?? 0, obj, p.Distance));
        }
        return list;
    }

    private void PartyPage(float lx, float top, Vector2 pMax)
    {
        var x0 = lx;
        var x1 = pMax.X;
        var cmdW = 230 * S;
        var bx1 = x1 - cmdW - 24 * S;
        var members = PartyMembers();
        var solo = members.Count <= 1;
        var others = solo ? NearbyMembers(3) : members.Skip(1).ToList();
        // alone: Tonight fills the space (your other characters, if the server can't say what's on)
        var alts = false;
        if (solo && others.Count == 0 && Ses.Me != null && members.Count > 0 && (Ses.Current == null || Story.TonightFailed))
        {
            others = Ses.Me.Characters.Where(ch => ch.Name != members[0].Name)
                .Select(ch => new Member(ch.Name, ch.World, "", 0, null)).Take(6).ToList();
            alts = others.Count > 0;
        }
        var everyone = members.Take(1).Concat(others).ToList();
        var myKey = members.Count > 0 ? Configuration.Key(members[0].Name, members[0].World) : "";
        if (everyone.All(m => Configuration.Key(m.Name, m.World) != partySel)) partySel = myKey;
        var c = Ses.Current;

        var waiting = Workshop.Gifts.Count(g => g.Incoming && g.Status == "open");
        // Help says what the thing under the mouse is (from the last frame), like the game's help line
        var help = homeHelp != "" ? homeHelp
            : members.Count == 0 ? "Log in to a character to see your party."
            : c == null ? "Link this character in Profiles, Characters to use Commsphere."
            : waiting > 0 ? $"{waiting} gift{(waiting == 1 ? " is" : "s are")} waiting for you in Items."
            : "Point at someone or a command.";
        homeHelp = "";
        var y = HelpStrip(x0, x1, top - 6 * S, help, "");
        var barsTop = y;   // the menu on the right starts level with the first bar
        if (Workshop.BagFor != (c?.Id ?? -1) && c != null) { Workshop.Reset(); Workshop.BagFor = c.Id; Workshop.Load(); }

        var footY = pMax.Y + 10 * S;   // the clock and gil strip, then Location under it (like the game's party menu)
        var mineH = 80 * S;
        const int slots = 7;
        var headH = solo ? 44 * S : 0;
        var barH = Math.Clamp((footY - y - mineH - headH - 10 * S) / slots - 8 * S, 38 * S, 80 * S);

        for (var i = 0; i < everyone.Count || i < slots + 1; i++)
        {
            if (solo && i >= everyone.Count) break;
            if (i == 1 && solo)
            {
                // a clear band saying this isn't a party: who these people are instead
                if (Plugin.Ot.LocalPlayer != null)
                    SoloBand(x0 + 6 * S, bx1, y + 4 * S, alts,
                        alts ? "Your other characters" : "Nearby on Commsphere",
                        alts ? "Nobody on Commsphere is near you right now" : others.Count > 0 ? "Not your party: players around you, closest first" : "Not in a party. Commsphere players near you will show here");
                y += headH;
            }
            var h = i == 0 ? mineH : barH;
            var at = new Vector2(x0 + 6 * S, y);
            var w = bx1 - x0 - 6 * S;
            if (i >= everyone.Count)
            {
                // empty party slots only when you're in a party; alone, the space just stays open
                if (!solo && i <= slots && y + h <= footY - 8 * S)
                {
                    DL.AddRectFilled(at, at + new Vector2(w, h), U(BarBottom with { W = 0.25f }));
                    DL.AddRect(at, at + new Vector2(w, h), U(BarEdge with { W = 0.25f }), 0, ImDrawFlags.None, 1f);
                }
                y += h + 8 * S;
                continue;
            }
            if (y + h > footY - 8 * S) break;
            var m = everyone[i];
            var key = Configuration.Key(m.Name, m.World);
            var me = i == 0;
            var prof = me && c != null ? null : Plugin.Cache.GetGentle(m.Name, m.World);
            var onNet = me ? c != null : prof?.Found == true && prof.Card != null;
            var sel = partySel == key;

            // the IC badge on your own bar switches you in or out of character
            var badgeR = h * 0.36f;
            var bc = new Vector2(at.X + w - badgeR - 12 * S, at.Y + h / 2);
            var onBadge = me && c != null && Vector2.Distance(ImGui.GetMousePos(), bc) <= badgeR + 3 * S;
            var pill = LfrpPill(at, w, h);
            var onPill = me && c != null && ImGui.IsMouseHoveringRect(pill.Min, pill.Max);
            var onLine = me && c != null && !onPill && !onBadge && ImGui.IsMouseHoveringRect(myLine.Min, myLine.Max);
            var (clicked, hov) = Hit($"##pm{key}", at, new Vector2(w, h));
            if (onPill && hov) ImGui.SetTooltip(c!.Status.Lfrp ? "You're looking for RP: open to walk-ups. Click to stop." : "Click to show you're looking for RP: open to walk-ups.");
            if (clicked)
            {
                if (onPill) { var (cid, on) = (c!.Id, !c.Status.Lfrp); Ses.Act(api => api.SetLfrp(cid, on), _ => Ses.Refresh(), on ? "Looking for RP. People nearby can see you're open to walk-ups." : "Not looking for RP."); }
                else if (onBadge) Plugin.SetOnAir(c!.Status.Ic != 1);
                else if (onLine) { currentlyEdit = c!.Status.Currently.Trim(); editCurrently = true; Sfx.Request(Sfx.Kind.Open); }
                else if (me && c != null) { Sfx.Request(Sfx.Kind.Open); ShowPlayer(c.Name, c.World); profileReturn = Page.Party; }
                else if (onNet) { Sfx.Request(Sfx.Kind.Open); OpenFromParty(m, Show.About); }
                else Sfx.Request(Sfx.Kind.Error);
            }
            // pointing at a bar picks it (the commands on the right are for them); one click opens their profile
            if (hov && !sel) { partySel = key; Sfx.Request(Sfx.Kind.Move); }
            if (hov && onLine) homeHelp = "What you're up to right now. Everyone sees it.";
            else if (hov && !onBadge && !onPill)
                homeHelp = me ? "Your character info." : onNet ? $"{m.Name}'s character info." : $"{m.Name} isn't on Commsphere.";
            if (onBadge && hov) ImGui.SetTooltip(c!.Status.Ic == 1 ? "Click to go Out of Character" : "Click to go In Character");
            var mm = m;
            RightClickMenu(at, at + new Vector2(w, h), m.Name, () => MemberCommands(mm, mm.Name == members[0].Name).Where(x => x.Label != "Target").Select(x => new MenuItem(x.Label, x.Do, Gap: x.Gap)).Concat(GameMenu.For(mm.Name, mm.World)).ToList());
            if (hov && !onNet && !me && prof != null) ImGui.SetTooltip($"{m.Name} isn't on Commsphere.");
            MemberBar(at, w, h, m, me ? MyProfile() : prof, sel, hov && !onBadge, me, me || !solo ? BarKind.Party : alts ? BarKind.Alt : BarKind.Nearby);
            y += h + 8 * S;
        }
        if (solo && !alts && c != null) TonightBlock(x0 + 6 * S, bx1, y + 6 * S, footY - 8 * S);
        if (editCurrently) { editCurrently = false; ImGui.OpenPopup("curpop"); }
        CurrentlyPopup();
        if (pendingHomePopup != null) { ImGui.OpenPopup(pendingHomePopup); pendingHomePopup = null; }
        AuraPopup();

        // footer, like the game's party menu: a strip with the clock on the left and gil on the right, then
        // "Location" over a box with where you are (and who's around, on its right)
        {
            var fx1 = bx1;   // under the bars, as in the game (the commands keep their column)
            var sh = 22 * S;
            DL.AddRectFilledMultiColor(new Vector2(x0, footY), new Vector2(fx1, footY + sh),
                U(0.55f, 0.62f, 0.78f, 0.55f), U(0.85f, 0.9f, 1f, 0.75f), U(0.85f, 0.9f, 1f, 0.75f), U(0.55f, 0.62f, 0.78f, 0.55f));
            DL.AddLine(new Vector2(x0, footY + sh), new Vector2(fx1, footY + sh), U(0.02f, 0.05f, 0.15f, 0.8f), 1.2f * S);
            var etMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 3600L / 175L;
            var etMin = (int)(etMs / 60000L % 1440L);
            var hh = etMin / 60; var mm = etMin % 60;
            var clock = $"ET {(hh % 12 == 0 ? 12 : hh % 12)}:{mm:00} {(hh < 12 ? "AM" : "PM")}   \u00B7   {DateTime.Now:h:mm tt}";
            uint gil = 0;
            unsafe { var inv = FFXIVClientStructs.FFXIV.Client.Game.InventoryManager.Instance(); if (inv != null) gil = inv->GetGil(); }
            using (Use(Small))
            {
                var dark = new Vector4(0.06f, 0.08f, 0.16f, 1f);
                Text(new Vector2(x0 + 22 * S, footY + (sh - Measure(clock).Y) / 2), clock, dark, false);
                const string gl = "Gil";
                var gw = Measure(gl).X;
                Text(new Vector2(fx1 - 10 * S - gw, footY + (sh - Measure(gl).Y) / 2), gl, Gold);
                var gs = gil.ToString("N0");
                Text(new Vector2(fx1 - 18 * S - gw - Measure(gs).X, footY + (sh - Measure(gs).Y) / 2), gs, dark, false);
                Text(new Vector2(x0 + 2 * S, footY + sh + 4 * S), "Location", Gold);
            }
            var ly = footY + sh + 20 * S;
            var lh = 26 * S;
            DL.AddRectFilledMultiColor(new Vector2(x0, ly), new Vector2(fx1, ly + lh), U(0.02f, 0.05f, 0.15f, 0.92f), U(0.06f, 0.14f, 0.32f, 0.55f), U(0.06f, 0.14f, 0.32f, 0.55f), U(0.02f, 0.05f, 0.15f, 0.92f));
            var where = RpMap.Where() is { } wh ? wh.Zone + (wh.Ward > 0 ? $" - Ward {wh.Ward}" : "") : "";
            var count = alts ? "nobody on Commsphere nearby"
                : solo ? $"{others.Count} on Commsphere nearby"
                : $"{members.Count} in party  \u00B7  {members.Count(mm2 => Plugin.Cache.GetGentle(mm2.Name, mm2.World)?.Found == true)} on Commsphere";
            using (Use(Small)) Text(new Vector2(fx1 - 10 * S - Measure(count).X, ly + (lh - Measure(count).Y) / 2), count, Aqua);
            using (Use(Menu)) Text(new Vector2(x0 + 22 * S, ly + (lh - Measure(where).Y) / 2), where, White);
        }

        // the command box, for whoever's picked
        var pick = everyone.FirstOrDefault(m => Configuration.Key(m.Name, m.World) == partySel);
        if (pick.Name != null) CommandBox(new Vector2(bx1 + 16 * S, barsTop - 14 * S), cmdW, pick, members.Count > 0 && pick.Name == members[0].Name);
    }

    /// <summary>Your own profile, as the bar shows it (from your account, so it's right away and always current).</summary>
    private static PublicProfile? MyProfile()
    {
        var c = Ses.Current;
        if (c == null) return null;
        return new PublicProfile { Found = true, Name = c.Name, World = c.World, Status = c.Status, Card = Ses.CardById(c.ActiveCard) };
    }

    private readonly record struct Command(string Label, Action Do, bool Gap = false, int Badge = 0, bool Dim = false, string Help = "");

    /// <summary>What a command does, in a line, for the Help strip.</summary>
    private static string CommandHelp(string label) => label switch
    {
        "Status" => "Character info: their profile, full screen.",
        "Items" => "The bag: things you carry, gifts waiting, stashes.",
        "Give item..." => "Hand them something from your bag.",
        "Workshop" => "Make your own items, letters, books and quests.",
        "Journal" => "Your quests, memories of your scenes, and memory spheres.",
        "Profiles" => "Your profiles, pets, bonds, linked characters and look.",
        "Directory" => "Everyone on Commsphere: look people up, see who's around.",
        "Config" => "Settings: windows, sounds, filters, the RP map.",
        "Help" => "The tutorial: how everything here works.",
        "Moderation" => "Reports and moderation tools.",
        "Conditions..." => "What's affecting you right now: injured, drunk, soaked...",
        "My status" => "In or Out of Character, what you're up to, your OOC note.",
        "Edit profile" => "Change the profile this character uses.",
        "Pick a profile" => "Choose which profile this character uses.",
        "Pets" => "Your pets' profiles.",
        "Target" => "Target them in game.",
        _ when label.StartsWith("Scene") => "A scene: shared dice rolls and a log for everyone in it.",
        _ => $"{label}.",
    };

    /// <summary>What you can do with a bar: your own things, or theirs.</summary>
    private List<Command> MemberCommands(Member m, bool me)
    {
        var list = new List<Command>();
        if (me)
        {
            var c = Ses.Current;
            var waiting = Workshop.Gifts.Count(g => g.Incoming && g.Status == "open");
            list.Add(new Command("Status", () => { if (c != null) { ShowPlayer(c.Name, c.World); profileReturn = Page.Party; } }, Dim: c == null));
            list.Add(new Command(Scenes.Current != null ? "Scene: " + Scenes.Current.Title : "Scene...", () => Plugin.SceneWin.IsOpen = true, Dim: c == null));
            list.Add(new Command("Conditions...", () => { auraEdit = c?.Status.Auras.Where(x => x.Live).Select(x => new Aura { Name = x.Name, Icon = x.Icon, Color = x.Color, Until = x.Until, Note = x.Note }).ToList() ?? []; pendingHomePopup = "aurapop"; }, Dim: c == null));
            list.Add(new Command("My status", () => Page = Page.Broadcast, Dim: c == null));
            var worn = c != null ? Ses.CardById(c.ActiveCard) : null;
            list.Add(new Command(worn != null ? "Edit profile" : "Pick a profile", () => { if (worn != null) edit.Open(worn); else Page = Page.Cards; }));
            list.Add(new Command("Pets", () => Page = Page.Pets));
            return list;
        }
        var prof = Plugin.Cache.GetGentle(m.Name, m.World);
        var onNet = prof?.Found == true && prof.Card != null;
        if (onNet)
        {
            list.Add(new Command("Items", () => OpenTheirBag(m.Name, m.World, Page.Party)));
            list.Add(new Command("Status", () => OpenFromParty(m, Show.About)));
            list.Add(new Command("Give item...", () =>
            {
                giveTo = (m.Name, m.World);
                itemsFor = null;
                itemsTab = 0;
                bagOpen = null;
                Page = Page.Items;
                Workshop.Load();
            }));
            for (var i = 1; i < CardPanel.ShowNames.Length; i++)
            {
                var section = (Show)i;
                if (section == Show.Pets && prof!.Pets.Count == 0) continue;
                list.Add(new Command(CardPanel.ShowNames[i], () => OpenFromParty(m, section), Gap: i == 1));
            }
        }
        if (m.Obj != null) list.Add(new Command("Target", () => Plugin.Tm.Target = m.Obj, Gap: onNet));
        return list;
    }

    private void OpenTheirBag(string name, string world, Page back)
    {
        itemsFor = (name, world);
        itemsReturn = back;
        theirOpen = null;
        giveTo = null;
        Page = Page.Items;
        Workshop.Carried(name, world, true);
    }

    /// <summary>Everything else, under the line: the same whoever is picked (like the game's menu).</summary>
    private List<Command> MenuCommands()
    {
        var waiting = Workshop.Gifts.Count(g => g.Incoming && g.Status == "open");
        var list = new List<Command>
        {
            new("Items", () => { itemsFor = null; giveTo = null; itemsTab = waiting > 0 ? 1 : 0; Page = Page.Items; Workshop.Load(); }, Badge: waiting),
            new("Workshop", () => { itemsFor = null; giveTo = null; Page = Page.Workshop; if (!Workshop.MineLoaded) Workshop.LoadCreations(); }),
            new("Journal", () => { Page = Page.Journal; if (Story.NewMemories > 0) journalTab = 1; }, Badge: Story.NewMemories),
            new("Profiles", () => { show = Show.About; Page = Story.BondsWaiting > 0 ? Page.Bonds : Page.Cards; }, Badge: Story.BondsWaiting),
            new("Directory", () => { show = Show.About; Page = Page.Directory; }),
            new("Config", () => Page = Page.Settings),
            new("Help", () => Plugin.Tutorial.Open(0)),
        };
        if (Ses.Me?.Admin == true) list.Add(new Command("Moderation", () => Page = Page.Moderation));
        return list;
    }

    /// <summary>
    /// The one menu, on the right like the game's party menu: the picked person's commands first (gold heading
    /// says whose), then a line, then everything else. The hand only shows on the one you point at.
    /// </summary>
    private void CommandBox(Vector2 p, float w, Member m, bool me)
    {
        var all = MemberCommands(m, me);
        var cmds = all.Take(me ? 6 : 4).ToList();   // the rest are on the right-click menu
        var rest = MenuCommands();
        var prof = me ? MyProfile() : Plugin.Cache.GetGentle(m.Name, m.World);
        var who = prof?.Card?.DisplayName(m.Name) ?? m.Name;
        // (no heading: the bar you're pointing at is lit, so it's clear whose commands these are)
        var rowH = 34 * S;
        var lineH = 16 * S;
        var topRows = Math.Max(1, cmds.Count);
        var h = (topRows + rest.Count) * rowH + lineH + 20 * S;
        var a = new Vector2(p.X, p.Y + 14 * S);
        var b = a + new Vector2(w, h);
        VioletBox(a, b);
        DL.AddRect(a, b, U(0.85f, 0.8f, 1f, 0.55f), 0, ImDrawFlags.None, 1.2f * S);
        Brackets(a - new Vector2(3 * S), b + new Vector2(3 * S));
        var y = a.Y + 10 * S;
        if (cmds.Count == 0)
            using (Use(Small)) Text(new Vector2(a.X + 50 * S, y + 8 * S), Fit($"{m.Name} isn't on Commsphere.", w - 60 * S), Soft);
        void Row(Command cmd, string id)
        {
            var rp = new Vector2(a.X + 8 * S, y);
            var (clicked, hov) = Hit(id, rp, new Vector2(w - 16 * S, rowH - 2 * S));
            if (hov) { Cursor(new Vector2(rp.X - 4 * S, rp.Y + rowH / 2 - 1 * S)); homeHelp = cmd.Help != "" ? cmd.Help : CommandHelp(cmd.Label); }
            using (Use(Menu))
            {
                var tp = new Vector2(rp.X + 42 * S, rp.Y + (rowH - 2 * S - Measure(cmd.Label).Y) / 2);
                Text(tp, Fit(cmd.Label, w - 90 * S), cmd.Dim ? Soft with { W = 0.6f } : hov ? White : new Vector4(0.88f, 0.86f, 1f, 0.9f));
            }
            if (cmd.Badge > 0)
            {
                var bcen = new Vector2(b.X - 24 * S, rp.Y + rowH / 2 - 1 * S);
                DL.AddCircleFilled(bcen, 10 * S, U(Gold), 16);
                using (Use(Small)) { var n = cmd.Badge.ToString(); Text(bcen - Measure(n) / 2, n, new Vector4(0.25f, 0.14f, 0.02f, 1f), false); }
            }
            if (clicked && !cmd.Dim) { Sfx.Request(Sfx.Kind.Confirm); cmd.Do(); }
            y += rowH;
        }
        for (var i = 0; i < cmds.Count; i++) Row(cmds[i], $"##cmd{i}");
        if (cmds.Count == 0) y += rowH;
        // the line between their commands and everything else
        DL.AddLine(new Vector2(a.X + 14 * S, y + lineH / 2), new Vector2(b.X - 14 * S, y + lineH / 2), U(0.85f, 0.8f, 1f, 0.55f), 1.2f * S);
        y += lineH;
        for (var i = 0; i < rest.Count; i++) Row(rest[i], $"##menu{i}");
    }

    private void CurrentlyPopup()
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("curpop"))
        {
            var c = Ses.Current;
            if (c == null) { ImGui.CloseCurrentPopup(); ImGui.EndPopup(); Options.PopFieldStyle(); return; }
            Options.VioletTitle("Currently");
            ImGui.TextColored(Soft, "What your character is up to, or a hook for people to walk up to.");
            ImGui.SetNextItemWidth(480 * S);
            var enter = ImGui.InputTextWithHint("##curedit", "Tending the bar at the Goblet...", ref currentlyEdit, 200, ImGuiInputTextFlags.EnterReturnsTrue);
            if (ImGui.Button("Save") || enter)
            {
                Ses.SaveStatus(c, c.Status.Ic, c.Status.Pstatus, currentlyEdit.Trim(), c.Status.Ooc);
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button("Clear")) { Ses.SaveStatus(c, c.Status.Ic, c.Status.Pstatus, "", c.Status.Ooc); ImGui.CloseCurrentPopup(); }
            ImGui.SameLine();
            if (ImGui.Button("More (OOC note, mode)...")) { Page = Page.Broadcast; ImGui.CloseCurrentPopup(); }
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    /// <summary>Where the LFRP pill sits on a bar: just left of the round badge, near the top.</summary>
    private static (Vector2 Min, Vector2 Max) LfrpPill(Vector2 p, float w, float h)
    {
        var badgeR = h * 0.36f;
        var right = p.X + w - badgeR * 2 - 30 * S;
        var a = new Vector2(right - 58 * S, p.Y + h / 2 - 11 * S);
        return (a, a + new Vector2(52 * S, 22 * S));
    }

    private string? pendingHomePopup;
    private List<Aura> auraEdit = [];
    private string auraName = "";
    private uint auraIcon;
    private int auraTime = 2;
    private static readonly string[] AuraTimes = ["15 minutes", "30 minutes", "1 hour", "3 hours", "Until I remove it"];
    private static readonly int[] AuraMinutes = [15, 30, 60, 180, 0];
    private static readonly string[] AuraPresets = ["Injured", "Bleeding", "Drunk", "Tipsy", "Soaked", "Exhausted", "Disguised", "Masked", "Sick", "Armed", "On duty", "Busy working"];

    /// <summary>Your conditions (Extended's auras): what's wrong with or true of your character right now, shown to everyone.</summary>
    private void AuraPopup()
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("aurapop"))
        {
            var c = Ses.Current;
            if (c == null) { ImGui.CloseCurrentPopup(); ImGui.EndPopup(); Options.PopFieldStyle(); return; }
            Options.VioletTitle("Conditions");
            ImGui.TextColored(Soft, "Shown on your bar, profile and target card. Up to 8.");
            for (var i = 0; i < auraEdit.Count; i++)
            {
                var a = auraEdit[i];
                ImGui.TextColored(FromHex(a.Color, Teal), a.Name);
                ImGui.SameLine();
                ImGui.TextColored(Soft, a.Until == 0 ? "until removed" : a.Left() != "" ? a.Left() + " left" : "wearing off");
                ImGui.SameLine();
                if (ImGui.SmallButton($"Remove##aura{i}")) { auraEdit.RemoveAt(i); break; }
            }
            ImGui.Separator();
            ImGui.TextColored(White, "Add");
            var n = 0;
            foreach (var pr in AuraPresets)
            {
                if (ImGui.SmallButton(pr)) auraName = pr;
                if (++n % 6 != 0) ImGui.SameLine();
            }
            ImGui.NewLine();
            var ic = auraIcon;
            if (IconPicker.Button("auraicon", ref ic, ImGui.GetFrameHeight() + 4 * S, "+")) auraIcon = ic;
            ImGui.SameLine();
            ImGui.SetNextItemWidth(200 * S);
            ImGui.InputTextWithHint("##auraname", "Or your own", ref auraName, 32);
            ImGui.SameLine();
            Options.Dropdown("##auratime", "For", ref auraTime, AuraTimes, 160 * S);
            if (ImGui.Button("Add") && auraName.Trim() != "" && auraEdit.Count < 8)
            {
                auraEdit.RemoveAll(x => x.Name.Equals(auraName.Trim(), StringComparison.OrdinalIgnoreCase));
                var min = AuraMinutes[Math.Clamp(auraTime, 0, AuraMinutes.Length - 1)];
                auraEdit.Insert(0, new Aura { Name = auraName.Trim(), Icon = auraIcon, Until = min == 0 ? 0 : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + min * 60_000L });
                auraName = "";
                auraIcon = 0;
            }
            ImGui.SameLine();
            if (ImGui.Button("Save"))
            {
                var (cid, list) = (c.Id, auraEdit.ToList());
                Ses.Act(api => api.SetAuras(cid, list), _ => { Ses.Refresh(); Plugin.Cache.Forget(); }, list.Count == 0 ? "No conditions." : "Conditions saved.");
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    private void OpenFromParty(Member m, Show section)
    {
        ShowPlayer(m.Name, m.World, section);
        profileReturn = Page.Party;
    }

    private enum BarKind { Party, Nearby, Alt }

    /// <summary>The heading over the bars when you're alone: a teal (nearby) or violet (your characters) band, so it never reads as a party.</summary>
    private static void SoloBand(float x0, float x1, float y, bool alts, string title, string sub)
    {
        var col = alts ? new Vector4(0.7f, 0.6f, 1f, 1f) : Teal;
        var h = 32 * S;
        DL.AddRectFilled(new Vector2(x0, y), new Vector2(x1, y + h), U(alts ? new Vector4(0.12f, 0.06f, 0.3f, 0.85f) : new Vector4(0.0f, 0.14f, 0.16f, 0.85f)));
        DL.AddRectFilled(new Vector2(x0, y), new Vector2(x0 + 5 * S, y + h), U(col));
        DL.AddLine(new Vector2(x0, y + h), new Vector2(x1, y + h), U(col with { W = 0.6f }), 1.2f * S);
        using (Use(Menu)) Text(new Vector2(x0 + 16 * S, y + (h - Measure(title).Y) / 2), title, col);
        using (Use(Small)) TextRight(new Vector2(x1 - 12 * S, y + (h - Measure(sub).Y) / 2), sub, Soft);
    }

    /// <summary>One bar: face, RP name (or game name), race and job, in-game job and level, and the IC badge. Yours has a gold edge.</summary>
    private static void MemberBar(Vector2 p, float w, float h, Member m, PublicProfile? prof, bool sel, bool hov, bool me = false, BarKind kind = BarKind.Party)
    {
        var b = p + new Vector2(w, h);
        // party members get the game's blue bars; people who aren't your party get a darker, tinted bar
        if (kind == BarKind.Party) BlueBar(p, b);
        else
        {
            var alt = kind == BarKind.Alt;
            var top = alt ? new Vector4(0.2f, 0.12f, 0.45f, 0.9f) : new Vector4(0.02f, 0.26f, 0.3f, 0.9f);
            var bot = alt ? new Vector4(0.1f, 0.05f, 0.25f, 0.9f) : new Vector4(0.01f, 0.12f, 0.16f, 0.9f);
            DL.AddRectFilledMultiColor(p, b, U(top), U(top with { W = 0.7f }), U(bot with { W = 0.7f }), U(bot));
            DL.AddRect(p, b, U(alt ? new Vector4(0.7f, 0.6f, 1f, 0.7f) : Teal with { W = 0.7f }), 0, ImDrawFlags.None, 1.2f * S);
        }
        if (me) DL.AddRect(p, b, U(Gold), 0, ImDrawFlags.None, 2.4f * S);
        if (sel) PickedBar(p, b);
        else if (hov && !me) DL.AddRect(p, b, U(Gold with { W = 0.6f }), 0, ImDrawFlags.None, 2f * S);
        if (hov)
            Cursor(new Vector2(p.X - 6 * S, p.Y + h / 2));
        var card = prof?.Found == true ? prof.Card : null;

        // face
        var face = h - 14 * S;
        var fp = new Vector2(p.X + 40 * S, p.Y + 7 * S);
        var tex = prof?.Found == true ? ImageCache.GetSmall(ImageCache.PortraitUrl(prof.Status, card), (int)face, (int)face) : null;
        PicStyle.Draw(DL, fp, new Vector2(face), card?.Characteristics, tex, 2 * S);

        // round badge on the right
        var badgeR = h * 0.36f;
        var bc = new Vector2(b.X - badgeR - 12 * S, p.Y + h / 2);
        var infoRight = bc.X - badgeR - 14 * S;
        if ((prof?.Found == true && prof.Status.Lfrp) || me) infoRight -= 72 * S;   // room for the LFRP pill
        float iw;
        using (Use(Small))
        {
            var c = card?.Characteristics;
            var l1 = c == null ? (prof == null ? "Checking..." : "Not on Commsphere") : string.Join(" \u00B7 ", new[] { c.Race, c.Job }.Where(s => s.Trim() != "").DefaultIfEmpty("On Commsphere"));
            var l2 = (m.Level > 0 ? $"Lv{m.Level} {m.Job}  \u00B7  " : "") + m.World + (m.Distance >= 0 ? $"  \u00B7  {m.Distance:0}y" : "");
            iw = Math.Max(Measure(l1).X, Measure(l2).X);
            var ly = h < 56 * S ? 4 * S : 12 * S;
            Text(new Vector2(infoRight - Measure(l1).X, p.Y + ly), l1, card != null ? Aqua : Soft);
            Text(new Vector2(infoRight - Measure(l2).X, p.Y + h - ly - Measure(l2).Y), l2, Soft);
        }
        var nameX = fp.X + face + 16 * S;
        // what they're up to, and their conditions, on a second line under the name (when the bar is tall enough for two)
        var auras = prof?.Found == true ? prof.Status.Auras.Where(a => a.Live).Take(4).ToList() : [];
        var doing = prof?.Found == true ? prof.Status.Currently.Trim().ReplaceLineEndings(" ") : "";
        var two = h >= 56 * S && (doing != "" || auras.Count > 0 || me);
        float smallH;
        using (Use(Small)) smallH = Measure("Ag").Y;
        var lineY = p.Y + h - smallH - 7 * S;
        using (Use(h < 56 * S ? Menu : Blitz.Title))
        {
            var n = card?.DisplayName(m.Name) ?? m.Name;
            var nc = me ? Gold : card != null ? FromHex(card.Characteristics.NameColor, White) : White;
            Text(new Vector2(nameX, two ? lineY - Measure(n).Y + 3 * S : p.Y + (h - Measure(n).Y) / 2), Fit(n, infoRight - iw - 20 * S - nameX), nc);
        }
        // looking for RP: a green pill by the badge (yours is a switch, shown dim when off)
        var lf = prof?.Found == true && prof.Status.Lfrp;
        if (lf || me)
        {
            var (pa, pb) = LfrpPill(p, w, h);
            DL.AddRectFilled(pa, pb, U(lf ? new Vector4(0.1f, 0.4f, 0.14f, 0.95f) : new Vector4(0.02f, 0.06f, 0.14f, 0.7f)), 10 * S);
            DL.AddRect(pa, pb, U(lf ? Green : Soft with { W = 0.5f }), 10 * S, ImDrawFlags.None, 1.2f * S);
            using (Use(Small)) { const string t = "LFRP"; var ts = Measure(t); Text((pa + pb) / 2 - ts / 2, t, lf ? Green : Soft with { W = 0.7f }, false); }
        }
        // conditions (Injured, Drunk...) as small chips, then Currently
        if (two)
        {
            var ax = nameX;
            using (Use(Small))
                foreach (var a in auras)
                {
                    var t = a.Name + (a.Left() != "" ? " " + a.Left() : "");
                    var ts = Measure(t);
                    var col = FromHex(a.Color, Teal);
                    var ca = new Vector2(ax + 4 * S, lineY);
                    if (ca.X + ts.X + 30 * S > infoRight - iw - 10 * S) break;
                    var iconW = a.Icon > 0 ? ts.Y + 4 * S : 0;
                    DL.AddRectFilled(ca - new Vector2(4 * S, 1 * S), ca + new Vector2(ts.X + iconW + 4 * S, ts.Y + 1 * S), U(0.01f, 0.05f, 0.12f, 0.75f));
                    if (a.Icon > 0) GameIcon(a.Icon, ca, ts.Y);
                    Text(ca + new Vector2(iconW, 0), t, col, false);
                    ax += ts.X + iconW + 16 * S;
                }
            var room = infoRight - iw - 20 * S - ax;
            if (room > 40 * S && (doing != "" || me))
                using (Use(Small))
                {
                    var t = Fit(doing != "" ? doing : prof?.Found == true ? "Say what your character is up to..." : "Link this character to set what you're up to.", room);
                    var end = new Vector2(ax + Measure(t).X, lineY + smallH);
                    var over = me && ImGui.IsMouseHoveringRect(new Vector2(ax, lineY - 3 * S), end + new Vector2(6 * S, 5 * S));
                    Text(new Vector2(ax, lineY), t, over ? White : doing != "" ? Aqua : Soft);
                    if (over) DL.AddLine(new Vector2(ax, end.Y + 1 * S), new Vector2(end.X, end.Y + 1 * S), U(Gold), 1.4f * S);
                    if (me) myLine = (new Vector2(ax, lineY - 3 * S), end + new Vector2(6 * S, 5 * S));
                }
        }
        DL.AddCircleFilled(bc, badgeR + 2 * S, U(me ? Gold with { W = 0.8f } : new Vector4(0.55f, 0.6f, 0.7f, 1f)), 32);
        DL.AddCircleFilled(bc, badgeR, U(0.02f, 0.02f, 0.04f, 1f), 32);
        using (Use(h < 56 * S ? Small : Menu))
        {
            var ic = prof?.Found == true && prof.Status.Ic == 1;
            var t = prof?.Found != true ? "\u2014" : ic ? "IC" : "OOC";
            var ts = Measure(t);
            Text(bc - ts / 2, t, ic ? Green : new Vector4(0.7f, 0.72f, 0.78f, 1f));
        }
    }
}
