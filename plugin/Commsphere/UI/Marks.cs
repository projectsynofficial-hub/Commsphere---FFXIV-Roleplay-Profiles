using System.Numerics;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The little marks beside things in a list: one for each kind of ability, medicine and piece of equipment, the way FFX tells them
/// apart. Polished silver with a dark edge, flasks coloured by what's in them, and a violet corner on what's worn. They're pictures,
/// in four sizes so that they're sharp at any: shapes put together here showed a seam wherever two pieces met.
/// </summary>
public static class Marks
{
    // in the order they are in Images/marks*.png
    public enum Mark
    {
        None,
        Skill, Special, White, Black, Overdrive, Summon, Sphere, SphereBlue,
        SphereGreen, SphereYellow, SphereOrange, SpherePurple, SphereAqua, SphereWhite, SphereBlack, Potion,
        Ether, Elixir, Phoenix, Remedy, FlaskPink, FlaskWhite, Sword, Greatsword,
        Katana, Spear, Staff, Rod, Claw, Dagger, Thrown, Axe,
        Bow, Gun, Gunblade, Scythe, Whip, Shield, Helm, Armor,
        Gloves, Bracer, Legs, Boots, Earring, Necklace, Bangle, Ring,
        Ball, Blitzball, Usable, Key, Book, Map, Scroll, Gem,
        Feather, Coin, Flower, Food, Mask, Corner,
    }

    /// <summary>The ones to pick from for something you've made, and what each is called.</summary>
    public static readonly (string Name, Mark[] Marks)[] Groups =
    [
        ("Weapons", [Mark.Sword, Mark.Greatsword, Mark.Katana, Mark.Gunblade, Mark.Dagger, Mark.Spear, Mark.Axe, Mark.Scythe, Mark.Claw, Mark.Bow, Mark.Gun, Mark.Rod, Mark.Staff, Mark.Whip, Mark.Ball, Mark.Thrown]),
        ("Armour", [Mark.Shield, Mark.Helm, Mark.Armor, Mark.Gloves, Mark.Bracer, Mark.Legs, Mark.Boots]),
        ("Accessories", [Mark.Earring, Mark.Necklace, Mark.Bangle, Mark.Ring]),
        ("Items", [Mark.Potion, Mark.Ether, Mark.Elixir, Mark.Phoenix, Mark.FlaskPink, Mark.FlaskWhite, Mark.Remedy, Mark.Food, Mark.Flower, Mark.Feather, Mark.Gem, Mark.Coin, Mark.Mask, Mark.Key, Mark.Usable]),
        ("Papers", [Mark.Book, Mark.Scroll, Mark.Map]),
        ("Spheres", [Mark.Sphere, Mark.SphereOrange, Mark.SphereYellow, Mark.SphereGreen, Mark.SphereAqua, Mark.SphereBlue, Mark.SpherePurple, Mark.SphereWhite, Mark.SphereBlack, Mark.Blitzball]),
        ("Abilities", [Mark.Skill, Mark.Special, Mark.White, Mark.Black, Mark.Summon, Mark.Overdrive]),
    ];

    public static string NameOf(Mark m) => m switch
    {
        Mark.Helm => "Helmet", Mark.Claw => "Claws", Mark.Thrown => "Bomb", Mark.Phoenix => "Orange flask", Mark.Potion => "Blue flask", Mark.Ether => "Green flask",
        Mark.Elixir => "Violet flask", Mark.FlaskPink => "Pink flask", Mark.FlaskWhite => "Clear flask", Mark.Remedy => "Jar", Mark.Usable => "Use", Mark.Key => "Chest",
        Mark.Sphere => "Red sphere", Mark.Skill => "Crossed swords", Mark.White => "White Magic", Mark.Black => "Black Magic", Mark.Summon => "Wings", Mark.Overdrive => "Star",
        Mark.Gloves => "Gauntlet", Mark.Legs => "Trousers", Mark.SphereBlue => "Blue sphere", Mark.SphereGreen => "Green sphere", Mark.SphereYellow => "Yellow sphere", Mark.SphereOrange => "Orange sphere",
        Mark.SpherePurple => "Purple sphere", Mark.SphereAqua => "Aqua sphere", Mark.SphereWhite => "White sphere", Mark.SphereBlack => "Black sphere",
        _ => m.ToString(),
    };

    // ---------- which one ----------

    public static Mark Of(Move m) => m.Kind == MoveKind.Item
        ? m.Hurts > 0 ? Mark.Thrown : m.Wakes > 0 ? Mark.Phoenix : m is { Hp: > 0, Mp: > 0 } ? Mark.Elixir : m.Mp > 0 ? Mark.Ether : m.Cures.Length > 0 && m.Hp == 0 ? Mark.Remedy : Mark.Potion
        : m.Kind == MoveKind.Overdrive ? Mark.Overdrive
        : m.Shown switch { MoveKind.Special => Mark.Special, MoveKind.White => Mark.White, MoveKind.Black => Mark.Black, MoveKind.Summon => Mark.Summon, _ => Mark.Skill };

    /// <summary>An ability on a profile, by its place in MainWindow.AbilityKinds.</summary>
    public static Mark OfKind(int kind) => kind switch { 1 => Mark.Special, 2 => Mark.White, 3 => Mark.Black, 4 => Mark.Blitzball, 5 => Mark.Overdrive, 6 => Mark.Summon, _ => Mark.Skill };

    private static readonly (Mark Mark, string[] Words)[] Arms =
    [
        (Mark.Gunblade, ["gunblade"]), (Mark.Greatsword, ["greatsword", "claymore", "zweihander"]), (Mark.Whip, ["whip", "lash"]),
        (Mark.Katana, ["katana", "samurai", "nodachi", "tachi", "wakizashi"]), (Mark.Spear, ["spear", "lance", "polearm", "trident", "halberd", "pike", "javelin"]),
        (Mark.Staff, ["staff", "stave", "cane"]), (Mark.Rod, ["rod", "wand", "scepter", "sceptre", "globe"]), (Mark.Claw, ["claw", "knuckle", "fist", "cesti", "baghnakh", "nouliths"]),
        (Mark.Ball, ["ball", "blitzball"]), (Mark.Dagger, ["dagger", "knife", "knives", "dirk", "stiletto", "chakram", "chakrams"]), (Mark.Axe, ["axe", "hammer", "mace", "club", "battleaxe"]),
        (Mark.Bow, ["bow", "longbow", "crossbow"]), (Mark.Gun, ["gun", "pistol", "rifle", "firearm", "revolver"]), (Mark.Scythe, ["scythe", "sickle"]),
        (Mark.Book, ["book", "grimoire", "codex", "tome"]),
    ];

    /// <summary>The one its maker chose, or None for the usual.</summary>
    public static Mark Picked(WsItem it) => Named(it.Data.Mark);

    private static Mark Named(string s) => s != "" && Enum.TryParse<Mark>(s, out var m) && Enum.IsDefined(m) && m != Mark.Corner ? m : Mark.None;

    public static Mark Of(WsItem it, string slot = "")
    {
        if (Picked(it) is var own && own != Mark.None) return own;
        if (it.IsDoc) return Mark.Book;
        if (it.IsQuest) return Mark.Key;
        switch (Workshop.WornAs(it) is { Length: > 0 } goes ? goes : slot)
        {
            case "weapon":
                var words = (it.Data.Category + " " + it.Name).ToLowerInvariant().Split(new[] { ' ', '-', ',', '/', '(', ')', '.', '\'' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w.EndsWith('s') && !w.EndsWith("ss") ? w[..^1] : w).ToList();
                foreach (var (mark, list) in Arms) if (words.Any(w => list.Contains(w) || list.Contains(w + "s") || list.Any(x => x.Length > 3 && w.EndsWith(x)))) return mark;
                return Mark.Sword;
            case "offhand": return Mark.Shield;
            case "head": return Mark.Helm;
            case "body": return Mark.Armor;
            case "hands": return Mark.Gloves;
            case "legs": return Mark.Legs;
            case "feet": return Mark.Boots;
            case "ears": return Mark.Earring;
            case "neck": return Mark.Necklace;
            case "wrists": return Mark.Bangle;
            case "ring" or "ring2": return Mark.Ring;
        }
        return it.Data.Usable ? Mark.Usable : Mark.Sphere;
    }

    // ---------- drawing them ----------

    private static readonly int[] Sizes = [24, 32, 48, 96];
    private const int Across = 8;
    private static readonly int Down = (Enum.GetValues<Mark>().Length - 2) / Across + 1;

    /// <summary>Weapons and armour, which have the corner.</summary>
    private static bool Worn(Mark m) => m is not (Mark.Ball or Mark.Thrown) && (Groups[0].Marks.Contains(m) || Groups[1].Marks.Contains(m) || Groups[2].Marks.Contains(m));

    /// <summary>Draws it around a point, about r to every side. Under 1, k dulls it.</summary>
    public static void Draw(Mark m, Vector2 c, float r, float k = 1, bool corner = true)
    {
        if (m == Mark.None) return;
        var side = MathF.Round(r * 2.5f);
        var size = Sizes.FirstOrDefault(s => s >= side - 1, Sizes[^1]);
        var a = new Vector2(MathF.Round(c.X - side / 2), MathF.Round(c.Y - side / 2));     // on whole pixels, so it isn't smeared across two
        var pic = Pic($"marks{size}.png");
        One(m);
        if (corner && Worn(m)) One(Mark.Corner);
        void One(Mark x)
        {
            var i = (int)x - 1;
            var part = new Vector2(1f / Across, 1f / Down);
            var uv = new Vector2(i % Across, i / Across) * part;
            DL.AddImage(pic, a, a + new Vector2(side), uv, uv + part, U(new Vector4(k, k, k, 1)));
        }
    }
}
