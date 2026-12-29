using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// Home: your party, laid out like the game's main menu. You're the gold-edged bar on top, with your In or
/// Out of Character badge (click it to switch) and your Currently line (click to edit). Party members are
/// under you, then Commsphere players near you, then Tonight. Click a bar to pick it,
/// click it again to open their profile. The command box on the right is for whoever's picked, and says
/// whose commands they are: yours (Items, Quests, Status...) or theirs (their Items, Status, Give item...).
/// </summary>
public sealed partial class MainWindow
{
    private string partySel = "";
    private string homeHelp = "";
    private string currentlyEdit = "";
    private bool editCurrently;
    private PublicProfile? askWho;   // who the Bond and Thank boxes are for, when opened from the menu
    private string? askPop;
    private static (Vector2 Min, Vector2 Max) myLine;   // the Currently line in your own bar, as last drawn
    private DateTime homeNearbyAt = DateTime.MinValue;

    internal readonly record struct Member(string Name, string World, string Job, int Level, Dalamud.Game.ClientState.Objects.Types.IGameObject? Obj, float Distance = -1, bool Off = false);

    /// <summary>
    /// Somebody in your party who's logged out. The game keeps them on its list with nothing filled in, and its own list of the party
    /// says who's online. Anybody standing in front of you is, whatever that says.
    /// </summary>
    private static unsafe bool LoggedOut(ulong content, uint entity, uint territory, uint maxHp, bool here)
    {
        if (here || content == 0) return false;
        try
        {
            var list = FFXIVClientStructs.FFXIV.Client.UI.Info.InfoProxyPartyMember.Instance();
            var of = list == null ? null : list->GetEntryByContentId(content);
            if (of != null)
            {
                var s = of->State;
                if (s.HasFlag(FFXIVClientStructs.FFXIV.Client.UI.Info.InfoProxyCommonList.CharacterData.OnlineStatus.Online)) return false;
                if (s == 0 || (s & (FFXIVClientStructs.FFXIV.Client.UI.Info.InfoProxyCommonList.CharacterData.OnlineStatus.Disconnected | FFXIVClientStructs.FFXIV.Client.UI.Info.InfoProxyCommonList.CharacterData.OnlineStatus.OfflineExd)) != 0) return true;
            }
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere: who's online: " + e.Message); }
        return entity is 0 or 0xE0000000 && territory == 0 && maxHp == 0;
    }

    internal static List<Member> Together() => PartyMembers();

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
                list.Add(new Member(name, m.World.Value.Name.ExtractText(), m.ClassJob.Value.Abbreviation.ExtractText(), m.Level, m.GameObject,
                    Off: LoggedOut((ulong)m.ContentId, m.EntityId, m.Territory.RowId, m.MaxHP, m.GameObject != null)));
            }
        }
        catch
        {
            // party list not ready
        }
        // a party from several worlds is kept somewhere else, until you're all in the same place
        CrossWorld(list);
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

    private static unsafe void CrossWorld(List<Member> list)
    {
        try
        {
            if (!FFXIVClientStructs.FFXIV.Client.UI.Info.InfoProxyCrossRealm.IsCrossRealmParty()) return;
            var worlds = Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.World>();
            var n = FFXIVClientStructs.FFXIV.Client.UI.Info.InfoProxyCrossRealm.GetPartyMemberCount();
            for (uint i = 0; i < n; i++)
            {
                var m = FFXIVClientStructs.FFXIV.Client.UI.Info.InfoProxyCrossRealm.GetGroupMember(i);
                if (m == null || m->NameString is not { Length: > 0 } name || !worlds.TryGetRow((uint)(ushort)m->HomeWorld, out var w)) continue;
                var world = w.Name.ExtractText();
                if (list.Any(x => x.Name == name && x.World == world)) continue;
                var o = Duel.Here(name, world);
                list.Add(new Member(name, world, o?.ClassJob.Value.Abbreviation.ExtractText() ?? (Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().TryGetRow(m->ClassJobId, out var job) ? job.Abbreviation.ExtractText() : ""), o?.Level ?? (byte)Math.Clamp((int)m->Level, 0, 100), o, Off: LoggedOut(m->ContentId, m->EntityId, (uint)(ushort)m->CurrentWorld, 0, o != null)));
            }
        }
        catch (Exception e) { Plugin.Log.Debug("Commsphere: cross-world party: " + e.Message); }
    }

    /// <summary>Commsphere players around you who aren't in your party, closest first.</summary>
    private List<Member> NearbyMembers(int max, List<Member> party)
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
        foreach (var p in nearby.Where(p => p.Found && !Cfg.Ignored.Contains(Configuration.Key(p.Name, p.World)) && !party.Any(m => m.Name == p.Name && m.World == p.World)).Take(max))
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
        var cmdW = 280 * S;
        var bx1 = x1 - cmdW - 24 * S;
        var members = PartyMembers();
        var solo = members.Count <= 1;
        var mates = members.Skip(1).ToList();
        var others = NearbyMembers(solo ? 3 : 4, members);
        // alone: Tonight fills the space (your other characters, if the server can't say what's on)
        var alts = false;
        if (solo && others.Count == 0 && Ses.Me != null && members.Count > 0 && (Ses.Current == null || Story.TonightFailed))
        {
            others = Ses.Me.Characters.Where(ch => ch.Name != members[0].Name)
                .Select(ch => new Member(ch.Name, ch.World, "", 0, null)).Take(Ses.Current == null ? 3 : 6).ToList();
            alts = others.Count > 0;
        }
        var myKey = members.Count > 0 ? Configuration.Key(members[0].Name, members[0].World) : "";
        var c = Ses.Current;

        var waiting = Workshop.Gifts.Count(g => g.Incoming && g.Status == "open");
        // Help says what the thing under the mouse is (from the last frame), like the game's help line
        var help = homeHelp != "" ? homeHelp
            : members.Count == 0 ? "Log in to a character to see your party."
            : c == null ? "This character isn't linked yet. Select it to link it."
            : waiting > 0 ? $"{waiting} gift{(waiting == 1 ? " is" : "s are")} waiting for you in Items."
            : "Point at someone or a command.";
        homeHelp = "";
        var y = HelpStrip(x0, x1, top - 6 * S, help, "");
        var barsTop = y;   // the menu on the right starts level with the first bar
        if (Workshop.BagFor != (c?.Id ?? -1) && c != null) { Workshop.Reset(); Workshop.BagFor = c.Id; Workshop.Load(); }

        var footY = pMax.Y + 10 * S;   // the clock and gil strip, then Location under it (like the game's party menu)
        var mineH = 80 * S;
        // a character that isn't set up yet gets the steps, right under its bar
        var steps = members.Count > 0 && (Ses.Me != null || !Ses.SignedIn) && (c == null || Ses.CardById(c.ActiveCard) == null);
        var stepsH = steps ? 148 * S : 0;
        var fit = HomeFit(mates.Count, others.Count, footY - 8 * S - y - mineH - 8 * S - stepsH, S);
        others = others.Take(fit.Near).ToList();
        var everyone = members.Take(1).Concat(mates).Concat(others).ToList();
        if (everyone.All(m => Configuration.Key(m.Name, m.World) != partySel)) partySel = myKey;
        var nearFrom = 1 + mates.Count;   // you, then your party, then people nearby
        var full = bx1 - x0 - 6 * S;
        var colW = (full - (fit.Cols - 1) * 10 * S) / fit.Cols;
        var bandDone = false;
        void NearBand()
        {
            bandDone = true;
            // a clear band saying these people aren't your party
            if (Plugin.Ot.LocalPlayer != null && y + 40 * S <= footY - 8 * S)
                SoloBand(x0 + 6 * S, bx1, y + 4 * S, alts,
                    alts ? "Your other characters" : "Nearby on Commsphere",
                    alts ? "Nobody on Commsphere is near you right now" : others.Count > 0 ? "Not your party: players around you, closest first" : solo ? "Not in a party. Commsphere players near you will show here" : "Commsphere players near you will show here");
            y += 44 * S;
        }

        for (var i = 0; i < everyone.Count; i++)
        {
            if (i == nearFrom) NearBand();
            var h = i == 0 ? mineH : fit.BarH;
            var col = i == 0 ? 0 : (i < nearFrom ? i - 1 : i - nearFrom) % fit.Cols;
            var last = i == 0 || col == fit.Cols - 1 || i == nearFrom - 1 || i == everyone.Count - 1;   // the end of a row
            var at = new Vector2(x0 + 6 * S + col * (colW + 10 * S), y);
            var w = i == 0 ? full : colW;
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
                else if (me && c == null && (Ses.Me != null || !Ses.SignedIn)) { Sfx.Request(Sfx.Kind.Open); ToLink(); }
                else if (!sel) { partySel = key; Sfx.Request(Sfx.Kind.Move); }
                else if (me && c != null) { Sfx.Request(Sfx.Kind.Open); ShowPlayer(c.Name, c.World); profileReturn = Page.Party; }
                else if (onNet) { Sfx.Request(Sfx.Kind.Open); OpenFromParty(m, Show.About); }
                else Sfx.Request(Sfx.Kind.Error);
            }
            // a click picks someone (the commands on the right are for them), and a click on whoever's picked opens their
            // profile. Pointing alone changes nothing, so the mouse can cross other bars on its way to the commands.
            if (hov && !sel && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) partySel = key;
            if (hov && onLine) homeHelp = "What you're up to right now. Everyone sees it.";
            else if (hov && !onBadge && !onPill)
                homeHelp = me ? c == null ? "Link this character, so people can see its profile." : "Your character info." : onNet ? $"{m.Name}'s character info." : $"{m.Name} isn't on Commsphere.";
            if (onBadge && hov) ImGui.SetTooltip(c!.Status.Ic == 1 ? "Click to go Out of Character" : "Click to go In Character");
            var mm = m;
            RightClickMenu(at, at + new Vector2(w, h), m.Name, () => MemberCommands(mm, mm.Name == members[0].Name).Where(x => x.Label != "Send Tell" && !GameLabels.Contains(x.Label)).Select(x => new MenuItem(x.Label, x.Do, Gap: x.Gap)).Concat(GameMenu.For(mm.Name, mm.World)).ToList());
            if (hov && !onNet && !me && prof != null) ImGui.SetTooltip($"{m.Name} isn't on Commsphere.");
            MemberBar(at, w, h, m, me ? MyProfile() : prof, sel, hov && !onBadge, me, i < nearFrom ? BarKind.Party : alts ? BarKind.Alt : BarKind.Nearby);
            if (last) y += h + 8 * S;
            if (i == 0 && steps) { SetupSteps(new Vector2(x0 + 6 * S, y), new Vector2(bx1, y + stepsH - 10 * S), m.Name, c); y += stepsH; }
        }
        if (!bandDone && members.Count > 0) NearBand();
        if (!alts && c != null && y + 112 * S <= footY) TonightBlock(x0 + 6 * S, bx1, y + 6 * S, footY - 8 * S);
        if (editCurrently) { editCurrently = false; ImGui.OpenPopup("curpop"); }
        CurrentlyPopup();
        if (askPop != null) { ImGui.OpenPopup(askPop); askPop = null; }
        if (askWho != null) { ThankPopup(askWho); BondPopup(askWho); }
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
                : $"{members.Count} in party  \u00B7  {(members.Count(x => x.Off) is > 0 and var off ? $"{off} offline  \u00B7  " : "")}{members.Count(mm2 => Plugin.Cache.GetGentle(mm2.Name, mm2.World)?.Found == true)} on Commsphere" + (others.Count > 0 ? $"  \u00B7  {others.Count} nearby" : "");
            using (Use(Small)) Text(new Vector2(fx1 - 10 * S - Measure(count).X, ly + (lh - Measure(count).Y) / 2), count, Aqua);
            using (Use(Menu)) Text(new Vector2(x0 + 22 * S, ly + (lh - Measure(where).Y) / 2), where, White);
        }

        // the command box, for whoever's picked
        var pick = everyone.FirstOrDefault(m => Configuration.Key(m.Name, m.World) == partySel);
        if (pick.Name != null) CommandBox(new Vector2(bx1 + 16 * S, barsTop - 14 * S), cmdW, footY - 8 * S, pick, members.Count > 0 && pick.Name == members[0].Name);
    }

    /// <summary>
    /// How Home shares its space: your party (in two columns from four people up), the people nearby, and Tonight.
    /// The bars get a little lower, then fewer people nearby show, before Tonight has to go.
    /// </summary>
    internal static (int Cols, float BarH, int Near) HomeFit(int party, int near, float room, float s)
    {
        var tall = Math.Clamp((room - 46 * s) / 7 - 8 * s, 38 * s, 80 * s);
        if (party == 0) return (1, tall, near);
        var cols = party >= 4 ? 2 : 1;
        var rows = (party + cols - 1) / cols;
        near = Math.Min(near, cols == 2 ? 4 : 3);
        var least = Math.Min(near, cols);
        foreach (var tonight in new[] { 180 * s, 112 * s })
            for (var k = near; k >= least; k -= cols)
            {
                var h = (room - 44 * s - tonight) / (rows + (k + cols - 1) / cols) - 8 * s;
                if (h >= (k > least ? 46 : 40) * s) return (cols, Math.Min(h, tall), k);
            }
        return (cols, Math.Clamp((room - 44 * s) / (rows + (least > 0 ? 1 : 0)) - 8 * s, 38 * s, tall), least);
    }

    /// <summary>Your own profile, as the bar shows it (from your account, so it's right away and always current).</summary>
    private static PublicProfile? MyProfile()
    {
        var c = Ses.Current;
        if (c == null) return null;
        return new PublicProfile { Found = true, Name = c.Name, World = c.World, Status = c.Status, Card = Ses.CardById(c.ActiveCard) };
    }

    /// <summary>What's left to do before people can read this character's profile, one box a step. The next one is lit, and opens where it's done.</summary>
    private void SetupSteps(Vector2 a, Vector2 b, string name, MyCharacter? c)
    {
        DL.AddRectFilled(a, b, U(0.03f, 0.05f, 0.2f, 0.88f));
        DL.AddRect(a, b, U(Gold with { W = 0.7f }), 0, ImDrawFlags.None, 1.4f * S);
        var first = name.Split(' ')[0];
        using (Use(Menu)) Text(a + new Vector2(14, 7) * S, Fit($"Set up {name}", b.X - a.X - 28 * S), Gold);
        var at = c == null ? 0 : 1;
        var none = Ses.Me == null || Ses.Me.Cards.Count == 0;
        (string Head, string Body, Action Do)[] all =
        [
            ("1. Link", $"Show that {first} is yours. It takes a minute, once.", ToLink),
            ("2. Profile", c == null ? $"{first} gets one automatically. Fill in what people read." : none ? $"Write what people read about {first}." : $"Choose which one {first} uses, or write a new one.", () => { show = Show.About; Page = Page.Cards; }),
            ("3. In Character", "Select the round badge on your bar when you're up for RP.", () => { }),
        ];
        var gap = 10 * S;
        var w = (b.X - a.X - 28 * S - gap * 2) / 3;
        for (var i = 0; i < all.Length; i++)
        {
            var p = new Vector2(a.X + 14 * S + i * (w + gap), a.Y + 38 * S);
            var q = new Vector2(p.X + w, b.Y - 10 * S);
            var now = i == at;
            var done = i < at;
            var (clicked, hov) = Hit($"##step{i}", p, q - p);
            if (now) BlueBar(p, q); else DL.AddRectFilled(p, q, U(0.05f, 0.1f, 0.26f, 0.8f));
            DL.AddRect(p, q, U(now ? hov ? White : Gold : BarEdge with { W = 0.35f }), 0, ImDrawFlags.None, (now ? 2f : 1f) * S);
            var dim = now ? 1f : 0.6f;
            using (Use(Menu)) Text(p + new Vector2(12, 6) * S, Fit(all[i].Head, w - (done ? 80 : 24) * S), done ? Green : now ? White : White with { W = dim });
            using (Use(Small))
            {
                if (done) TextRight(new Vector2(q.X - 10 * S, p.Y + 10 * S), "Done", Green);
                TextWrapped(p + new Vector2(12, 34) * S, all[i].Body, White with { W = dim }, q.X - 10 * S);
            }
            if (!now) continue;
            if (hov) { Cursor(new Vector2(p.X - 4 * S, (p.Y + q.Y) / 2)); homeHelp = i == 0 ? $"Link {name}." : $"Choose {first}'s profile."; }
            if (clicked) { Sfx.Request(Sfx.Kind.Confirm); all[i].Do(); }
        }
    }

    private readonly record struct Command(string Label, Action Do, bool Gap = false, int Badge = 0, bool Dim = false, string Help = "");

    /// <summary>What a command does, in a line, for the Help strip.</summary>
    private static string CommandHelp(string label) => label switch
    {
        "Profile" => "Character info, full screen.",
        "Send Friend Request" => "Ask to add them to your friend list.",
        "Kick From Party" => "Remove them from your party.",
        "Items" => "The bag: things you carry, gifts waiting, stashes.",
        "Give Item" => "Hand them something from your bag.",
        "Workshop" => "Make your own items, letters and books.",
        "Quests" => "Play quests people have made, and make your own.",
        "Journal" => "Your quests, memories of your scenes, and memory spheres.",
        "Profiles" => "Your profiles, pets, bonds, linked characters and look.",
        "Directory" => "Everyone on Commsphere: look people up, see who's around.",
        "Config" => "Settings: windows, sounds, filters, the RP map.",
        "Help" => "How everything works, and what's new.",
        "Moderation" => "Reports and moderation tools.",
        "Conditions" => "What's affecting you right now: injured, drunk, soaked...",
        "My status" => "In or Out of Character, what you're up to, your OOC note.",
        "Edit profile" => "Change the profile this character uses.",
        "Pick a profile" => "Choose which profile this character uses.",
        "Pets" => "Your pets' profiles.",
        "Send Tell" => "Start a tell to them in chat.",
        "Bond" => "What they are to you: rival, sibling, old flame...",
        "Thank" => "A note after a good scene.",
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
            if (c == null) list.Add(new Command("Link character", ToLink, Help: "Link this character, so people can see its profile."));
            list.Add(new Command("Profile", () => { if (c != null) { ShowPlayer(c.Name, c.World); profileReturn = Page.Party; } }, Dim: c == null));
            list.Add(new Command(Scenes.Current != null ? "Scene: " + Scenes.Current.Title : "Scene", () => Plugin.SceneWin.IsOpen = true, Dim: c == null));
            list.Add(new Command("Conditions", EditConditions, Dim: c == null));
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
            list.Add(new Command("Profile", () => OpenFromParty(m, Show.About)));
            list.Add(new Command("Give Item", () => GiveTo(m.Name, m.World)));
            list.Add(new Command("Send Tell", () => GameMenu.Tell(m.Name, m.World)));
            if (Ses.Current != null)
            {
                list.Add(new Command("Bond", () => { askWho = prof; askPop = "bondpop"; }));
                list.Add(new Command("Thank", () => { thankText = ""; askWho = prof; askPop = "thankpop"; }));
            }
            GameOnes(list, m);
            for (var i = 1; i < CardPanel.ShowNames.Length; i++)
            {
                var section = (Show)i;
                if (section == Show.Pets && prof!.Pets.Count == 0) continue;
                list.Add(new Command(CardPanel.ShowNames[i], () => OpenFromParty(m, section), Gap: i == 1));
            }
        }
        else
        {
            list.Add(new Command("Send Tell", () => GameMenu.Tell(m.Name, m.World)));
            GameOnes(list, m);
        }
        return list;
    }

    /// <summary>Friend request and kick, when they apply.</summary>
    private static void GameOnes(List<Command> list, Member m)
    {
        foreach (var label in GameLabels)
            if (GameMenu.One(m.Name, m.World, label) is { } it) list.Add(new Command(label, it.Do));
    }

    private static readonly string[] GameLabels = ["Send Friend Request", "Kick From Party"];

    /// <summary>Opens your bag to pick something to hand them.</summary>
    public void GiveTo(string name, string world)
    {
        giveTo = (name, world);
        itemsFor = null;
        bankFor = null;
        itemsTab = 0;
        bagOpen = null;
        Page = Page.Items;
        IsOpen = true;
        Workshop.Load();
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
            new("Quests", () => OpenQuests(2)),
            new("Journal", () => { Page = Page.Journal; journalTab = Crew.Unanswered > 0 ? 0 : Story.NewMemories > 0 ? 1 : journalTab; }, Badge: Story.NewMemories + Crew.Unanswered),
            new("Profiles", () => { show = Show.About; Page = Story.BondsWaiting > 0 ? Page.Bonds : Page.Cards; }, Badge: Story.BondsWaiting),
            new("Directory", () => { if (Story.GroupsWaiting > 0) OpenNews("groups"); else { show = Show.About; Page = Page.Directory; } }, Badge: Story.GroupsWaiting),
            new("Config", () => Page = Page.Settings),
            new("Help", () => Plugin.Tutorial.Open()),
        };
        if (Ses.Me?.Admin == true) list.Add(new Command("Moderation", () => Page = Page.Moderation));
        return list;
    }

    /// <summary>
    /// The one menu, on the right like the game's party menu: the picked person's commands first (gold heading
    /// says whose), then a line, then everything else. The hand only shows on the one you point at.
    /// </summary>
    private void CommandBox(Vector2 p, float w, float maxY, Member m, bool me)
    {
        var all = MemberCommands(m, me);
        var cmds = (me ? all.Take(6) : all.TakeWhile(x => !x.Gap)).ToList();   // the rest are on the right-click menu
        var rest = MenuCommands();
        var prof = me ? MyProfile() : Plugin.Cache.GetGentle(m.Name, m.World);
        var who = prof?.Card?.DisplayName(m.Name) ?? m.Name;
        // (no heading: the bar you're pointing at is lit, so it's clear whose commands these are)
        var rowH = 34 * S;
        var lineH = 16 * S;
        var topRows = Math.Max(1, cmds.Count);
        // a long list closes up a little rather than running past the bottom
        rowH = Math.Clamp((maxY - p.Y - 14 * S - lineH - 20 * S) / (topRows + rest.Count), 24 * S, rowH);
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
                Text(tp, Fit(cmd.Label, w - (cmd.Badge > 0 ? 90 : 62) * S), cmd.Dim ? Soft with { W = 0.6f } : hov ? White : new Vector4(0.88f, 0.86f, 1f, 0.9f));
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
            if (Options.Btn("Save") || enter)
            {
                Ses.SaveStatus(c, c.Status.Ic, c.Status.Pstatus, currentlyEdit.Trim(), c.Status.Ooc);
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (Options.Btn("Clear")) { Ses.SaveStatus(c, c.Status.Ic, c.Status.Pstatus, "", c.Status.Ooc); ImGui.CloseCurrentPopup(); }
            ImGui.SameLine();
            if (Options.Btn("More (OOC note, mode)...")) { Page = Page.Broadcast; ImGui.CloseCurrentPopup(); }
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

    private List<Aura> auraEdit = [];
    private string auraName = "";
    private uint auraIcon;
    private int auraTime = 2;
    private static readonly string[] AuraTimes = ["15 minutes", "30 minutes", "1 hour", "3 hours", "Until I remove it"];
    private static readonly int[] AuraMinutes = [15, 30, 60, 180, 0];
    private static readonly string[] AuraPresets = ["Injured", "Bleeding", "Drunk", "Tipsy", "Soaked", "Exhausted", "Disguised", "Masked", "Sick", "Armed", "On duty", "Busy working"];

    private bool auraOpen, auraShown, auraChanged;

    /// <summary>Opens the Conditions box (from the menu, or by clicking a condition on your own profile).</summary>
    private void EditConditions()
    {
        auraEdit = Ses.Current?.Status.Auras.Where(x => x.Live).Select(x => new Aura { Name = x.Name, Icon = x.Icon, Color = x.Color, Until = x.Until, Note = x.Note }).ToList() ?? [];
        auraName = ""; auraIcon = 0; auraChanged = false;
        auraOpen = true;
    }

    private void PutCondition(string name)
    {
        name = name.Trim();
        if (name == "" || auraEdit.Count >= 8 && auraEdit.All(x => !x.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return;
        auraEdit.RemoveAll(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        var min = AuraMinutes[Math.Clamp(auraTime, 0, AuraMinutes.Length - 1)];
        auraEdit.Add(new Aura { Name = name, Icon = auraIcon, Until = min == 0 ? 0 : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + min * 60_000L });
        auraName = ""; auraIcon = 0; auraChanged = true;
    }

    /// <summary>
    /// Your conditions (Extended's auras): what's wrong with or true of your character right now, shown to everyone.
    /// Picking one puts it on, picking it again takes it off; closing the box saves.
    /// </summary>
    private void AuraPopup()
    {
        if (auraOpen) { auraOpen = false; auraShown = true; ImGui.OpenPopup("aurapop"); }
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("aurapop"))
        {
            ImGui.SetWindowFontScale(Blitz.Fs);
            Options.VioletTitle("Conditions");
            ImGui.TextColored(Aqua, "Lasts");
            ImGui.SameLine();
            Options.Dropdown("##auratime", "For", ref auraTime, AuraTimes, 180 * S);
            ImGui.Dummy(new Vector2(1, 2 * S));
            // the usual ones, then any of your own: lit when they're on
            var names = AuraPresets.Concat(auraEdit.Select(a => a.Name).Where(n => !AuraPresets.Contains(n))).ToList();
            for (var i = 0; i < names.Count; i++)
            {
                if (i % 4 != 0) ImGui.SameLine();
                var on = auraEdit.FirstOrDefault(a => a.Name == names[i]);
                var p = ImGui.GetCursorScreenPos();
                var sz = new Vector2(138, 30) * S;
                ImGui.Dummy(sz);
                var (clicked, hov) = Hit($"##aura{i}", p, sz);
                DL.AddRectFilled(p, p + sz, on != null ? U(0.36f, 0.2f, 0.85f, 0.95f) : U(0.02f, 0.09f, 0.22f, 0.9f), 4 * S);
                DL.AddRect(p, p + sz, U(hov ? Gold : on != null ? White : Teal with { W = 0.45f }), 4 * S, ImDrawFlags.None, 1.3f * S);
                using (Use(Small))
                {
                    var left = on?.Left() ?? "";
                    var lw = left != "" ? Measure(left).X + 8 * S : 0;
                    var ix = on is { Icon: > 0 } ? 24 * S : 0;
                    if (ix > 0) GameIcon(on!.Icon, p + new Vector2(6 * S, 5 * S), 20 * S);
                    Text(p + new Vector2(8 * S + ix, (sz.Y - Measure("A").Y) / 2), Fit(names[i], sz.X - 14 * S - ix - lw), on != null ? White : Soft);
                    if (left != "") Text(p + new Vector2(sz.X - lw, (sz.Y - Measure("A").Y) / 2), left, Gold);
                }
                if (!clicked) continue;
                Sfx.Request(on != null ? Sfx.Kind.Back : Sfx.Kind.Confirm);
                if (on != null) { auraEdit.Remove(on); auraChanged = true; }
                else PutCondition(names[i]);
            }
            ImGui.Dummy(new Vector2(1, 2 * S));
            var ic = auraIcon;
            if (IconPicker.Button("auraicon", ref ic, ImGui.GetFrameHeight() + 4 * S, "+")) auraIcon = ic;
            ImGui.SameLine();
            ImGui.SetNextItemWidth(300 * S);
            var enter = ImGui.InputTextWithHint("##auraname", "Something else...", ref auraName, 32, ImGuiInputTextFlags.EnterReturnsTrue);
            ImGui.SameLine();
            if (Options.Btn("Add") || enter) PutCondition(auraName);
            ImGui.EndPopup();
        }
        else if (auraShown && !ImGui.IsPopupOpen("aurapop"))
        {
            auraShown = false;
            PutCondition(auraName);   // typed but not added yet: they meant it
            if (auraChanged && Ses.Current is { } c)
            {
                var (cid, list) = (c.Id, auraEdit.ToList());
                c.Status.Auras = list;   // on screen at once
                NamePlates.Bump();
                Ses.Act(api => api.SetAuras(cid, list), _ => { Ses.Refresh(); Plugin.Cache.Forget(); }, list.Count == 0 ? "No conditions." : "Conditions saved.");
            }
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
        var narrow = w < 560 * S;   // two to a row: less beside the name
        var fp = new Vector2(p.X + (narrow ? 22 : 40) * S, p.Y + 7 * S);
        var tex = prof?.Found == true ? ImageCache.GetSmall(ImageCache.PortraitUrl(prof.Status, card), (int)face, (int)face) : null;
        PicStyle.Draw(DL, fp, new Vector2(face), card?.Characteristics, tex, 2 * S);

        // round badge on the right
        var badgeR = h * 0.36f;
        var bc = new Vector2(b.X - badgeR - 12 * S, p.Y + h / 2);
        var infoRight = bc.X - badgeR - 14 * S;
        if (prof?.Found == true && (prof.Status.Lfrp || me)) infoRight -= 72 * S;   // room for the LFRP pill
        float iw;
        using (Use(Small))
        {
            var c = card?.Characteristics;
            var l1 = c == null ? me ? (Ses.SignedIn && Ses.Me == null ? "Loading..." : "Not linked yet") : (prof == null ? "Checking..." : "Not on Commsphere") : string.Join(" \u00B7 ", new[] { c.Race, c.Job }.Where(s => s.Trim() != "").DefaultIfEmpty("On Commsphere"));
            if (narrow && c != null) l1 = c.Race.Trim() != "" ? c.Race.Trim() : c.Job.Trim();
            var l2 = narrow && m.Level > 0 ? $"Lv{m.Level} {m.Job}" + (m.Distance >= 0 ? $"  \u00B7  {m.Distance:0}y" : "")
                : (m.Level > 0 ? $"Lv{m.Level} {m.Job}  \u00B7  " : "") + Disguise.Home(m.World) + (m.Distance >= 0 ? $"  \u00B7  {m.Distance:0}y" : "");
            if (m.Off) (l1, l2) = ("Offline", m.World);
            iw = Math.Max(Measure(l1).X, Measure(l2).X);
            var ly = h < 56 * S ? 4 * S : 12 * S;
            Text(new Vector2(infoRight - Measure(l1).X, p.Y + ly), l1, m.Off ? Soft : card != null ? Aqua : Soft);
            Text(new Vector2(infoRight - Measure(l2).X, p.Y + h - ly - Measure(l2).Y), l2, Soft);
        }
        var nameX = fp.X + face + 16 * S;
        // what they're up to, and their conditions, on a second line under the name (when the bar is tall enough for two)
        var auras = prof?.Found == true ? prof.Status.Auras.Where(a => a.Live).Take(4).ToList() : [];
        var doing = !m.Off && prof?.Found == true ? prof.Status.Currently.Trim().ReplaceLineEndings(" ") : "";
        var two = h >= 56 * S && (doing != "" || auras.Count > 0 || me);
        float smallH;
        using (Use(Small)) smallH = Measure("Ag").Y;
        var lineY = p.Y + h - smallH - 7 * S;
        using (Use(h < 56 * S ? Menu : Blitz.Title))
        {
            var n = card?.DisplayName(m.Name) ?? m.Name;
            var nc = m.Off ? White with { W = 0.5f } : me ? Gold : card != null ? FromHex(card.Characteristics.NameColor, White) : White;
            Text(new Vector2(nameX, two ? lineY - Measure(n).Y + 3 * S : p.Y + (h - Measure(n).Y) / 2), Fit(n, infoRight - iw - 20 * S - nameX), nc);
        }
        // looking for RP: a green pill by the badge (yours is a switch, shown dim when off)
        var lf = !m.Off && prof?.Found == true && prof.Status.Lfrp;
        if (lf || (me && prof?.Found == true))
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
                    var t = Fit(doing != "" ? doing : prof?.Found == true ? "Say what your character is up to..." : "Select to link this character.", room);
                    var end = new Vector2(ax + Measure(t).X, lineY + smallH);
                    var over = me && ImGui.IsMouseHoveringRect(new Vector2(ax, lineY - 3 * S), end + new Vector2(6 * S, 5 * S));
                    Text(new Vector2(ax, lineY), t, over ? White : doing != "" ? Aqua : prof?.Found == true ? Soft : White);
                    if (over) DL.AddLine(new Vector2(ax, end.Y + 1 * S), new Vector2(end.X, end.Y + 1 * S), U(Gold), 1.4f * S);
                    if (me) myLine = (new Vector2(ax, lineY - 3 * S), end + new Vector2(6 * S, 5 * S));
                }
        }
        DL.AddCircleFilled(bc, badgeR + 2 * S, U(me ? Gold with { W = 0.8f } : new Vector4(0.55f, 0.6f, 0.7f, 1f)), 32);
        DL.AddCircleFilled(bc, badgeR, U(0.02f, 0.02f, 0.04f, 1f), 32);
        using (Use(h < 56 * S ? Small : Menu))
        {
            var ic = prof?.Found == true && prof.Status.Ic == 1;
            ic &= !m.Off;
            var t = m.Off || prof?.Found != true ? "\u2014" : ic ? "IC" : "OOC";
            var ts = Measure(t);
            Text(bc - ts / 2, t, ic ? Green : new Vector4(0.7f, 0.72f, 0.78f, 1f));
        }
    }
}
