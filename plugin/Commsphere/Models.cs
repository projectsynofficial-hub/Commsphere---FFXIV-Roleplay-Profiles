using System.Text.Json;
using System.Text.Json.Serialization;

namespace Commsphere;

// ---------- Sphere Card (stored on the server as three JSON sections) ----------

public class Characteristics
{
    public string Title { get; set; } = "";
    public string First { get; set; } = "";
    public string Last { get; set; } = "";
    public string FullTitle { get; set; } = "";
    public string Race { get; set; } = "";
    public string Job { get; set; } = "";
    public string NameColor { get; set; } = "7FE0FF";
    public string JobColor { get; set; } = "";          // TRP3 "class colour"; empty = default
    public string Age { get; set; } = "";
    public string Gender { get; set; } = "";
    public string Pronouns { get; set; } = "";
    public string Eyes { get; set; } = "";
    public string EyeColor { get; set; } = "";          // hex swatch, optional
    public string EyeColor2 { get; set; } = "";         // right eye's colour, when Heterochromia is on
    public bool Heterochromia { get; set; }             // each eye a different colour: Eyes/EyeColor = left, EyesRight/EyeColor2 = right
    public string EyesRight { get; set; } = "";
    public string Height { get; set; } = "";
    public string Build { get; set; } = "";
    public string Birthplace { get; set; } = "";
    public string Residence { get; set; } = "";
    public int Relationship { get; set; }
    // the character-info bar, FFX style. Empty = the real in-game numbers (when they're known)
    public string Level { get; set; } = "";
    public string Hp { get; set; } = "";             // "8818/8818" or just "8818"
    public string Mp { get; set; } = "";
    public string Next { get; set; } = "";           // experience to the next level
    public int Limit { get; set; }                   // limit level, 0-3 (where FFX shows Overdrive)
    public string Mode { get; set; } = "";          // what pushes them to their limit (FFX's Overdrive Mode)
    public string Disposition { get; set; } = "";   // their temperament in a word or two
    public uint Icon { get; set; }
    public string PicFrame { get; set; } = "";      // around the picture: "" = silver, "none", or one of PicStyle.Frames
    public string PicBack { get; set; } = "";       // behind it: "" = nothing (transparent), or one of PicStyle.Backs
    public string PicBackColor { get; set; } = "";  // for PicBack "colour"
    public List<InfoRow> Rows { get; set; } = [];
    public List<Trait> Traits { get; set; } = [];
    public List<Stat> Stats { get; set; } = [];
    public List<CharAbility> Abilities { get; set; } = [];
    // where the stats and abilities come from, and what that needs so everyone else sees the same ones
    public Kit Kit { get; set; }
    public uint Class { get; set; }
    public int ClassLevel { get; set; }
    public int[] Real { get; set; } = [];               // In-Game: HP, MP, then the attributes in BattleStats' order
    public int[] Plus { get; set; } = [];               // what a moderator's added to the class's battle stats
    public int[] Vital { get; set; } = [];              // battle HP, MP and overdrive as they stand, in thousandths
    public Dictionary<string, string> Moves { get; set; } = [];     // Battle Ready: what they've renamed, moved to another menu or left out
    public bool StatsSet { get; set; }                  // the eight have been put in once (so taking them all out sticks)

    /// <summary>The stats to edit: a profile starts with FFX's eight, to rename, change, switch off or remove.</summary>
    public void StartStats()
    {
        if (StatsSet) return;
        StatsSet = true;
        foreach (var n in Labels.StatPresets.Where(n => Stats.All(s => s.Name != n)).Reverse()) Stats.Insert(0, new Stat { Name = n });
    }

    /// <summary>The ones in use: named, and not switched off.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public List<Stat> LiveStats => BattleStats.Set(this) ? [.. BattleStats.Of(this), .. Stats.Where(s => !s.Off && s.Name.Trim() != "" && !BattleStats.Taken(s.Name))] : (StatsSet || Stats.Count > 0 ? Stats : Labels.StatPresets.Select(n => new Stat { Name = n })).Where(s => !s.Off && s.Name.Trim() != "").ToList();

    /// <summary>What the profile shows: nothing until at least one has been given a number or a name of its own.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public List<Stat> ShownStats => BattleStats.Set(this) || Stats.Any(s => !s.Off && (s.Bonus != 0 || s.Dice.Trim() != "" || !Labels.StatPresets.Contains(s.Name.Trim()))) ? LiveStats : [];
}

/// <summary>Something they can do: a skill, a spell, a blitzball technique. Kind is its place in MainWindow.AbilityKinds.</summary>
public class CharAbility
{
    public string Name { get; set; } = "";
    public int Kind { get; set; }
    public string Cost { get; set; } = "";              // MP, shown in the badge; empty = free
    public string Text { get; set; } = "";
    public string Rolls { get; set; } = "";             // a stat's name or dice, rolled when it's used
    [System.Text.Json.Serialization.JsonIgnore] public uint Action { get; set; }   // the class action it is, when it's one
    public CharAbility Copy() => (CharAbility)MemberwiseClone();
}

/// <summary>Something they're good (or bad) at: "/roll Agility" rolls its dice with its bonus.</summary>
public class Stat
{
    public string Name { get; set; } = "";
    public int Bonus { get; set; }
    public string Dice { get; set; } = "";              // empty = 1d20
    public bool Off { get; set; }                       // kept, but not on the profile and not rollable

    /// <summary>The number the game itself has for it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Real { get; set; } = "";

    private string Plus => Bonus > 0 ? $"+{Bonus}" : Bonus < 0 ? Bonus.ToString() : "";
    /// <summary>What gets rolled: "1d20+5".</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Expr => (Dice.Trim() == "" ? "1d20" : Dice.Replace(" ", "")) + Plus;
    /// <summary>What the profile shows: "+5", or the whole roll when it isn't a d20.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Shown => Real != "" ? Real : Dice.Trim() == "" || Dice.Trim().ToLowerInvariant() is "1d20" or "d20" ? (Bonus > 0 ? $"+{Bonus}" : Bonus.ToString()) : Expr;
}

public class InfoRow
{
    public uint Icon { get; set; }
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
    public bool OnTarget { get; set; }                  // also show on the On Target strip
}

public class Trait
{
    public string Left { get; set; } = "";
    public string Right { get; set; } = "";
    public int Value { get; set; } = 10;                // points toward Left, 0-20
    public uint LeftIcon { get; set; }
    public uint RightIcon { get; set; }
    public string LeftColor { get; set; } = "";         // hex; empty = Blitz orange
    public string RightColor { get; set; } = "";        // hex; empty = Blitz aqua
}

public class AboutFrame
{
    public uint Icon { get; set; }
    public int Background { get; set; }
    public string Text { get; set; } = "";
}

public class About
{
    public int Template { get; set; } = 1;              // 1 free page, 2 frames, 3 fixed sections
    public int Background { get; set; }                 // index into Backgrounds.Names
    public string Text { get; set; } = "";
    public List<AboutFrame> Frames { get; set; } = [];
    public string Appearance { get; set; } = "";
    public string Personality { get; set; } = "";
    public string History { get; set; } = "";
    public int ThemeSong { get; set; }                  // a game track (Orchestrion's id), 0 = none
    public string ThemeSongName { get; set; } = "";     // its name, for people without Orchestrion
    public string ThemeLink { get; set; } = "";         // the song on a music site; opens in the browser only
}

public class Glance
{
    public bool On { get; set; }
    public uint Icon { get; set; }
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
}

public class Misc
{
    public List<Glance> Glances { get; set; } = [new(), new(), new(), new(), new()];
    public int Walkup { get; set; }
    public int Proficiency { get; set; }
    public int Guild { get; set; }                      // 0 hidden, 1 IC membership, 2 OOC membership
    public Dictionary<string, int> Rules { get; set; } = new();
    public bool Adult { get; set; }                     // 18+ / NSFW profile: red on the RP Map, a badge on the profile
}

public class Versions
{
    public int C { get; set; }
    public int A { get; set; }
    public int M { get; set; }
}

public class Card
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public Versions V { get; set; } = new();
    public string Picture { get; set; } = "";   // this card's own uploaded picture ("" = the character's)
    public string Icon { get; set; } = "";      // this card's own uploaded icon ("" = the game icon in Characteristics.Icon)
    public Characteristics Characteristics { get; set; } = new();
    public About About { get; set; } = new();
    public Misc Misc { get; set; } = new();

    public Card Clone() => JsonSerializer.Deserialize<Card>(JsonSerializer.Serialize(this, Json.Options), Json.Options)!;

    public string DisplayName(string fallback)
    {
        var c = Characteristics;
        // just First Last: easy to read and to find. The title shows on its own line on the card.
        var n = $"{c.First} {c.Last}".Trim();
        return n.Length > 0 ? n : fallback;
    }

    /// <summary>All the text on the card, for the mature-word filter.</summary>
    public string AllText()
    {
        var c = Characteristics;
        var a = About;
        return string.Join('\n', new[] { c.Title, c.FullTitle, c.Race, c.Job, a.Text, a.Appearance, a.Personality, a.History }
            .Concat(a.Frames.Select(f => f.Text)).Concat(c.Rows.Select(r => r.Value)).Concat(Misc.Glances.Select(g => g.Title + " " + g.Text)));
    }
}

public class Status
{
    public int Ic { get; set; }
    public int Pstatus { get; set; }
    public string Currently { get; set; } = "";
    public string Ooc { get; set; } = "";
    public int V { get; set; }
    public string Portrait { get; set; } = "";
    public string Picture { get; set; } = "";   // uploaded portrait, a path on the Commsphere server ("" = use the Lodestone one)
    public string Face { get; set; } = "";
    public bool Lfrp { get; set; }                       // looking for RP: open to walk-ups
    public bool Online { get; set; } = true;             // playing right now
    public int Posts { get; set; } = -1;                 // how they like battles with players: 0 no posts, 1 welcome, 2 required. -1 not said
    public List<Aura> Auras { get; set; } = [];          // conditions right now: Injured, Drunk, Soaked...
}

/// <summary>A condition on a character (Extended's "aura"): a name, an icon, and when it wears off (0 = until removed).</summary>
public class Aura
{
    public string Name { get; set; } = "";
    public uint Icon { get; set; }
    public string Color { get; set; } = "";
    public long Until { get; set; }
    public string Note { get; set; } = "";

    public bool Live => Until == 0 || Until > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>"12m", "2h", or "" when it lasts until removed.</summary>
    public string Left()
    {
        if (Until == 0) return "";
        var m = (Until - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) / 60000.0;
        return m <= 0 ? "" : m < 60 ? $"{Math.Ceiling(m):0}m" : $"{Math.Round(m / 60):0}h";
    }
}

public class MyCharacter
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public string LodestoneId { get; set; } = "";
    public string? ActiveCard { get; set; }
    public Status Status { get; set; } = new();
    public bool Listed { get; set; } = true;
}

/// <summary>One row of the network Directory.</summary>
public class DirectoryEntry
{
    public bool Online { get; set; } = true;
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public int Ic { get; set; }
    public string Face { get; set; } = "";
    public long Updated { get; set; }
    public string Display { get; set; } = "";
    public string FullTitle { get; set; } = "";
    public string Race { get; set; } = "";
    public string Currently { get; set; } = "";
}

/// <summary>A post on the LFRP board.</summary>
public class BoardPost
{
    public EventPin? Pin { get; set; }
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "recruiting";
    public string Section { get; set; } = "fc";
    public string Sub { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Tags { get; set; } = "";
    public string World { get; set; } = "";
    public string Location { get; set; } = "";
    public string When { get; set; } = "";
    public long Created { get; set; }
    public long Bumped { get; set; }
    public long Expires { get; set; }
    public string Name { get; set; } = "";
    public string HomeWorld { get; set; } = "";
    public int Ic { get; set; }
    public string Face { get; set; } = "";
    public bool Mine { get; set; }
    public bool Mature { get; set; }
    public string? TeamId { get; set; }
    public string TeamName { get; set; } = "";
    public int Applicants { get; set; }
    public long? Starts { get; set; }
    public int Going { get; set; }
}

/// <summary>An RP listing from the game's Party Finder, shared by Commsphere players.</summary>
public class PfListing
{
    public long Id { get; set; }
    public string Dc { get; set; } = "";
    public string Name { get; set; } = "";
    public string HomeWorld { get; set; } = "";
    public string World { get; set; } = "";
    public string Description { get; set; } = "";
    public string Category { get; set; } = "";
    public string Kind { get; set; } = "advert";
    public string Section { get; set; } = "other";
    public string Sub { get; set; } = "";
    public string Tags { get; set; } = "";
    public string Location { get; set; } = "";
    public bool Mature { get; set; }
    public long Seen { get; set; }
    public long Expires { get; set; }

    /// <summary>A short name for the board, pulled from the listing's text (see PfTitles).</summary>
    private string? title;
    public string Title => title ??= PfTitles.Make(this);
}

public static class PfTitles
{
    // leading [tags] and decorations go, but "<3" stays: people use it on purpose
    private static readonly System.Text.RegularExpressions.Regex Lead = new(@"^\s*(?:[\[\(\{][^\]\)\}]{0,40}[\]\)\}]\s*|(?!<3)[^\p{L}\p{N}\s<]+\s*|<(?!3)\s*)+");
    // the big title font only has Latin letters and plain punctuation: other symbols (♠ ★ ♥...) become a space there.
    // The listing's full text keeps them.
    private static readonly System.Text.RegularExpressions.Regex TitleUnsafe = new(@"[^\u0020-\u007E\u00A0-\u024F\u2018-\u201F\u2026]");
    private static readonly System.Text.RegularExpressions.Regex Url = new(@"(https?://|discord\.gg/|www\.)\S+", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    // rating words are shown as a badge, not in the name
    private static readonly System.Text.RegularExpressions.Regex Tags = new(@"[\[\(]?\b(nsfw|sfw|erp|mature|adults? only)\b[\]\)]?|[\[\(]?\b(18|21)\s*\+[\]\)]?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    private static readonly string[] Cuts = [" [", " (", " <<", " <->", ": ", " - ", " | ", " is ", " are ", " now ", "! ", ". ", "? ", ", ", " ~ ", " \u00B7 ", " > ", " open ", " tonight", " opening "];
    private static readonly HashSet<string> Small = ["OF", "IN", "AT", "TO", "ON", "AN", "A", "AND", "OR", "THE", "FOR", "BY"];

    /// <summary>
    /// A listing's name. If the first line gives nothing useful ("10 : / 180", "8.05"), try the next lines,
    /// then build one from what we know: its tags, section and type, and where it is.
    /// </summary>
    public static string Make(PfListing p)
    {
        var lines = p.Description.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < Math.Min(lines.Length, 4); i++)
        {
            var n = Make(string.Join('\n', lines.Skip(i)));
            if (!Vague(n)) return n;
        }
        // the first line was vague and there's only one: try the text after its first sentence break
        var flat = string.Join(' ', lines);
        foreach (var sep in new[] { ". ", "! ", " | ", " - ", ": ", " / " })
        {
            var at = flat.IndexOf(sep, StringComparison.Ordinal);
            if (at < 0) continue;
            var n = Make(flat[(at + sep.Length)..]);
            if (!Vague(n)) return n;
        }
        return Built(p);
    }

    /// <summary>Too little to go on: under four letters, mostly numbers and symbols, or a stock fallback.</summary>
    public static bool Vague(string name)
    {
        if (name == "Party Finder listing") return true;
        var letters = name.Count(char.IsLetter);
        var other = name.Count(c => !char.IsLetter(c) && c != ' ');
        return letters < 4 || letters < other;
    }

    private static readonly (string Tag, string Word)[] TagWords =
    [
        ("music", "Music"), ("dancing", "Dance"), ("tarot", "Tarot"), ("gpose", "Gpose"), ("horror", "Horror"),
        ("mystery", "Mystery"), ("fantasy", "Fantasy"), ("food & drink", "Food & Drink"), ("lgbtq+", "LGBTQ+"),
        ("blitzball", "Blitzball"), ("combat/dice", "Combat"), ("new rpers welcome", "Beginner-friendly"),
    ];

    private static string Built(PfListing p)
    {
        var tag = TagWords.FirstOrDefault(t => p.Tags.Contains(t.Tag, StringComparison.OrdinalIgnoreCase)).Word;
        var what = p.Section switch
        {
            "venue" => "Venue",
            "fc" => p.Sub == "blitzball" ? "Blitzball Team" : "Free Company",
            "linkshell" => "Community",
            "story" => "Story RP",
            "partner" => "RP Partners",
            _ => p.Kind switch { "event" => "Event", "recruiting" => "Recruiting", "looking" => "Looking for RP", _ => "RP Listing" },
        };
        if (p.Kind == "event" && what != "Event") what += " Event";
        var name = tag != null ? $"{tag} {what}" : what;
        if (p.Location != "") name += " \u00B7 " + p.Location;
        else if (p.World != "") name += " on " + p.World;
        return name.Length > 40 ? name[..39] + "\u2026" : name;
    }

    public static string Make(string description)
    {
        var t = description.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";
        t = Url.Replace(t, "").Trim();
        t = TitleUnsafe.Replace(t, " ");
        t = System.Text.RegularExpressions.Regex.Replace(t, @"<3(?=\S)", "<3 ");
        t = Lead.Replace(t, "").Trim();
        if (t == "") return "Party Finder listing";

        // a name written in capitals at the start
        var words = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var caps = new List<string>();
        foreach (var w in words)
        {
            var core = new string(w.SkipWhile(ch => !char.IsLetterOrDigit(ch)).Reverse().SkipWhile(ch => !char.IsLetterOrDigit(ch)).Reverse().ToArray());
            if (core.Length == 0 || core.Any(char.IsDigit) || !core.Any(char.IsLetter) || core.Any(char.IsLower)) break;
            caps.Add(core);
            if (w != core) break;   // punctuation ends the name
        }
        string name;
        if (caps.Count >= 2 || (caps.Count == 1 && caps[0].Length >= 8))
            name = TitleCase(caps);
        else
        {
            name = t;
            var cut = Cuts.Select(c => t.IndexOf(c, StringComparison.OrdinalIgnoreCase)).Where(i => i >= 6).DefaultIfEmpty(-1).Min();
            if (cut > 0)
            {
                name = t[..cut];
                // "REVERB [21+ NSFW Christmas Party]": the bracket is the event's name, keep it as a subtitle
                if (t[cut..].StartsWith(" ["))
                {
                    var end = t.IndexOf(']', cut);
                    var inner = end > cut ? Tags.Replace(t[(cut + 2)..end], " ").Trim(' ', '-', '|', '/') : "";
                    inner = System.Text.RegularExpressions.Regex.Replace(inner, @"\s{2,}", " ");
                    if (inner.Length >= 3 && inner.Any(char.IsLetter) && name.Length + inner.Length < 44) name += ": " + inner;
                }
            }
            name = new string(name.Reverse().SkipWhile(ch => !char.IsLetterOrDigit(ch) && ch != ')').Reverse().ToArray());
        }
        // a SHOUTED word reads better as Title Case ("SPLASH Crystal's" -> "Splash Crystal's")
        name = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w =>
            w.Length >= 4 && w.Any(char.IsLetter) && !w.Any(char.IsLower) && !w.Any(char.IsDigit) && w is not ("LGBT" or "LGBTQ" or "LFRP")
                ? char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant() : w));
        // rating words come off the name (they're a badge), with any brackets left empty or unmatched
        name = Tags.Replace(name, " ");
        name = System.Text.RegularExpressions.Regex.Replace(name, @"[\[\]\(\)]|\s{2,}", " ").Trim(' ', '-', '|', '/', '\u00B7');
        if (name == "") name = "Party Finder listing";
        if (name.Length > 40)
        {
            var sp = name.LastIndexOf(' ', 39);
            name = (sp > 20 ? name[..sp] : name[..39]) + "\u2026";
        }
        return name;
    }

    private static string TitleCase(List<string> words)
    {
        var parts = new List<string>();
        for (var i = 0; i < words.Count; i++)
        {
            var w = words[i];
            if (i > 0 && Small.Contains(w)) parts.Add(w.ToLowerInvariant());
            else if (w.Length <= 2 || w is "LGBT" or "LGBTQ" or "NSFW" or "SFW" or "ERP" or "LFRP") parts.Add(w);   // FC, RP, DJ...
            else parts.Add(char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant());
        }
        return string.Join(' ', parts);
    }
}

public class PfList
{
    public List<PfListing> Results { get; set; } = [];
}

public class BoardResponse
{
    public List<BoardPost> Results { get; set; } = [];
    public bool More { get; set; }
    public int Offset { get; set; }
}

/// <summary>What gets sent when making or editing a post.</summary>
public class PostDraft
{
    public long CharacterId { get; set; }
    public string Kind { get; set; } = "recruiting";
    public string Section { get; set; } = "fc";
    public string Sub { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Tags { get; set; } = "";
    public string World { get; set; } = "";
    public string Location { get; set; } = "";
    public string When { get; set; } = "";
    public int Days { get; set; } = 7;
    public bool Mature { get; set; }
    public string? TeamId { get; set; }
    public long? Starts { get; set; }
}

/// <summary>The board's kinds and sections, with the words shown in the window.</summary>
public static class BoardLabels
{
    public static readonly string[] Kinds = ["recruiting", "looking", "advert", "event"];
    public static readonly string[] KindNames = ["Recruiting", "Looking for", "Advert", "Event"];

    // (section, sub, label). Blitzball teams live inside FCs.
    public static readonly (string Section, string Sub, string Label)[] Sections =
    [
        ("fc", "", "Free Company"),
        ("fc", "blitzball", "FC > Blitzball team"),
        ("linkshell", "", "Linkshell"),
        ("venue", "", "Venue"),
        ("story", "", "Story / campaign"),
        ("partner", "", "RP partners"),
        ("other", "", "Other"),
    ];

    public static string Kind(string k) => Array.IndexOf(Kinds, k) is var i and >= 0 ? KindNames[i] : k;

    public static string Section(string sec, string sub) =>
        Sections.FirstOrDefault(x => x.Section == sec && x.Sub == sub).Label ?? sec;

    public static int SectionIndex(string sec, string sub)
    {
        for (var i = 0; i < Sections.Length; i++)
            if (Sections[i].Section == sec && Sections[i].Sub == sub)
                return i;
        return 0;
    }
}

/// <summary>One answer from /versions: is this player on Commsphere, and are they On Air.</summary>
public class VersionResult
{
    public bool? Online { get; set; }
    public string Key { get; set; } = "";
    public bool Found { get; set; }
    public int Ic { get; set; }
    public bool Lfrp { get; set; }
    public string? Card { get; set; }
    public int Status { get; set; }                 // version numbers: they go up when something changes
    public int C { get; set; }
    public int A { get; set; }
    public int M { get; set; }
    public string? Glow { get; set; }
}

public class VersionResponse
{
    public List<VersionResult> Results { get; set; } = [];
}

public class DirectoryResponse
{
    public List<DirectoryEntry> Results { get; set; } = [];
    public bool More { get; set; }
    public int Offset { get; set; }
}

public class MeResponse
{
    public string Account { get; set; } = "";
    public string? Token { get; set; }
    public List<MyCharacter> Characters { get; set; } = [];
    public List<Card> Cards { get; set; } = [];
    public List<Pet> Pets { get; set; } = [];
    public bool Admin { get; set; }
    public bool Owner { get; set; }        // runs the server, and picks the other moderators
}

public class ModeratorList { public List<Moderator> Results { get; set; } = []; }

public class Moderator
{
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public bool Online { get; set; }
    public string Face { get; set; } = "";
    public long Since { get; set; }
    public bool Owner { get; set; }
}

public class XivAuthInfo
{
    public string Id { get; set; } = "";
    public string Redirect { get; set; } = "";
}

public class StartResponse
{
    public string LodestoneId { get; set; } = "";
    public string Code { get; set; } = "";
    public string EditUrl { get; set; } = "";
    public string Instructions { get; set; } = "";
}

public class PublicProfile
{
    public bool Found { get; set; }
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public Status Status { get; set; } = new();
    public Card? Card { get; set; }
    public List<TeamRef> Teams { get; set; } = [];
    public List<Pet> Pets { get; set; } = [];
    public List<ThanksNote> Thanks { get; set; } = [];
    public List<Bond> Bonds { get; set; } = [];
    public NextMatch? Match { get; set; }
    public string Glow { get; set; } = "";             // the effect on the weapon they've made and equipped
}

/// <summary>A pet profile: a chocobo companion, minion or mount with its own little profile.</summary>
public class Pet
{
    public string Id { get; set; } = "";
    public long CharacterId { get; set; }
    public string Kind { get; set; } = "minion";      // chocobo | minion | mount
    public uint GameId { get; set; }                  // the game's Companion (minion) or Mount row; 0 for the chocobo
    public bool Hidden { get; set; }
    public PetData Data { get; set; } = new();
    public long Updated { get; set; }

    public Pet Clone() => JsonSerializer.Deserialize<Pet>(JsonSerializer.Serialize(this, Json.Options), Json.Options)!;
}

public class PetData
{
    public string Name { get; set; } = "";
    public string Title { get; set; } = "";          // a short title: "Loyal companion"
    public string Subtitle { get; set; } = "";       // older pets only (now Title)
    public string Species { get; set; } = "";        // species / breed
    public string Age { get; set; } = "";
    public string Sex { get; set; } = "";
    public string Size { get; set; } = "";
    public string Temperament { get; set; } = "";
    public string Diet { get; set; } = "";           // favourite food
    public List<Glance> Glances { get; set; } = [];  // their own At a Glance (up to 5)
    public string About { get; set; } = "";
    public string Color { get; set; } = "";
    public List<PetRow> Rows { get; set; } = [];
}

public class PetRow
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
}

public class TeamRef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Tag { get; set; } = "";
    public string Position { get; set; } = "";
    public string Role { get; set; } = "";
    public int Wins { get; set; }
    public int Losses { get; set; }
    public int Draws { get; set; }
}

/// <summary>A Free Company or Blitzball team page.</summary>
/// <summary>One of a group's own ranks. Members keep the id, so renaming or reordering ranks doesn't mix anyone up.</summary>
public class TeamRank
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>Someone asking to join, or someone who's been invited.</summary>
public class TeamAsk
{
    public long Id { get; set; }                        // the character
    public string Kind { get; set; } = "ask";           // ask | invite
    public string Message { get; set; } = "";
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public string Display { get; set; } = "";
    public bool Online { get; set; }
    public bool Me { get; set; }
}

public class Team
{
    public string Base { get; set; } = "";              // where to find them
    public string Hours { get; set; } = "";             // when they're open, or play
    public string Join { get; set; } = "";              // how to join
    public string Known { get; set; } = "";             // what people have heard about them
    public string Ooc { get; set; } = "";               // what to expect Out of Character
    public string Link { get; set; } = "";
    public bool Adult { get; set; }
    public bool Emblem { get; set; }                    // the icon and colours, even when there's a crest
    public List<TeamRank> Ranks { get; set; } = [];     // their own ranks, highest first
    public string Logo { get; set; } = "";              // uploaded, a path on the server
    public string Banner { get; set; } = "";
    public List<string> Crest { get; set; } = [];       // the FC crest's layers from the Lodestone, bottom first
    public long CrestAt { get; set; }
    public bool Lead { get; set; }                      // you help run it
    public int Sent { get; set; }                       // after inviting a whole FC: how many went out
    public bool Invited { get; set; }                   // on your own list: they've invited you
    public int Waiting { get; set; }                    // ...and how many are asking to join
    public List<TeamAsk> Asks { get; set; } = [];
    public List<BoardPost> Posts { get; set; } = [];
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "fc";
    public string Focus { get; set; } = "";             // what sort of Free Company (TeamLabels.Types), "" = not said
    public string Focus2 { get; set; } = "";            // and what else: plenty are a tavern with a mercenary company upstairs
    public string FocusOther { get; set; } = "";        // their own word, when it's Other
    public string? ParentId { get; set; }
    public string ParentName { get; set; } = "";
    public string Name { get; set; } = "";
    public string Tag { get; set; } = "";
    public string World { get; set; } = "";
    public string Motto { get; set; } = "";
    public string About { get; set; } = "";
    public string Color1 { get; set; } = "#3aa0ff";
    public string Color2 { get; set; } = "#ffc23a";
    public uint Icon { get; set; }
    public bool Recruiting { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    public int Draws { get; set; }
    public int Members { get; set; }
    public bool Mine { get; set; }
    public List<TeamMember> Roster { get; set; } = [];
    public List<Team> SubTeams { get; set; } = [];
}

public class TeamMember
{
    public int Rank { get; set; }                       // one of the group's ranks, 0 = none
    public string Title { get; set; } = "";             // what they do
    public string Display { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public string Shown => Display != "" ? Display : Name;
    public bool Online { get; set; } = true;
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public int Ic { get; set; }
    public string Face { get; set; } = "";
    public string Position { get; set; } = "";
    public string Role { get; set; } = "member";
    public bool Me { get; set; }
}

public class TeamList
{
    public List<Team> Results { get; set; } = [];
    public bool More { get; set; }
}

/// <summary>What gets sent when making or editing a team.</summary>
public class TeamDraft
{
    public string Base { get; set; } = "";              // where to find them
    public string Hours { get; set; } = "";             // when they're open, or play
    public string Join { get; set; } = "";              // how to join
    public string Known { get; set; } = "";             // what people have heard about them
    public string Ooc { get; set; } = "";               // what to expect Out of Character
    public string Link { get; set; } = "";
    public bool Adult { get; set; }
    public bool Emblem { get; set; }                    // the icon and colours, even when there's a crest
    public List<TeamRank> Ranks { get; set; } = [];     // their own ranks, highest first
    public string Kind { get; set; } = "fc";
    public string Focus { get; set; } = "";
    public string Focus2 { get; set; } = "";
    public string FocusOther { get; set; } = "";
    public string? ParentId { get; set; }
    public string Name { get; set; } = "";
    public string Tag { get; set; } = "";
    public string World { get; set; } = "";
    public string Motto { get; set; } = "";
    public string About { get; set; } = "";
    public string Color1 { get; set; } = "#3aa0ff";
    public string Color2 { get; set; } = "#ffc23a";
    public uint Icon { get; set; }
    public bool Recruiting { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    public int Draws { get; set; }
    public long? CaptainId { get; set; }
}

public static class TeamLabels
{
    /// <summary>
    /// The sorts of RP Free Company there are, from the community's own theme list and directories. "blitzball" is a
    /// team page of its own; the rest are Free Companies. Short is for the list.
    /// </summary>
    public static readonly (string Key, string Label, string Short)[] Types =
    [
        ("adventurers", "Adventurers", "Adventure"),
        ("mercenaries", "Mercenaries & Bounty Hunters", "Mercenary"),
        ("hunters", "Monster Hunters", "Hunters"),
        ("military", "Military & Grand Company", "Military"),
        ("knights", "Knights & Vigilantes", "Knights"),
        ("resistance", "Resistance & Freedom Fighters", "Resistance"),
        ("merchants", "Merchants & Crafters", "Merchants"),
        ("tavern", "Tavern, Inn & Lounge", "Tavern"),
        ("performers", "Performers & Entertainment", "Performers"),
        ("crime", "Crime & Underworld", "Crime"),
        ("investigators", "Investigators & Spies", "Detectives"),
        ("explorers", "Explorers & Treasure Hunters", "Explorers"),
        ("pirates", "Pirates & Airship Crews", "Pirates"),
        ("scholars", "Scholars & Academy", "Scholars"),
        ("research", "Magic & Magitek Research", "Research"),
        ("occult", "Occult & Paranormal", "Occult"),
        ("healers", "Healers & Clinic", "Healers"),
        ("sanctuary", "Sanctuary & Charity", "Sanctuary"),
        ("faith", "Faith & Temple", "Faith"),
        ("noble", "Noble House & Politics", "Noble"),
        ("clan", "Clan, Tribe & Family", "Clan"),
        ("social", "Social & Casual RP", "Social"),
        ("blitzball", "Blitzball Team", "Blitzball"),
        ("other", "Other", "Other"),
    ];

    private static (string Key, string Label, string Short) Type(string key) => Types.FirstOrDefault(t => t.Key == key);

    /// <summary>"Mercenaries & Bounty Hunters, Tavern, Inn & Lounge" for a page's top line.</summary>
    public static string TypeLine(Team t)
    {
        if (t.Kind == "blitzball") return "Blitzball Team";
        string One(string k) => k == "other" && t.FocusOther.Trim() != "" ? t.FocusOther.Trim() : Type(k).Label ?? "";
        var both = new[] { One(t.Focus), One(t.Focus2) }.Where(x => x != "").Distinct().ToList();
        return both.Count > 0 ? string.Join("  +  ", both) : "Free Company";
    }

    public static string TypeShort(Team t) => t.Kind == "blitzball" ? "Blitzball" : Type(t.Focus).Short ?? "";

    /// <summary>Whoever runs it: a Blitzball team has a captain, a Free Company is led by someone.</summary>
    public static string LeadMark(string kind) => kind == "blitzball" ? "(C)" : "(Lead)";

    // Blitzball positions, plus bench and coach. Empty = none.
    public static readonly string[] Positions = ["", "LF", "RF", "MF", "LD", "RD", "GK", "Sub", "Coach"];
    public static readonly string[] PositionNames = ["(none)", "LF  Left forward", "RF  Right forward", "MF  Midfielder", "LD  Left defender", "RD  Right defender", "GK  Keeper", "Sub", "Coach"];

    /// <summary>"LF" as "Left forward".</summary>
    public static string PositionName(string key)
    {
        var i = Array.IndexOf(Positions, key);
        return i <= 0 ? key : PositionNames[i].Length > 4 && PositionNames[i][2] == ' ' ? PositionNames[i][4..] : PositionNames[i];
    }
}

/// <summary>Someone who pressed "I'm interested" on your post.</summary>
public class Applicant
{
    public string Id { get; set; } = "";
    public string Message { get; set; } = "";
    public string Status { get; set; } = "open";
    public long Created { get; set; }
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public string Face { get; set; } = "";
    public int Ic { get; set; }
}

public class ApplicantList
{
    public List<Applicant> Results { get; set; } = [];
}

/// <summary>A post you said you're interested in.</summary>
public class MyApplication
{
    public string Id { get; set; } = "";
    public string PostId { get; set; } = "";
    public string Status { get; set; } = "open";
    public string Title { get; set; } = "";
    public string AsName { get; set; } = "";
}

public class MyApplicationList
{
    public List<MyApplication> Results { get; set; } = [];
}

/// <summary>A report, as moderators see it.</summary>
public class AdminReport
{
    public long Id { get; set; }
    public string Reason { get; set; } = "";
    public long Created { get; set; }
    public string Status { get; set; } = "open";
    public string Note { get; set; } = "";
    public string NameKey { get; set; } = "";
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public string Account { get; set; } = "";
    public bool Banned { get; set; }
    public string What { get; set; } = "character";
    public string TargetId { get; set; } = "";
    public string Title { get; set; } = "";
    public bool Hidden { get; set; }
    public int ReportsOnThem { get; set; }
    public bool ByAccount { get; set; }
    public long? CharId { get; set; }
    public string CardPicture { get; set; } = "";
    public string CardIcon { get; set; } = "";
    public bool CardPictureHidden { get; set; }
    public string Picture { get; set; } = "";
    public bool PictureHidden { get; set; }
}

public class AdminReportList
{
    public List<AdminReport> Results { get; set; } = [];
}

// ---------- Kept only on your PC (never sent) ----------

public class SeenPlayer
{
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public string Display { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime LastSeen { get; set; }
}

public class PlayerNotes
{
    public string Account { get; set; } = "";                          // visible from every card
    public Dictionary<string, string> PerCard { get; set; } = new();    // your card id -> note
}

/// <summary>A bond you keep to yourself: what someone is to you, only on this PC.</summary>
public class PrivateBond
{
    public string Name { get; set; } = "";
    public string World { get; set; } = "";
    public string Display { get; set; } = "";
    public string Word { get; set; } = "";
}

/// <summary>The old private relationship tags. Only read now, to turn them into private bonds.</summary>
public class ChannelType
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public string Color { get; set; } = "7FE0FF";
    public uint Icon { get; set; }
    public string Text { get; set; } = "%p and %t";     // %p = you, %t = them
}

public class GlancePreset
{
    public string Name { get; set; } = "";
    public List<Glance> Glances { get; set; } = [];
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };
}

public static class Labels
{
    public static readonly string[] Relationship = ["Don't show", "Single", "Taken", "Married", "Divorced", "Widowed"];
    public static readonly string[] Proficiency = ["Don't show", "Newcomer", "Casual", "Veteran", "Newcomer guide"];
    public static readonly string[] Walkup = ["Don't show", "Open play (walk-ups welcome)"];
    public static readonly string[] PlayerStatus = ["Normal", "Away", "Do not disturb"];
    public static readonly string[] RuleAnswer = ["Don't show", "Yes", "No", "Ask me first"];
    public static readonly string[] Guild = ["Don't show", "In character", "Out of character"];
    public static readonly string[] Templates = ["Free page", "Frames", "Three sections"];

    public static readonly (string Key, string Label)[] Rules =
    [
        ("injury", "Character injury"),
        ("death", "Character death"),
        ("romance", "Romance"),
        ("criminal", "Criminal activity"),
        ("control", "Loss of control"),
    ];

    /// <summary>TRP3's additional-information presets.</summary>
    public static readonly string[] InfoPresets =
        ["Guild name", "Guild rank", "House name", "Motto", "Nickname", "Voice reference", "Facial features", "Team"];

    /// <summary>The eight on FFX's character info screen, in its order (down the left column, then the right).</summary>
    public static readonly string[] StatPresets =
        ["Strength", "Defense", "Magic", "Magic Defense", "Agility", "Luck", "Evasion", "Accuracy"];

    /// <summary>What a Blitzball player is measured by.</summary>
    public static readonly string[] BlitzStatPresets = ["Shot", "Pass", "Attack", "Block", "Catch", "Endurance", "Speed"];

    /// <summary>TRP3's default personality traits.</summary>
    public static readonly (string Left, string Right)[] TraitPresets =
    [
        ("Chaotic", "Lawful"), ("Chaste", "Lustful"), ("Forgiving", "Vindictive"), ("Altruistic", "Selfish"),
        ("Sincere", "Deceitful"), ("Gentle", "Brutal"), ("Superstitious", "Rational"), ("Renegade", "Paragon"),
        ("Cautious", "Impulsive"), ("Ascetic", "Bon vivant"), ("Valorous", "Spineless"),
    ];

    /// <summary>Eye colour presets.</summary>
    public static readonly (string Name, string Hex)[] EyeColors =
    [
        ("Sea green", "3FBF9F"), ("Ice blue", "8FD8FF"), ("Deep blue", "2F5FCF"), ("Amber", "E0A030"),
        ("Gold", "FFD24A"), ("Hazel", "8F7A3A"), ("Brown", "6A4428"), ("Grey", "9AA4AE"),
        ("Violet", "9A6AE8"), ("Crimson", "C8343A"), ("Rose", "E87AA8"), ("Pale white", "E8EEF4"),
    ];

    /// <summary>Job colour presets, like TRP3's per-class colours, using FFXIV role colours plus a few job tints.</summary>
    public static readonly (string Name, string Hex)[] JobColors =
    [
        ("Tank blue", "4F7FFF"), ("Healer green", "5FD068"), ("DPS red", "E85A5A"),
        ("Blitzball orange", "FF9E33"), ("Sphere aqua", "7FE0FF"), ("Summoner violet", "A07CFF"),
        ("Gold", "FFC83A"), ("Pearl white", "F0F4FF"),
    ];
}

/// <summary>About-page backgrounds: tints over the water art.</summary>
public static class Backgrounds
{
    public static readonly string[] Names = ["Deep water", "Shallows", "Night match", "Sunset pool", "Violet broadcast", "Clear"];

    public static readonly System.Numerics.Vector4[] Tints =
    [
        new(0.01f, 0.06f, 0.16f, 0.62f),
        new(0.05f, 0.30f, 0.38f, 0.45f),
        new(0.00f, 0.02f, 0.06f, 0.82f),
        new(0.30f, 0.10f, 0.05f, 0.55f),
        new(0.18f, 0.08f, 0.40f, 0.62f),
        new(0.00f, 0.00f, 0.00f, 0.00f),
    ];
}

/// <summary>Someone sharing where they RP, from the RP Map.</summary>
public class MapPerson
{
    public string Name { get; set; } = "";
    public string HomeWorld { get; set; } = "";
    public string World { get; set; } = "";
    public string Dc { get; set; } = "";
    public uint Territory { get; set; }
    public uint Map { get; set; }
    public string Zone { get; set; } = "";
    public int Ward { get; set; }
    public int Plot { get; set; }
    public string Currently { get; set; } = "";
    public string Display { get; set; } = "";
    public string Color { get; set; } = "";
    public bool Ic { get; set; }
    public bool Lfrp { get; set; }
    public bool Adult { get; set; }
    public float? X { get; set; }
    public float? Z { get; set; }
}

/// <summary>A board event happening around now, pinned to a spot on the map.</summary>
public class MapEvent
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Location { get; set; } = "";
    public long? Starts { get; set; }
    public string Host { get; set; } = "";
    public bool Mature { get; set; }
    public uint Map { get; set; }
    public int Ward { get; set; }
    public float? X { get; set; }
    public float? Z { get; set; }
}

public class MapList
{
    public List<MapPerson> People { get; set; } = [];
    public bool Spots { get; set; }
    public List<MapEvent> Events { get; set; } = [];
}

public class EventPin
{
    public uint Territory { get; set; }
    public uint Map { get; set; }
    public int Ward { get; set; }
    public float X { get; set; }
    public float Z { get; set; }
    public string Zone { get; set; } = "";
}

public class ThanksNote
{
    public long Id { get; set; }
    public string From { get; set; } = "";
    public string FromWorld { get; set; } = "";
    public string Text { get; set; } = "";
    public bool Shown { get; set; }
    public long Created { get; set; }
}

public class ThanksList { public List<ThanksNote> Results { get; set; } = []; }
