using Dalamud.Configuration;

namespace Commsphere;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int SortItems { get; set; }      // your inventory: 0 by kind, 1 by name, 2 most first
    public int Version { get; set; } = 2;

    // Server
    public string ServerUrl { get; set; } = "https://commsphere.synexe.workers.dev";   // the shared Commsphere network (change in Config to use another server)
    public string Token { get; set; } = "";

    // Window
    public float UiScale { get; set; } = 1.0f;

    // On Target strip
    public bool ShowTargetCard { get; set; } = true;
    public bool TargetCardOnlyBroadcasting { get; set; }
    public bool TargetShowStats { get; set; } = true;
    public bool TargetShowNowPlaying { get; set; } = true;
    public bool TargetShowGlances { get; set; } = true;
    public int TargetCardX { get; set; } = 900;
    public int TargetCardY { get; set; } = 80;
    public bool TargetCardLocked { get; set; }
    public float TargetCardScale { get; set; } = 1f;

    // Names over heads and the hover card
    public bool PlateNames { get; set; } = true;
    public bool PlateTitles { get; set; } = true;
    public bool PlateSelf { get; set; } = true;
    public bool PlateConditions { get; set; } = true;   // Injured, Drunk... over heads, after the title
    public bool PlateLfrp { get; set; } = true;   // "Looking for RP" over the heads of people who are
    public bool PlateOnlyIc { get; set; }
    public bool PlateHonorificFirst { get; set; } = true;   // a player's Honorific title wins over their Commsphere title
    public bool HoverCard { get; set; } = true;
    public bool HoverOnlyIc { get; set; }      // true: can't be dragged (clicking still opens the profile)

    // Toolbar
    public bool ShowToolbar { get; set; } = true;
    public bool ToolbarOnlyBroadcasting { get; set; }
    public int ToolbarX { get; set; } = 60;
    public int ToolbarY { get; set; } = 300;
    public float ToolbarScale { get; set; } = 1.0f;
    public bool ToolbarLocked { get; set; }         // true: can't be dragged

    // Right-click menu, chat
    public bool ContextMenu { get; set; } = true;

    // Chat, the TRP3 way
    public bool LeaveMount { get; set; }                 // your mount stays where you got off it until you leave the zone
    public bool SeeMounts { get; set; } = true;          // and so do other people's
    public bool OnlySphere { get; set; }                 // other players who aren't on Commsphere aren't drawn, on this screen only
    public bool TypingLine { get; set; } = true;         // "Alex is typing...", both ways
    public bool WeaponGlow { get; set; } = true;         // the effects people have given weapons they've made
    public bool HudBattle { get; set; }                  // battle mode on Blitz HUD: In Character people's profile HP, MP, level and overdrive
    public bool ModBattle { get; set; } = true;          // moderators: the battle test menu's button on the toolbar
    public bool ChatNames { get; set; } = true;          // profile names (in their colour) for Commsphere players
    public bool ChatColours { get; set; } = true;        // *emotes* and ((OOC)) coloured inside lines
    public string ChatEmoteColour { get; set; } = "F0A050";
    public string ChatOocColour { get; set; } = "8FA3B5";
    public string ChatNpcColour { get; set; } = "E8D27A";
    public string NpcName { get; set; } = "";
    public int NpcVerb { get; set; }
    public bool SeenWelcome { get; set; }
    public bool Sounds { get; set; } = true;
    public CombatConfig Combat { get; set; } = new();   // RP combat, a test that stays on this PC
    public float SoundVolume { get; set; } = 0.5f;
    public bool ThemeAutoPlay { get; set; }             // play a profile's theme song when you open its About page
    public float ReadingScale { get; set; } = 1.25f;    // About pages, At a Glance and other long text, on top of the UI scale
    public float WindowOpacity { get; set; } = 1f;      // the main window's water background, 0.2 to 1
    public bool MovingWater { get; set; } = true;       // the water behind everything sways and glints
    public bool WindowFrame { get; set; } = true;       // the menu-style border around the main window
    public string SoundFolder { get; set; } = "";
    public string PictureFolder { get; set; } = "";
    // The screenshot and crop behind each uploaded picture/icon, so "Edit" can reopen it. Kept on this PC only.
    // Keys: "char:<id>", "card:<id>", "icon:<id>".
    public Dictionary<string, PictureSource> PictureSources { get; set; } = new();
    public bool SharePartyFinder { get; set; } = true;
    public bool BoardShowPartyFinder { get; set; } = true;
    public bool BoardHideMature { get; set; }           // leave 18+ posts and listings off the board entirely
    public bool MapShare { get; set; } = true;          // show me on the RP Map (grey while Out of Character); switch off in Settings
    public bool MapHideAdult { get; set; }              // leave 18+ profiles off my scans
    public bool MapScanButton { get; set; } = true;     // the Scan for RPers button on the game map
    public bool MapShowSelf { get; set; }               // a gold ring where Commsphere thinks you are (for checking the map maths)
    public string BoardWhere { get; set; } = "";        // "" everywhere, "dc:Crystal" one data centre, "w:Balmung" one world
    public bool WelcomeMessage { get; set; } = true;

    // Workshop: items, gifts, stashes and quests
    public bool MapShowStashes { get; set; } = true;     // stash boxes on the map after a Scan
    public bool GiftNotify { get; set; } = true;         // a chat line when someone sends you something
    public bool DialogueTypewriter { get; set; } = true; // quest talk appears letter by letter
    public bool TutorialSeen { get; set; }               // the tutorial opens by itself until it's been closed once
    public bool ChatLinks { get; set; } = true;          // [Item|IT-...] tags in chat become gold clickable links
    public bool SceneListed { get; set; }                // your scenes show under Tonight on other people's Home
    public Dictionary<string, string> SceneShells { get; set; } = new();   // sync plugin -> the Syncshell your scenes broadcast on it
    public List<SceneBroadcast> SceneBroadcasts { get; set; } = new();     // on right now, to be put back when the scene ends
    public bool ShowSpheres { get; set; } = true;        // memory spheres float where they were left
    public HashSet<string> SpheresPlayed { get; set; } = new();
    public Dictionary<long, long> MemorySeen { get; set; } = new();   // character id -> the newest memory they've looked at
    public bool SceneLog { get; set; }                   // write what scene members say to a text file on this PC
    public Dictionary<int, string> GearsetCards { get; set; } = new();   // gearset number -> card id
    // quest progress, per character: "<characterId>:<itemId>"
    public Dictionary<string, QuestProgress> Quests { get; set; } = new();
    public bool QuestShare { get; set; } = true;          // leading a party, what you're on is what they're on
    public bool QuestParty { get; set; }                  // one of yours is for your party, so the server's told who that is
    public bool QuestAlong { get; set; } = true;          // and in one, what your leader's on is what you're on
    public string FollowQuest { get; set; } = "";       // the one whose trail and battles are on, by the same key
    public List<QuestFoe> MyEnemies { get; set; } = new(); // kept to use again in any quest
    public Dictionary<string, List<string>> StoryNotes { get; set; } = new();   // what a maker's quests and items remember about a character

    // Mature filter: cards containing these words are hidden behind a warning until you choose to view them.
    public bool MatureFilter { get; set; } = true;
    public List<string> MatureWords { get; set; } = ["nsfw", "18+", "erp", "lewd", "explicit"];

    // Automation
    public bool FollowRpTag { get; set; } = true;
    public bool AutoOffAirInDuty { get; set; }
    public bool AutoOnAirAfterDuty { get; set; }
    public Dictionary<uint, string> JobCards { get; set; } = new();   // ClassJob id -> card id

    // Kept only on this PC
    public Dictionary<string, SeenPlayer> Directory { get; set; } = new();
    public int DirectoryKeepDays { get; set; } = 60;
    public Dictionary<string, PlayerNotes> Notes { get; set; } = new();
    public List<ChannelType> ChannelTypes { get; set; } =
    [
        new() { Id = "friend", Name = "Teammate", Color = "7FE0FF", Text = "%t is on %p's team" },
        new() { Id = "rival", Name = "Rival", Color = "FF8A8A", Text = "%p's rival" },
        new() { Id = "business", Name = "Business", Color = "FFC83A", Text = "%p does business with %t" },
        new() { Id = "family", Name = "Family", Color = "A07CFF", Text = "%t is family to %p" },
        new() { Id = "love", Name = "Love", Color = "FF8AC8", Text = "%p's beloved" },
    ];
    public Dictionary<string, string> Channels { get; set; } = new();     // old tags: player key -> channel type id
    public Dictionary<string, PrivateBond> PrivateBonds { get; set; } = new();
    public HashSet<string> Ignored { get; set; } = new();
    public HashSet<string> FlaggedMature { get; set; } = new();
    public HashSet<string> MatureAllowed { get; set; } = new();           // "show anyway" choices
    public List<GlancePreset> GlancePresets { get; set; } = new();

    public static string Key(string name, string world) => $"{name}@{world}".ToLowerInvariant();

    /// <summary>
    /// The settings loader adds saved list entries onto the built-in defaults instead of replacing them,
    /// so lists with defaults grew a copy every restart. Keep one of each.
    /// </summary>
    public void Tidy()
    {
        var before = ChannelTypes.Count + MatureWords.Count;
        ChannelTypes = ChannelTypes.GroupBy(t => t.Id).Select(g => g.Last()).ToList();
        MatureWords = MatureWords.Select(w => w.Trim()).Where(w => w != "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var old = Channels.Count > 0;
        // relationship tags became bonds you keep to yourself
        foreach (var (key, id) in Channels)
            if (!PrivateBonds.ContainsKey(key) && ChannelTypes.FirstOrDefault(t => t.Id == id) is { } tag && Directory.TryGetValue(key, out var who))
                PrivateBonds[key] = new PrivateBond { Name = who.Name, World = who.World, Display = who.Display, Word = tag.Name };
        Channels.Clear();
        if (old || ChannelTypes.Count + MatureWords.Count != before)
            Save();
    }

    public Dictionary<string, QuestRuns> QuestRuns { get; set; } = new();   // how many times each has been finished. It outlives the quest's place in the Journal
    public Dictionary<string, QuestMods> RoleMods { get; set; } = new();   // what you said about the mods in each quest
    public bool RoleModsDrop { get; set; }        // they go by themselves when it's finished
    public Dictionary<string, List<RoleLine>> RolePosts { get; set; } = new();   // what you wrote playing a part yourself
    public Dictionary<string, List<QuestSave>> QuestSaves { get; set; } = new();   // by character and quest

    public void Save() => Plugin.Pi.SavePluginConfig(this);
}

public class QuestRuns { public int N { get; set; } public long Last { get; set; } }

public class QuestProgress
{
    public long PausedAt { get; set; }                  // when it was put down, so a time limit doesn't run while it is
    public long CharacterId { get; set; }
    public string ItemId { get; set; } = "";
    public int Step { get; set; }
    public bool Done { get; set; }
    public long Started { get; set; }
    public long Finished { get; set; }
    public bool Due { get; set; }                       // finished, but its reward hasn't arrived yet
    public List<int> Cleared { get; set; } = new();
    public int MetAt { get; set; } = -1;                // which step these two are about
    public List<int> Met { get; set; } = new();         // the groups on the way that've been beaten
    public List<int> Found { get; set; } = new();       // and what's been looked at
    public List<QuestSave> Saves { get; set; } = new();  // where they used to be kept
    /// <summary>Where they've saved in it, to go back to. Kept apart from this, so starting again doesn't lose them.</summary>
    public List<QuestSave> Files()
    {
        var all = Plugin.Config.QuestSaves;
        var key = $"{CharacterId}:{ItemId}";
        if (!all.TryGetValue(key, out var l)) all[key] = l = [];
        if (Saves.Count > 0) { l.InsertRange(0, Saves); Saves = []; }
        return l;
    }
    public double Played { get; set; }                  // seconds spent on it
    public long Arrived { get; set; }                  // when this step began, for the ones with a time limit
    public bool Test { get; set; }   // being tried out from the Quest Maker
    public WsItem? Quest { get; set; }   // the quest as it was when last seen, so it still reads if the scroll leaves your bag
}

public class PictureSource
{
    public int Shape { get; set; }                      // a banner: whole (0) or cut to fill the header (1)
    public string Path { get; set; } = "";
    public float Zoom { get; set; } = 1f;
    public int Left { get; set; } = 50;
    public int Top { get; set; } = 40;
}
