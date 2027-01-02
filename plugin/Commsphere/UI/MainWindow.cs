using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Dalamud.Utility;
using Lumina.Excel.Sheets;
using Action = System.Action;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

public enum Page { Broadcast, Cards, Pets, Items, Journal, Thanks, TunedIn, Directory, Party, Characters, Customize, Settings, Moderation, Workshop, Bonds, Quests }

/// <summary>
/// The one Commsphere window, laid out like TRP3 (menu on the left, list in the middle, details on the right)
/// and drawn like FFX's Blitzball menus.
/// </summary>
public sealed partial class MainWindow : Window
{
    private static Session Ses => Plugin.Session;
    private static Configuration Cfg => Plugin.Config;
    /// <summary>Help's "Show me": go to the screen a topic is about.</summary>
    public void ShowForTutorial(string what)
    {
        IsOpen = true;
        viewing = null;
        itemsFor = null;
        giveTo = null;
        bankFor = null;
        bagOpen = null;
        switch (what)
        {
            case "home": Page = Page.Party; break;
            case "chars": Page = Page.Characters; break;
            case "cards": Page = Page.Cards; break;
            case "directory": Page = Page.Directory; dirTab = 0; break;
            case "items": Page = Page.Items; itemsTab = 0; Workshop.Load(); break;
            case "workshop": Page = Page.Workshop; itemsTab = 3; if (!Workshop.MineLoaded) Workshop.LoadCreations(); break;
            case "quests": quest = null; OpenQuests(0); break;
            case "play": quest = null; OpenQuests(2); break;
            case "journal": Page = Page.Journal; journalTab = 0; break;
            case "spheres": Page = Page.Journal; journalTab = 2; break;
            case "memories": Page = Page.Journal; journalTab = 1; Story.LoadMemories(); break;
            case "scene": Plugin.SceneWin.IsOpen = true; break;
            case "board": Page = Page.Directory; dirTab = 1; break;
            case "fcs": Page = Page.Directory; dirTab = 2; break;
            case "synth": OpenSynthesis(); break;
            case "battle": IsOpen = false; Plugin.OpenFight(); break;
            case "settings8stats": if (Ses.CardById(Ses.Current?.ActiveCard) is { } worn) { Page = Page.Cards; edit.Open(worn, 2); } else Page = Page.Cards; break;
            case "moderation" when Ses.Moderator: Page = Page.Moderation; break;
            case "settings10": Page = Page.Settings; settingsSel = 10; break;
            case ['s', 'e', 't', 't', 'i', 'n', 'g', 's', var n and >= '0' and <= '9']: Page = Page.Settings; settingsSel = n - '0'; break;
        }
        show = Show.About;
    }

    private static readonly string[] ProfileTabs = ["Profiles", "Pets", "Characters", "Bonds", "Thanks", "Automation"];
    private static readonly Page[] ProfilePages = [Page.Cards, Page.Pets, Page.Characters, Page.Bonds, Page.Thanks, Page.Customize];

    // where Back goes after a profile opened from somewhere other than Recently Seen (the Party page's Status)
    private Page? profileReturn;

    public Page Page = Page.Party;
    private string? selCard;
    private Show show = Show.About;
    private (string Name, string World)? viewing;
    private string search = "";
    private int dirFilter;
    private long selChar = -1;
    private int settingsSel;
    private readonly EditView edit = new();

    // text boxes
    private string lodestoneInput = "";
    private string serverInput = "";
    private string importText = "";
    private string reportText = "";
    private string matureWords = "";
    private long airFor = -1;
    private int airVersion = -1;
    private string airCurrently = "";
    private string airOoc = "";

    public MainWindow() : base("Commsphere RP Network###CommsphereMain",
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse |
        ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse)
    {
        Size = new Vector2(1440, 860);
        // Dalamud handles Esc for us, which also stops the game opening its system menu; OnClose turns it
        // into "step back a screen" whenever there's somewhere to go back to (see GoBack)
        RespectCloseHotkey = true;
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = MinSize, MaximumSize = new Vector2(4000, 2400) };
    }

    private static readonly float[] ScaleSteps = [0.5f, 0.6f, 0.7f, 0.8f, 0.9f, 1f, 1.1f, 1.25f, 1.4f];
    private static readonly float[] ReadSteps = [1f, 1.12f, 1.25f, 1.4f, 1.6f];
    private static readonly string[] ReadNames = ["Normal", "A bit larger", "Larger", "Large", "Largest"];
    private static readonly string[] ScaleNames = ["50%", "60%", "70%", "80%", "90%", "100%", "110%", "125%", "140%"];

    // the layout needs about this much room; it grows with the UI scale setting
    // the size the layout is drawn for at the chosen UI scale; a smaller window shrinks everything to fit
    private static Vector2 DesignSize => new Vector2(1400, 800) * Plugin.Config.UiScale;
    private static Vector2 MinSize => new(560, 320);

    // when the UI scale changes, the window is resized by the same amount (once; you can drag it after)
    private float sizedForScale = -1;
    private Vector2 lastSize;

    public override void PreDraw()
    {
        SizeConstraints = new WindowSizeConstraints { MinimumSize = MinSize, MaximumSize = new Vector2(4000, 2400) };
        var scale = Plugin.Config.UiScale;
        if (sizedForScale < 0)
            sizedForScale = scale;
        if (Math.Abs(scale - sizedForScale) > 0.001f && lastSize.X > 0)
        {
            var want = lastSize * (scale / sizedForScale);
            Size = Vector2.Max(want, MinSize);
            SizeCondition = ImGuiCond.Always;
            sizedForScale = scale;
        }
        else if (SizeCondition == ImGuiCond.Always)
        {
            // the resize happened last frame: hand the size back to the player
            Size = null;
            SizeCondition = ImGuiCond.FirstUseEver;
        }
        base.PreDraw();
    }

    // set while Esc is only stepping back, so OnOpen doesn't treat it as a fresh open
    private bool reopening;
    private bool typingLastFrame;
    private DateTime escAt = DateTime.MinValue;   // when Esc was last pressed with this window focused

    public override void OnClose()
    {
        Sfx.Request(Sfx.Kind.Back);
        // closed by Esc (still held: Dalamud closes on the press): step back instead when there's somewhere
        // to go (typing or a dialog just loses Esc)
        var byEsc = Plugin.Keys[Dalamud.Game.ClientState.Keys.VirtualKey.ESCAPE] || (DateTime.UtcNow - escAt).TotalSeconds < 0.5;
        if (byEsc && (typingLastFrame || Confirm.IsOpen || GoBack()))
        {
            reopening = true;
            IsOpen = true;
        }
    }

    private string soundFolder = "";

    public override void OnOpen()
    {
        if (reopening)
        {
            reopening = false;
            return;
        }
        Sfx.Request(Sfx.Kind.Open);
        // the first time: a few quick questions alongside, once the house rules have been read
        if (!Cfg.TutorialSeen && Cfg.SeenWelcome && !string.IsNullOrEmpty(Cfg.ServerUrl) && !Plugin.Setup.IsOpen) Plugin.Setup.Open();
        serverInput = Cfg.ServerUrl;
        soundFolder = Cfg.SoundFolder;
        matureWords = string.Join(", ", Cfg.MatureWords);
        if (string.IsNullOrEmpty(Cfg.ServerUrl))
            Page = Page.Settings;
        else if (Ses.SignedIn && Ses.Me == null)
            Ses.Refresh();
    }

    /// <summary>Open someone's Sphere Card in Tuned In.</summary>
    public void ShowPlayer(string name, string world, Show section = Show.About, string? petId = null)
    {
        viewing = (name, world);
        profileReturn = null;
        Page = Page.TunedIn;
        show = section;
        CardPanel.PetFocus = petId;
        IsOpen = true;
    }

    public override void Draw()
    {
        GameCursor.Mark();
        lastSize = ImGui.GetWindowSize() / ImGuiHelpers.GlobalScale;
        // dragged smaller than the layout needs: draw everything smaller, the same way a lower UI scale would. The words shrink
        // less than the boxes do, so they can still be read
        var fit = Math.Clamp(Math.Min(lastSize.X / DesignSize.X, lastSize.Y / DesignSize.Y), 0.3f, 1f);
        S = Cfg.UiScale * fit * ImGuiHelpers.GlobalScale;
        Blitz.MainFs(Cfg.UiScale * Math.Min(MathF.Pow(fit, 0.7f), fit * 1.12f));
        using (Use(Body))
            DrawPage();
        var wmin = ImGui.GetWindowPos();
        if (Cfg.WindowFrame)
            WindowFrame(wmin, wmin + ImGui.GetWindowSize());
        Confirm.Draw(wmin, wmin + ImGui.GetWindowSize());
        Blitz.ClearFs();
    }

    private void DrawPage()
    {
        Blitz.TextScale(Blitz.Fs);
        var min = ImGui.GetWindowPos();
        var max = min + ImGui.GetWindowSize();

        // Esc itself is handled by Dalamud and OnClose (so the game doesn't also open its menu)
        typingLastFrame = ImGui.GetIO().WantTextInput;
        focusedLastFrame = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
        if (ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) && ImGui.IsKeyPressed(ImGuiKey.Escape))
            escAt = DateTime.UtcNow;

        Backdrop(min, max, Math.Clamp(Cfg.WindowOpacity, 0.2f, 1f));
        // lists and words are straight on the water on these pages, so it's darker under them
        if (Page != Page.Party && !ProfileOpen && !GroupOpen)
            DL.AddRectFilled(new Vector2(min.X, min.Y + 134 * S), max, U(0.01f, 0.05f, 0.18f, 0.5f * Math.Clamp(Cfg.WindowOpacity, 0.2f, 1f)));
        DrawHeader(min, max);
        FriezeBand(min.X, max.X, min.Y + 86 * S);
        bandMin = new Vector2(min.X, min.Y + 86 * S);
        bandMax = new Vector2(max.X, min.Y + 134 * S);
        var top = min.Y + 160 * S;

        if (edit.Card != null)
        {
            if (edit.PictureRequested)
            {
                // the screenshot picker, for this card's own picture or icon
                if (picCard != edit.Card.Id || picIcon != edit.PictureIsIcon) StartCardPicture(edit.Card, edit.PictureIsIcon, edit.PictureRecrop);
                var pMin = new Vector2(min.X + 40 * S, top - 12 * S);
                var pMax = new Vector2(max.X - 40 * S, max.Y - 70 * S);
                Panel(pMin, pMax);
                PicturePanel(pMin, pMax);
            }
            else if (!edit.Draw(min, max, top))
                Ses.Refresh();
            StatusLine(min, max);
            return;
        }

        if (!Cfg.SeenWelcome)
        {
            Welcome(min, max, top);
            StatusLine(min, max);
            return;
        }

        // someone's profile takes over the whole window, like the game's character info screen
        if (ProfileOpen)
        {
            ProfileScreen(min, max, top);
            StatusLine(min, max);
            return;
        }

        // and so does a Free Company's or a team's page
        if (GroupOpen)
        {
            GroupScreen(min, max, top);
            StatusLine(min, max);
            return;
        }

        // one menu, like the game's, on Home. Every other page has Back in the header, and HELP says where you are
        var home = Page == Page.Party && itemsFor == null && giveTo == null && bankFor == null;
        var wide = home || Page is Page.Items or Page.Workshop or Page.Quests;
        AfterLink();
        if (!wide && Page != Page.Characters) HelpStrip(min.X, max.X, top, WhereHelp());
        var lx = min.X + (wide ? 40 : 64) * S;
        var lw = 400 * S;
        var panelMin = new Vector2(min.X + 504 * S, top - 12 * S);
        var panelMax = new Vector2(max.X - 26 * S, max.Y - 96 * S);

        // nothing a page draws may spill past the card panel's right edge
        ImGui.PushClipRect(min, new Vector2(panelMax.X - 2 * S, max.Y), true);
        switch (Page)
        {
            case Page.Broadcast: BroadcastPage(lx, lw, top, panelMin, panelMax, max); break;
            case Page.Cards: ProfileGroupTabs(lx, top, panelMin); CardsPage(lx, lw, top + 40 * S, panelMin, panelMax, max); break;
            case Page.Pets: ProfileGroupTabs(lx, top, panelMin); PetsPage(lx, lw, top + 40 * S, panelMin, panelMax, max); break;
            case Page.TunedIn: DirStrip(lx, top, panelMin); TunedInPage(lx, lw, top + 40 * S, panelMin, panelMax, max); break;
            case Page.Directory: DirectoryPage(lx, lw, top, panelMin, panelMax, max); break;
            case Page.Party: PartyPage(lx, top, panelMax); break;
            case Page.Items: if (itemsTab == 3) itemsTab = 0; ItemsPage(lx, top, panelMax, max); break;
            case Page.Workshop: itemsTab = 3; itemsFor = null; bankFor = null; giveTo = null; ItemsPage(lx, top, panelMax, max); break;
            case Page.Quests: QuestsPage(lx, top, panelMax, max); break;
            case Page.Journal: JournalPage(lx, lw, top, panelMin, panelMax, max); break;
            case Page.Thanks: ProfileGroupTabs(lx, top, panelMin); ThanksPage(lx, lw, top + 40 * S, panelMin, panelMax, max); break;
            case Page.Bonds: ProfileGroupTabs(lx, top, panelMin); BondsPage(lx, lw, top + 40 * S, panelMin, panelMax, max); break;
            case Page.Characters: ProfileGroupTabs(lx, top, panelMin); CharactersPage(lx, lw, top + 40 * S, panelMin, panelMax); break;
            case Page.Customize: ProfileGroupTabs(lx, top, panelMin); CustomizePage(lx, lw, top + 40 * S, panelMin, panelMax); break;
            case Page.Settings: SettingsPage(lx, lw, top, panelMin, panelMax); break;
            case Page.Moderation: ModerationPage(lx, lw, top, panelMin, panelMax, max); break;
        }
        ImGui.PopClipRect();

        StatusLine(min, max);
    }

    // ---------- first run ----------

    private static readonly (string Head, string Body)[] Rules =
    [
        ("Your profile is public", "Anyone with Commsphere can read the profile your character uses, see it in the Directory, and read your board posts and team pages."),
        ("You're on the RP Map", "People who scan your zone's map see where you're standing: a coloured sphere In Character, grey Out of Character. Switch it off in Settings, RP Map, to stay off it."),
        ("Keep real life out", "No real names, addresses, socials you didn't mean to share, or anyone else's private details."),
        ("Mark mature things", "Use the mature words filter for your own viewing, and tick Mature on board posts with mature themes. Nothing sexual involving minors, ever."),
        ("Be decent", "No harassment, hate, or stalking, in character or out. Ignore and Report are there when you need them."),
        ("Moderators", "Reports go to the server's moderators. They can hide a profile, post or team, and suspend accounts that break these rules."),
    ];

    private void Welcome(Vector2 min, Vector2 max, float top)
    {
        var pMin = new Vector2(min.X + 120 * S, top - 12 * S);
        var pMax = new Vector2(max.X - 120 * S, max.Y - 70 * S);
        Panel(pMin, pMax);
        var x = pMin.X + 40 * S;
        var w = pMax.X - x - 40 * S;
        using (Use(Blitz.Title)) Text(new Vector2(x, pMin.Y + 26 * S), "Welcome to the Commsphere RP Network", White);
        VioletLine(x - 4 * S, pMax.X - 36 * S, pMin.Y + 68 * S);
        var y = pMin.Y + 86 * S;
        ImGui.SetCursorScreenPos(new Vector2(x, y));
        WrapAt(x + w);
        UText(White, "A profile is your character's RP page, in the Blitzball style. Going In Character follows your game's Role-playing status. A few house rules first:");
        ImGui.PopTextWrapPos();
        y = ImGui.GetCursorScreenPos().Y + 14 * S;
        foreach (var (head, body) in Rules)
        {
            Diamond(new Vector2(x + 14 * S, y + 11 * S), 6, Gold);
            using (Use(Menu)) Text(new Vector2(x + 34 * S, y), head, Gold);
            ImGui.SetCursorScreenPos(new Vector2(x + 34 * S, y + 26 * S));
            WrapAt(x + w);
            using (Use(Small)) UText(Soft, body);
            ImGui.PopTextWrapPos();
            y = ImGui.GetCursorScreenPos().Y + 12 * S;
        }
        y += 8 * S;
        using (Use(Small))
            y = TextWrapped(new Vector2(x, y), "You're listed in the Directory once you use a profile. You can hide any character from it in Characters, or here:", Teal, x + w) + 10 * S;
        if (Options.Plate("Got it", new Vector2(x, y), 160 * S))
        {
            Cfg.SeenWelcome = true;
            Cfg.Save();
            if (!Cfg.TutorialSeen) Plugin.Setup.Open();
        }
        var linked = Ses.Me?.Characters ?? [];
        if (linked.Count > 0 && Options.Plate("Got it, and hide me from the Directory", new Vector2(x + 180 * S, y), 360 * S))
        {
            Ses.SetListedAll(linked.ToList(), false);
            Cfg.SeenWelcome = true;
            Cfg.Save();
        }
    }

    // ---------- frame ----------

    private void DrawHeader(Vector2 min, Vector2 max)
    {
        // Back sits top-left (only when there's somewhere to go back to); emblem + title are centred.
        BackButton(min);
        var title = edit.Card != null ? $"Edit Profile: {edit.Card.Label}" : "Commsphere RP Network";
        var local = Session.LocalCharacter();
        var sub = local == null ? "Not logged in to a character" : $"{local.Value.Name} @ {local.Value.World}" + (Ses.Current != null ? "" : "  \u00B7  not linked yet");
        Vector2 ts, ss;
        using (Use(Blitz.Title)) ts = Measure(title);
        using (Use(Small)) ss = Measure(sub);
        var emblem = 64 * S;
        var groupW = emblem + 12 * S + Math.Max(ts.X, ss.X);
        var gx = (min.X + max.X) / 2 - groupW / 2;
        DL.AddImage(Emblem, new Vector2(gx, min.Y + 10 * S), new Vector2(gx + emblem, min.Y + 10 * S + emblem), Vector2.Zero, Vector2.One, U(1, 1, 1, 1));
        var tx = gx + emblem + 12 * S;
        using (Use(Blitz.Title))
            Text(new Vector2(tx, min.Y + 16 * S), title, White);
        using (Use(Small))
            Text(new Vector2(tx + 2 * S, min.Y + 54 * S), sub, Soft);

        // drag the window by its header
        Hit("##drag", min, new Vector2(max.X - min.X - 70 * S, 84 * S));
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);

        var cx = new Vector2(max.X - 40 * S, min.Y + 14 * S);
        var (close, hover) = Hit("##close", cx, new Vector2(24 * S));
        var col = U(hover ? Gold : new Vector4(1, 1, 1, 0.85f));
        DL.AddLine(cx + new Vector2(4 * S), cx + new Vector2(20 * S), col, 2.2f * S);
        DL.AddLine(cx + new Vector2(20 * S, 4 * S), cx + new Vector2(4 * S, 20 * S), col, 2.2f * S);
        if (close)
            IsOpen = false;
    }

    /// <summary>What this page is, for the HELP line.</summary>
    private string WhereHelp() => Page switch
    {
        Page.Broadcast => CommandHelp("My status"),
        Page.Cards when Ses.Current is { } c && Ses.CardById(c.ActiveCard) == null && Ses.Me?.Cards.Count > 0 => $"{c.Name} isn't using a profile yet. Pick one, then Use it.",
        Page.Cards => "The pages people read. Each character uses one, and can share it.",
        Page.Pets => "Profiles for your pets, minions and mounts.",
        Page.Bonds => "Who your character is something to.",
        Page.Thanks => "Notes from people you've played with.",
        Page.Customize => "Which profile goes on when.",
        Page.TunedIn => "Everyone whose profile you've seen.",
        Page.Directory => dirTab switch
        {
            1 => "Looking for RP: posts, events and Party Finder.",
            2 => "Free Companies and Blitzball teams.",
            3 => "Commsphere players around you.",
            _ => "Everyone on Commsphere.",
        },
        Page.Journal => CommandHelp("Journal"),
        Page.Settings => CommandHelp("Config"),
        Page.Moderation => CommandHelp("Moderation"),
        _ => "",
    };

    /// <summary>
    /// Tabs drawn like the Blitzball menu's sub-headings, fitted into the room given (smaller text if they
    /// don't fit). Returns the tab clicked, or -1.
    /// </summary>
    private static int TabStrip(string id, string[] names, int sel, float lx, float room, float top)
    {
        float need;
        using (Use(Menu)) need = names.Sum(t => Measure(t).X);
        var gap = Math.Clamp((room - need) / Math.Max(1, names.Length - 1), 10 * S, 24 * S);
        var tabFont = need + gap * (names.Length - 1) <= room ? Menu : Small;
        if (tabFont == Small) gap = 18 * S;
        var tx = lx + 8 * S;
        var hit = -1;
        using (Use(tabFont))
        {
            for (var i = 0; i < names.Length; i++)
            {
                var sz = Measure(names[i]);
                var (clicked, hov) = Hit($"##{id}{i}", new Vector2(tx - 6 * S, top - 8 * S), new Vector2(sz.X + 12 * S, 30 * S));
                if (clicked && i != sel) hit = i;
                Text(new Vector2(tx, top - 6 * S), names[i], sel == i ? Gold : hov ? White : Dim);
                if (sel == i)
                    DL.AddRectFilled(new Vector2(tx, top + 20 * S), new Vector2(tx + sz.X, top + 22.5f * S), U(Gold));
                tx += sz.X + gap;
            }
        }
        if (hit >= 0) Sfx.Request(Sfx.Kind.Move);
        return hit;
    }

    /// <summary>Profiles, Pets, Characters and Customization share one menu entry, with these tabs on top.</summary>
    private void ProfileGroupTabs(float lx, float top, Vector2 pMin)
    {
        var sel = Array.IndexOf(ProfilePages, Page);
        var full = Page == Page.Characters;   // Characters uses the whole width
        var hit = TabStrip("pgtab", ProfileTabs, sel, lx, (full ? pMin.X + 480 * S : pMin.X) - lx - 20 * S, top);
        if (hit >= 0) { Page = ProfilePages[hit]; show = Show.About; }
    }

    private static void StatusLine(Vector2 min, Vector2 max)
    {
        var msg = Ses.Busy ? "Working..." : Ses.Message;
        if (msg == "")
            return;
        using (Use(Small))
            TextRight(new Vector2(max.X - 56 * S, min.Y + 18 * S), Fit(msg, (max.X - min.X) * 0.3f), Ses.Busy ? Aqua : Ses.MessageIsError ? Red : Green);   // header, top right, just left of the close X
    }

    // ---------- shared list pieces ----------

    private static void ColumnHeader(float lx, float lw, float y, string title, string? c1 = null, string? c2 = null, string? c2Widest = null)
    {
        using (Use(Small))
        {
            Text(new Vector2(lx + 14 * S, y), title, Teal);
            var (colX, c1Right) = Columns(lx, lw, c2, c2Widest);
            if (c1 != null) TextRight(new Vector2(c1Right, y), c1, Teal);
            if (c2 != null)
            {
                if (c2Widest != null) Text(new Vector2(colX, y), c2, Teal);
                else TextRight(new Vector2(lx + lw - 8 * S, y), c2, Teal);
            }
        }
    }

    // where the last column starts and where the middle column ends. With c2Widest the last column is a fixed,
    // left-aligned column as wide as that word, so the middle one sits right next to it on every row.
    private static (float ColX, float C1Right) Columns(float lx, float lw, string? c2, string? c2Widest)
    {
        if (c2Widest == null || c2 == null)
            return (lx + lw - 8 * S, lx + lw - (c2 == null ? 8 : 70) * S);
        var colX = lx + lw - 8 * S - MathF.Max(Measure(c2Widest).X, Measure(c2).X);
        return (colX, colX - 12 * S);
    }

    private static bool ListRow(string id, float lx, float lw, float y, bool selected, string text, Vector4 col,
        string? c1 = null, Vector4? c1Col = null, string? c2 = null, Vector4? c2Col = null, string? c2Widest = null)
    {
        var h = 38 * S;
        var (clicked, hovered) = Hit(id, new Vector2(lx, y), new Vector2(lw, h));
        if (selected)
        {
            PickedRow(new Vector2(lx, y), new Vector2(lx + lw, y + h));
        }
        if (hovered) Cursor(new Vector2(lx - 26 * S, y + h / 2));
        // right side first: the kind column is wide enough for its longest word, the world sits left of it,
        // and the name gets whatever room is left (cut with "..." rather than running into them)
        var textEnd = lx + lw - 8 * S;
        using (Use(Small))
        {
            var (colX, c1Right) = Columns(lx, lw, c2, c2Widest);
            if (c2 != null)
            {
                if (c2Widest != null) Text(new Vector2(colX, y + 12 * S), c2, c2Col ?? Orange);
                else TextRight(new Vector2(lx + lw - 8 * S, y + 12 * S), c2, c2Col ?? Orange);
            }
            if (c1 != null)
            {
                TextRight(new Vector2(c1Right, y + 12 * S), c1, c1Col ?? Green);
                textEnd = c1Right - Measure(c1).X - 12 * S;
            }
            else if (c2 != null)
                textEnd = c1Right;
        }
        using (Use(Menu))
        {
            var shown = FitText(text, textEnd - (lx + 14 * S));
            Text(new Vector2(lx + 14 * S, y + (h - Measure(shown).Y) / 2), shown, hovered && !selected ? Gold : col);
        }
        RowLine(lx, lx + lw, y + h);
        return clicked;
    }

    private int lastVolStep = -1;

    /// <summary>Cut text to fit a width in the current font, ending in "...".</summary>
    private static string FitText(string text, float width)
    {
        if (width <= 0) return "";
        if (Measure(text).X <= width) return text;
        var t = text.TrimEnd('.', ' ');
        while (t.Length > 1 && Measure(t + "...").X > width)
            t = t[..^1].TrimEnd();
        return t + "...";
    }

    // a list that stretches to fill the panel, leaving `below` for whatever sits under it; never shorter than minRows
    private float FillList(float listTop, Vector2 pMax, float below, int minRows)
        => MathF.Max(minRows * 40 * S + 8 * S, pMax.Y - listTop - below);

    private void ShowList(float lx, float lw, float y, bool withNotes)
    {
        ColumnHeader(lx, lw, y, "Profile Sections");
        RowLine(lx, lx + lw, y + 20 * S);
        // your own profile: About, Stats and Preferences (Equipment and Inventory are your character's, on the Items page)
        var list = withNotes ? new[] { Show.About, Show.Stats, Show.Abilities, Show.Rules, Show.Pets, Show.Notes } : CardPanel.OwnSections;
        if (Array.IndexOf(list, show) < 0) show = Show.About;
        using (Use(Menu))
        {
            for (var i = 0; i < list.Length; i++)
            {
                var sec = list[i];
                var p = new Vector2(lx + 14 * S, y + 32 * S + i * 34 * S);
                var (clicked, hovered) = Hit($"##show{i}", p - new Vector2(8 * S, 4 * S), new Vector2(260 * S, 30 * S));
                if (clicked) { show = sec; CardPanel.PetFocus = null; }
                var sel = show == sec;
                if (sel) PickedRow(p - new Vector2(10 * S, 4 * S), p + new Vector2(250 * S, 26 * S));
                if (hovered) Cursor(new Vector2(lx - 26 * S, p.Y + 11 * S));
                Text(p, CardPanel.ShowNames[(int)sec], sel ? White : hovered ? Gold : LightAqua);
            }
        }
    }

    /// <summary>
    /// The action buttons under a page's panel: real buttons in the menu style, sized to their words.
    /// Deleting / removing ones are red. (Back lives top-left; Esc goes back.)
    /// </summary>
    private static void Hints(Vector2 panelMin, Vector2 max, params (string Key, string Label, Action Do)[] hints) => Hints(panelMin, max, null, hints);

    /// <param name="more">What's needed less often, kept in a menu that opens upwards from its button.</param>
    private static void Hints(Vector2 panelMin, Vector2 max, List<MenuItem>? more, params (string Key, string Label, Action Do)[] hints)
    {
        var x = panelMin.X;
        var y = max.Y - 52 * S;
        foreach (var (k, l, a) in hints)
        {
            if (l.StartsWith("Back") || l is "Cancel" or "Cancel giving" or "Close") continue;   // Back in the header does exactly this
            var danger = l.StartsWith("Delete") || l.StartsWith("Remove") || l.StartsWith("Take down") || l.StartsWith("Leave");
            float w;
            using (Use(Small))
            {
                Blitz.TextScale(Blitz.Fs);
                w = Math.Max(110 * S, Measure(l).X + 34 * S);
                Blitz.TextScale(Blitz.Fs);
            }
            if (Options.Plate(l, new Vector2(x, y), w, danger))
            {
                if (IsBackLabel(l)) Sfx.Request(Sfx.Kind.Back);
                a();
            }
            x += w + 12 * S;
        }
        if (more is { Count: > 0 } && Options.Plate("More...", new Vector2(x, y), 110 * S)) Plugin.Menu.Open("", more, new Vector2(x, y - 6 * S), above: true);
    }

    private static bool IsBackLabel(string l) => l.StartsWith("Back") || l.StartsWith("Cancel") || l.StartsWith("Close");

    /// <summary>Top-left Back in the header, on every screen that has somewhere to go back to. Same as Esc.</summary>
    private void BackButton(Vector2 min)
    {
        if (!GoBack(true)) return;
        var p = new Vector2(min.X + 22 * S, min.Y + 24 * S);
        Vector2 sz;
        using (Use(Menu)) sz = Measure("Back");
        var box = new Vector2(sz.X + 50 * S, 38 * S);
        var (clicked, hover) = Hit("##topback", p, box);
        VioletBox(p, p + box);
        if (hover) DL.AddRect(p, p + box, U(Gold), 0, ImDrawFlags.None, 1.5f * S);
        var c = new Vector2(p.X + 18 * S, p.Y + box.Y / 2);
        var col = U(hover ? Gold : White);
        DL.AddTriangleFilled(c + new Vector2(-6, 0) * S, c + new Vector2(4, -7) * S, c + new Vector2(4, 7) * S, col);
        using (Use(Menu))
            Text(new Vector2(p.X + 32 * S, p.Y + (box.Y - sz.Y) / 2), "Back", hover ? Gold : White);
        if (clicked)
        {
            Sfx.Request(Sfx.Kind.Back);
            GoBack();
        }
    }

    /// <summary>Esc: step back one screen, like the Blitzball menus. Returns false at the top level (the window then closes).</summary>
    private bool GoBack(bool dry = false)
    {
        // only what's open on the page you're looking at counts: something left open on another page
        // doesn't make a Back button appear here (and Esc with nothing open closes the window)
        if (edit.Card != null && edit.PictureRequested) { if (!dry) { edit.PictureRequested = false; picCard = null; picIcon = false; } return true; }
        if (edit.Card != null) return dry || edit.Back();
        if (bigPortrait != null) { if (!dry) bigPortrait = null; return true; }
        if (ReadingStory) { if (!dry) { readFor = null; readScroll = null; } return true; }
        if (use is { } u && (u.Where == "bag" ? Page == Page.Items : ProfileOpen && u.Where == (show == Show.Inventory ? "inventory" : show == Show.Abilities ? "abilities" : ""))) { if (!dry) use = null; return true; }
        if (ProfileOpen && show == Show.Pets && petOpen != null) { if (!dry) petOpen = null; return true; }
        switch (Page)
        {
            case Page.Items:
                if (bankFor != null) { if (!dry) { bankFor = null; Page = Page.Directory; } return true; }
                if (itemsFor != null && theirOpen != null) { if (!dry) theirOpen = null; return true; }
                if (itemsFor != null) { if (!dry) { itemsFor = null; Page = itemsReturn; } return true; }
                if (giveTo != null) { if (!dry) { giveTo = null; Page = Page.Party; } return true; }
                if (bagOpen != null) { if (!dry) bagOpen = null; return true; }
                if (Workshop.Opened != null) { if (!dry) Workshop.Opened = null; return true; }
                break;
            case Page.Journal:
                if (sphereEdit != null && journalTab == 2) { if (!dry) { sphereEdit = null; Story.Recording = null; } return true; }
                break;
            case Page.Quests:
                if (QuestBack(dry)) return true;
                break;
            case Page.Workshop:
                if (wsTab == 1 && synthReturn is { } from) { if (!dry) { Page = from; synthReturn = null; wsTab = 0; } return true; }
                if (wsTab == 0 && wsEdit != null) { if (!dry) wsEdit = null; return true; }
                break;
            case Page.Characters:
                if (picFor != null) { if (!dry) picFor = null; return true; }
                break;
            case Page.Pets:
                if (petEdit != null) { if (!dry) PetBack(); return true; }
                if (petSel != null) { if (!dry) petSel = null; return true; }
                break;
            case Page.TunedIn:
                if (viewing != null)
                {
                    if (!dry)
                    {
                        viewing = null;
                        // opened with Status from the Party page: go back there
                        if (profileReturn is { } back) { Page = back; profileReturn = null; }
                    }
                    return true;
                }
                break;
            case Page.Directory when dirTab == 1:   // LFRP board
                if (boardEdit != null) { if (!dry) boardEdit = null; return true; }
                if (applicantsFor != null) { if (!dry) applicantsFor = null; return true; }
                if (boardSel != null) { if (!dry) boardSel = null; return true; }
                if (pfSel != null) { if (!dry) pfSel = null; return true; }
                break;
            case Page.Directory when dirTab == 2:   // Free Companies
                if (PagePicking) { if (!dry) picTeam = null; return true; }
                if (teamEdit != null) { if (!dry) teamEdit = null; return true; }
                if (teamSel != null) { if (!dry) teamSel = null; return true; }
                break;
            case Page.Directory:                    // Players, Nearby
                if (viewing != null) { if (!dry) viewing = null; return true; }
                break;
            case Page.Moderation:
                if (reportSel != -1) { if (!dry) reportSel = -1; return true; }
                break;
        }
        // any other page: back to Home, where the menu is (like closing a menu in the game)
        if (Page != Page.Party && !ProfileOpen) { if (!dry) { show = Show.About; Page = Page.Party; } return true; }
        return false;
    }

    private static void PanelText(Vector2 panelMin, string title, string body)
    {
        // no title when the tab above already says it
        if (title != "")
            using (Use(Menu)) Text(panelMin + new Vector2(30, 30) * S, title, Gold);
        ImGui.SetCursorScreenPos(panelMin + new Vector2(30, title != "" ? 66 : 30) * S);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 560 * S);
        UText(White, body);
        ImGui.PopTextWrapPos();
    }

    /// <summary>The character you're playing isn't linked: says so, with the way there.</summary>
    private void NeedLink(Vector2 panelMin, string why)
    {
        var who = Session.LocalCharacter()?.Name ?? "This character";
        PanelText(panelMin, $"{who} isn't linked yet", why);
        if (Options.Plate("Link this character", panelMin + new Vector2(30, 112) * S, 220 * S)) ToLink();
    }

    /// <summary>Opens the page that links the character you're playing.</summary>
    public void LinkForSetup() { IsOpen = true; BringToFront(); ToLink(); }
    private void ToLink()
    {
        selChar = -1;
        picFor = null;
        Page = Page.Characters;
    }

    /// <summary>Once a character's linked: straight to its profile, ready to fill in.</summary>
    private void AfterLink()
    {
        if (Ses.JustLinked == 0) return;
        selChar = Ses.JustLinked;
        Ses.JustLinked = 0;
        selCard = Ses.Me?.Characters.FirstOrDefault(x => x.Id == selChar)?.ActiveCard;
        show = Show.About;
        Page = Page.Cards;
    }

    // ---------- Broadcast ----------

    private void BroadcastPage(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        var c = Ses.Current;
        Panel(pMin, pMax);
        if (c == null || Ses.Me == null)
        {
            NeedLink(pMin, "Your status belongs to the character you're playing.");
            return;
        }

        if (airFor != c.Id || airVersion != c.Status.V)
        {
            airFor = c.Id; airVersion = c.Status.V;
            airCurrently = c.Status.Currently; airOoc = c.Status.Ooc;
        }

                var y = top;
        var on = c.Status.Ic == 1;
        if (ListRow("##b_on", lx, lw, y, false, "Status", White, on ? "IN CHARACTER" : "OUT OF CHARACTER", on ? Green : Soft))
            Plugin.SetOnAir(!on);
        y += 40 * S;
        if (ListRow("##b_ps", lx, lw, y, false, "Player", White, Labels.PlayerStatus[Math.Clamp(c.Status.Pstatus, 0, 2)], c.Status.Pstatus == 0 ? White : c.Status.Pstatus == 1 ? Gold : Red))
            Ses.SaveStatus(c, c.Status.Ic, (c.Status.Pstatus + 1) % 3, c.Status.Currently, c.Status.Ooc);
        y += 40 * S;
        var wearing = Ses.CardById(c.ActiveCard);
        if (ListRow("##b_card", lx, lw, y, false, "Profile", White, wearing?.Label ?? "(none)", Orange))
            ImGui.OpenPopup("wearpop");
        y += 40 * S;
        if (ListRow("##b_por", lx, lw, y, false, "Portrait", White, "Refresh", Aqua))
            Ses.RefreshPortrait(c);
        WearPopup(c);

        using (Use(Small))
        {
            TextWrapped(new Vector2(lx + 14 * S, y + 56 * S),
                Cfg.FollowRpTag ? $"Follows your game status (now: {RpTag.StatusName}). Role-playing = In Character." : "Not tied to your game status (Settings > Menus & Chat).", Soft, lx + lw);
        }

        // the panel: Currently on the left, the target card preview beside it (or under it in a narrow window)
        var x = pMin.X + 30 * S;
        var full = pMax.X - x - 30 * S;
        var cardW = TargetStrip.Width;
        var side = full >= cardW + 300 * S;                 // wide: beside the text boxes
        var byButton = !side && full >= cardW + 200 * S;   // narrower: to the right of the Save button
        var w = side ? full - cardW - 30 * S : full;
        using (Use(Blitz.Title))
            Text(new Vector2(x, pMin.Y + 22 * S), "Currently", White);
        VioletLine(x - 4 * S, pMax.X - 26 * S, pMin.Y + 64 * S);
        Options.PushFieldStyle();
        var fy = pMin.Y + 84 * S;
        using (Use(Small))
            fy = TextWrapped(new Vector2(x, fy), "In character: what your character is up to, or a hook for RP", Teal, x + w) + 4 * S;
        // in a narrow panel the boxes get shorter so the preview still fits under them
        var boxH = side ? 110 * S : 80 * S;
        ImGui.SetCursorScreenPos(new Vector2(x, fy));
        ImGui.InputTextMultiline("##currently", ref airCurrently, 400, new Vector2(w, boxH));
        fy += boxH + 12 * S;
        using (Use(Small))
            fy = TextWrapped(new Vector2(x, fy), "OOC note: something about you, the player", Teal, x + w) + 4 * S;
        ImGui.SetCursorScreenPos(new Vector2(x, fy));
        ImGui.InputTextMultiline("##ooc", ref airOoc, 400, new Vector2(w, side ? 90 * S : 64 * S));
        fy += (side ? 90 * S : 64 * S) + 14 * S;
        Options.PopFieldStyle();
        var changed = airCurrently != c.Status.Currently || airOoc != c.Status.Ooc;
        if (Options.Plate("Save", new Vector2(x, fy), 160 * S))
            Ses.SaveStatus(c, c.Status.Ic, c.Status.Pstatus, airCurrently, airOoc);
        using (Use(Small))
            Text(byButton ? new Vector2(x, fy + 40 * S) : new Vector2(x + 176 * S, fy + 8 * S), changed ? "Not saved yet" : "Saved", changed ? Orange : Soft);
        fy += 50 * S;

        // what people see when they target you
        var cp = side ? new Vector2(pMax.X - 30 * S - cardW, pMin.Y + 84 * S)
               : byButton ? new Vector2(pMax.X - 30 * S - cardW, fy - 50 * S)
               : new Vector2(x, fy);
        using (Use(Small))
            Text(cp, "What people see when they target you:", Soft);
        ImGui.PushClipRect(pMin, pMax, true);
        TargetStrip.DrawPreview(cp + new Vector2(3 * S, 26 * S), c.Name, c.World, c.Status, wearing);
        ImGui.PopClipRect();

        Hints(pMin, max, ("E", "Edit my profile", () =>
            {
                if (wearing != null) edit.Open(wearing);
                else { Page = Page.Cards; Ses.Note("You're not using a profile yet. Make or pick one here, then press Use it."); }
            }));
    }

    private static void WearPopup(MyCharacter c)
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("wearpop"))
        {
            Options.VioletTitle("Use a Profile");
            if (ImGui.Selectable("(none)")) Ses.Wear(c, null);
            foreach (var card in Ses.Me!.Cards)
                if (ImGui.Selectable($"{(card.Id == c.ActiveCard ? "> " : "   ")}{card.Label}##{card.Id}"))
                    Ses.Wear(c, card.Id);
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    // ---------- Sphere Cards ----------

    private void CardsPage(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        var me = Ses.Me;
        if (me == null)
        {
            Panel(pMin, pMax);
            PanelText(pMin, "Not signed in", Ses.SignedIn ? "Loading your profiles..." : "Link a character in Characters to start making profiles.");
            return;
        }

        // whose page this is: the character you're playing, and the profile it uses
        WhoUses(lx, lw, top - 6 * S, me);
        top += 78 * S;
        ColumnHeader(lx, lw, top, "Name", "Used by", "Ver.");
        var listH = FillList(top, pMax, 150 * S, 5);
        ImGui.SetCursorScreenPos(new Vector2(lx - 40 * S, top + 12 * S));
        Options.PushFieldStyle();
        if (Blitz.BeginChild("##cardlist", new Vector2(lw + 40 * S, listH)))
        {
            Blitz.TextScale(Blitz.Fs);
            var y = ImGui.GetCursorScreenPos().Y;
            foreach (var card in me.Cards.OrderBy(k => k.Id == Ses.Current?.ActiveCard ? 0 : 1))   // the one you're using first
            {
                var wornBy = string.Join(", ", me.Characters.Where(ch => ch.ActiveCard == card.Id).Select(ch => ch.Name.Split(' ')[0]));
                if (ListRow($"##card{card.Id}", lx, lw, y, selCard == card.Id, card.Label, White, wornBy == "" ? "-" : wornBy, wornBy == "" ? Soft : Green, $"{card.V.C + card.V.A + card.V.M - 2}", Orange))
                    selCard = card.Id;
                var rc = card;
                RightClickMenu(new Vector2(lx, y), new Vector2(lx + lw, y + 38 * S), rc.Label, () => CardMenu(rc));
                y += 40 * S;
            }
            if (ListRow("##newcard", lx, lw, y, false, "+ New profile", LightAqua))
                Ses.NewCard("New profile", made =>
                {
                    selCard = made.Id;
                    edit.Open(made);
                    // (a character without one starts using it)
                    if (Ses.Current is { } cc && Ses.CardById(cc.ActiveCard) == null) Ses.WearNew(cc, made.Id);
                });
            y += 40 * S;
            if (ListRow("##import", lx, lw, y, false, "Import profile code", LightAqua))
                ImGui.OpenPopup("importpop");
            y += 40 * S;
            ImGui.SetCursorScreenPos(new Vector2(lx, y));
            ImGui.Dummy(new Vector2(1, 1));
        }
        ImportPopup();
        Blitz.EndChild();
        Options.PopFieldStyle();

        var card0 = Ses.CardById(selCard) ?? Ses.CardById(Ses.Current?.ActiveCard) ?? me.Cards.FirstOrDefault();
        selCard = card0?.Id;
        if (show is Show.Notes or Show.Pets) show = Show.About;

        var c = Ses.Current;
        if (card0 == null)
        {
            Panel(pMin, pMax);
            PanelText(pMin, "Make your first profile", "Choose + New profile. You can keep several: your main look, a disguise, an event persona. Any of your characters can use any of them.");
            return;
        }

        if (show is Show.About or Show.Stats or Show.Abilities) OwnPage(pMin, pMax, card0, c);
        else CardPanel.Draw(pMin, pMax, card0, c?.Status ?? new Status(), c?.Name ?? "", c?.World ?? "", show, null,
            c == null ? null : Ses.Me?.Pets.Where(p => p.CharacterId == c.Id).ToList());

        // the main things you do with a card, big and right under the list
        var ay = top + listH + 30 * S;   // right under the list
        if (Options.Plate("Edit this profile", new Vector2(lx + 10 * S, ay), 190 * S))
            edit.Open(card0);
        var worn = c != null && c.ActiveCard == card0.Id;
        if (c != null && !worn && Options.Plate($"Use it for {c.Name.Split(' ')[0]}", new Vector2(lx + 215 * S, ay), 180 * S))
            Ses.Wear(c, card0.Id);
        if (c == null && Session.LocalCharacter() is { } lc && Options.Plate($"Link {lc.Name.Split(' ')[0]} to use it", new Vector2(lx + 215 * S, ay), 180 * S)) ToLink();
        if (worn)
            using (Use(Small)) Text(new Vector2(lx + 215 * S, ay + 8 * S), $"{c!.Name.Split(' ')[0]} is using this", Green);

        Hints(pMin, max,
            ("E", "Edit profile", () => edit.Open(card0)),
            ("D", "Duplicate", () => Ses.DuplicateCard(card0, made => selCard = made.Id)),
            ("X", "Copy code", () => { ImGui.SetClipboardText(Session.Export(card0)); Ses.Note("Profile code copied. Paste it to share or back up."); }),
            ("Del", "Delete", () => Confirm.Ask($"Delete \"{card0.Label}\"?",
                "This profile is deleted for good. Copy its code first if you might want it back.",
                "Delete profile", () => { Ses.DeleteCard(card0.Id); selCard = null; })));
    }

    /// <summary>The character you're playing and which profile it uses, over the list. Selecting it goes to your characters.</summary>
    private void WhoUses(float lx, float lw, float y, MeResponse me)
    {
        if (Session.LocalCharacter() is not { } who) return;
        var c = Ses.Current;
        var card = c == null ? null : Ses.CardById(c.ActiveCard);
        var a = new Vector2(lx, y);
        var b = new Vector2(lx + lw, y + 60 * S);
        var (clicked, hov) = Hit("##whouses", a, b - a);
        BlueBar(a, b);
        DL.AddRect(a, b, U(card == null || hov ? Gold : BarEdge), 0, ImDrawFlags.None, (card == null ? 2f : 1.4f) * S);
        if (hov) Cursor(new Vector2(a.X - 6 * S, (a.Y + b.Y) / 2));
        using (Use(Menu)) Text(a + new Vector2(16, 7) * S, Fit(who.Name, lw - 32 * S), White);
        using (Use(Small))
            Text(a + new Vector2(16, 35) * S, Fit(c == null ? "Not linked yet, so it can't use a profile. Select to link it."
                : card == null ? me.Cards.Count == 0 ? "No profile yet. Make one below." : "No profile yet. Pick one below, then Use it." : $"Uses {card.Label}", lw - 32 * S), card == null ? Gold : Aqua);
        if (!clicked) return;
        Sfx.Request(Sfx.Kind.Confirm);
        if (c == null) ToLink();
        else { selChar = c.Id; Page = Page.Characters; }
    }

    private void ImportPopup()
    {
        if (ImGui.BeginPopup("importpop"))
        {
            Options.VioletTitle("Import a Profile Code");
            ImGui.TextColored(White, "Paste a code that starts with COMMSPHERE1:");
            ImGui.SetNextItemWidth(420 * S);
            ImGui.InputText("##importtext", ref importText, 60000);
            if (Options.Btn("Import"))
            {
                Ses.Import(importText, made => selCard = made.Id);
                importText = "";
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
    }

    // ---------- Tuned In (directory) ----------

    private static readonly string[] DirFilters = ["Everyone", "With notes", "With a bond", "Ignored"];

    private void TunedInPage(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        Options.PushFieldStyle();
        ImGui.SetCursorScreenPos(new Vector2(lx, top - 6 * S));
        ImGui.SetNextItemWidth(lw - 170 * S);
        ImGui.InputTextWithHint("##search", "Search names", ref search, 40);
        ImGui.SameLine();
        Options.Dropdown("##dirfilter", "Show", ref dirFilter, DirFilters, 160 * S);
        Options.PopFieldStyle();

        var entries = Cfg.Directory.Values
            .Where(p => search == "" || p.Display.Contains(search, StringComparison.OrdinalIgnoreCase) || p.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .Where(p =>
            {
                var k = Configuration.Key(p.Name, p.World);
                return dirFilter switch
                {
                    1 => Cfg.Notes.ContainsKey(k),
                    2 => Story.BondWord(p.Name, p.World) != "",
                    3 => Cfg.Ignored.Contains(k),
                    _ => !Cfg.Ignored.Contains(k),
                };
            })
            .OrderByDescending(p => p.LastSeen).ToList();

        var listH = FillList(top + 56 * S, pMax, 276 * S, 6);
        ColumnHeader(lx, lw, top + 30 * S, "Name", "Bond", "Seen");
        RowLine(lx, lx + lw, top + 50 * S);
        ImGui.SetCursorScreenPos(new Vector2(lx - 40 * S, top + 56 * S));
        Options.PushFieldStyle();
        if (Blitz.BeginChild("##dirlist", new Vector2(lw + 40 * S, listH)))
        {
            Blitz.TextScale(Blitz.Fs);
            var y = ImGui.GetCursorScreenPos().Y;
            if (entries.Count == 0)
                using (Use(Small))
                    Text(new Vector2(lx + 14 * S, y + 10 * S), "Target someone on Commsphere and they'll show up here.", Soft);
            foreach (var p in entries)
            {
                var k = Configuration.Key(p.Name, p.World);
                var tie = Story.BondWord(p.Name, p.World);
                var ago = DateTime.UtcNow - p.LastSeen;
                var seen = ago.TotalHours < 1 ? "now" : ago.TotalDays < 1 ? $"{(int)ago.TotalHours}h" : $"{(int)ago.TotalDays}d";
                var sel = viewing != null && Configuration.Key(viewing.Value.Name, viewing.Value.World) == k;
                var label = p.Display + (Cfg.Notes.ContainsKey(k) ? "  *" : "");
                if (ListRow($"##dir{k}", lx, lw, y, sel, label, White, tie == "" ? "-" : tie, tie == "" ? Soft : Gold, seen, Soft))
                {
                    viewing = (p.Name, p.World);
                    show = Show.About;
                }
                var (pn, pw) = (p.Name, p.World);
                RightClickMenu(new Vector2(lx, y), new Vector2(lx + lw, y + 38 * S), p.Display, () => ProfileMenu(pn, pw));
                y += 40 * S;
            }
            ImGui.SetCursorScreenPos(new Vector2(lx, y));
            ImGui.Dummy(new Vector2(1, 1));
        }
        Blitz.EndChild();
        Options.PopFieldStyle();

        if (viewing == null)
        {
            Panel(pMin, pMax);
            PanelText(pMin, "", "Everyone whose profile you've seen, kept on this PC. Pick someone to read their profile, add notes or a bond. Right-click a player in game and choose \"Open profile\" to jump here.");
            return;
        }
        ViewingPanel(pMin, pMax, max);
    }

    /// <summary>The right-hand card for whoever is picked in Tuned In or the Directory.</summary>
    private void ViewingPanel(Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        // a profile was just clicked: it opens full window next frame, so don't flash the old side panel
        if (viewing == null || ProfileOpen)
            return;

        var (name, world) = viewing.Value;
        var key = Configuration.Key(name, world);
        var prof = Plugin.Cache.Get(name, world);

        if (Cfg.Ignored.Contains(key))
        {
            Panel(pMin, pMax);
            PanelText(pMin, $"{name} is ignored", "You won't see their Target bar or profile. Their data isn't downloaded.");
            Hints(pMin, max, ("I", "Stop ignoring", () => { Cfg.Ignored.Remove(key); Cfg.Save(); }));
            return;
        }
        if (prof == null)
        {
            Panel(pMin, pMax);
            PanelText(pMin, name, "Loading...");
            return;
        }
        if (!prof.Found)
        {
            Panel(pMin, pMax);
            PanelText(pMin, name, "Not on the Commsphere network any more.");
            return;
        }

        if (IsMatureHidden(key, prof.Card))
        {
            Panel(pMin, pMax);
            PanelText(pMin, "Mature content", "This profile was flagged as mature, or contains words on your mature filter list. Show it anyway?");
            if (Options.Plate("Show anyway", pMin + new Vector2(30, 140) * S, 180 * S))
            {
                Cfg.MatureAllowed.Add(key);
                Cfg.Save();
            }
            return;
        }

        CardPanel.Draw(pMin, pMax, prof.Card, prof.Status, prof.Name, prof.World, show, key, prof.Pets);
        TeamLine(prof, pMin, pMax);
        BondPopup(prof);
        ReportPopup(prof);
        Hints(pMin, max,
            ("B", "Bond", () => ImGui.OpenPopup("bondpop")),
            ("I", "Ignore", () => { Cfg.Ignored.Add(key); Cfg.Save(); }),
            ("M", Cfg.FlaggedMature.Contains(key) ? "Unflag mature" : "Flag mature", () =>
            {
                if (!Cfg.FlaggedMature.Remove(key)) { Cfg.FlaggedMature.Add(key); Cfg.MatureAllowed.Remove(key); }
                Cfg.Save();
            }),
            ("R", "Report", () => ImGui.OpenPopup("reportpop")),
            ("F", "Refresh", () => Plugin.Cache.Forget()));
    }

    // ---------- Directory (the whole network) ----------

    private string netSearch = "";
    private string netWorld = "";
    private bool netOnAir;
    private readonly List<DirectoryEntry> net = [];
    private bool netMore, netLoading, netLoaded;
    private string netError = "";
    private string netQuery = "\u0001";
    private string netTyped = "";
    private DateTime netTypedAt = DateTime.MinValue;
    private DateTime netAt = DateTime.MinValue, netSeen = DateTime.MinValue;   // when it was last fetched, and last on screen

    private void LoadDirectory(bool more)
    {
        if (netLoading || string.IsNullOrEmpty(Cfg.ServerUrl))
            return;
        netLoading = true;
        netError = "";
        var offset = more ? net.Count : 0;
        var (q, w, ic) = (netSearch.Trim(), netWorld.Trim(), netOnAir);
        Task.Run(async () =>
        {
            try
            {
                var res = await Plugin.Api.Directory(q, w, ic, offset);
                await Plugin.Framework.RunOnFrameworkThread(() =>
                {
                    if (!more) net.Clear();
                    net.AddRange(res.Results);
                    netMore = res.More;
                });
            }
            catch (ApiException e)
            {
                netError = e.Message;
            }
            catch (Exception e)
            {
                Plugin.Log.Error(e, "Commsphere directory failed");
                netError = "Couldn't load the directory. Details are in /xllog.";
            }
            finally
            {
                netAt = DateTime.UtcNow;
                netLoading = false;
                netLoaded = true;
            }
        });
    }

    private int dirTab;   // 0 = players, 1 = LFRP board, 2 = Free Companies, 3 = nearby
    private static readonly string[] DirTabs = ["Players", "LFRP", "FCs", "Nearby", "Recently Seen"];

    /// <summary>The Directory's tabs; the last one, Recently Seen, is its own page under the same tabs.</summary>
    private void DirStrip(float lx, float top, Vector2 pMin)
    {
        var sel = Page == Page.TunedIn ? 4 : dirTab;
        var hit = TabStrip("dirtab", DirTabs, sel, lx, pMin.X - lx - 20 * S, top);
        if (hit < 0) return;
        viewing = null; boardSel = null; boardEdit = null; teamEdit = null;
        if (hit == 4) Page = Page.TunedIn;
        else { dirTab = hit; Page = Page.Directory; }
    }

    private void DirectoryPage(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        DirStrip(lx, top, pMin);
        if (dirTab == 1)
            BoardTab(lx, lw, top + 40 * S, pMin, pMax, max);
        else if (dirTab == 2)
            TeamsTab(lx, lw, top + 40 * S, pMin, pMax, max);
        else if (dirTab == 3)
            NearbyTab(lx, lw, top + 40 * S, pMin, pMax, max);
        else
            PlayersTab(lx, lw, top + 40 * S, pMin, pMax, max);
    }

    private void PlayersTab(float lx, float lw, float top, Vector2 pMin, Vector2 pMax, Vector2 max)
    {
        Options.PushFieldStyle();
        ImGui.SetCursorScreenPos(new Vector2(lx, top - 6 * S));
        ImGui.SetNextItemWidth(lw - 170 * S);
        var enter = ImGui.InputTextWithHint("##netsearch", "Search the network", ref netSearch, 40, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(160 * S);
        enter |= ImGui.InputTextWithHint("##networld", "World", ref netWorld, 20, ImGuiInputTextFlags.EnterReturnsTrue);
        Options.PopFieldStyle();

        // reload when the filters change (after a short pause in typing) or on Enter
        var query = $"{netSearch.Trim()}|{netWorld.Trim()}|{netOnAir}";
        if (query != netTyped)
        {
            netTyped = query;
            netTypedAt = DateTime.UtcNow;
        }
        var settled = (DateTime.UtcNow - netTypedAt).TotalSeconds > 0.7;
        // and by itself: when you come back to the page, and every minute while it's open (unless you've paged further down)
        var opened = (DateTime.UtcNow - netSeen).TotalSeconds > 1;
        netSeen = DateTime.UtcNow;
        var age = (DateTime.UtcNow - netAt).TotalSeconds;
        var old = opened && age > 10 || age > 60 && net.Count <= 50;
        if (!netLoading && (enter || !netLoaded || old || (query != netQuery && settled)))
        {
            netQuery = query;
            LoadDirectory(false);
        }

        var listH = FillList(top + 56 * S, pMax, 314 * S, 5);
        ColumnHeader(lx, lw, top + 30 * S, "Name", "World", "Status");
        RowLine(lx, lx + lw, top + 50 * S);
        ImGui.SetCursorScreenPos(new Vector2(lx - 40 * S, top + 56 * S));
        Options.PushFieldStyle();
        if (Blitz.BeginChild("##netlist", new Vector2(lw + 40 * S, listH)))
        {
            Blitz.TextScale(Blitz.Fs);
            var y = ImGui.GetCursorScreenPos().Y;
            var shown = 0;
            foreach (var p in net)
            {
                var k = Configuration.Key(p.Name, p.World);
                if (Cfg.Ignored.Contains(k))
                    continue;
                shown++;
                var sel = viewing != null && Configuration.Key(viewing.Value.Name, viewing.Value.World) == k;
                if (ListRow($"##net{k}", lx, lw, y, sel, Short(p.Display, 22), p.Online ? White : White with { W = 0.5f }, Disguise.Home(p.World), Soft, !p.Online ? "Offline" : p.Ic == 1 ? "IC" : "OOC", p.Ic == 1 ? Green : p.Online ? White : Soft))
                {
                    viewing = (p.Name, p.World);
                    show = Show.About;
                }
                var (nn, nw) = (p.Name, p.World);
                RightClickMenu(new Vector2(lx, y), new Vector2(lx + lw, y + 38 * S), p.Display, () => ProfileMenu(nn, nw));
                y += 40 * S;
            }
            if (shown == 0)
                using (Use(Small))
                    Text(new Vector2(lx + 14 * S, y + 10 * S),
                        netLoading ? "Loading..." : netError != "" ? netError : string.IsNullOrEmpty(Cfg.ServerUrl) ? "Add the server address in Settings first." : "Nobody matches.", netError != "" ? Red : Soft);
            if (netMore && !netLoading)
            {
                ImGui.SetCursorScreenPos(new Vector2(lx + 14 * S, y + 6 * S));
                if (Options.Btn("Load more"))
                    LoadDirectory(true);
                y += 40 * S;
            }
            ImGui.SetCursorScreenPos(new Vector2(lx, y));
            ImGui.Dummy(new Vector2(1, 1));
        }
        Blitz.EndChild();
        Options.PopFieldStyle();

        var ty = top + 56 * S + listH + 16 * S;
        if (TickBox("##netonair", "In Character only", netOnAir, new Vector2(lx, ty), lw))
            netOnAir = !netOnAir;
        // which part of their profile to read

        if (viewing == null)
        {
            Panel(pMin, pMax);
            PanelText(pMin, "", "Everyone on the Commsphere network who's using a profile, In Character first. Pick someone to read their profile. You can hide your own characters from here in Characters.");
            Hints(pMin, max, ("F", "Refresh", () => LoadDirectory(false)));
            return;
        }
        ViewingPanel(pMin, pMax, max);
    }

    /// <summary>The teams someone plays for, under their card. Click one to open its page.</summary>
    private void TeamLine(PublicProfile prof, Vector2 pMin, Vector2 pMax)
    {
        if (prof.Teams.Count == 0)
            return;
        var x = pMin.X + 6 * S;
        var y = pMax.Y + 10 * S;
        using (Use(Small))
        {
            Text(new Vector2(x, y), "With", Teal);
            x += Measure("With").X + 12 * S;
            foreach (var t in prof.Teams.Take(4))
            {
                var label = t.Name + (t.Position != "" ? $" ({t.Position})" : "") + (t.Role == "captain" ? (t.Kind == "blitzball" ? " (C)" : " (Lead)") : "");
                var sz = Measure(label);
                if (x + sz.X > pMax.X) break;
                var (c, h) = Hit($"##pt{t.Id}", new Vector2(x, y), sz + new Vector2(4 * S, 2 * S));
                Diamond(new Vector2(x - 2 * S, y + sz.Y / 2), 3 * S, t.Kind == "blitzball" ? Aqua : Gold);
                Text(new Vector2(x + 6 * S, y), label, h ? Gold : White);
                if (c)
                {
                    Page = Page.Directory;
                    OpenTeam(t.Id);
                }
                x += sz.X + 24 * S;
            }
        }
    }

    public static bool IsMatureHidden(string key, Card? card)
    {
        var cfg = Plugin.Config;
        if (cfg.MatureAllowed.Contains(key))
            return false;
        if (cfg.FlaggedMature.Contains(key))   // you said so yourself: hidden even with the word filter off
            return true;
        if (!cfg.MatureFilter || card == null)
            return false;
        var text = card.AllText();
        return cfg.MatureWords.Any(w => w.Length > 1 && text.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    private void ReportPopup(PublicProfile prof)
    {
        Options.PushFieldStyle();
        if (ImGui.BeginPopup("reportpop"))
        {
            Options.VioletTitle($"Report {prof.Name}");
            ImGui.TextColored(White, "For profiles that break the rules (harassment, real-life info, illegal content),\nnot for profiles you just don't like. Moderators will see this.");
            ImGui.InputTextMultiline("##reason", ref reportText, 500, new Vector2(460 * S, 90 * S));
            if (Options.Btn("Send report"))
            {
                Ses.Report(prof.Name, prof.World, prof.Card?.Id, reportText);
                reportText = "";
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        Options.PopFieldStyle();
    }

    // ---------- Characters ----------

    /// <summary>
    /// Party: your linked characters as long blue bars, the way the game's party menu lists its members
    /// (name, profile and world, and a round badge saying In or Out of Character), with the commands for
    /// the selected one down the right. Status opens their profile full window, like the info screen.
    /// </summary>
    private void CharactersPage(float lx, float lw, float top, Vector2 pMin, Vector2 pMax)
    {
        var me = Ses.Me;
        var x0 = lx;
        var cmdW = 230 * S;
        var cmdX = pMax.X - cmdW;
        var linking = selChar == -1 && Ses.Current == null;
        var x1 = (linking ? pMin.X : cmdX) - 24 * S;   // linking needs the room
        var y = top - 6 * S;

        // picking a screenshot for a character takes the whole area
        var picking = me?.Characters.FirstOrDefault(x => x.Id == picFor);
        if (picking != null)
        {
            Panel(new Vector2(x0, top - 12 * S), pMax);
            PicturePanel(new Vector2(x0, top - 12 * S), pMax);
            Hints(new Vector2(x0, 0), pMax + new Vector2(0, 96 * S), ("B", "Back", () => picFor = null), ("F", "Refresh list", ScanShots));
            return;
        }

        y = HelpStrip(x0, pMax.X, y, selChar == -1 ? "Link this character to Commsphere." : "Your characters. Pick one, then a command.", "");

        var barH = 64 * S;
        if (me != null)
        {
            foreach (var ch in me.Characters)
            {
                var worn = Ses.CardById(ch.ActiveCard);
                var sel = selChar == ch.Id;
                var (clicked, hov) = Hit($"##party{ch.Id}", new Vector2(x0, y), new Vector2(x1 - x0, barH));
                if (clicked)
                {
                    // first click picks the character; clicking the picked one opens its profile
                    if (!sel) { selChar = ch.Id; Sfx.Request(Sfx.Kind.Move); }
                    else { Sfx.Request(Sfx.Kind.Open); ShowPlayer(ch.Name, ch.World); profileReturn = Page.Characters; }
                }
                PartyBar(new Vector2(x0, y), x1 - x0, barH, ch, worn, sel, hov);
                y += barH + 8 * S;
            }
        }
        var canLink = Ses.Current == null && Session.LocalCharacter() != null && !string.IsNullOrEmpty(Cfg.ServerUrl);
        if (canLink)
        {
            var (clicked, hov) = Hit("##partylink", new Vector2(x0, y), new Vector2(x1 - x0, 44 * S));
            DL.AddRectFilled(new Vector2(x0, y), new Vector2(x1, y + 44 * S), U(0.02f, 0.07f, 0.2f, selChar == -1 ? 0.9f : 0.6f));
            DL.AddRect(new Vector2(x0, y), new Vector2(x1, y + 44 * S), U(hov || selChar == -1 ? Gold : BarEdge with { W = 0.6f }), 0, ImDrawFlags.None, 1.4f * S);
            using (Use(Menu))
                Text(new Vector2(x0 + 44 * S, y + 10 * S), "+ Link this character", hov || selChar == -1 ? Gold : LightAqua);
            if (hov) Cursor(new Vector2(x0 - 6 * S, y + 22 * S));
            if (clicked) selChar = -1;
            y += 52 * S;
        }
        else if (selChar == -1 && me?.Characters.Count > 0)
            selChar = me.Characters[0].Id;

        // footer, like the game's play time and gil line
        using (Use(Small))
        {
            var n = me?.Characters.Count ?? 0;
            Text(new Vector2(x0 + 6 * S, y + 4 * S), n == 1 ? "1 character" : $"{n} characters", Aqua);
            var cur = Ses.Current;
            var right = cur != null ? $"Logged in as {cur.Name}" : Session.LocalCharacter() is { } lc ? $"Logged in as {lc.Name} (not linked)" : "";
            Text(new Vector2(x1 - Measure(right).X, y + 4 * S), right, White);
        }

        // the right column: linking, or the selected character's commands
        if (selChar == -1)
        {
            var linkMin = new Vector2(pMin.X, top + 40 * S);
            Panel(linkMin, pMax);
            LinkFlow(linkMin, pMax);
            return;
        }
        var c = me?.Characters.FirstOrDefault(x => x.Id == selChar);
        if (c == null)
            return;
        var wornCard = Ses.CardById(c.ActiveCard);
        var custom = c.Status.Picture != "";
        var cy = top + 40 * S;
        var cmds = new List<(string Label, Action Do, bool Danger, string Tip)>
        {
            ("Profile", () => { ShowPlayer(c.Name, c.World); profileReturn = Page.Characters; }, false, "See this character's profile the way other people see it."),
            (wornCard != null ? "Edit profile" : "Pick a profile", () => { if (wornCard != null) edit.Open(wornCard); else Page = Page.Cards; }, false, wornCard != null ? $"Edit \"{wornCard.Label}\", the profile this character uses." : "Choose which profile this character uses."),
            ("Profiles", () => Page = Page.Cards, false, "All your profiles: make, edit, and choose which one this character uses."),
            ("Pets", () => Page = Page.Pets, false, "Profiles for your chocobo, minions and mounts."),
            (custom ? "New screenshot" : "Use screenshot", () => StartPicture(c), false, "Use one of your screenshots as this character's picture, instead of the Lodestone one."),
        };
        if (custom)
        {
            cmds.Add(("Edit picture", () => StartPicture(c, recrop: true), false, "Move or recrop the screenshot."));
            cmds.Add(("Lodestone picture", () => Ses.Act(api => api.RemovePicture(c.Id), _ => Ses.Refresh(), "Using your Lodestone portrait again."), false, "Go back to the picture from your Lodestone profile."));
        }
        else
            cmds.Add(("Refresh picture", () => Ses.RefreshPortrait(c), false, "Fetch your Lodestone portrait again."));
        cmds.Add((c.Listed ? "Hide from Directory" : "Show in Directory", () => Ses.SetListed(c, !c.Listed), false,
            c.Listed ? "Listed in the network Directory. People who target you still see your profile if you hide it." : "Not listed in the Directory."));
        cmds.Add(("Remove", () => Confirm.Ask($"Remove {c.Name}?",
            $"{c.Name} @ {c.World} leaves Commsphere: off the Directory, out of character, and off any team rosters. Your profiles stay. You can link the character again later.",
            "Remove character", () => Ses.Unlink(c)), true, "Take this character off Commsphere."));

        string? tip = null;
        foreach (var (label, act, danger, t) in cmds)
        {
            var h = 36 * S;
            var (clicked, hov) = Hit($"##cmd{label}", new Vector2(cmdX, cy), new Vector2(cmdW, h));
            if (danger)
            {
                DL.AddRectFilled(new Vector2(cmdX, cy), new Vector2(pMax.X, cy + h), U(0.6f, 0.12f, 0.2f, hov ? 1f : 0.85f));
                DL.AddRect(new Vector2(cmdX, cy), new Vector2(pMax.X, cy + h), U(1f, 0.6f, 0.65f, 0.9f), 0, ImDrawFlags.None, 1.4f * S);
            }
            else
                BlueBar(new Vector2(cmdX, cy), new Vector2(pMax.X, cy + h));
            if (hov)
            {
                Cursor(new Vector2(cmdX - 40 * S, cy + h / 2));
                tip = t;
            }
            using (Use(Menu))
                Text(new Vector2(cmdX + 16 * S, cy + (h - Measure(label).Y) / 2), label, hov ? Gold : White);
            if (clicked) { Sfx.Request(Sfx.Kind.Confirm); act(); }
            cy += h + 6 * S;
        }
        // what the hovered command does, under the column
        using (Use(Small))
            TextWrapped(new Vector2(cmdX, cy + 8 * S), tip ?? (wornCard?.Picture is { Length: > 0 }
                ? $"Showing the picture from the profile you're using ({wornCard.Label})."
                : custom ? "Showing your uploaded screenshot, mods and all."
                : "Showing your Lodestone picture, which never shows mods."), Soft, pMax.X);
    }

    /// <summary>One party member: a long blue bar with the name, profile and world, and the In/Out of Character badge.</summary>
    private static void PartyBar(Vector2 p, float w, float h, MyCharacter ch, Card? worn, bool sel, bool hov)
    {
        var b = p + new Vector2(w, h);
        BlueBar(p, b);
        if (sel) PickedBar(p, b);
        else if (hov) DL.AddRect(p, b, U(Gold with { W = 0.6f }), 0, ImDrawFlags.None, 2f * S);
        if (hov)
            Cursor(new Vector2(p.X - 6 * S, p.Y + h / 2));
        // small face on the left
        var face = h - 14 * S;
        var fp = new Vector2(p.X + 40 * S, p.Y + 7 * S);
        var tex = ImageCache.GetSmall(ImageCache.PortraitUrl(ch.Status, worn), (int)face, (int)face);
        PicStyle.Draw(DL, fp, new Vector2(face), worn?.Characteristics, tex, 2 * S);

        var badgeR = h * 0.36f;
        var bc = new Vector2(b.X - badgeR - 12 * S, p.Y + h / 2);
        var infoRight = bc.X - badgeR - 14 * S;
        using (Use(Small))
        {
            var l1 = w < 480 * S ? "" : worn != null ? $"Profile: {worn.Label}" : "No profile";   // (no room while linking)
            var l2 = ch.World + (ch.Listed ? "" : "  \u00B7  hidden");
            var iw = Math.Max(Measure(l1).X, Measure(l2).X);
            Text(new Vector2(infoRight - Measure(l1).X, p.Y + 12 * S), l1, Aqua);
            Text(new Vector2(infoRight - Measure(l2).X, p.Y + 34 * S), l2, Soft);
            var nameX = fp.X + face + 16 * S;
            using (Use(Blitz.Title))
                Text(new Vector2(nameX, p.Y + (h - Measure(ch.Name).Y) / 2), Fit(worn?.DisplayName(ch.Name) ?? ch.Name, infoRight - iw - 20 * S - nameX), worn != null ? FromHex(worn.Characteristics.NameColor, White) : White);
        }
        // the round badge, where the game shows a level
        var ic = ch.Status.Ic == 1;
        DL.AddCircleFilled(bc, badgeR + 2 * S, U(0.55f, 0.6f, 0.7f, 1f), 32);
        DL.AddCircleFilled(bc, badgeR, U(0.02f, 0.02f, 0.04f, 1f), 32);
        using (Use(Menu))
        {
            var t = ic ? "IC" : "OOC";
            var ts = Measure(t);
            Text(bc - ts / 2, t, ic ? Green : new Vector4(0.7f, 0.72f, 0.78f, 1f));
        }
    }

    private string codeCopied = "";

    private void LinkFlow(Vector2 pMin, Vector2 pMax)
    {
        var x = pMin.X + 30 * S;
        var end = pMax.X - 30 * S;
        var w = end - x;
        var who = Session.LocalCharacter();
        using (Use(Blitz.Title)) Text(new Vector2(x, pMin.Y + 24 * S), Fit($"Link {who?.Name ?? "this character"}", w), White);
        VioletLine(x - 4 * S, pMax.X - 26 * S, pMin.Y + 66 * S);
        var y = pMin.Y + 80 * S;
        XivAuth.Look();
        float Say(string t, Vector4 col, float at) { using (Use(Small)) return TextWrapped(new Vector2(x, at), t, col, end); }

        var p = who is { } w0 && Ses.PendingFor == Configuration.Key(w0.Name, w0.World) ? Ses.Pending : null;   // (a code is for one character)
        if (p == null)
        {
            if (XivAuth.Offered)
            {
                using (Use(Menu)) Text(new Vector2(x, y), "With XIVAuth", Gold);
                y = Say("No code to paste. It opens your browser, you pick your characters, and they're all linked at once. If you use it for Snowcloak or anything else, your characters are there already.", White, y + 28 * S) + 10 * S;
                if (XivAuth.Waiting)
                {
                    using (Use(Small)) Text(new Vector2(x, y + 8 * S), "Waiting for your browser", Aqua);
                    if (Options.Plate("Stop", new Vector2(x + 220 * S, y), 100 * S)) XivAuth.Cancel();
                }
                else if (Options.Plate("Link with XIVAuth", new Vector2(x, y), 220 * S)) Ses.LinkXivAuth();
                y += 56 * S;
                using (Use(Menu)) Text(new Vector2(x, y), "With a Lodestone code", Gold);
                y += 28 * S;
            }
            y = Say("Commsphere checks the character is yours with a short code in your Lodestone profile. You can delete it once you're linked.", White, y) + 12 * S;
            if (Options.Plate("Get my code", new Vector2(x, y), 220 * S))
                Ses.StartLink(lodestoneInput);
            y = Say("Can't find your character? Paste its Lodestone link here first:", Soft, y + 48 * S) + 6 * S;
            Options.PushFieldStyle();
            ImGui.SetCursorScreenPos(new Vector2(x, y));
            ImGui.SetNextItemWidth(w);
            ImGui.InputText("##lodestone", ref lodestoneInput, 200);
            Options.PopFieldStyle();
            return;
        }

        // the code goes on the clipboard by itself
        if (codeCopied != p.Code) { codeCopied = p.Code; ImGui.SetClipboardText(p.Code); }
        using (Use(Menu)) Text(new Vector2(x, y), "1. Your code", Teal);
        y += 30 * S;
        float cw, ch;
        using (Use(Num)) { (cw, ch) = (Measure(p.Code).X, Measure(p.Code).Y); Text(new Vector2(x + 18 * S, y + (32 * S - ch) / 2), p.Code, Orange); }
        if (Options.Plate("Copy", new Vector2(x + cw + 40 * S, y), 90 * S)) { ImGui.SetClipboardText(p.Code); Ses.Note("Code copied."); }
        using (Use(Small)) Text(new Vector2(x + cw + 146 * S, y + 8 * S), "Already copied, ready to paste.", Soft);
        y += 50 * S;
        using (Use(Menu)) Text(new Vector2(x, y), "2. Paste it in your Lodestone profile and save", Teal);
        y = Say($"The Lodestone changes one character at a time. If it's on another one, switch to {who?.Name} first.", White, y + 28 * S) + 10 * S;
        if (Options.Plate("Switch character", new Vector2(x, y), 190 * S))
            Util.OpenLink("https://na.finalfantasyxiv.com/lodestone/account/select_character/");
        if (Options.Plate("Open my profile there", new Vector2(x + 206 * S, y), 230 * S))
            Util.OpenLink(p.EditUrl);
        y += 54 * S;
        using (Use(Menu)) Text(new Vector2(x, y), "3. Come back and press Verify", Teal);
        y = Say("If it can't see the code yet, give the Lodestone a minute.", White, y + 28 * S) + 10 * S;
        if (Options.Plate("Verify", new Vector2(x, y), 190 * S))
            Ses.Verify();
        if (Options.Plate("Start over", new Vector2(x + 206 * S, y), 140 * S))
            Ses.StartLink(lodestoneInput);
    }

    // ---------- Automation ----------

    private void CustomizePage(float lx, float lw, float top, Vector2 pMin, Vector2 pMax)
    {
        ListRow("##cu1", lx, lw, top, true, "Automation", White);

        Panel(pMin, pMax);
        var o = Options.Fit(pMin, pMax, pMin.Y + 24 * S);
        Options.PushFieldStyle();
        ImGui.SetCursorScreenPos(pMin + new Vector2(12 * S));
        if (Blitz.BeginChild("##custom", pMax - pMin - new Vector2(24 * S)))
        {
            Blitz.TextScale(Blitz.Fs);
            o.Y = ImGui.GetCursorScreenPos().Y + 10 * S;
            Automation(o);
            ImGui.SetCursorScreenPos(new Vector2(pMin.X, o.Y));
            ImGui.Dummy(new Vector2(1, 10 * S));
        }
        Blitz.EndChild();
        Options.PopFieldStyle();
    }

    private static void Automation(Options o)
    {
        o.Heading("Automation");
        var off = Cfg.AutoOffAirInDuty;
        o.Toggle("OOC in duties", ref off, "Go Out of Character automatically when you enter a duty.");
        var back = Cfg.AutoOnAirAfterDuty;
        o.Toggle("IC after duties", ref back, "Go back In Character when you leave the duty, if you were In Character before.");
        if (off != Cfg.AutoOffAirInDuty || back != Cfg.AutoOnAirAfterDuty)
        {
            Cfg.AutoOffAirInDuty = off; Cfg.AutoOnAirAfterDuty = back; Cfg.Save();
        }

        var cards = Ses.Me?.Cards ?? [];
        var names = new[] { "(no change)" }.Concat(cards.Select(c => c.Label)).ToArray();

        // most RPers keep an outfit per gearset: change gearset, change profile
        o.Heading("Profile per Gearset");
        o.Note("Use a profile automatically when you switch to a gearset (your bartender outfit, your armour...). This wins over the job list below.");
        var sets = Gearsets.All();
        if (sets.Count == 0) o.Note("Log in to see your gearsets.", Soft);
        foreach (var g in sets)
        {
            Cfg.GearsetCards.TryGetValue(g.Index, out var gid);
            var gi = gid == null ? 0 : cards.FindIndex(c => c.Id == gid) + 1;
            var gb = gi;
            o.Choice($"{g.Index + 1}. {Fit(g.Name, 200 * S)}", ref gi, names, "");
            if (gi != gb)
            {
                if (gi == 0) Cfg.GearsetCards.Remove(g.Index); else Cfg.GearsetCards[g.Index] = cards[gi - 1].Id;
                Cfg.Save();
            }
        }

        o.Heading("Profile per Job");
        o.Note("Use a different profile automatically when you change job.");
        foreach (var job in Jobs())
        {
            Cfg.JobCards.TryGetValue(job.Id, out var cardId);
            var idx = cardId == null ? 0 : cards.FindIndex(c => c.Id == cardId) + 1;
            var before = idx;
            o.Choice(job.Abbr, ref idx, names, $"Profile to use as {job.Abbr}.");
            if (idx != before)
            {
                if (idx == 0) Cfg.JobCards.Remove(job.Id); else Cfg.JobCards[job.Id] = cards[idx - 1].Id;
                Cfg.Save();
            }
        }
    }

    private static List<(uint Id, string Abbr)>? jobs;

    private static List<(uint Id, string Abbr)> Jobs()
    {
        if (jobs != null) return jobs;
        jobs = [];
        try
        {
            foreach (var row in Plugin.Dm.GetExcelSheet<ClassJob>())
            {
                if (row.RowId == 0 || row.JobIndex == 0) continue;
                var abbr = row.Abbreviation.ExtractText();
                if (abbr != "") jobs.Add((row.RowId, abbr));
            }
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Commsphere: couldn't read the job list");
        }
        return jobs;
    }

    // ---------- Settings ----------

    private bool hearing;     // a victory theme's being tried
    private static readonly string[] SettingsGroups = ["Server", "Window", "Names & Cards", "Toolbar", "Mature Filter", "RP Map & Items", "Menus & Chat", "Account", "Battles", "Player Visibility", "Mounts"];

    private string blockName = "", blockNote = "";

    private void BattleSettings(ref Options o, ref bool save)
    {
        var c = Cfg.Combat;
        o.Heading("Battles");
        var on = c.On;
        o.Toggle("RP battles", ref on, "Turn-based battles in the style of Final Fantasy X. Right-click a player, an NPC, a monster or a striking dummy to start one.");
        if (on && !c.On) { c.On = true; save = true; }
        else if (!on && c.On)
            // it stays on until they've said yes
            Confirm.Ask("Turn off RP battles?",
                "Until you turn them back on:\n\n"
                + "\u2022 You can't start battles, and nobody can ask you to one.\n"
                + "\u2022 The Battle button and right-click options are hidden.\n"
                + (CombatStage.Fight != null && !CombatStage.Watching ? "\u2022 The battle you're in ends now.\n" : "")
                + "\nYou'll still see the battles going on around you. Your profile, its stats and your battle setup stay as they are."
                + (c.Requests != 2 ? "\n\nIf it's only the requests, keep battles on and use \"Auto-deny player battles\" below instead." : ""),
                "Turn off battles", () => { c.On = false; Plugin.Config.Save(); if (!CombatStage.Watching) CombatStage.Stop(); }, no: "Keep them on");
        var hs = Cfg.HudBattle;
        o.Toggle("Battle mode on Blitz HUD", ref hs, "While you're In Character, Blitz HUD shows your profile's HP, MP and level, and your Overdrive in place of the Limit Break. Other In Character players' HP, MP and level come from their profiles too. In a real fight or a duty it switches to the game's, and back again afterwards. You can also type /sphere hud.");
        if (hs != Cfg.HudBattle) { Cfg.HudBattle = hs; save = true; }
        o.Heading("Quests Together");
        var along2 = Cfg.QuestAlong;
        o.Toggle("Join your leader's quest", ref along2, "In a party or an alliance, whatever quest the leader's following is yours too, for as long as you're with them. You can leave it in your Journal.");
        if (along2 != Cfg.QuestAlong) { Cfg.QuestAlong = along2; Cfg.Save(); }
        var lend = Cfg.QuestShare;
        o.Toggle("Take your party on your quest", ref lend, "When you're the leader, the quest you follow is everyone's.");
        if (lend != Cfg.QuestShare) { Cfg.QuestShare = lend; Cfg.Save(); }
        o.Heading("Players in Quests");
        o.Begin("Your parts", "Quests you're an enemy in, who can ask you to be in theirs, how you look and what you say.");
        if (Options.SmallBtn("Open##parts")) Plugin.Parts.List();
        o.Finish();
        var tidy = Cfg.RoleModsDrop;
        o.Toggle("Delete a quest's mods when it's finished", ref tidy, "Off, you're asked each time. This is only what Commsphere downloaded for the quest, never your own mods.");
        if (tidy != Cfg.RoleModsDrop) { Cfg.RoleModsDrop = tidy; Cfg.Save(); }
        var stored = Roles.All();
        o.Begin("Downloaded mods", stored.Count == 0 ? "Nothing's been downloaded for any quest." : "");
        if (stored.Count > 0)
        {
            ImGui.TextColored(White, PartsWindow.Size(stored.Sum(m => m.Bytes)));
            ImGui.SameLine();
            if (Options.SmallBtn("Delete all##qmods")) Confirm.Ask("Delete every quest's mods?", "They're asked about again if you play those quests. Your own mods aren't touched.", "Delete all", () => { foreach (var m in Roles.All().ToList()) Roles.Delete(m.Item); });
        }
        o.Finish();
        foreach (var m in stored)
        {
            o.Begin(Fit(m.Name, 230 * S), "");
            ImGui.TextColored(Soft, PartsWindow.Size(m.Bytes));
            ImGui.SameLine();
            if (Options.SmallBtn($"Delete##{m.Item}")) Roles.Delete(m.Item);
            o.Finish();
        }
        if (!c.On) return;
        if (Options.Plate("Battle settings", new Vector2(o.ValueX, o.Y), 170 * S)) Plugin.BattleSetup.Show();
        if (Options.Plate("Ability Synthesis", new Vector2(o.ValueX + 182 * S, o.Y), 190 * S)) OpenSynthesis();
        o.Y += 48 * S;

        o.Heading("Out in the World");
        var rand = c.Random;
        o.Toggle("Random battles", ref rand, "Travelling on foot where enemies live, some of them find you, and may leave items behind. Never in towns, duties or while mounted. In a party they only find the leader, and everyone nearby is in them.");
        if (rand != c.Random) { c.Random = rand; save = true; }
        if (rand)
        {
            var often = c.RandomOften;
            o.Choice("How often", ref often, Wander.Often, "");
            if (often != c.RandomOften) { c.RandomOften = often; save = true; }
        }
        var pw = c.PostWild;
        o.Choice("Posting, out in the world", ref pw, CombatConfig.Posting, "Whether your moves wait for a post in random battles.");
        if (pw != c.PostWild) { c.PostWild = pw; save = true; }
        var along = c.JoinRandom;
        o.Toggle("Follow your leader", ref along, "In a party, any battle your leader starts or runs into against NPCs takes you in with it. When it's against other players you're asked first.");
        if (along != c.JoinRandom) { c.JoinRandom = along; save = true; }

        o.Heading("Battles With Players");
        var deny = c.Requests == 2;
        o.Toggle("Auto-deny player battles", ref deny, "Nobody can ask you. They're told you aren't taking battle requests.");
        if (deny != (c.Requests == 2)) { c.Requests = deny ? 2 : 0; save = true; }
        if (!deny)
        {
            var pv = c.PostVs;
            o.Choice("Posting, with players", ref pv, CombatConfig.Posting, "It's on your profile, and anyone who challenges you sees it first. Required means every move needs a post of at least 20 letters, with five minutes to write it.");
            if (pv != c.PostVs) { c.PostVs = pv; save = true; }
            var bonds = c.Requests == 1;
            o.Toggle("Only your bonds", ref bonds, "Only people you have a bond with can ask you.");
            if (bonds != (c.Requests == 1)) { c.Requests = bonds ? 1 : 0; save = true; }
            var party = c.ShowParty;
            o.Toggle("Party battles", ref party, "Someone asking you sees which of your party are here and on Commsphere, and can ask them along. Everyone still picks Battle or Flee for themselves.");
            if (party != c.ShowParty) { c.ShowParty = party; save = true; }
        }

        bool share = c.Share, watch = c.Watch;
        o.Toggle("Others see your battles", ref share, "Commsphere players standing nearby see your battle play out, against NPCs too. They don't get the battle screen, only what the characters do.");
        o.Toggle("See battles near you", ref watch, "The same for theirs.");
        if (share != c.Share || watch != c.Watch) { c.Share = share; c.Watch = watch; save = true; }

        o.Heading("In a Battle");
        bool wait = c.WaitForPost, cam = c.Camera, glass = c.Glass, clear = c.ClearScreen, music = c.Music;
        o.Toggle("Moves wait for your post", ref wait, "When posts are welcome, your move goes off once you've written it in chat. Off, you never have to, unless a battle requires it.");
        o.Toggle("Battle camera", ref cam, "It changes angle by itself as people act, and can't be turned during a battle. Off, it stays yours.");
        o.Toggle("Screen shatters", ref glass, "At the start.");
        o.Toggle("Hide the game's interface", ref clear, "Everything but the chat, until it's over.");
        o.Toggle("Battle music", ref music, "");
        if (wait != c.WaitForPost || cam != c.Camera || glass != c.Glass || clear != c.ClearScreen || music != c.Music)
        { c.WaitForPost = wait; c.Camera = cam; c.Glass = glass; c.ClearScreen = clear; c.Music = music; save = true; }

        o.Heading("When You Win");
        o.Begin("Victory theme", "In a party it's one of everyone's, at random, and you all hear the same one.");
        ImGui.TextColored(Gold, BattleMusic.File("victory") != null && c.VictorySong == 0 ? "Your own file" : BattleMusic.NameOf(c.VictorySong));
        ImGui.SameLine();
        if (Options.SmallBtn("Choose##victory")) Plugin.BattleSetup.PickVictory();
        ImGui.SameLine();
        if (Options.SmallBtn(hearing ? "Stop##victory" : "Hear it##victory")) { hearing = !hearing; if (hearing) BattleMusic.Hear(c.VictorySong); else BattleMusic.Stop(); }
        Plugin.BattleSetup.VictoryPicker(ref save);
        o.Finish();

        o.Heading("Blocked Players");
        o.TextField("Player", ref blockName, 54, blockNote != "" ? blockNote : "They can't ask you to battle, and aren't told why. People you ignore are blocked too.", "First Last@World");
        if (Options.Plate("Block", new Vector2(o.ValueX, o.Y), 130 * S))
        {
            var p = blockName.Split('@', StringSplitOptions.TrimEntries);
            if (p.Length == 2 && p[0].Contains(' ') && p[1] != "") { Duel.Block(p[0], p[1]); blockName = blockNote = ""; }
            else blockNote = "Write it as First Last@World.";
        }
        o.Y += 44 * S;
        foreach (var k in c.Blocked.ToList())
        {
            o.Begin("", "");
            ImGui.TextColored(White, System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(k));
            ImGui.SameLine();
            if (Options.SmallBtn("Unblock##" + k)) { c.Blocked.Remove(k); save = true; }
            o.Finish();
        }
        if (c.Blocked.Count == 0) o.Note("Nobody's blocked.");
    }

    private void SettingsPage(float lx, float lw, float top, Vector2 pMin, Vector2 pMax)
    {
        for (var i = 0; i < SettingsGroups.Length; i++)
            if (ListRow($"##set{i}", lx, lw, top + i * 40 * S, settingsSel == i, SettingsGroups[i], White))
                settingsSel = i;

        Panel(pMin, pMax);
        // scrolls when a section's explanations don't fit
        ImGui.SetCursorScreenPos(pMin + new Vector2(4, 4) * S);
        Options.PushFieldStyle();
        Blitz.BeginChild("##settingsbody", pMax - pMin - new Vector2(8, 8) * S);
        Blitz.TextScale(Blitz.Fs);
        var o = Options.Fit(pMin, pMax, ImGui.GetCursorScreenPos().Y + 26 * S);
        Options.Help = "";
        var save = false;
        switch (settingsSel)
        {
            case 8: BattleSettings(ref o, ref save); break;
            case 10:
            {
                o.Heading("Parked Mounts");
                var leave = Cfg.LeaveMount;
                o.Toggle("Leave my mount behind", ref leave, "It stays where you got off it until you leave the zone, mount up again or put it away. Commsphere players nearby see it too.");
                if (leave != Cfg.LeaveMount) { Cfg.LeaveMount = leave; save = true; Parking.Changed(); }
                if (Parking.Mine && Options.Plate("Put mine away", new Vector2(o.ValueX, o.Y + 6 * S), 180 * S)) Parking.PutAway();
                break;
            }
            case 9:
            {
                o.Heading("Who and What You See");
                o.Note("Only what's on your screen changes. Nobody else sees a difference, and duties and cutscenes always show everyone.");
                var c = Cfg.Combat;
                bool only = Cfg.OnlySphere, see = Cfg.SeeMounts;
                o.Toggle("Only show Commsphere players", ref only, "Everyone else is hidden, with their mounts, minions and pets. Your party always shows. Someone new can take a few seconds to be looked up.");
                if (only != Cfg.OnlySphere) { Cfg.OnlySphere = only; save = true; }
                var hide = c.HideFoes;
                o.Toggle("Hide enemies", ref hide, "Enemies out in the world aren't shown, on your screen only. They're still there and can still attack you.");
                if (hide && !c.HideFoes)
                    Confirm.Ask("Hide enemies?",
                        "This only stops you seeing them. It doesn't stop them seeing you.\n\n"
                        + "\u2022 Aggressive enemies still attack if you get close, unless you're 11 or more levels above them.\n"
                        + "\u2022 One that's in a fight shows itself.\n"
                        + "\u2022 FATEs and duties always show theirs.",
                        "Hide enemies", () => { c.HideFoes = true; Plugin.Config.Save(); }, no: "Keep them visible");
                else if (!hide && c.HideFoes) { c.HideFoes = false; save = true; }
                o.Toggle("Show other people's parked mounts", ref see, "Mounts other Commsphere players have left standing near you.");
                if (see != Cfg.SeeMounts) { Cfg.SeeMounts = see; save = true; Parking.Changed(); }
                o.Heading("Names");
                bool mine = c.HideName, all = c.HideEveryone;
                var shown = c.HideNameAs;
                o.Toggle("Hide my name", ref mine, "Your character and profile names are drawn as something else, everywhere.");
                o.Toggle("Hide everyone's name", ref all, "Yours too, along with worlds and Free Companies. Other people show as Player 1, Player 2 and so on: over their heads, in chat, in here and in the game's own windows.");
                if (mine || all) o.TextField("Show me as", ref shown, 24, "What your own name is swapped for.", "Hero");
                if (mine != c.HideName || all != c.HideEveryone || shown != c.HideNameAs) { (c.HideName, c.HideEveryone, c.HideNameAs) = (mine, all, shown); save = true; Disguise.Tick(true); }
                break;
            }
            case 0:
                o.Heading("Help");
                o.Note("How everything works, and what's new. Also /sphere help.");
                if (Options.Plate("Open Help", new Vector2(o.ValueX, o.Y), 200 * S)) Plugin.Tutorial.Open();
                if (Options.Plate("First-time setup", new Vector2(o.ValueX + 212 * S, o.Y), 200 * S)) Plugin.Setup.Open();
                o.Y += 48 * S;
                o.Heading("Server");
                o.TextField("Address", ref serverInput, 200, "Your Commsphere server, e.g. https://commsphere.yourname.workers.dev");
                if (Options.Plate("Save address", new Vector2(o.ValueX, o.Y + 6 * S), 180 * S))
                {
                    Cfg.ServerUrl = serverInput.Trim().TrimEnd('/');
                    Plugin.Cache.Forget();
                    save = true;
                    if (Ses.SignedIn) Ses.Refresh();
                }
                break;
            case 1:
                o.Heading("Window");
                // fixed steps, not a slider: dragging a slider that resizes the window under the mouse feeds back on itself
                var idx = Array.FindIndex(ScaleSteps, v => Math.Abs(v - Cfg.UiScale) < 0.01f);
                if (idx < 0) idx = Array.IndexOf(ScaleSteps, 1f);
                var pick = idx;
                o.Choice("UI scale", ref pick, ScaleNames, "Size of the Commsphere window and its text.");
                if (pick != idx) { Cfg.UiScale = ScaleSteps[pick]; save = true; }
                var rIdx = Array.FindIndex(ReadSteps, v => Math.Abs(v - Cfg.ReadingScale) < 0.01f);
                if (rIdx < 0) rIdx = 2;
                var rPick = rIdx;
                o.Choice("Reading text", ref rPick, ReadNames, "Size of the text in About pages and At a Glance, on top of the UI scale.");
                if (rPick != rIdx) { Cfg.ReadingScale = ReadSteps[rPick]; save = true; }
                var opac = Cfg.WindowOpacity;
                o.Slider("Background", ref opac, 0.2f, 1f, "%.2f", "How solid the window's water background is. Lower lets the game show through.");
                if (Math.Abs(opac - Cfg.WindowOpacity) > 0.001f) { Cfg.WindowOpacity = opac; save = true; }
                var water = Cfg.MovingWater;
                o.Toggle("Moving water", ref water, "The water sways, the light glints and bubbles rise. Off: a still picture.");
                if (water != Cfg.MovingWater) { Cfg.MovingWater = water; save = true; }
                var frame = Cfg.WindowFrame;
                o.Toggle("Window border", ref frame, "The menu-style frame around the whole window.");
                if (frame != Cfg.WindowFrame) { Cfg.WindowFrame = frame; save = true; }

                o.Heading("Menu Sounds");
                var snd = Cfg.Sounds;
                o.Toggle("Sounds", ref snd, "Cursor, confirm and back sounds, like the Blitzball menus.");
                var vol = Cfg.SoundVolume;
                var volLetGo = o.Slider("Volume", ref vol, 0f, 1f, "%.2f", "How loud the menu sounds are. You hear the new level as you drag.");
                // play a sample while dragging (every 0.1) and on letting go, so you hear the new level straight away
                var volStep = (int)MathF.Floor(vol * 10f);
                var volTick = snd && vol > 0 && (volLetGo || (o.SliderHeld && volStep != lastVolStep));
                lastVolStep = volStep;
                o.TextField("Sound folder", ref soundFolder, 260, "Leave empty to use the sounds that come with Commsphere. Or point it at your own folder with move, confirm, back, error, open, onair and offair files (.wav, .ogg, .mp3).", "(built-in sounds)");
                if (snd != Cfg.Sounds || Math.Abs(vol - Cfg.SoundVolume) > 0.001f || soundFolder.Trim() != Cfg.SoundFolder)
                {
                    var folderChanged = soundFolder.Trim() != Cfg.SoundFolder;
                    Cfg.Sounds = snd; Cfg.SoundVolume = vol; Cfg.SoundFolder = soundFolder.Trim();
                    if (folderChanged) Sfx.Reload();
                    save = true;
                }
                if (volTick) Sfx.Request(volLetGo ? Sfx.Kind.Confirm : Sfx.Kind.Move);
                var found = Sfx.Found().Where(f => f.File != null).Select(f => f.Kind.ToString().ToLowerInvariant()).ToList();
                o.Note(found.Count == 0 ? "No sound files found in that folder." : "Found: " + string.Join(", ", found), found.Count == 0 ? Red : Soft);
                o.Heading("Theme Songs");
                var auto = Cfg.ThemeAutoPlay;
                o.Toggle("Play automatically", ref auto, "Play someone's theme song when you open their About page. Needs the Orchestrion plugin; it stops when you leave their profile.");
                if (auto != Cfg.ThemeAutoPlay) { Cfg.ThemeAutoPlay = auto; save = true; }
                if (!ThemeSong.Orchestrion)
                    o.Note("Orchestrion isn't installed, so theme songs show their name but can't play.", Soft);
                break;
            case 2:
            {
                o.Heading("Target Card");
                bool a = Cfg.ShowTargetCard, b = Cfg.TargetCardOnlyBroadcasting, s1 = Cfg.TargetShowStats, s2 = Cfg.TargetShowNowPlaying, s3 = Cfg.TargetShowGlances;
                int x = Cfg.TargetCardX, y = Cfg.TargetCardY;
                o.Toggle("Show", ref a, "Show a strip when you target someone on Commsphere.");
                o.Toggle("Only if In Character", ref b, "Only show it when they're broadcasting (in character).");
                o.Toggle("Stats", ref s1, "Show AGE, HGT and JOB on the card.");
                o.Toggle("Currently", ref s2, "Show what they're up to and their OOC note.");
                o.Toggle("At a Glance", ref s3, "Show their At a Glance icons. Hover one to read it.");
                o.Heading("Names Over Heads");
                bool pn = Cfg.PlateNames, pt = Cfg.PlateTitles, ps = Cfg.PlateSelf, pi = Cfg.PlateOnlyIc;
                o.Toggle("Profile names", ref pn, "Commsphere players' name plates show their profile name, in its colour. Only what you see changes.");
                o.Toggle("Titles", ref pt, "Show their short title (\"Left Forward, Team Captain\") above the name.");
                o.Toggle("On yourself too", ref ps, "Show your own profile name over your head.");
                o.Toggle("Only if In Character", ref pi, "Only change the names of players who are In Character.");
                var hf = Cfg.PlateHonorificFirst;
                o.Toggle("Honorific titles first", ref hf, NamePlates.Honorific.Present
                    ? "Honorific is installed. When it shows a custom title for someone, that title stays and only the name changes. Off: their Commsphere title replaces it."
                    : "For players using the Honorific plugin (not installed here): their Honorific title stays and only the name changes.");
                if (hf != Cfg.PlateHonorificFirst) { Cfg.PlateHonorificFirst = hf; save = true; NamePlates.Bump(); }
                if (pn != Cfg.PlateNames || pt != Cfg.PlateTitles || ps != Cfg.PlateSelf || pi != Cfg.PlateOnlyIc)
                { Cfg.PlateNames = pn; Cfg.PlateTitles = pt; Cfg.PlateSelf = ps; Cfg.PlateOnlyIc = pi; save = true; NamePlates.Bump(); }
                o.Heading("Hover Card");
                bool hc = Cfg.HoverCard, hi = Cfg.HoverOnlyIc;
                o.Toggle("Show", ref hc, "A small card beside your cursor when you hover over a Commsphere player: name, title, Currently and OOC note.");
                o.Toggle("Only if In Character", ref hi, "Only for players who are In Character.");
                if (hc != Cfg.HoverCard || hi != Cfg.HoverOnlyIc) { Cfg.HoverCard = hc; Cfg.HoverOnlyIc = hi; save = true; }
                o.Heading("Target Card Position");
                var tl = Cfg.TargetCardLocked;
                o.Toggle("Lock position", ref tl, "Stop the card moving when you drag it. Clicking it still opens their profile.");
                if (tl != Cfg.TargetCardLocked) { Cfg.TargetCardLocked = tl; save = true; }
                var tcs = Cfg.TargetCardScale;
                if (o.Slider("Size", ref tcs, 0.6f, 2f, "%.2f", "Or point at the card and drag its corner. Double-click the corner for the usual size.")) save = true;
                Cfg.TargetCardScale = tcs;
                o.Int("X", ref x, 0, 8000, "Left edge of the strip, in pixels.");
                o.Int("Y", ref y, 0, 8000, "Top edge of the strip, in pixels.");
                if (a != Cfg.ShowTargetCard || b != Cfg.TargetCardOnlyBroadcasting || s1 != Cfg.TargetShowStats || s2 != Cfg.TargetShowNowPlaying || s3 != Cfg.TargetShowGlances || x != Cfg.TargetCardX || y != Cfg.TargetCardY)
                {
                    Cfg.ShowTargetCard = a; Cfg.TargetCardOnlyBroadcasting = b; Cfg.TargetShowStats = s1; Cfg.TargetShowNowPlaying = s2; Cfg.TargetShowGlances = s3; Cfg.TargetCardX = x; Cfg.TargetCardY = y;
                    save = true;
                }
                break;
            }
            case 3:
            {
                o.Heading("Toolbar");
                bool a = Cfg.ShowToolbar, b = Cfg.ToolbarOnlyBroadcasting;
                int x = Cfg.ToolbarX, y = Cfg.ToolbarY;
                var tsc = Cfg.ToolbarScale;
                o.Toggle("Show", ref a, "The small Commsphere plate: click the crest to open this window, the light to go In Character.");
                o.Toggle("Only if In Character", ref b, "Hide the toolbar while you're out of character.");
                var tbl = Cfg.ToolbarLocked;
                o.Toggle("Lock position", ref tbl, "Stop the toolbar moving when you drag it. Unlocked, drag it by any empty part.");
                if (tbl != Cfg.ToolbarLocked) { Cfg.ToolbarLocked = tbl; save = true; }
                o.Int("X", ref x, 0, 8000, "Left edge of the toolbar, in pixels.");
                o.Int("Y", ref y, 0, 8000, "Top edge of the toolbar, in pixels.");
                o.Slider("Size", ref tsc, 0.6f, 1.6f, "%.2f", "Size of the toolbar.");
                if (a != Cfg.ShowToolbar || b != Cfg.ToolbarOnlyBroadcasting || x != Cfg.ToolbarX || y != Cfg.ToolbarY || Math.Abs(tsc - Cfg.ToolbarScale) > 0.001f)
                {
                    Cfg.ShowToolbar = a; Cfg.ToolbarOnlyBroadcasting = b; Cfg.ToolbarX = x; Cfg.ToolbarY = y; Cfg.ToolbarScale = tsc;
                    save = true;
                }
                break;
            }
            case 4:
            {
                o.Heading("Mature Filter");
                var on = Cfg.MatureFilter;
                o.Toggle("Filter", ref on, "Hide profiles you flagged, or that contain these words, behind a warning.");
                o.TextField("Words", ref matureWords, 1000, "Comma-separated. Profiles containing any of these are hidden until you choose to show them.");
                if (Options.Plate("Save words", new Vector2(o.ValueX, o.Y + 6 * S), 160 * S))
                {
                    Cfg.MatureWords = matureWords.Split(',').Select(w => w.Trim()).Where(w => w.Length > 1).ToList();
                    save = true;
                }
                if (on != Cfg.MatureFilter) { Cfg.MatureFilter = on; save = true; }
                o.Y += 48 * S;
                o.Heading("18+ Players and Listings");
                var hm = Cfg.MapHideAdult;
                o.Toggle("Hide 18+ on the map", ref hm, "Leave people whose profile is marked 18+ off the RP Map when you scan.");
                if (hm != Cfg.MapHideAdult) { Cfg.MapHideAdult = hm; save = true; }
                var hb = Cfg.BoardHideMature;
                o.Toggle("Hide 18+ listings", ref hb, "Leave 18+ posts and Party Finder listings off the LFRP board (the same as its Hide 18+ tick box).");
                if (hb != Cfg.BoardHideMature) { Cfg.BoardHideMature = hb; save = true; }
                break;
            }
            case 5:
            {
                o.Heading("RP Map");
                var share = Cfg.MapShare;
                o.Toggle("Show me on the RP Map", ref share,
                    "People who scan your zone see a sphere where you're standing, with your name and Currently line: coloured In Character, grey Out of Character. Turning this off takes you off the map within a minute.");
                if (share != Cfg.MapShare) { Cfg.MapShare = share; save = true; RpMap.Changed(); }
                o.Note(RpMap.StatusText, Soft);
                var btn = Cfg.MapScanButton;
                o.Toggle("Scan button on the map", ref btn, "Adds a Scan for RPers button to the game's map window.");
                if (btn != Cfg.MapScanButton) { Cfg.MapScanButton = btn; save = true; }
                var self = Cfg.MapShowSelf;
                o.Toggle("Show my own ring", ref self, "After a scan, draws a gold ring where Commsphere thinks you're standing. If it sits on your arrow, the spheres are in the right places.");
                if (self != Cfg.MapShowSelf) { Cfg.MapShowSelf = self; save = true; }
                var stash = Cfg.MapShowStashes;
                o.Toggle("Show stashes", ref stash, "After a scan, stashes people have left in the zone show as small gold boxes (yours in teal). Hidden ones only turn up when you walk up to them.");
                if (stash != Cfg.MapShowStashes) { Cfg.MapShowStashes = stash; save = true; }
                var sph = Cfg.ShowSpheres;
                o.Toggle("Show memory spheres", ref sph, "Spheres people have left float where they left them, and show on the map after a scan. Never in combat, duties or cutscenes.");
                if (sph != Cfg.ShowSpheres) { Cfg.ShowSpheres = sph; save = true; }
                o.Heading("Items & Quests");
                bool gn = Cfg.GiftNotify, tw = Cfg.DialogueTypewriter;
                o.Toggle("Tell me about gifts", ref gn, "A chat line when someone sends you an item.");
                o.Toggle("Type out quest talk", ref tw, "Quest conversations appear letter by letter. Click or press Space to show the whole line.");
                if (gn != Cfg.GiftNotify || tw != Cfg.DialogueTypewriter) { Cfg.GiftNotify = gn; Cfg.DialogueTypewriter = tw; save = true; }
                bool cl = Cfg.ChatLinks, pl = Cfg.PlateLfrp, pc = Cfg.PlateConditions;
                o.Toggle("Links in chat", ref cl, "Item and profile tags people paste in chat ([Healing Drop|IT-...]) show as gold names you can click.");
                o.Toggle("Looking for RP over heads", ref pl, "Shows \"Looking for RP\" in green above people who've switched it on.");
                o.Toggle("Conditions over heads", ref pc, "Shows Injured, Drunk and so on after people's titles.");
                bool wg = Cfg.WeaponGlow;
                o.Toggle("Weapon effects", ref wg, "Shows the effects you and other Commsphere players have given weapons made in the Workshop. They're off in duties.");
                if (wg != Cfg.WeaponGlow) { Cfg.WeaponGlow = wg; save = true; }
                if (cl != Cfg.ChatLinks || pl != Cfg.PlateLfrp || pc != Cfg.PlateConditions) { Cfg.ChatLinks = cl; Cfg.PlateLfrp = pl; Cfg.PlateConditions = pc; save = true; NamePlates.Bump(); }
                break;
            }
            case 6:
            {
                o.Heading("Chat");
                bool cn = Cfg.ChatNames, cc = Cfg.ChatColours;
                o.Toggle("Profile names", ref cn, "In chat, Commsphere players show under their profile name, in its colour. Only your chat changes; nothing extra is sent.");
                o.Toggle("Emote and OOC colours", ref cc, "Colours *emote text* and ((OOC text)) inside chat lines.");
                if (cn != Cfg.ChatNames || cc != Cfg.ChatColours) { Cfg.ChatNames = cn; Cfg.ChatColours = cc; save = true; }
                bool ty = Cfg.TypingLine;
                o.Toggle("Who's typing", ref ty, "Shows \"Alex is typing...\" for Commsphere players near you, in your party or writing you a tell, and lets them see it of you. What you write is never sent.");
                if (ty != Cfg.TypingLine) { Cfg.TypingLine = ty; save = true; }
                string ce = Cfg.ChatEmoteColour, co = Cfg.ChatOocColour, cp = Cfg.ChatNpcColour;
                o.Color("Emote colour", ref ce, "For *emote text*. Chat can only use the game's own colours, so the closest one is used.");
                o.Color("OOC colour", ref co, "For ((OOC text)).");
                o.Color("NPC name colour", ref cp, "For NPC lines sent with NPC speech (/sphere npc).");
                if (ce != Cfg.ChatEmoteColour || co != Cfg.ChatOocColour || cp != Cfg.ChatNpcColour) { Cfg.ChatEmoteColour = ce; Cfg.ChatOocColour = co; Cfg.ChatNpcColour = cp; save = true; }
                if (Options.Plate("Open NPC speech", new Vector2(o.ValueX, o.Y + 4 * S), 200 * S))
                    Plugin.Npc.IsOpen = true;
                o.Y += 50 * S;
                o.Heading("Menus & Chat");
                var spf = Cfg.SharePartyFinder;
                o.Toggle("Share PF listings", ref spf, "When your game shows you Party Finder listings that look like RP or a social event (venues, FCs, parties), share them with the Commsphere server, so they show on everyone's LFRP board. Combat and selling listings aren't shared.");
                if (spf != Cfg.SharePartyFinder) { Cfg.SharePartyFinder = spf; save = true; }
                o.Note(PfWatch.LastError != ""
                    ? $"Party Finder sharing failed: {PfWatch.LastError}"
                    : PfWatch.Seen == 0
                        ? "No Party Finder listings seen yet this session. Open Party Finder in game to share what's up."
                        : $"This session: {PfWatch.Seen} listings seen, {PfWatch.Shared} sent, {PfWatch.Accepted} on the board." +
                          (PfWatch.LastSent > DateTime.MinValue ? $" Last sent {(int)(DateTime.UtcNow - PfWatch.LastSent).TotalSeconds}s ago." : ""));
                bool a = Cfg.ContextMenu, b = Cfg.WelcomeMessage, rp = Cfg.FollowRpTag;
                o.Toggle("Follow the RP tag", ref rp, "In Character follows the game's Role-playing status, like TRP3's IC/OOC. Going In Character runs /roleplaying on, going Out of Character runs /roleplaying off, and changing your status in game changes In Character too.");
                if (rp != Cfg.FollowRpTag) { Cfg.FollowRpTag = rp; save = true; }
                var days = Cfg.DirectoryKeepDays;
                o.Toggle("Right-click menu", ref a, "Adds \"Open profile\" when you right-click a player, and In Character / Out of Character on yourself.");
                o.Toggle("Login message", ref b, "A chat line when you log in saying which profile you're using and whether you're In Character.");
                o.Int("Keep Recently Seen (days)", ref days, 1, 3650, "Players you haven't seen for this long are forgotten, unless you gave them notes or a bond.");
                if (a != Cfg.ContextMenu || b != Cfg.WelcomeMessage || days != Cfg.DirectoryKeepDays)
                {
                    Cfg.ContextMenu = a; Cfg.WelcomeMessage = b; Cfg.DirectoryKeepDays = days; save = true;
                }
                break;
            }
            case 7:
                o.Heading("Account");
                if (!Ses.SignedIn)
                {
                    o.Note("Not signed in. Link a character in Characters.");
                    break;
                }
                if (Options.Plate("Sign out on this PC", new Vector2(o.ValueX, o.Y), 240 * S))
                    Ses.SignOut();
                o.Y += 50 * S;
                o.Note("Deleting your account removes every character, profile, post and picture you have on Commsphere, for good.");
                if (Options.Plate("Delete my Commsphere account", new Vector2(o.ValueX, o.Y + 6 * S), 300 * S, danger: true))
                    Confirm.Ask("Delete your Commsphere account?",
                        "Every character, profile, board post and picture you have on Commsphere is deleted. This can't be undone.",
                        "Delete everything", () => Ses.DeleteAccount());
                o.Y += 46 * S;
                break;
        }
        ImGui.SetCursorScreenPos(new Vector2(pMin.X, o.Y + 20 * S));
        ImGui.Dummy(new Vector2(1, 1));
        Blitz.EndChild();
        Options.PopFieldStyle();
        if (save) Cfg.Save();
    }
}
