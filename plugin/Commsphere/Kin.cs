using System.Text.RegularExpressions;
using Dalamud.Game.ClientState.Objects.Types;

namespace Commsphere;

/// <summary>
/// What kind of creature an enemy is, and what that kind shrugs off. Every one of FFX's families has its own spread (a flan can be
/// put to sleep, a bomb can't; nothing works on a tonberry), so each of this game's enemies takes after the family it's closest to.
/// </summary>
public static class Kin
{
    private const int I = 999;     // nothing gets through

    /// <summary>The order every row below is in, as Data/moves.txt names them.</summary>
    private static readonly string[] Codes = ["sil", "slp", "drk", "psn", "pet", "slw", "pbr", "mbr", "abr", "tbr", "thr", "die", "doo", "prv", "dly", "bsk"];

    // How much each resists, in hundredths: what's usual for that family in FFX, leaving out the ones made for its arena. The place
    // in this list goes between players, so new ones only ever go on the end
    private static readonly (string Name, Regex In, int[] Holds)[] All =
    [
        ("Fiend", new("$^"), [20, 20, 20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Humanoid", new("$^"), [20, 50, 95, 25, 25, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Tonberry", W("tonberr(y|ies)|dinglberry"), [I, 20, I, I, I, I, I, I, I, I, I, I, 0, I, I, I]),
        ("Cactuar", W("cactuar|sabotender|flowering cactuar"), [I, 80, I, 25, 25, 0, I, I, I, I, 0, 25, 0, 0, I, I]),
        ("Bomb", W("bombs?|grenade|balloon|puroboros|snoll|firecracker"), [20, I, 20, 0, 50, 0, 0, 0, 0, 0, I, 50, 0, 0, 0, 0]),
        ("Chimera", W("chimera|dhorme|manticore|cerberus|ketos"), [20, I, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Evil Eye", W("ahriman|eye|deepeye|gazer|smolenkos|oculus|bat|bats|vampire bat"), [20, 20, 20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Behemoth", W("behemoth|catoblepas|bandersnatch"), [I, 80, I, 50, I, I, 80, 0, I, I, I, I, 0, 0, I, 0]),
        ("Flan", W("flan|pudding|slime|gelato|gelatin|jelly|ooze|amoeba|blancmange|custard"), [20, 20, 20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Elemental", W("sprite|elemental|wisp|spark|element|crystal|geist|corpse candle|will-o'-the-wisp|hedetet"), [20, I, I, I, I, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Coeurl", W("coeurl|panther|lynx|leopard|tiger|sabre|torama|opo-opo|cat"), [20, 20, 0, 0, 0, 0, 0, 0, 0, 0, I, 0, 0, 0, 0, 0]),
        ("Adamantoise", W("adamantoise|tortoise|turtle|adamantite|uragnite|snail|molluck|aspidochelone|gowrow|zaratan"), [20, 20, 0, 75, 80, I, I, I, 0, 0, I, I, 0, 0, I, 0]),
        ("Basilisk", W("basilisk|cockatrice|snake|serpent|cobra|viper|python|naga|lamia|anaconda|asp|melusine"), [0, 20, 0, 0, I, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Lupine", W("wolf|wolves|jackal|hound|hyena|dog|dingo|coyote|mongrel|fox|vulpes|kuribu|garm|cur|warg|rat|rats|marmot|squirrel|mongoose|polecat|nutkin|ferret|otter|spriggan"), [20, 20, 20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Wasp", W("wasp|bee|hornet|gnat|midge|midges|chigoe|vilekin|fly|flies|dragonfly|mosquito|locust|ant|scarab|beetle|ladybug|diremite|spider|widow|tarantula|scorpion|mite|mantis|moth|butterfly|damselfly|firefly|syrphid|antling|swarm"), [20, 20, 20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Roc", W("roc|zu|garuda|griffin|gryphon|condor|gagana|alicanto|simurgh|phoenix|ziz|rukh|thunderbird|hippogryph"), [20, I, 0, 0, 0, 0, 0, 0, 0, 0, I, 0, 0, I, 0, 0]),
        ("Bird", W("bird|vulture|kite|hawk|falcon|eagle|crow|raven|owl|cormorant|gull|dodo|chocobo|axebeak|heron|crane|stork|buzzard|pelican|apkallu|penguin|puk|puks|duck|goose|cock|hen|swallow|peacock|emu|harrier|pteryx|bennu|karakul tern"), [20, 20, 20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Drake", W("drake|dragon|dragonet|wyvern|wyrm|aevis|biast|salamander|hydra|vouivre|elbst|leviathan|ice drake|wyrmling"), [20, 20, 20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Reptile", W("raptor|lizard|gecko|peiste|croc|crocodile|alligator|iguana|iguion|newt|eft|toad|frog|gigantoad|archaeosaur|dinosaur|saurian|tyrannosaur|deinonychus|velociraptor|monitor|skink|chameleon|allosaurus|brachiosaur"), [20, 20, 20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Helm", W("armadillo|crab|pagura|clam|shell|shellfish|megalocrab|scallop|isopod|trilobite|gastropod|mole|hedgehog|porcupine|hedgemole|yarzon"), [20, 20, 20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Ruminant", W("goat|buffalo|antelope|ram|sheep|karakul|boar|hog|pig|aurochs|bison|dhalmel|yak|elk|stag|deer|doe|buck|rhino|rhinoceros|mammoth|bull|ox|cow|gazelle|gnu|colibri|camel|mule|horse|unicorn|billygoat|gagana calf|moose|tapir|elephant|dzo|zebra|warthog|muskox|triceratops"), [0, 80, 95, 25, 25, I, 0, I, 0, 0, 0, 50, 0, 0, 0, 0]),
        ("Phantom", W("ghost|wraith|spirit|specter|spectre|shade|phantom|banshee|bhoot|soul|souls|apparition|haunt|poltergeist|revenant|skeleton|zombie|dead|undead|ghast|ghoul|lich|bones?|skull|draugr|wight|mummy|corpse|death|gravekeeper|reaper|pirate ghost|dullahan"), [95, I, I, I, I, I, 0, 0, I, I, I, I, 0, I, 0, I]),
        ("Machina", W("magitek|drone|machina|automaton|bit|sentry|turret|cannon|node|system|unit|gunship|vanguard|death claw|roader|spinner|rook|hexadrone|gunhawk|triton|dreadnought|juggernaut|proto|mark|avenger|walker|claw|hunter-killer|servomechanical|engine|robot|bot|mechanism|field generator|orb|sprocket|gear|cog|satellite|armor|interceptor|enforcer|punisher"), [20, I, 20, I, 0, 0, 0, 0, 0, 0, I, I, 0, 0, 0, 0]),
        ("Defender", W("golem|colossus|guardian|defender|statue|gargouille|sentinel|soldier of stone|stone|clay|dolmen|monolith|idol|soulkin|vessel|doll|puppet|effigy|scarecrow|warden|sphinx|clockwork.*|automatic.*"), [0, I, 20, I, I, I, I, 0, 0, 0, I, I, 0, 0, 0, 0]),
        ("Iron Giant", W("iron giant|giant|gigas|gigantes|hecatoncheires|titan|cyclops|hecteyes"), [20, 50, 20, 0, 0, 0, 0, 0, 0, 0, I, 0, 0, 0, 0, I]),
        ("Ogre", W("ogre|ape|troll|gorilla|yeti|sasquatch|goobbue|buffoon|orangutan|baboon|monkey|minotaur|bear|ursus|grizzly|panda|wendigo|bandercoot|sloth|catch|funguar king"), [0, 80, 95, 25, 25, 0, I, 0, 0, 0, 0, 25, 0, 0, 0, 0]),
        ("Worm", W("worm|sandworm|wamoura|wamouracampa|leech|slug|nemertean|bloodworm"), [0, 80, 20, 0, I, I, 50, 0, 0, 0, I, I, 0, I, 0, 0]),
        ("Imp", W("imp|gargoyle|demon|devil|succubus|incubus|fiend|voidsent|hellhound|satyr|quasit|mephit|vodoriga|blackguard|persona|gremlin|harpy"), [20, 20, 20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Malboro", W("m[oa]lbor[oi]?|morbol|great morbol|seedkin"), [I, I, I, I, I, I, 0, 0, 0, 0, I, I, 0, 0, 0, I]),
        ("Ochu", W("ochu|mandragora|korrigan|korpokkur|alraune|roselet|leannan|mandrake|roseling|adenium"), [20, 20, I, 25, 0, 0, 0, 0, 0, 0, 0, 0, 0, I, 0, 0]),
        ("Plant", W("treant|sapling|trillium|flytrap|rafflesia|grat|vine|bramble|thorn|tree|leaf|flower|bloom|root|roots|log|trunk|sundew|nepenthes?|pitcher|lily|kelp|weed|shrub|bush|seedling|microchu|sprout|rose|tendril|cabbage|melon|tomato|onion|garlic|pumpkin|eggplant|olive|arbor.*|dryad|sylvan.*|ent|cactus|wood|acorn|orchid|violet|tulip|marigold|fern"), [20, 80, I, 25, 25, I, 0, 0, 0, 0, 0, 25, 0, 0, 0, 0]),
        ("Fungus", W("fungus|mushroom|funguar|toadstool|myconid|fungal|spore|truffle|mycoid|puffball"), [20, 20, I, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Larva", W("larva|larvae|grub|caterpillar|maggot|hatchling|cocoon|pupa|chrysalis|nymph|worker"), [20, I, I, I, I, I, 0, 0, 0, 0, 0, I, 0, 0, 0, I]),
        ("Cephalopod", W("octopus|squid|jellyfish|cuttlefish|cuttle|kraken|tentacle|nautilus|ammonite|urchin|starfish|anemone|devilfish|sea cucumber|medusa"), [0, I, 0, 0, 0, 0, 0, 0, 0, 0, I, 0, 0, 0, 0, 0]),
        ("Dinofish", W("fish|shark|piranha|eel|bass|carp|remora|angler|orca|whale|ray|barracuda|coelacanth|seahorse|sawfish|pike|trout|monkfish|lamprey|narwhal|walrus|seal|manta|dolphin"), [0, I, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        ("Sahagin", W("sahagin|spinner|reaver|shelfeye|coral|scale|fin|finned|mamool|gurangatch"), [0, 0, 0, I, 0, 0, 0, 0, 0, 0, 0, 0, I, 0, 0, 0]),
        ("Spellspinner", W("ultros|magic pot|mimic|coffer|treasure|book|tome|grimoire|page|bibliothecary|biblio.*|scroll"), [I, I, I, I, 80, I, 0, I, I, 0, I, I, 0, I, I, I]),
        ("Aeon", W("ifrit|shiva|ramuh|bahamut|odin|ravana|bismarck|sephirot|sophia|zurvan|susano|lakshmi|tsukuyomi|hades|primal|weapon|diamond weapon|omega|alexander|zodiark|hydaelyn|belias|anima"), [I, I, I, I, I, I, I, I, I, I, I, I, 0, I, I, I]),
    ];

    // Of FFX's 77 bosses, how many in a hundred each does nothing to. What more than three quarters can't be given, none of ours can
    private static readonly int[] Bosses = [75, I, 75, 75, I, 65, 57, 60, 53, 52, I, I, I, I, 62, I];

    private static Regex W(string any) => new($@"\b(?:{any})(?:s|es)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string Called(int kind) => kind <= 0 || kind >= All.Length ? "Other fiends" : All[kind].Name;

    /// <summary>Which it is, by its English name, whatever language the game's in.</summary>
    public static int Of(string name, bool person)
    {
        // the last word is what it is and those before it which one: a sand worm's a worm, a worm hunter isn't
        var best = (Kind: 0, At: -1);
        for (var i = 2; i < All.Length; i++)
            foreach (Match m in All[i].In.Matches(name))
                if (m.Index + m.Length > best.At) best = (i, m.Index + m.Length);
        return person ? 1 : best.Kind;
    }

    public static unsafe int Of(IGameObject o)
    {
        try
        {
            var named = (o as ICharacter)?.NameId ?? 0;
            var name = named != 0 && Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.BNpcName>(Dalamud.Game.ClientLanguage.English).TryGetRow(named, out var r) ? r.Singular.ExtractText() : "";
            var look = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)o.Address)->ModelContainer.ModelCharaId;
            // people have no creature's model at all
            var person = look <= 0 || Plugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ModelChara>().TryGetRow((uint)look, out var m) && m.Type == 1;
            return name == "" && !person ? 0 : Of(name, person);
        }
        catch { return 0; }
    }

    public static string NameOf(int kind) => All[Math.Clamp(kind, 0, All.Length - 1)].Name;

    /// <summary>How much of a chance is left of something taking, in hundredths. 0 is immune.</summary>
    public static int Left(int kind, bool boss, string code)
    {
        var i = Array.IndexOf(Codes, code);
        if (i < 0) return boss && code == "dem" ? 0 : 100;
        var holds = kind >= 0 && kind < All.Length ? All[kind].Holds[i] : 0;
        return Math.Clamp(100 - Math.Max(holds, boss ? Bosses[i] : 0), 0, 100);
    }
}
