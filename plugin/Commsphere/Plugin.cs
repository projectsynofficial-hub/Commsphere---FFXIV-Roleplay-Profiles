using Commsphere.UI;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace Commsphere;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] public static IDalamudPluginInterface Pi { get; private set; } = null!;
    [PluginService] public static ICommandManager Cmd { get; private set; } = null!;
    [PluginService] public static IObjectTable Ot { get; private set; } = null!;
    [PluginService] public static ITargetManager Tm { get; private set; } = null!;
    [PluginService] public static ITextureProvider Tp { get; private set; } = null!;
    [PluginService] public static IPluginLog Log { get; private set; } = null!;
    [PluginService] public static IClientState Cs { get; private set; } = null!;
    [PluginService] public static IDataManager Dm { get; private set; } = null!;
    [PluginService] public static IFramework Framework { get; private set; } = null!;
    [PluginService] public static ICondition Cond { get; private set; } = null!;
    [PluginService] public static IChatGui Chat { get; private set; } = null!;
    [PluginService] public static IToastGui Toast { get; private set; } = null!;
    [PluginService] public static IContextMenu Cm { get; private set; } = null!;
    [PluginService] public static IPartyFinderGui Pf { get; private set; } = null!;
    [PluginService] public static INamePlateGui Plates { get; private set; } = null!;
    [PluginService] public static IGameGui Gui { get; private set; } = null!;
    [PluginService] public static IPartyList Party { get; private set; } = null!;
    [PluginService] public static IKeyState Keys { get; private set; } = null!;
    [PluginService] public static IAddonLifecycle Life { get; private set; } = null!;
    [PluginService] public static ISigScanner Sigs { get; private set; } = null!;
    [PluginService] public static IGameInteropProvider Hooks { get; private set; } = null!;

    public static Configuration Config { get; private set; } = null!;
    public static Api Api { get; private set; } = null!;
    public static Session Session { get; private set; } = null!;
    public static ProfileCache Cache { get; private set; } = null!;
    public static MainWindow Main { get; private set; } = null!;
    public static NpcWindow Npc { get; private set; } = null!;
    public static UI.CommandMenuWindow Menu { get; private set; } = null!;
    public static UI.DocumentWindow Doc { get; private set; } = null!;
    public static UI.DialogueWindow Talk { get; private set; } = null!;
    public static UI.SceneWindow SceneWin { get; private set; } = null!;
    public static UI.SphereWindow SphereWin { get; private set; } = null!;
    public static UI.ScoreWindow Score { get; private set; } = null!;
    public static UI.ItemViewWindow ItemView { get; private set; } = null!;
    public static UI.TutorialWindow Tutorial { get; private set; } = null!;
    public static UI.BattleSetupWindow BattleSetup { get; private set; } = null!;
    public static UI.ChallengeWindow Challenge { get; private set; } = null!;
    public static UI.PartsWindow Parts { get; private set; } = null!;
    public static UI.SetupWindow Setup { get; private set; } = null!;
    public static UI.QuestCardWindow QuestCard { get; private set; } = null!;

    private readonly WindowSystem windows = new("Commsphere");

    // automation state
    private DateTime nextTick = DateTime.MinValue;
    private bool inDuty;
    private bool wasOnAirBeforeDuty;
    private int? wantIc;
    private bool welcomed;
    private uint lastJob;

    public Plugin()
    {
        Config = Pi.GetPluginConfig() as Configuration ?? new Configuration();
        Config.Tidy();
        Workshop.CountOld();
        Api = new Api(Config);
        Session = new Session(Api, Config);
        Cache = new ProfileCache(Api);
        Blitz.BuildFonts();

        Main = new MainWindow();
        windows.AddWindow(Main);
        windows.AddWindow(new TargetStrip());
        windows.AddWindow(new Toolbar());
        windows.AddWindow(new HoverCard());
        Npc = new NpcWindow();
        windows.AddWindow(Npc);
        Menu = new UI.CommandMenuWindow();
        windows.AddWindow(Menu);
        Doc = new UI.DocumentWindow();
        windows.AddWindow(Doc);
        Talk = new UI.DialogueWindow();
        windows.AddWindow(Talk);
        SceneWin = new UI.SceneWindow();
        windows.AddWindow(SceneWin);
        SphereWin = new UI.SphereWindow();
        windows.AddWindow(SphereWin);
        Score = new UI.ScoreWindow();
        windows.AddWindow(Score);
        ItemView = new UI.ItemViewWindow();
        windows.AddWindow(ItemView);
        Tutorial = new UI.TutorialWindow();
        windows.AddWindow(Tutorial);
        BattleSetup = new UI.BattleSetupWindow();
        windows.AddWindow(BattleSetup);
        Challenge = new UI.ChallengeWindow();
        windows.AddWindow(Challenge);
        Parts = new UI.PartsWindow();
        windows.AddWindow(Parts);
        Setup = new UI.SetupWindow();
        windows.AddWindow(Setup);
        QuestCard = new UI.QuestCardWindow();
        windows.AddWindow(QuestCard);

        Cmd.AddHandler("/commsphere", new CommandInfo(OnCommand) { HelpMessage = "Open the Commsphere RP Network window." });
        Cmd.AddHandler("/sphere", new CommandInfo(OnCommand) { HelpMessage = "Open Commsphere. \"/sphere on\" / \"/sphere off\": in or out of character. \"/sphere npc\": NPC speech. \"/sphere scene\": the Scene window. \"/sphere help\": how it all works." });

        Pi.UiBuilder.Draw += windows.Draw;
        Pi.UiBuilder.Draw += Sfx.Flush;
        Pi.UiBuilder.Draw += ThemeSong.Tick;
        Pi.UiBuilder.Draw += UI.MapOverlay.Draw;
        Pi.UiBuilder.Draw += UI.SphereOverlay.Draw;
        Pi.UiBuilder.Draw += UI.NativeMenuIcon.Draw;
        Pi.UiBuilder.Draw += UI.QuestOverlay.Draw;
        Pi.UiBuilder.Draw += UI.SaveMenu.Draw;
        Pi.UiBuilder.Draw += UI.BattleHud.Draw;
        Pi.UiBuilder.Draw += UI.GameCursor.Apply;
        Pi.UiBuilder.OpenMainUi += OpenMain;
        Pi.UiBuilder.OpenConfigUi += OpenSettings;
        Cs.Login += OnLogin;
        Cs.Logout += OnLogout;
        Framework.Update += Main.TakeKeys;
        Framework.Update += Doc.TakeKeys;
        Framework.Update += Talk.TakeKeys;
        Framework.Update += Tutorial.TakeKeys;
        Framework.Update += OnUpdate;
        Framework.Update += CombatTick;
        Cm.OnMenuOpened += OnMenu;
        PfWatch.Init();
        Disguise.Init();
        Everyone.Init();
        ChatNames.Init();
        NamePlates.Init();
        RollCommand.Init();
        RollStats.Init();
        Story.Init();
        Cues.Init();
        BattleScreen.Init();
        HudStats.Init();
        QuestLink.Init();
        Things.Init();
        Typing.Init();
        FoeMoves.Start();

        if (Session.SignedIn && !string.IsNullOrEmpty(Config.ServerUrl))
            Session.Refresh();
    }

    private DateTime nextQuest;

    private void CombatTick(IFramework framework)
    {
        try { Disguise.Tick(); } catch (Exception e) { Log.Debug("Commsphere names: " + e.Message); }
        try { Duel.Tick(); } catch (Exception e) { Log.Error(e, "Commsphere battle requests"); }
        try { Spectate.Tick(); } catch (Exception e) { Log.Error(e, "Commsphere battles nearby"); }
        CombatStage.Tick();
        FoeMoves.Tick();
        try { HudStats.Tick(); QuestLink.Tick(); Typing.Tick(); } catch (Exception e) { Log.Debug("Commsphere: for the HUD: " + e.Message); }
        try { Vitals.Tick(); } catch (Exception e) { Log.Error(e, "Commsphere: between battles"); }
        try { WeaponGlow.Tick(); } catch (Exception e) { Log.Error(e, "Commsphere: weapon effects"); }
        try { Subtitles.Tick(); Cast.Frame(); Stand.Frame(); Things.Frame(); if (DateTime.UtcNow >= nextQuest) { nextQuest = DateTime.UtcNow.AddMilliseconds(100); Crew.Tick(); Roles.Tick(); Following.Tick(); UI.MainWindow.Recording(); } } catch (Exception e) { Log.Error(e, "Commsphere: quests"); }
        try { Unseen.Tick(); Wander.Tick(); } catch (Exception e) { Log.Error(e, "Commsphere: out in the world"); }
        try { Parking.Frame(); } catch (Exception e) { Log.Error(e, "Commsphere: parked mounts"); }
        BattleTrace.Tick();
        ArcadeTrace.Tick();
    }

    /// <summary>The battle setup, with your target on the other side.</summary>
    public static void OpenFight()
    {
        if (BattleStats.WhyNot is { Length: > 0 } why) { Chat.Print("[Commsphere] " + why); return; }
        BattleSetup.Show();
    }

    private void OpenMain() => Main.IsOpen = true;

    private void OpenSettings()
    {
        Main.Page = Page.Settings;
        Main.IsOpen = true;
    }

    private void OnLogout(int type, int code)
    {
        Beat.Bye();
        Parking.Out();
    }

    private void OnLogin()
    {
        Cache.Forget();
        Workshop.Reset();
        Story.Reset();
        Following.StopTest();
        welcomed = false;
        if (Session.SignedIn && !string.IsNullOrEmpty(Config.ServerUrl))
            Session.Refresh();
    }

    private void OnCommand(string command, string args)
    {
        var a = args.Trim().ToLowerInvariant();
        var c = Session.Current;
        if ((a == "on" || a == "off") && c != null)
        {
            SetOnAir(a == "on");
            return;
        }
        if (a == "npc")
        {
            Npc.IsOpen = !Npc.IsOpen;
            return;
        }
        if (a is "tutorial" or "help" or "tour" || a.StartsWith("help "))
        {
            Tutorial.Open(find: a.StartsWith("help ") ? a[5..] : "");
            return;
        }
        if (a == "arcade") { ArcadeTrace.Toggle(); return; }
        if (a == "setup") { Setup.Open(); return; }
        if (a is "parts" or "roles") { Parts.List(); return; }
        if (a is "fight" or "battle")
        {
            OpenFight();
            return;
        }
        if (a is "fight stop" or "battle stop")
        {
            CombatStage.Stop();
            return;
        }
        if (a == "hud")
        {
            Config.HudBattle = !Config.HudBattle;
            Config.Save();
            Chat.Print("[Commsphere] Battle mode on Blitz HUD is " + (!Config.HudBattle ? "off." : c == null || c.Status.Ic != 1 ? "on. It shows once you're In Character." : "on."));
            return;
        }
        if (a is "park" or "unpark")
        {
            if (Parking.Mine) { Parking.PutAway(); return; }
            Config.LeaveMount = !Config.LeaveMount;
            Config.Save();
            Chat.Print("[Commsphere] " + (Config.LeaveMount ? "Your mount stays where you get off it, until you leave the zone." : "Your mount goes away when you get off it, as usual."));
            return;
        }
        if (a == "scene")
        {
            SceneWin.IsOpen = !SceneWin.IsOpen;
            return;
        }
        Main.IsOpen = !Main.IsOpen;
    }

    /// <summary>
    /// Go On Air (IC) or Off-air (OOC). With "Follow the RP tag" on, this also turns the game's
    /// Role-playing status on or off, the way TRP3 ties IC/OOC to your status.
    /// </summary>
    public static void SetOnAir(bool on)
    {
        Sfx.Request(on ? Sfx.Kind.OnAir : Sfx.Kind.OffAir);
        var c = Session.Current;
        if (Config.FollowRpTag && Cs.IsLoggedIn)
            RpTag.Set(on);
        if (c != null && c.Status.Ic != (on ? 1 : 0))
            Session.SaveStatus(c, on ? 1 : 0, c.Status.Pstatus, c.Status.Currently, c.Status.Ooc);
    }

    // ---------- right-click menu ----------

    /// <summary>
    /// The menu's for another player: one that's there, or a name in chat or on one of the game's lists. Their minions, mounts and
    /// fashion accessories have menus too, with a name and a world on them, and none of this is for those.
    /// </summary>
    private static bool ForPlayer(IMenuOpenedArgs args, MenuTargetDefault t)
    {
        if (t.TargetObject is { } o) return o is IPlayerCharacter;
        if (args.AddonName is null or "" or "NamePlate" or "_TargetInfo" or "_TargetInfoMainTarget") return false;      // it's for something out there, and that isn't a player
        var w = t.TargetName.Split(' ');
        return w.Length == 2 && w.All(x => x.Length is > 1 and < 16 && char.IsLetter(x[0])) && t.TargetHomeWorld.ValueNullable is { IsPublic: true };
    }

    /// <summary>Somebody or something that could be fought: an enemy, a dummy or an NPC, and nothing that only follows a player about.</summary>
    private static bool Fightable(Dalamud.Game.ClientState.Objects.Types.IGameObject o) =>
        o.ObjectKind is Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc || o.ObjectKind is Dalamud.Game.ClientState.Objects.Enums.ObjectKind.BattleNpc && o.SubKind is 5 or 9;

    private void OnMenu(IMenuOpenedArgs args)
    {
        // whichever menu this is, the last one's lines are done with: their places in it are used again for whatever's in this one
        UI.NativeMenuIcon.Begin();
        if (!Config.ContextMenu || string.IsNullOrEmpty(Config.ServerUrl) || args.MenuType != ContextMenuType.Default)
            return;
        if (args.Target is not MenuTargetDefault t || string.IsNullOrEmpty(t.TargetName))
            return;

        string world;
        try
        {
            world = t.TargetHomeWorld.Value.Name.ExtractText();
        }
        catch
        {
            return;
        }
        if (string.IsNullOrEmpty(world))
            return;

        // an enemy's menu (a striking dummy's, say) may not say which object it's for, but it's always your target's
        var who = t.TargetObject ?? (Tm.Target?.Name.TextValue == t.TargetName ? Tm.Target : null);
        if (BattleStats.Can && who != null && who.GameObjectId != Ot.LocalPlayer?.GameObjectId && !CombatStage.Busy)
        {
            // another player is asked first; anything else just fights
            if (who is IPlayerCharacter)
            {
                if (Session.Current != null && Spectate.Fighting(who.GameObjectId)) args.AddMenuItem(UI.NativeMenuIcon.Line("Join Battle", () => Duel.Join(t.TargetName, world)));
                else if (Session.Current != null) args.AddMenuItem(UI.NativeMenuIcon.Line("Battle", () => { Tm.Target = who; if (CombatStage.CloseEnough(who)) Challenge.Ask(t.TargetName, world); }));
            }
            else if (Fightable(who)) args.AddMenuItem(UI.NativeMenuIcon.Line("Start a Battle", () => { Tm.Target = who; if (CombatStage.CloseEnough(who)) OpenFight(); }));
        }

        if (!ForPlayer(args, t)) return;
        var name = t.TargetName;
        var local = Session.LocalCharacter();
        if (local != null && local.Value.Name == name && local.Value.World == world)
        {
            var c = Session.Current;
            if (c == null)
                return;
            var on = c.Status.Ic == 1;
            args.AddMenuItem(UI.NativeMenuIcon.Line(on ? "Go Out of Character" : "Go In Character", () => SetOnAir(!on)));
            return;
        }

        args.AddMenuItem(UI.NativeMenuIcon.Line("Open profile", () => Main.ShowPlayer(name, world)));
        // the sync plugins put their own option on someone you click out in the world; from chat and lists it's only here
        foreach (var item in UI.GameMenu.Sync(name, world))
        {
            var world3d = string.IsNullOrEmpty(args.AddonName);
            if (item.Off ? !world3d || !item.Label.StartsWith("Paired") : world3d) continue;
            var line = UI.NativeMenuIcon.Line(item.Label, item.Do);
            line.IsEnabled = !item.Off;
            args.AddMenuItem(line);
        }
        if (UI.Moderators.Offer(name, world) is { } add) args.AddMenuItem(UI.NativeMenuIcon.Line(add ? "Make Moderator" : "Remove Moderator", () => UI.Moderators.Ask(name, world, add)));
        // leading one: anybody can be asked along, by themselves or with a party of their own
        if (Crew.Lead && Crew.Now!.People.All(p => p.Name != name || p.World != world) && Cache.GetGentle(name, world) is { Found: true })
        {
            args.AddMenuItem(UI.NativeMenuIcon.Line("Invite to Quest", () => Crew.Invite(name, world, false)));
            args.AddMenuItem(UI.NativeMenuIcon.Line("Invite as Party Lead", () => Crew.Invite(name, world, true)));
        }
        // on a quest of their own? You can ask to come along
        else
        if (Session.Current != null && Cache.GetGentle(name, world) is { Found: true } && (!Crew.On || Crew.Now!.People.All(p => p.Name != name || p.World != world)))
            args.AddMenuItem(UI.NativeMenuIcon.Line("Join Their Quest", () => Crew.Ask(name, world)));
        // someone near you who's on Commsphere: hand them something
        if (Session.Current != null && Cache.GetGentle(name, world) is { Found: true, Card: not null } &&
            Ot.OfType<IPlayerCharacter>().Any(p => p.Name.TextValue == name && p.HomeWorld.RowId == t.TargetHomeWorld.RowId))
            args.AddMenuItem(UI.NativeMenuIcon.Line("Give Item", () => Main.GiveTo(name, world)));
    }

    // ---------- automation + login message (checked once a second) ----------

    private DateTime nextTagTry;

    private void OnUpdate(IFramework framework)
    {
        UI.SaveMenu.Keys();
        if (DateTime.UtcNow < nextTick)
            return;
        nextTick = DateTime.UtcNow.AddSeconds(1);
        PfWatch.Tick();
        NamePlates.Tick();
        RollCommand.Tick();
        Story.Tick();
        RpMap.Tick();
        try { Parking.Tick(); } catch (Exception e) { Log.Error(e, "Commsphere: parked mounts"); }
        Workshop.CheckGoals();
        Beat.Tick();
        Cache.Tick();
        Gearsets.Tick();
        BattleStats.Tick();

        var c = Session.Current;
        if (c == null || Session.Busy)
            return;
        UI.Moderators.Ensure();

        if (Config.WelcomeMessage && !welcomed)
        {
            welcomed = true;
            var card = Session.CardById(c.ActiveCard);
            Chat.Print($"[Commsphere] {(c.Status.Ic == 1 ? "In character" : "Out of character")}{(card != null ? $", using the profile \"{card.Label}\"" : "")}. /commsphere to open.");
        }

        // duties
        var duty = Cond[ConditionFlag.BoundByDuty] || Cond[ConditionFlag.BoundByDuty56] || Cond[ConditionFlag.BoundByDuty95];
        if (duty != inDuty)
        {
            inDuty = duty;
            if (duty && Config.AutoOffAirInDuty && c.Status.Ic == 1)
            {
                wasOnAirBeforeDuty = true;
                wantIc = 0;
            }
            else if (!duty && Config.AutoOnAirAfterDuty && wasOnAirBeforeDuty)
            {
                wasOnAirBeforeDuty = false;
                wantIc = 1;
            }
        }
        if (wantIc != null)
        {
            if (c.Status.Ic != wantIc.Value || (Config.FollowRpTag && RpTag.State is int t && t != wantIc.Value))
                SetOnAir(wantIc.Value == 1);
            wantIc = null;
            return;
        }

        // the game's RP tag is the source of truth: Role-playing = On Air, Online = Off-air.
        // Other statuses (AFK, Busy...) leave On Air as it is.
        if (Config.FollowRpTag && !RpTag.Settling && RpTag.State is int tag && tag != c.Status.Ic && DateTime.UtcNow >= nextTagTry)
        {
            nextTagTry = DateTime.UtcNow.AddSeconds(Session.MessageIsError ? 60 : 5);   // the server isn't taking saves: ask again in a minute, not every second
            Session.SaveStatus(c, tag, c.Status.Pstatus, c.Status.Currently, c.Status.Ooc);
            return;
        }

        // card per job
        // card per job: only when the job changes, so a card you pick by hand stays on
        var job = Ot.LocalPlayer?.ClassJob.RowId ?? 0;
        if (job == 0 || job == lastJob)
            return;
        var first = lastJob == 0;
        lastJob = job;
        if (!first && Config.JobCards.TryGetValue(job, out var cardId) && c.ActiveCard != cardId && Session.CardById(cardId) != null)
            Session.Wear(c, cardId);
    }

    public void Dispose()
    {
        Cm.OnMenuOpened -= OnMenu;
        PfWatch.Dispose();
        FoeMoves.Dispose();
        ChatNames.Dispose();
        ChatLinks.Dispose();
        Everyone.Dispose();
        Disguise.Dispose();
        NamePlates.Dispose();
        Framework.Update -= OnUpdate;
        Framework.Update -= CombatTick;
        try { Framework.RunOnFrameworkThread(() => { Cast.Clear(); Stand.Clear(); Things.Dispose(); Parking.Clear(); MountLooks.Dispose(); CombatStage.Dispose(); Unseen.ShowAll(); WeaponGlow.Dispose(); }).Wait(1000); }   // everyone back where they were
        catch (Exception e) { Log.Warning(e, "Commsphere battle: clean-up"); }
        BattleScreen.Dispose();
        HudStats.Dispose();
        QuestLink.Dispose();
        Typing.Dispose();
        Pi.UiBuilder.Draw -= UI.QuestOverlay.Draw;
        Pi.UiBuilder.Draw -= UI.SaveMenu.Draw;
        Pi.UiBuilder.Draw -= UI.BattleHud.Draw;
        Framework.Update -= Main.TakeKeys;
        Framework.Update -= Doc.TakeKeys;
        Framework.Update -= Talk.TakeKeys;
        Framework.Update -= Tutorial.TakeKeys;
        Pi.UiBuilder.Draw -= windows.Draw;
        Pi.UiBuilder.Draw -= Sfx.Flush;
        Pi.UiBuilder.Draw -= ThemeSong.Tick;
        Pi.UiBuilder.Draw -= UI.MapOverlay.Draw;
        Pi.UiBuilder.Draw -= UI.SphereOverlay.Draw;
        ThemeSong.Stop();
        RpMap.Dispose();
        Pi.UiBuilder.Draw -= UI.NativeMenuIcon.Draw;
        Pi.UiBuilder.Draw -= UI.GameCursor.Apply;
        UI.GameCursor.Dispose();
        Sfx.Dispose();
        Pi.UiBuilder.OpenMainUi -= OpenMain;
        Pi.UiBuilder.OpenConfigUi -= OpenSettings;
        Cs.Login -= OnLogin;
        Cs.Logout -= OnLogout;
        RollCommand.Dispose();
        RollStats.Dispose();
        Cues.Dispose();
        Cmd.RemoveHandler("/commsphere");
        Cmd.RemoveHandler("/sphere");
        windows.RemoveAllWindows();
        Blitz.DisposeFonts();
        ImageCache.Dispose();
        Api.Dispose();
    }
}
