using System.Numerics;
using System.Text.Json;

namespace Commsphere;

// ---------- what the server sends ----------

/// <summary>Something made in the Workshop: an item, a document or a quest. Copies in bags point at it.</summary>
public class WsItem
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "item";       // item | document | quest
    public string Name { get; set; } = "";
    public uint Icon { get; set; }
    public int Quality { get; set; } = 1;
    public ItemData Data { get; set; } = new();
    public bool Shared { get; set; }
    public bool Retired { get; set; }
    public int Version { get; set; }
    public string Maker { get; set; } = "";
    public string MakerWorld { get; set; } = "";
    public bool Mine { get; set; }
    public string By { get; set; } = "";             // tells makers who keep their name off things apart, without saying who they are
    public long Updated { get; set; }

    public bool IsDoc => Kind == "document";
    public bool IsQuest => Kind == "quest";

    /// <summary>What Use is called for this thing: Read, Start quest, or the maker's own word (Drink, Wear...).</summary>
    public string UseLabel => IsDoc ? "Read" : IsQuest ? "Start quest" : Data.Usable ? (Data.UseVerb.Trim() != "" ? Data.UseVerb.Trim() : "Use") : "";

    public WsItem Clone() => JsonSerializer.Deserialize<WsItem>(JsonSerializer.Serialize(this, Json.Options), Json.Options)!;
}

public class ItemData
{
    public string Description { get; set; } = "";
    public string Category { get; set; } = "";
    public string Slot { get; set; } = "";            // where it's worn or held ("" = not said)
    public string Mark { get; set; } = "";            // the icon it has in lists, one of UI.Marks; "" = the usual for what it is
    public string Value { get; set; } = "";
    public string Weight { get; set; } = "";
    public bool Usable { get; set; }
    public string UseVerb { get; set; } = "";
    public string UseText { get; set; } = "";
    public bool Consumable { get; set; }
    public int Uses { get; set; } = 1;                // used up after this many
    public int Cooldown { get; set; }                 // minutes to wait between uses
    public List<Rule> Rules { get; set; } = new();     // when this happens, if that, then these
    public string Glow { get; set; } = "";             // another weapon's effect, on whatever they really hold: WeaponGlow. Looks only
    public bool Unique { get; set; }
    public string Dice { get; set; } = "";
    public string CraftNote { get; set; } = "";
    public AuraDef? Aura { get; set; }                 // using it puts this condition on you
    public string ClearAura { get; set; } = "";       // ...or takes this one off
    public List<Ingredient> Recipe { get; set; } = new();  // making it takes these from your bag
    // documents
    public string Style { get; set; } = "parchment";
    public List<string> Pages { get; set; } = new();
    // quests
    public string Summary { get; set; } = "";
    public string Reward { get; set; } = "";
    public List<RulePart> Rewards { get; set; } = new();   // handed over by the server when it's finished, once per character
    public string Campaign { get; set; } = "";        // the bigger story it's part of
    public int Chapter { get; set; }
    public List<QuestStep> Steps { get; set; } = new();
}

public class AuraDef
{
    public string Name { get; set; } = "";
    public uint Icon { get; set; }
    public string Color { get; set; } = "";
    public int Minutes { get; set; } = 30;
    public string Note { get; set; } = "";
}

public class Ingredient
{
    public string Item { get; set; } = "";
    public int Count { get; set; } = 1;
}

/// <summary>A step that finishes by itself: somewhere to be, something to have, or something to do.</summary>
public class StepGoal
{
    public string Kind { get; set; } = "";      // place | item | emote | say | talk | time | weather
    public uint Territory { get; set; }
    public int Ward { get; set; }
    public float X { get; set; }
    public float Z { get; set; }
    public int Radius { get; set; } = 10;
    public string Zone { get; set; } = "";
    public string Item { get; set; } = "";
    public string ItemName { get; set; } = "";
    public int Count { get; set; } = 1;
    public int Emote { get; set; }
    public string Text { get; set; } = "";      // the words to say
    public uint Npc { get; set; }                // to someone in particular, by the game's own number for them (0 = anyone)
    public string NpcName { get; set; } = "";
    public int From { get; set; }               // Eorzea hours
    public int To { get; set; }
    public int Weather { get; set; }
    public float Y { get; set; }                 // how high up, for a battle's enemies to stand on
    public int Seconds { get; set; } = 4;        // how long it takes to search
}

public class QuestStep
{
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string Hint { get; set; } = "";
    public StepGoal? Goal { get; set; }
    public bool Optional { get; set; }
    public int Minutes { get; set; }             // to do it in, 0 = no limit
    public string OnFail { get; set; } = "";     // "" again, back a step, on regardless
    public string FailText { get; set; } = "";
    public bool Card { get; set; }               // its title comes up on the screen
    public string After { get; set; } = "";      // said once it's done
    public List<TrailPoint> Trail { get; set; } = new();
    public List<TrailSpot> Spots { get; set; } = new();
    public List<QuestFoe> People { get; set; } = new();      // standing about while it's this step
    public string Walk { get; set; } = "";       // random battles on the way: "" the player's own setting, none, mine
    public List<QuestFoe> WalkFoes { get; set; } = new();
    public List<QuestGroup> Groups { get; set; } = new();    // WalkFoes is how they were kept before there were groups
    public bool OnFoot { get; set; }             // riders are left alone until they get off
    public List<QuestThing> Things { get; set; } = new();
    public int Find { get; set; }                // how many of those it takes, 0 = all
    public int WalkOften { get; set; } = 1;
    public int Pace { get; set; }                // Trails.Harder
    public QuestFight? Fight { get; set; }
    public List<DlgLine> Dialogue { get; set; } = new();     // the narration
    /// <summary>Everything that's said on it, by anybody.</summary>
    public IEnumerable<DlgLine> Spoken() => Dialogue.Concat(People.SelectMany(p => p.Talk ?? []));
}

public class DlgLine
{
    public uint Icon { get; set; }                   // a face for the speaker (a game icon)
    public string Speaker { get; set; } = "";
    public string Text { get; set; } = "";
    public List<DlgChoice> Choices { get; set; } = new();
}

public class DlgChoice
{
    public string Text { get; set; } = "";
    /// <summary>-1 carry on talking, -2 end the talk, -3 finish the quest, 0 and up: go to that step.</summary>
    public int Goto { get; set; } = -1;
    public string Id { get; set; } = "";
    public List<RulePart> If { get; set; } = new();      // only offered when these hold
    public List<RulePart> Then { get; set; } = new();
    public string Dice { get; set; } = "";               // a check: roll this...
    public int Need { get; set; }                        // ...reach this...
    public int Fail { get; set; } = -1;                  // ...or go here instead
}

public class BagEntry
{
    public long Id { get; set; }
    public int Count { get; set; }
    public string Note { get; set; } = "";
    public bool Shown { get; set; }
    public string Slot { get; set; } = "";             // equipped here (weapon, head...), "" = just in the bag
    public long Got { get; set; }
    public int Spent { get; set; }                      // uses gone from the one in hand
    public long UsedAt { get; set; }
    public WsItem Item { get; set; } = new();
}

public class BagList
{
    public List<BagEntry> Results { get; set; } = new();
    public int Size { get; set; } = 80;
    public int Incoming { get; set; }
    public bool Open { get; set; }                      // anyone can browse the whole bag on this character's profile
}

public class Gift
{
    public long Id { get; set; }
    public bool Incoming { get; set; }
    public string From { get; set; } = "";
    public string FromWorld { get; set; } = "";
    public string To { get; set; } = "";
    public string ToWorld { get; set; } = "";
    public int Count { get; set; }
    public string Note { get; set; } = "";
    public string Message { get; set; } = "";
    public string Status { get; set; } = "open";
    public long Created { get; set; }
    public long? Decided { get; set; }
    public long DeliverAt { get; set; }
    public WsItem Item { get; set; } = new();
    public bool IsLetter => Item.IsDoc;
}

/// <summary>What someone carries openly (the things they ticked "Show to others" on).</summary>
public class CarriedList
{
    public bool Found { get; set; }
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public bool Open { get; set; }                      // they let anyone browse their whole bag
    public List<BagEntry> Results { get; set; } = new();
}

public class GiftList { public List<Gift> Results { get; set; } = new(); }
public class WsItemList { public List<WsItem> Results { get; set; } = new(); }

public class StashSlot
{
    public long Id { get; set; }
    public int Count { get; set; }
    public string Note { get; set; } = "";
    public WsItem Item { get; set; } = new();
}

public class Stash
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public uint Icon { get; set; }
    public string World { get; set; } = "";
    public string Dc { get; set; } = "";
    public uint Territory { get; set; }
    public uint Map { get; set; }
    public string Zone { get; set; } = "";
    public int Ward { get; set; }
    public int Plot { get; set; }
    public float? X { get; set; }
    public float? Y { get; set; }
    public float? Z { get; set; }
    public bool HiddenScan { get; set; }
    public bool Locked { get; set; }
    public bool Mine { get; set; }
    public string Owner { get; set; } = "";
    public string OwnerWorld { get; set; } = "";
    public int? Count { get; set; }
    public long Updated { get; set; }
    public List<StashSlot>? Items { get; set; }

    public float Distance(Vector3 p) => X is { } x && Y is { } y && Z is { } z ? Vector3.Distance(new Vector3(x, y, z), p) : float.MaxValue;
}

public class StashList { public List<Stash> Results { get; set; } = new(); }
public class Created { public bool Ok { get; set; } public string Id { get; set; } = ""; }
public class DiceRoll { public string Spec { get; set; } = ""; public List<int> Rolls { get; set; } = new(); public int Total { get; set; } }
public class UseResult : RunResult { public bool Ok { get; set; } public DiceRoll? Roll { get; set; } public bool Used { get; set; } public int Left { get; set; } public int UsesLeft { get; set; } public bool Counted { get; set; } = true; }

// ---------- calls ----------

public sealed partial class Api
{
    private static object ItemBody(WsItem it, long characterId, bool addCopy = false) => new
    {
        characterId, kind = it.Kind, name = it.Name, icon = it.Icon, quality = it.Quality, data = it.Data, shared = it.Shared, addCopy,
    };

    public Task<JsonElement> ReportThing(string makerName, string makerWorld, string? itemId, string? stashId, string reason) =>
        Send<JsonElement>(HttpMethod.Post, "/report", new { name = makerName, world = makerWorld, itemId, stashId, reason });

    public Task<WsItemList> MyItems() => Send<WsItemList>(HttpMethod.Get, "/items/mine");
    public Task<WsItem> Item(string id) => Send<WsItem>(HttpMethod.Get, $"/items/{id}");
    public Task<Created> CreateItem(WsItem it, long characterId, bool addCopy) => Send<Created>(HttpMethod.Post, "/items", ItemBody(it, characterId, addCopy));
    public Task<JsonElement> SaveItem(WsItem it) => Send<JsonElement>(HttpMethod.Put, $"/items/{it.Id}", ItemBody(it, 0));
    public Task<JsonElement> DeleteItem(string id) => Send<JsonElement>(HttpMethod.Delete, $"/items/{id}");
    public Task<JsonElement> AddCopies(string id, long characterId, int count) => Send<JsonElement>(HttpMethod.Post, $"/items/{id}/copies", new { characterId, count });
    public Task<JsonElement> ImportItem(string code, long characterId) => Send<JsonElement>(HttpMethod.Post, "/items/import", new { characterId, code });

    public Task<BagList> Bag(long characterId) => Send<BagList>(HttpMethod.Get, $"/inventory?characterId={characterId}");
    public Task<JsonElement> SetNote(long entryId, string note) => Send<JsonElement>(HttpMethod.Put, $"/inventory/{entryId}", new { note });
    public Task<JsonElement> SetShown(long entryId, bool shown) => Send<JsonElement>(HttpMethod.Put, $"/inventory/{entryId}", new { shown });
    public Task<JsonElement> SetOpenBag(long characterId, bool open) => Send<JsonElement>(HttpMethod.Put, "/inventory/open", new { characterId, open });
    public Task<JsonElement> SetSlot(long entryId, string slot) => Send<JsonElement>(HttpMethod.Put, $"/inventory/{entryId}", new { slot });
    public Task<CarriedList> Carried(string name, string world) =>
        Send<CarriedList>(HttpMethod.Get, $"/carried?name={Uri.EscapeDataString(name)}&world={Uri.EscapeDataString(world)}");
    public Task<JsonElement> Discard(long entryId, int count) => Send<JsonElement>(HttpMethod.Delete, $"/inventory/{entryId}?count={count}");
    public Task<UseResult> UseItem(long entryId, List<string> rules) => Send<UseResult>(HttpMethod.Post, $"/inventory/{entryId}/use", new { rules });
    public Task<JsonElement> Give(long entryId, string toName, string toWorld, int count, string message, int delayMinutes = 0) =>
        Send<JsonElement>(HttpMethod.Post, $"/inventory/{entryId}/give", new { toName, toWorld, count, message, delayMinutes });
    public Task<JsonElement> Craft(string itemId, long characterId) => Send<JsonElement>(HttpMethod.Post, "/craft", new { itemId, characterId });

    public Task<GiftList> Gifts(long characterId) => Send<GiftList>(HttpMethod.Get, $"/trades?characterId={characterId}");
    public Task<JsonElement> AnswerGift(long id, string what) => Send<JsonElement>(HttpMethod.Post, $"/trades/{id}/{what}", new { });

    private static object At(RpMap.Place p) => new { world = p.World, territory = p.Territory, ward = p.Ward, x = p.Pos.X, y = p.Pos.Y, z = p.Pos.Z };

    public Task<Created> PlaceStash(long characterId, string name, uint icon, bool hiddenScan, bool locked, RpMap.Place p) =>
        Send<Created>(HttpMethod.Post, "/stashes", new
        {
            characterId, name, icon, hiddenScan, locked, world = p.World, territory = p.Territory, map = p.Map, zone = p.Zone,
            ward = p.Ward, plot = p.Plot, x = p.Pos.X, y = p.Pos.Y, z = p.Pos.Z,
        });
    public Task<JsonElement> EditStash(Stash s) => Send<JsonElement>(HttpMethod.Put, $"/stashes/{s.Id}", new { name = s.Name, icon = s.Icon, hiddenScan = s.HiddenScan, locked = s.Locked });
    public Task<JsonElement> PickUpStash(string id) => Send<JsonElement>(HttpMethod.Delete, $"/stashes/{id}");
    public Task<StashList> MyStashes() => Send<StashList>(HttpMethod.Get, "/stashes/mine");
    public Task<StashList> ZoneStashes(string world, uint territory) => Send<StashList>(HttpMethod.Get, $"/stashes?world={Uri.EscapeDataString(world)}&territory={territory}");
    public Task<StashList> NearStashes(RpMap.Place p) => Send<StashList>(HttpMethod.Post, "/stashes/near", At(p));
    public Task<Stash> OpenStash(string id, RpMap.Place p) => Send<Stash>(HttpMethod.Post, $"/stashes/{id}/open", At(p));
    public Task<JsonElement> TakeFromStash(string id, long characterId, long slot, int count, RpMap.Place p) =>
        Send<JsonElement>(HttpMethod.Post, $"/stashes/{id}/take", new { characterId, slot, count, world = p.World, territory = p.Territory, ward = p.Ward, x = p.Pos.X, y = p.Pos.Y, z = p.Pos.Z });
    public Task<JsonElement> PutInStash(string id, long inventoryId, int count, RpMap.Place p) =>
        Send<JsonElement>(HttpMethod.Post, $"/stashes/{id}/put", new { inventoryId, count, world = p.World, territory = p.Territory, ward = p.Ward, x = p.Pos.X, y = p.Pos.Y, z = p.Pos.Z });
}

// ---------- what this PC knows ----------

/// <summary>
/// The current character's bag, gifts and nearby stashes, plus your Workshop creations. Lists load in the
/// background; anything that changes something goes through Session.Act so it shows on the status line.
/// New gifts come with the regular check-in (Beat) and are announced in chat.
/// </summary>
public static class Workshop
{
    public static BagList? Bag;
    public static long BagFor = -1;
    public static List<Gift> Gifts = new();
    public static List<WsItem> Mine = new();
    public static bool MineLoaded;
    public static List<Stash> Near = new();
    public static List<Stash> MyStashes = new();
    public static Stash? Opened;
    public static string Note = "";
    private static volatile bool loading;
    private static DateTime nextNear = DateTime.MinValue;
    private static readonly HashSet<long> announced = new();
    private static long announcedFor = -1;

    public static readonly string[] QualityNames = ["Poor", "Common", "Uncommon", "Rare", "Epic", "Legendary"];
    public static readonly Vector4[] QualityColours =
    [
        new(0.62f, 0.62f, 0.62f, 1f), new(1f, 1f, 1f, 1f), new(0.45f, 0.95f, 0.45f, 1f),
        new(0.35f, 0.65f, 1f, 1f), new(0.78f, 0.45f, 1f, 1f), new(1f, 0.6f, 0.2f, 1f),
    ];
    /// <summary>Equipment slots, in the order the Equipment page lists them (left column, then right).</summary>
    public static readonly (string Key, string Label)[] Slots =
    [
        ("weapon", "Weapon"), ("head", "Head"), ("body", "Body"), ("hands", "Hands"), ("legs", "Legs"), ("feet", "Feet"),
        ("offhand", "Off-hand"), ("ears", "Earrings"), ("neck", "Necklace"), ("wrists", "Bracelets"), ("ring", "Ring"), ("ring2", "Ring"),
    ];

    public static string SlotLabel(string key) => Slots.FirstOrDefault(s => s.Key == key).Label ?? key;

    // words that say where a thing goes, for items made before they could say it themselves
    private static readonly (string Slot, string[] Ends, string[] Exact)[] SlotWords =
    [
        ("weapon", ["weapon", "sword", "blade", "spear", "lance", "staff", "dagger", "knife", "knives", "katana", "rapier", "scythe", "hammer", "pistol", "rifle", "wand", "longbow", "crossbow", "battleaxe", "saber", "sabre", "cutlass", "knuckle", "claw", "whip", "trident", "halberd"], ["axe", "bow", "rod", "gun", "mace", "club"]),
        ("offhand", ["shield", "buckler", "offhand", "off-hand"], []),
        ("head", ["helmet", "headband", "headwear", "circlet", "goggle", "glasses", "bandana", "crown", "tiara"], ["head", "hat", "helm", "hood", "cap", "mask", "beret"]),
        ("body", ["armor", "armour", "coat", "robe", "shirt", "jacket", "dress", "tunic", "cuirass", "chainmail", "cloak", "breastplate", "doublet"], ["body", "vest", "chest", "gown", "kimono"]),
        ("hands", ["glove", "gauntlet", "mitten"], ["hands"]),
        ("legs", ["trouser", "pants", "skirt", "breeches", "legging", "jeans"], ["legs", "shorts"]),
        ("feet", ["boot", "shoe", "sandal", "slipper", "greave"], ["feet"]),
        ("ears", ["earring"], ["ears"]),
        ("neck", ["necklace", "pendant", "amulet", "choker", "scarf", "locket"], ["neck"]),
        ("wrists", ["bracelet", "bangle", "armlet", "bracer", "wristband"], ["wrists"]),
        ("ring", [], ["ring", "signet"]),
    ];

    /// <summary>Where this goes: what its maker picked, else worked out from its category, then its name. "" = can't tell.</summary>
    public static string WornAs(WsItem it)
    {
        if (it.Kind != "item") return "";
        if (it.Data.Slot != "") return it.Data.Slot;
        var name = it.Name.ToLowerInvariant();
        var of = name.IndexOf(" of ", StringComparison.Ordinal);
        if (of > 0) name = name[..of];                    // "Ring of the Blade" is a ring
        foreach (var text in new[] { it.Data.Category.ToLowerInvariant(), name })
            foreach (var raw in text.Split(new[] { ' ', ',', '/', '(', ')', '.', ':' }, StringSplitOptions.RemoveEmptyEntries).Reverse())
            {
                var w = raw.EndsWith("'s") || raw.EndsWith("\u2019s") ? "" : raw;     // "Smith's Gloves": not the smith
                var one = w.EndsWith('s') && !w.EndsWith("ss") ? w[..^1] : w;
                if (w == "") continue;
                foreach (var (slot, ends, exact) in SlotWords)
                    if (exact.Contains(w) || exact.Contains(one) || ends.Any(x => w.EndsWith(x) || one.EndsWith(x))) return slot;
            }
        return "";
    }

    public static Vector4 QualityColour(int q) => QualityColours[Math.Clamp(q, 0, QualityColours.Length - 1)];
    public static string QualityName(int q) => QualityNames[Math.Clamp(q, 0, QualityNames.Length - 1)];

    public static long CharacterId => Plugin.Session.Current?.Id ?? -1;

    private static void Background(Func<Task> work)
    {
        if (loading) return;
        loading = true;
        Task.Run(async () =>
        {
            try { await work(); }
            catch (ApiException e) { Note = e.Message; }
            catch (Exception e) { Plugin.Log.Warning(e, "Commsphere workshop load failed"); }
            finally { loading = false; }
        });
    }

    /// <summary>Load the current character's bag and gifts (and your creations once).</summary>
    public static void Load(bool creations = false)
    {
        var cid = CharacterId;
        if (cid < 0 || string.IsNullOrEmpty(Plugin.Config.Token)) return;
        Background(async () =>
        {
            var bag = await Plugin.Api.Bag(cid);
            var gifts = await Plugin.Api.Gifts(cid);
            Bag = bag;
            BagFor = cid;
            Gifts = gifts.Results;
            Note = "";
            SnapshotQuests(cid, bag);
            if (creations || !MineLoaded)
            {
                Mine = (await Plugin.Api.MyItems()).Results;
                MineLoaded = true;
            }
        });
    }

    private static DateTime lastTry = DateTime.MinValue;

    /// <summary>The bag hasn't arrived (an earlier load was busy or failed): try again every few seconds.</summary>
    public static void EnsureLoaded()
    {
        if (loading || (DateTime.UtcNow - lastTry).TotalSeconds < 4) return;
        lastTry = DateTime.UtcNow;
        Load();
    }

    public static void LoadCreations() => Background(async () =>
    {
        Mine = (await Plugin.Api.MyItems()).Results;
        MineLoaded = true;
    });

    public static void LoadMyStashes() => Background(async () => MyStashes = (await Plugin.Api.MyStashes()).Results);

    /// <summary>Look for stashes within reach (every few seconds while the Stashes tab is up).</summary>
    public static void LookAround(bool now = false)
    {
        if (!now && DateTime.UtcNow < nextNear) return;
        nextNear = DateTime.UtcNow.AddSeconds(8);
        if (RpMap.Where() is not { } here || string.IsNullOrEmpty(Plugin.Config.Token)) return;
        Background(async () => Near = (await Plugin.Api.NearStashes(here)).Results);
    }

    private static (int, long)? lastGift;        // how many are waiting, and the newest

    /// <summary>The check-in says how many gifts are waiting: when there's a new one, get them and say so in chat.</summary>
    public static void GiftsWaiting(long cid, int count, long last)
    {
        if (cid != CharacterId) return;
        if (announcedFor != cid) { announced.Clear(); announcedFor = cid; lastGift = null; }
        if (lastGift == (count, last)) return;
        if (count == 0 && lastGift == null) { lastGift = (0, last); return; }
        Background(async () =>
        {
            var gifts = (await Plugin.Api.Gifts(cid)).Results;
            Gifts = gifts;
            lastGift = (count, last);
            var fresh = gifts.Where(g => g.Incoming && g.Status == "open" && !announced.Contains(g.Id)).ToList();
            foreach (var g in fresh) announced.Add(g.Id);
            if (fresh.Count == 0 || !Plugin.Config.GiftNotify) return;
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                foreach (var g in fresh.Take(3))
                    Plugin.Chat.Print(g.IsLetter
                        ? $"[Commsphere] A letter has arrived from {g.From}: {g.Item.Name}. Open Items, Gifts to take it."
                        : $"[Commsphere] {g.From} sent you {(g.Count > 1 ? $"{g.Count}x " : "")}{g.Item.Name}{(g.Message != "" ? $": \"{g.Message}\"" : "")}. Open Items, Gifts to accept it.");
                if (fresh.Count > 3) Plugin.Chat.Print($"[Commsphere] ...and {fresh.Count - 3} more gifts are waiting.");
                Sfx.Request(Sfx.Kind.Open);
            });
        });
    }

    public static void Reset()
    {
        Bag = null;
        BagFor = -1;
        Gifts = new();
        Near = new();
        Opened = null;
    }

    // ---------- what other people carry openly ----------

    private sealed class CarriedEntry { public CarriedList? List; public DateTime At; public bool Loading; }
    private static readonly Dictionary<string, CarriedEntry> carried = new();

    /// <summary>Someone's shown items: cached for a minute, fetched in the background. Null while loading.</summary>
    public static CarriedList? Carried(string name, string world, bool fresh = false)
    {
        var key = Configuration.Key(name, world);
        if (!carried.TryGetValue(key, out var e)) carried[key] = e = new CarriedEntry();
        if (!e.Loading && (e.List == null || fresh || (DateTime.UtcNow - e.At).TotalSeconds > 60) && !string.IsNullOrEmpty(Plugin.Config.ServerUrl))
        {
            e.Loading = true;
            e.At = DateTime.UtcNow;
            Task.Run(async () =>
            {
                try { e.List = await Plugin.Api.Carried(name, world); }
                catch (Exception ex) { Plugin.Log.Debug("Commsphere carried: " + ex.Message); e.List ??= new CarriedList(); }
                finally { e.Loading = false; }
            });
        }
        return e.List;
    }

    public static void ForgetCarried() => carried.Clear();

    // ---------- quests (progress stays on this PC) ----------

    public static string QuestKey(long cid, string itemId) => $"{cid}:{itemId}";

    public static QuestProgress? Progress(string itemId) =>
        Following.Test is { } t && t.ItemId == itemId ? t : Crew.Mine is { } m && m.ItemId == itemId ? m : Plugin.Config.Quests.TryGetValue(QuestKey(CharacterId, itemId), out var p) ? p : null;

    public static IEnumerable<QuestProgress> MyQuests() =>
        (Following.Test is { } t ? new[] { t } : []).Concat(Crew.Mine is { } m && !Plugin.Config.Quests.ContainsValue(m) ? [m] : []).Concat(Saved());

    private static IEnumerable<QuestProgress> Saved() =>
        // on it with others, theirs is the one that counts: your own from before waits out of sight
        Plugin.Config.Quests.Values.Where(q => q.CharacterId == CharacterId && q.Quest != null && (Crew.Mine is not { } m || m == q || m.ItemId != q.ItemId)).OrderBy(q => q.Done).ThenByDescending(q => q.Started);

    public static QuestProgress StartQuest(WsItem quest)
    {
        var key = QuestKey(CharacterId, quest.Id);
        if (!Plugin.Config.Quests.TryGetValue(key, out var p) || p.Done)
        {
            p = new QuestProgress { CharacterId = CharacterId, ItemId = quest.Id, Started = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
            Plugin.Config.Quests[key] = p;
        }
        if (Following.Now == null) Following.Follow(p);
        p.Quest = quest.Clone();
        Plugin.Config.Save();
        return p;
    }

    /// <summary>How many of something you carry.</summary>
    public static int Carrying(string itemId) => Bag != null && BagFor == CharacterId ? Bag.Results.Where(e => e.Item.Id == itemId).Sum(e => e.Count) : 0;

    /// <summary>Use a quest scroll: start it (or start a finished one again), and play its first talk.</summary>
    public static void Begin(WsItem it)
    {
        if (!it.IsQuest || CharacterId < 0) return;
        var already = Progress(it.Id);
        if (already is { Done: true }) Cues.Restart(it);
        var p = StartQuest(it);
        Following.Follow(p);          // what you've just started is what you're on
        if (already is { Done: false }) return;
        Plugin.Chat.Print($"[Commsphere] Quest started: {it.Name}");
        Cues.Fire(it, p, "started");
        Arrive(p);
    }

    // ---------- putting one down, and how often it's been done ----------

    /// <summary>It comes off your quest list, and everything about it stops, until you take it up again from the Journal.</summary>
    public static void Pause(QuestProgress p)
    {
        if (!Following.Is(p)) return;
        if (p.Test) { Following.StopTest(); return; }
        void Do()
        {
            Following.Follow(null);
            Plugin.Chat.Print($"[Commsphere] {p.Quest?.Name} is paused. Resume it from your Journal.");
        }
        if (!Crew.Shares(p)) { Do(); return; }
        if (!Crew.Lead) return;          // it's the leader's to put down
        if (Crew.Now!.People.Count(x => !x.Asks) < 2) { Crew.Stop(false); Do(); return; }
        Plugin.Main.OpenJournal(p.ItemId);
        UI.Confirm.Ask("Pause it for everyone?", "Everyone on it with you stops too. When you resume it, they're back on it with you.", "Pause", () => { Crew.Stop(false); Do(); });
    }

    private static string RunKey(QuestProgress p) => QuestKey(p.CharacterId, p.ItemId);
    public static int Runs(string itemId) => Plugin.Config.QuestRuns.GetValueOrDefault(QuestKey(CharacterId, itemId))?.N ?? 0;
    public static int Runs(QuestProgress p) => p.Test ? 0 : Math.Max(p.Done ? 1 : 0, Plugin.Config.QuestRuns.GetValueOrDefault(RunKey(p))?.N ?? 0);
    public static string Times(int n) => n == 1 ? "Completed once" : n == 2 ? "Completed twice" : $"Completed {n} times";
    public static string RunsText(QuestProgress p)
    {
        var last = Plugin.Config.QuestRuns.GetValueOrDefault(RunKey(p))?.Last ?? p.Finished;
        return Times(Runs(p)) + (last > 0 ? $", last on {DateTimeOffset.FromUnixTimeMilliseconds(last).ToLocalTime():MMMM d, yyyy}" : "");
    }
    private static void Ran(QuestProgress p)
    {
        var all = Plugin.Config.QuestRuns;
        if (!all.TryGetValue(RunKey(p), out var r)) all[RunKey(p)] = r = new QuestRuns();
        (r.N, r.Last) = (r.N + 1, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }
    /// <summary>Ones that were finished before they were counted have been done the once.</summary>
    public static void CountOld()
    {
        foreach (var p in Plugin.Config.Quests.Values) if (p.Done && !Plugin.Config.QuestRuns.ContainsKey(RunKey(p))) Plugin.Config.QuestRuns[RunKey(p)] = new QuestRuns { N = 1, Last = p.Finished };
    }

    /// <summary>From the top, with what it remembered wiped.</summary>
    public static void StartOver(QuestProgress p)
    {
        if (Crew.Shares(p) && !Crew.Lead) return;
        if (Crew.Shares(p)) Crew.Step(p.Step, 0);
        if (p.Quest != null) Cues.Restart(p.Quest);
        p.Step = 0;
        p.Done = false;
        p.Played = 0;
        p.PausedAt = 0;
        p.Cleared.Clear();
        Plugin.Config.Save();
        if (p.Quest != null) { Cues.Fire(p.Quest, p, "started"); Arrive(p); }
    }

    /// <summary>Move a quest on and let the new step begin: its rules, then its talk.</summary>
    public static void Advance(QuestProgress p, int step)
    {
        if (Crew.Shares(p) && !Crew.Taken())
        {
            if (!Crew.May(p, step)) return;
            Crew.Step(p.Step, step < 0 ? p.Quest?.Data.Steps.Count ?? 0 : step);
        }
        if (p.Quest?.Data.Steps.ElementAtOrDefault(p.Step) is { } did && did.After.Trim() != "") Subtitles.Say("", Fill(did.After), p.Quest.Name);
        var was = p.Step;
        GoToStep(p, step);
        if (p.Done || p.Quest?.Data.Steps.ElementAtOrDefault(p.Step) is not { } next) return;
        if (step > was) Subtitles.Title(p.Quest.Data.Steps[was].Title.Trim() is { Length: > 0 } called ? Fill(called) : p.Quest.Name, $"Stage {was + 1} of {p.Quest.Data.Steps.Count} complete");
        Sfx.Request(Sfx.Kind.Confirm);
        Plugin.Chat.Print($"[Commsphere] {p.Quest.Name}: {Fill(next.Title)}");
        Arrive(p);
    }

    internal static void Arrive(QuestProgress p)
    {
        if (p.Done || p.Quest is not { } q || p.Step >= q.Data.Steps.Count) return;
        var step = p.Step;
        p.Arrived = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (!p.Test) Plugin.Config.Save();
        if (q.Data.Steps[step].Card) Subtitles.Title(Fill(q.Data.Steps[step].Title), Fill(q.Name));
        Cues.Fire(q, p, "step", step: step);
        if (!p.Done && p.Step == step && q.Data.Steps[step].Dialogue.Count > 0 && (q.Data.Steps[step].Goal is not { Kind: "talk", Territory: > 0 } || Following.Host(q.Data.Steps[step]) != null)) Plugin.Talk.Play(p, q, step);
    }

    /// <summary>What a step is waiting for you to do, for the kinds a player should be told about.</summary>
    public static string GoalText(StepGoal? g)
    {
        var to = g is { Npc: not 0 } && g.NpcName != "" ? $" to {g.NpcName}" : "";
        return g?.Kind switch
        {
            "emote" when g.Emote > 0 => $"Do the {Cues.EmoteName((uint)g.Emote)} emote{to}.",
            "talk" when g.NpcName != "" && g.Territory > 0 => $"Go up to {g.NpcName}.",
            "talk" when g.NpcName != "" => $"Go up to {g.NpcName} and target them.",
            "say" => $"Say the right words out loud{to}.",
            "time" => $"Wait until it's between {g.From}:00 and {g.To}:00 Eorzea time.",
            "search" => "Get there and look for something to examine.",
            "battle" => "Win the battle.",
            "weather" when g.Weather > 0 => $"Wait for the weather: {Cues.WeatherList().FirstOrDefault(w => w.Id == g.Weather).Name}.",
            _ => "",
        };
    }

    /// <summary>What finishing a quest brings, in words.</summary>
    public static string RewardText(ItemData d) => string.Join(", ",
        new[] { d.Reward.Trim() }.Concat(d.Rewards.Where(g => g.Item != "").Select(g => $"{(g.N > 1 ? $"{g.N}x " : "")}{g.ItemName}")).Where(s => s != ""));

    /// <summary>Move a quest on: to a step, or past its last one to finished.</summary>
    public static void GoToStep(QuestProgress p, int step)
    {
        var steps = p.Quest?.Data.Steps.Count ?? 0;
        if (!p.Cleared.Contains(p.Step)) p.Cleared.Add(p.Step);
        if (step >= steps || step < 0)
            Finish(p);
        else
        {
            p.Step = step;
            p.Cleared.Remove(step);           // sent back to one: it's to be done again
        }
        if (!p.Test) Plugin.Config.Save();
    }

    public static void Finish(QuestProgress p)
    {
        if (!p.Cleared.Contains(p.Step)) p.Cleared.Add(p.Step);
        p.Done = true;
        p.Finished = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Sfx.Request(Sfx.Kind.Confirm);
        Subtitles.Title("Quest Complete", p.Quest?.Name ?? "");
        if (p.Test) { Plugin.Chat.Print($"[Commsphere] That's the end of {p.Quest?.Name}. The test is over."); if (p.Quest != null) Cues.Fire(p.Quest, p, "finished"); Following.StopTest(); return; }
        Ran(p);
        Plugin.Config.Save();
        if (Following.Is(p) || Plugin.Config.FollowQuest == QuestKey(p.CharacterId, p.ItemId)) Following.Follow(null);
        var (fid, fcid) = (p.ItemId, p.CharacterId);
        Task.Run(async () => { try { var r = await Plugin.Api.FinishQuest(fid, fcid); if (r is { First: true, Notes: true }) await Plugin.Framework.RunOnFrameworkThread(() => Plugin.Main.AskNote(fid)); } catch (Exception e) { Plugin.Log.Debug("Commsphere quest: " + e.Message); } });
        Plugin.Chat.Print($"[Commsphere] Quest complete: {p.Quest?.Name}{(p.Quest != null && RewardText(p.Quest.Data) is { Length: > 0 } r ? $". Reward: {Fill(r)}" : "")}");
        if (p.Quest != null) Cues.Fire(p.Quest, p, "finished");
        Roles.Finished(p);
    }

    public static void Abandon(QuestProgress p)
    {
        if (p.Test) { Following.StopTest(); return; }
        if (Crew.Shares(p)) { if (Crew.Lead) Crew.Stop(true); else Crew.Leave(); }
        Roles.Finished(p);
        if (Plugin.Config.FollowQuest == QuestKey(p.CharacterId, p.ItemId)) Following.Follow(null);
        // giving up on doing it again doesn't take away having done it
        if (!p.Done && Runs(p) > 0 && p.Quest is { } q)
        {
            (p.Done, p.Due, p.PausedAt, p.Step) = (true, false, 0, Math.Max(0, q.Data.Steps.Count - 1));
            p.Cleared = [.. Enumerable.Range(0, q.Data.Steps.Count)];
            Plugin.Config.Save();
            return;
        }
        Plugin.Config.Quests.Remove(QuestKey(p.CharacterId, p.ItemId));
        Plugin.Config.QuestSaves.Remove(QuestKey(p.CharacterId, p.ItemId));
        Plugin.Config.Save();
    }

    /// <summary>The maker changed a quest you carry: keep your copy of its text up to date.</summary>
    private static void SnapshotQuests(long cid, BagList bag)
    {
        var changed = false;
        foreach (var e in bag.Results.Where(e => e.Item.IsQuest))
        {
            if (Plugin.Config.Quests.TryGetValue(QuestKey(cid, e.Item.Id), out var p) && p.Quest != null && p.Quest.Version != e.Item.Version)
            {
                p.Quest = e.Item.Clone();
                if (p.Step >= p.Quest.Data.Steps.Count) p.Step = Math.Max(0, p.Quest.Data.Steps.Count - 1);
                changed = true;
            }
        }
        if (changed) Plugin.Framework.RunOnFrameworkThread(() => Plugin.Config.Save());
    }

    /// <summary>Once a second: a quest step that finishes by reaching a place or having an item moves on by itself.</summary>
    public static void CheckGoals()
    {
        if (CharacterId < 0 || Plugin.Talk.IsOpen) return;
        var here = RpMap.Where();
        foreach (var p in MyQuests().Where(q => !q.Done).ToList())
        {
            if (Crew.Shares(p) && !Crew.Lead) continue;
            var step = p.Quest!.Data.Steps.ElementAtOrDefault(p.Step);
            var g = step?.Goal;
            if (g == null || g.Kind is "" or "battle" or "search" || g is { Kind: "talk", Territory: > 0 }) continue;      // those two are Following's
            var met = false;
            if (g.Kind == "place" && here is { } h && h.Territory == g.Territory && (g.Ward == 0 || h.Ward == g.Ward))
            {
                var dx = h.Pos.X - g.X;
                var dz = h.Pos.Z - g.Z;
                met = Math.Sqrt(dx * dx + dz * dz) <= Math.Max(3, g.Radius) && !Encounters.Holds(p);
            }
            else if (g.Kind == "item" && g.Item != "")
                met = Carrying(g.Item) >= Math.Max(1, g.Count);
            else if (g.Kind is "emote" or "say") met = Cues.TakeMet(p);
            else if (g.Kind == "talk") met = g.Npc != 0 && Cues.WithThem(g, 6f);
            else if (g.Kind == "time") met = Cues.HourBetween(g.From, g.To);
            else if (g.Kind == "weather") met = g.Weather > 0 && Cues.IsWeather(g.Weather);
            if (!met) continue;
            Advance(p, p.Step + 1);
            return;   // one at a time
        }
    }

    private static readonly (string Tag, string She, string He, string They)[] Words =
    [
        ("they", "she", "he", "they"), ("them", "her", "him", "them"), ("their", "her", "his", "their"), ("theirs", "hers", "his", "theirs"), ("themself", "herself", "himself", "themself"),
        ("are", "is", "is", "are"), ("were", "was", "was", "were"), ("have", "has", "has", "have"), ("s", "s", "s", ""), ("sir", "ma'am", "sir", "friend"),
    ];

    /// <summary>{they}, {their} and the rest become whatever the profile you're using says. With a capital, so do they. Anything it can't tell stays they.</summary>
    public static string Pronoun(string s, string says)
    {
        var w = says.ToLowerInvariant().Split(new[] { ' ', '/', ',', '.', '|', '-' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(x => x is "she" or "he" or "they" or "her" or "him") ?? "they";
        foreach (var (tag, she, he, they) in Words)
        {
            var to = w is "she" or "her" ? she : w is "he" or "him" ? he : they;
            s = s.Replace("{" + tag + "}", to);
            if (to.Length > 0) s = s.Replace("{" + char.ToUpperInvariant(tag[0]) + tag[1..] + "}", char.ToUpperInvariant(to[0]) + to[1..]);
        }
        return s;
    }

    /// <summary>{me} in quest text and dialogue becomes your RP name.</summary>
    public static string Fill(string s)
    {
        if (!s.Contains('{')) return s;
        var c = Plugin.Session.Current;
        var card = c != null ? Plugin.Session.CardById(c.ActiveCard) : null;
        var me = card?.DisplayName(c!.Name) ?? c?.Name ?? Plugin.Ot.LocalPlayer?.Name.TextValue ?? "you";
        var first = me.Split(' ')[0];
        s = s.Replace("{me}", me).Replace("{name}", me).Replace("{first}", first);
        if (!s.Contains('{')) return s;
        s = s.Replace("{job}", Plugin.Ot.LocalPlayer?.ClassJob.ValueNullable?.Name.ExtractText() is { Length: > 0 } j ? System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(j) : "adventurer").Replace("{level}", (Plugin.Ot.LocalPlayer?.Level ?? 1).ToString()).Replace("{race}", card?.Characteristics.Race.Trim() is { Length: > 0 } r ? r : "traveler").Replace("{world}", c?.World ?? "");
        return Pronoun(s, card?.Characteristics.Pronouns ?? "");
    }
}
