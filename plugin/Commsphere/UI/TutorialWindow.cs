using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The tutorial, laid out like the game's own help screens: lessons down the left with the pointer, the
/// lesson on the right a page at a time, and "Show me" to jump straight to the screen it's about.
/// Opens by itself the first time you use Commsphere; after that it's in Settings, on Home, and /sphere tutorial.
/// </summary>
public sealed class TutorialWindow : Window
{
    private readonly record struct Lesson(string Title, string Show, string[] Pages);

    private static readonly Lesson[] Lessons =
    [
        new("Welcome", "chars",
        [
            "{h2}Welcome to Commsphere{/h2}\nCommsphere is a roleplay profile network for FINAL FANTASY XIV, in the spirit of TRP3. Other players with Commsphere can see your character's real name, looks, story and mood, and you can see theirs.\n\nThis tutorial takes a few minutes. Use the arrows (or Left and Right) to turn pages, and \"Show me\" to jump to the screen a lesson is about.",
            "{h2}First steps{/h2}\n{col:FFC83A}1.{/col} Link your character: Profiles, Characters. It checks the character is yours with a short code on your Lodestone page.\n\n{col:FFC83A}2.{/col} Make a profile: Profiles, then New. Fill in as much or as little as you like; you can change it any time.\n\n{col:FFC83A}3.{/col} Put it on: the profile you wear is the one people see. You can keep several (a casual one, a mercenary, a disguise) and switch between them.",
        ]),
        new("Home", "home",
        [
            "{h2}Home: your party menu{/h2}\nHome works like the game's main menu. You're the gold-edged bar on top.\n\n{col:7FE07A}IC / OOC{/col}: the round badge on your bar. Click it to go In or Out of Character. Out of Character, people still see your profile, marked OOC.\n\n{col:7FE07A}LFRP{/col}: the pill beside it. Switch it on when you're open to walk-ups: people see \"Looking for RP\" over your head and you're first in their Nearby list.",
            "{h2}Currently, and the people around you{/h2}\nUnder your bar is your {col:5FE0C8}Currently{/col} line: what your character is doing right now. Click it to change it.\n\nBelow that is your party. With no party, you get Commsphere players near you, then {col:FFC83A}Tonight{/col}: who's looking for RP on your data centre, open scenes, events and Blitzball matches.\n\nClick a bar to pick that person, and the command box on the right is theirs. Click them again to open their profile, or right-click for everything else.",
        ]),
        new("Your profile", "cards",
        [
            "{h2}Profiles{/h2}\nA profile opens on {col:FFC83A}About{/col}: who they are, their story, personality and the quick facts people notice {col:FFC83A}At a Glance{/col}. Then {col:FFC83A}Stats{/col}, laid out like a character info screen: Strength, Agility, Luck and the rest, which you can roll with /roll and the stat's name. {col:FFC83A}Abilities{/col} is what they can do: skills, spells and blitzball techniques, with what each costs.\n\nOn someone's profile, {col:FFC83A}Equipment{/col} shows what they wear and {col:FFC83A}Inventory{/col} what they carry openly (or their whole bag, if they've opened it). Equip things from your own bag on the Items page.\n\nTick {col:FF6060}18+{/col} in RP preferences if your profile is for adults; people with the mature filter on won't see it.",
            "{h2}Pets, Bonds, Thanks and automation{/h2}\nUnder Profiles you'll also find tabs for {col:FFC83A}Pets{/col} (profiles for your minions and companions), {col:FFC83A}Bonds{/col} (what you and someone else are to each other, shown on both profiles once you've both agreed, or kept to yourself), {col:FFC83A}Thanks{/col} (notes other players sent you after a scene) and {col:FFC83A}Automation{/col}.\n\nAutomation can switch profiles for you: one per gearset (your bartender outfit wears your bartender profile) or one per job. It can also take you Out of Character in duties.",
        ]),
        new("Meeting people", "directory",
        [
            "{h2}Seeing other players{/h2}\nWhen you target someone with Commsphere, a card shows their RP name, title and the basics. Their RP names also show over their heads and in chat (you can turn either off in Config).\n\nClick the card, or a name anywhere in Commsphere, to open their full profile. Turn pages with the tabs or Left and Right; Esc goes back.",
            "{h2}Directory{/h2}\nDirectory lists everyone on Commsphere, plus:\n{col:FFC83A}LFRP{/col}: the board of posts and events.\n{col:FFC83A}FCs{/col}: Free Companies and Blitzball teams.\n{col:FFC83A}Nearby{/col}: Commsphere players around you, closest first.\n{col:FFC83A}Recently Seen{/col}: everyone you've crossed paths with.\n\nOn someone's profile you can {col:7FE07A}Thank{/col} them after a scene, copy a {col:7FE07A}Web link{/col} to share their profile on Discord, or {col:7FE07A}Link in chat{/col}.",
        ]),
        new("The RP Map", "settings5",
        [
            "{h2}Finding roleplay on the map{/h2}\nOpen the game's map and press the {col:FFC83A}SCAN{/col} button in its bottom right. Everyone sharing where they are in that zone shows up as a sphere:\n\n{col:66EB73}Green{/col}: In Character.   {col:B0B4BE}Grey{/col}: Out of Character.   {col:FF6060}Red{/col}: 18+ profile.\nA {col:FFC83A}gold ring{/col} means they're looking for RP.\n\nHover a sphere for who it is; click it for their profile. You can scan zones you aren't in, too.",
            "{h2}Stars and boxes{/h2}\nA {col:FFC83A}gold star{/col} is an event from the board happening around now. Hover it for the details.\n\nA {col:FFC83A}small gold box{/col} is a stash someone left there (yours are teal). Walk up to it and open it from Items, Stashes.\n\nYou can stop sharing where you are, or hide 18+ spheres, in Config, RP Map & Items.",
        ]),
        new("Items", "items",
        [
            "{h2}Your bag{/h2}\nItems is your character's bag. The item under the pointer is described in the help bar along the top. Click an item to look at it closely; right-click it for everything you can do:\n\n{col:FFC83A}Use{/col} it, {col:FFC83A}Give{/col} it to someone, {col:FFC83A}Put it in a stash{/col}, add a {col:FFC83A}Note{/col}, {col:FFC83A}Show to others{/col} (so it's listed on your profile as something you carry), {col:FFC83A}Link in chat{/col}, or {col:FFC83A}Discard{/col} it.",
            "{h2}Gifts, stashes and team banks{/h2}\n{col:5FE0C8}Gifts{/col}: things people sent you wait here until you accept. Letters can be sent to arrive later.\n\n{col:5FE0C8}Stashes{/col}: boxes left in the world. Stand near one to open it. You can place your own, hide it from scans, or make it so only you can put things in.\n\n{col:5FE0C8}Team bank{/col}: your FC or team's shared items, from their page in Directory, FCs.\n\nYou can look in someone else's bag from Home (Items on their bar). You'll only see what they chose to show.",
        ]),
        new("The Workshop", "workshop",
        [
            "{h2}Making things{/h2}\nThe {col:FFC83A}Workshop{/col} page is where you make your own:\n\n{col:FFC83A}Items{/col}: give them a quality colour, a description, and a Use command. Using one can show a line of text, roll dice, put a condition on you (a pint makes you Tipsy) or cure one.\n\n{col:FFC83A}Documents{/col}: letters, flyers, books. Pick a paper style and write pages.\n\n{col:FFC83A}Quests{/col}: steps with talk and answers to choose.",
            "{h2}Sharing and crafting{/h2}\nEvery creation has a code. Tick \"Anyone with the code\" and others can import a copy. Fix a typo later and every copy out there shows the fix.\n\nAn item can have a {col:FFC83A}recipe{/col} made of your other creations. Anyone carrying one can right-click it and Make another from the ingredients in their bag.\n\nNothing you make can say anything in game chat for someone else, so nobody can hand you a rigged item.",
            "{h2}What it does{/h2}\nItems, documents and quests can make things happen. Under {col:FFC83A}What it does{/col}, press {col:FFC83A}+ When{/col} and fill in the sentence:\n\n{col:5FE0C8}When{/col} it's used, {col:5FE0C8}if{/col} they have the Old Key, {col:5FE0C8}then{/col} give them 3x Gem. {col:5FE0C8}Otherwise{/col}, tell them: It's locked.\n\nYou can give and take your own creations, open a document, start a quest, put on a condition, or {col:FFC83A}remember{/col} something. What's remembered can be checked later by anything else you've made.\n\nTo make words in a document clickable, write {col:FFC83A}{do*open*Open the box}{/col} in its text.",
        ]),
        new("Quests", "journal",
        [
            "{h2}Playing a quest{/h2}\nQuests come as scrolls. Use one from your bag to start it, and it goes in your Journal.\n\n{col:FFC83A}Talk{/col} plays the current step's conversation in a box along the bottom of the screen: click or press Space to go on, and pick answers with the pointer.\n\n{col:FFC83A}Step done{/col} moves you on. Some steps finish by themselves: reach a place, have an item, go up to someone, do an emote, say the right words, or wait for an hour or a weather.\n\nItem rewards go straight into your bag when you finish, once per character.",
            "{h2}Making a quest{/h2}\nIn the Workshop, a quest is a list of steps. Each step has a title, what's happening, a hint, and talk.\n\nTalk lines have a speaker (and a face icon if you like) and up to four answers. An answer can carry on, end the talk, jump to another step or finish the quest. Press {col:FFC83A}More{/col} on an answer to add a dice check, only offer it when something is true, or make picking it do something.\n\nUse {col:5FE0C8}{me}{/col} in any text and it becomes the player's own name.",
        ]),
        new("Scenes & dice", "scene",
        [
            "{h2}Scenes{/h2}\nA scene is a group roleplaying together, party or not. Start one with {col:FFC83A}/sphere scene{/col} (or Home, Scene) and give it a title; people near you can join it from their Scene window.\n\nRoll dice anywhere with {col:FFC83A}/roll 1d20+5 Perception{/col}, or {col:FFC83A}/roll Agility{/col} if that's a stat on your profile. The result goes to your current chat channel, so everyone can read it, with or without Commsphere. The Scene window has buttons for it too, and lists what everyone in the scene rolled.",
            "{h2}Memories and conditions{/h2}\nWhen a scene ends, everyone who was in it gets a page in their Journal, {col:FFC83A}Memories{/col}: who was there, the best rolls, and room for your own notes.\n\nTick \"Keep a log\" in the Scene window and what the scene's members say is saved to a text file on your PC, to read back or share later.\n\n{col:5FE0C8}Conditions{/col} (Home, Conditions...) show the state your character is in: Injured, Drunk, Soaked, Disguised, or anything you type. They show on your bar, your profile and your target card, and can wear off by themselves.",
        ]),
        new("Memory spheres", "spheres",
        [
            "{h2}Moments left in the world{/h2}\nA memory sphere holds something that happened. It floats where it was left: walk up and click it, and it plays line by line, then you can leave a few words in it.\n\nA {col:FFC83A}gold rim{/col} means you haven't played it yet. A map Scan shows them too.",
            "{h2}Leaving one{/h2}\nStand where it happened and open Journal, {col:FFC83A}Spheres{/col}. Write the lines, or press {col:FFC83A}Record{/col} and act it out: what you say and emote goes in. Only you are recorded.\n\nChoose who can find it (anyone, your FC or team, people you have a bond with), hide it from scans, or make it need an item you made.",
        ]),
        new("Config & safety", "settings4",
        [
            "{h2}Your settings{/h2}\nConfig has everything you can change: the window's size and see-through background, reading text size, sounds, what shows over heads and in chat, the toolbar, and the RP Map.\n\nThe {col:FF6060}Mature filter{/col} hides 18+ profiles, board posts and map spheres. Ignoring someone (right-click them) hides them from you everywhere.",
            "{h2}Staying in control{/h2}\nYou choose what people see: profiles you wear, items you show, whether you share where you are, and whether you're listed in the Directory at all (Profiles, Characters).\n\nIf something breaks the rules, use {col:FFC83A}Report{/col} on the profile, post, item or stash. Moderators look at every report.\n\nThat's it. You can open this tutorial again from Help on Home or with {col:FFC83A}/sphere tutorial{/col}. Have fun out there!",
        ]),
    ];

    private int lesson;
    private int page;
    private bool leftHeld, rightHeld;
    private int step;
    private bool focused;

    public TutorialWindow() : base("Commsphere Tutorial###CommsphereTutorial",
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoCollapse)
    {
        Size = new Vector2(980, 600);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(700, 440), MaximumSize = new Vector2(1800, 1200) };
        RespectCloseHotkey = true;
    }

    public void Open(int at = 0)
    {
        lesson = Math.Clamp(at, 0, Lessons.Length - 1);
        page = 0;
        IsOpen = true;
        BringToFront();
    }

    public override void OnOpen() => Sfx.Request(Sfx.Kind.Open);

    public override void OnClose()
    {
        Sfx.Request(Sfx.Kind.Back);
        if (!Plugin.Config.TutorialSeen) { Plugin.Config.TutorialSeen = true; Plugin.Config.Save(); }
    }

    /// <summary>Left and Right turn pages while this window has focus (taken from the game so the camera stays put).</summary>
    public void TakeKeys(Dalamud.Plugin.Services.IFramework _)
    {
        if (!IsOpen || !focused || ImGui.GetIO().WantTextInput) { leftHeld = rightHeld = false; return; }
        var keys = Plugin.Keys;
        var l = keys[Dalamud.Game.ClientState.Keys.VirtualKey.LEFT];
        var r = keys[Dalamud.Game.ClientState.Keys.VirtualKey.RIGHT];
        if (l) { if (!leftHeld) step = -1; keys[Dalamud.Game.ClientState.Keys.VirtualKey.LEFT] = false; }
        if (r) { if (!rightHeld) step = 1; keys[Dalamud.Game.ClientState.Keys.VirtualKey.RIGHT] = false; }
        leftHeld = l;
        rightHeld = r;
    }

    private void Turn(int d)
    {
        var pages = Lessons[lesson].Pages.Length;
        var np = page + d;
        if (np < 0 && lesson > 0) { lesson--; page = Lessons[lesson].Pages.Length - 1; }
        else if (np >= pages && lesson < Lessons.Length - 1) { lesson++; page = 0; }
        else if (np >= 0 && np < pages) page = np;
        else return;
        Sfx.Request(Sfx.Kind.Move);
    }

    public override void Draw()
    {
        GameCursor.Mark();
        S = ImGuiHelpers.GlobalScale * Plugin.Config.UiScale;
        focused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
        if (step != 0) { Turn(step); step = 0; }
        var min = ImGui.GetWindowPos();
        var max = min + ImGui.GetWindowSize();
        Backdrop(min, max);
        WindowFrame(min, max);
        ImGui.SetWindowFontScale(Plugin.Config.UiScale);

        // title, drag strip and close
        using (Use(Blitz.Title)) Text(new Vector2(min.X + 30 * S, min.Y + 18 * S), "Tutorial", Gold);
        Hit("##tutdrag", min, new Vector2(max.X - min.X - 60 * S, 60 * S));
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);
        var cx = new Vector2(max.X - 46 * S, min.Y + 20 * S);
        var (close, hov) = Hit("##tutclose", cx, new Vector2(24 * S));
        DL.AddLine(cx + new Vector2(5 * S), cx + new Vector2(19 * S), U(hov ? Gold : White), 2f * S);
        DL.AddLine(cx + new Vector2(19 * S, 5 * S), cx + new Vector2(5 * S, 19 * S), U(hov ? Gold : White), 2f * S);
        if (close) IsOpen = false;

        // lessons down the left
        var lx = min.X + 30 * S;
        var top = min.Y + 76 * S;
        var lw = 230 * S;
        var rowH = Math.Min(40 * S, (max.Y - top - 70 * S) / Lessons.Length);
        using (Use(Menu))
        {
            for (var i = 0; i < Lessons.Length; i++)
            {
                var p = new Vector2(lx + 30 * S, top + i * rowH);
                var (clicked, h) = Hit($"##lesson{i}", p - new Vector2(8 * S, 2 * S), new Vector2(lw - 30 * S, rowH - 4 * S));
                if (i == lesson) PickedRow(p - new Vector2(8 * S, 2 * S), p + new Vector2(lw - 38 * S, rowH - 6 * S));
                if (h) Cursor(new Vector2(lx - 4 * S, p.Y + rowH / 2 - 4 * S));
                Text(p, Fit($"{i + 1}. {Lessons[i].Title}", lw - 40 * S), i == lesson ? White : h ? Gold : Dim);
                if (clicked && i != lesson) { lesson = i; page = 0; Sfx.Request(Sfx.Kind.Move); }
            }
        }
        DL.AddRectFilled(new Vector2(lx + lw + 8 * S, top), new Vector2(lx + lw + 10 * S, max.Y - 70 * S), U(0.55f, 0.9f, 1f, 0.45f));

        // the lesson
        var pMin = new Vector2(lx + lw + 30 * S, top - 6 * S);
        var pMax = new Vector2(max.X - 30 * S, max.Y - 70 * S);
        Panel(pMin, pMax);
        var ls = Lessons[lesson];
        page = Math.Clamp(page, 0, ls.Pages.Length - 1);
        ImGui.SetCursorScreenPos(pMin + new Vector2(24 * S, 20 * S));
        if (ImGui.BeginChild("##tutpage", pMax - pMin - new Vector2(40 * S, 36 * S)))
        {
            ImGui.SetWindowFontScale(Plugin.Config.UiScale);
            using (Use(Body))
            {
                ImGui.SetWindowFontScale(Plugin.Config.UiScale * Plugin.Config.ReadingScale / 1.25f);
                ImGui.PushTextWrapPos(ImGui.GetContentRegionAvail().X);
                Markup(ls.Pages[page], White);
                ImGui.PopTextWrapPos();
            }
        }
        ImGui.EndChild();

        // page dots, and the commands along the bottom
        var dotsY = pMax.Y + 22 * S;
        var mid = (pMin.X + pMax.X) / 2;
        for (var i = 0; i < ls.Pages.Length; i++)
            Diamond(new Vector2(mid + (i - (ls.Pages.Length - 1) / 2f) * 22 * S, dotsY), 5, i == page ? Gold : Soft with { W = 0.5f });
        var last = lesson == Lessons.Length - 1 && page == ls.Pages.Length - 1;
        var first = lesson == 0 && page == 0;
        var by = max.Y - 54 * S;
        if (!first && Options.Plate("Back", new Vector2(pMin.X, by), 120 * S)) Turn(-1);
        if (ls.Show != "" && Options.Plate("Show me", new Vector2(mid - 80 * S, by), 160 * S))
        {
            Plugin.Main.ShowForTutorial(ls.Show);
            Sfx.Request(Sfx.Kind.Confirm);
        }
        if (Options.Plate(last ? "Done" : "Next", new Vector2(pMax.X - 120 * S, by), 120 * S))
        {
            if (last) IsOpen = false;
            else Turn(1);
        }
    }
}
