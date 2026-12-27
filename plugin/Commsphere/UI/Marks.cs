using System.Numerics;
using static Commsphere.UI.Blitz;

namespace Commsphere.UI;

/// <summary>
/// The little marks beside things in a list: one for each kind of ability, medicine and piece of equipment, the way FFX tells them
/// apart. Silver shapes with a dark edge, flasks coloured by what's in them, and a corner of colour on what's worn.
/// </summary>
public static class Marks
{
    public enum Mark
    {
        None, Skill, Special, White, Black, Summon, Overdrive, Blitzball,
        Potion, Ether, Elixir, Phoenix, Remedy, Thrown, Usable, Sphere, Key, Book,
        Sword, Katana, Spear, Rod, Claw, Ball, Dagger, Axe, Bow, Gun, Scythe,
        Shield, Helm, Armor, Gloves, Legs, Boots, Earring, Necklace, Bangle, Ring,
    }

    // ---------- which one ----------

    public static Mark Of(Move m) => m.Kind == MoveKind.Item
        ? m.Hurts > 0 ? Mark.Thrown : m.Wakes > 0 ? Mark.Phoenix : m is { Hp: > 0, Mp: > 0 } ? Mark.Elixir : m.Mp > 0 ? Mark.Ether : m.Cures.Length > 0 && m.Hp == 0 ? Mark.Remedy : Mark.Potion
        : m.Kind == MoveKind.Overdrive ? Mark.Overdrive
        : m.Shown switch { MoveKind.Special => Mark.Special, MoveKind.White => Mark.White, MoveKind.Black => Mark.Black, MoveKind.Summon => Mark.Summon, _ => Mark.Skill };

    /// <summary>An ability on a profile, by its place in MainWindow.AbilityKinds.</summary>
    public static Mark OfKind(int kind) => kind switch { 1 => Mark.Special, 2 => Mark.White, 3 => Mark.Black, 4 => Mark.Blitzball, 5 => Mark.Overdrive, 6 => Mark.Summon, _ => Mark.Skill };

    private static readonly (Mark Mark, string[] Words)[] Arms =
    [
        (Mark.Katana, ["katana", "samurai", "nodachi", "tachi", "wakizashi"]), (Mark.Spear, ["spear", "lance", "polearm", "trident", "halberd", "pike", "javelin"]),
        (Mark.Rod, ["rod", "staff", "stave", "cane", "wand", "scepter", "sceptre", "globe"]), (Mark.Claw, ["claw", "knuckle", "fist", "cesti", "baghnakh", "nouliths"]),
        (Mark.Ball, ["ball", "blitzball"]), (Mark.Dagger, ["dagger", "knife", "knives", "dirk", "stiletto", "chakram", "chakrams"]), (Mark.Axe, ["axe", "hammer", "mace", "club", "battleaxe"]),
        (Mark.Bow, ["bow", "longbow", "crossbow"]), (Mark.Gun, ["gun", "pistol", "rifle", "gunblade", "firearm", "revolver"]), (Mark.Scythe, ["scythe", "sickle"]),
        (Mark.Book, ["book", "grimoire", "codex", "tome"]),
    ];

    public static Mark Of(WsItem it, string slot = "")
    {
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
        return it.Data.Battle switch { "hp" => Mark.Potion, "mp" => Mark.Ether, "both" => Mark.Elixir, "wake" => Mark.Phoenix, "cure" => Mark.Remedy, "hurt" => Mark.Thrown, _ => it.Data.Usable ? Mark.Usable : Mark.Sphere };
    }

    // ---------- drawing them ----------

    private readonly record struct Bit(Vector2 A, Vector2 B, Vector2 C, float W, Vector4? Tint);

    private static readonly List<Bit> bits = [];
    private static Vector4? tint;

    private static Vector2 V(float x, float y) => new(x, y);
    private static void Line(float x0, float y0, float x1, float y1, float w) => bits.Add(new(V(x0, y0), V(x1, y1), default, w, tint));
    private static void Tri(Vector2 a, Vector2 b, Vector2 c) => bits.Add(new(a, b, c, 0, tint));
    private static void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d) { Tri(a, b, c); Tri(a, c, d); }
    private static void Arc(float x, float y, float rx, float ry, float from, float to, float w, int n = 10)
    {
        for (var i = 0; i < n; i++)
        {
            float a = from + (to - from) * i / n, b = from + (to - from) * (i + 1) / n;
            Line(x + MathF.Cos(a) * rx, y + MathF.Sin(a) * ry, x + MathF.Cos(b) * rx, y + MathF.Sin(b) * ry, w);
        }
    }

    private const float Pi = MathF.PI;
    private static readonly Vector4 Edge = new(0.03f, 0.03f, 0.08f, 1);

    /// <summary>Polished: a white band across the middle, going blue above and below it.</summary>
    private static Vector4 Silver(float y) => Vector4.Lerp(new(1f, 1f, 1f, 1), new(0.50f, 0.56f, 0.86f, 1), Math.Clamp((Math.Abs(y) - 0.12f) / 0.78f, 0, 1));

    /// <summary>Everything set down so far: every dark edge first, so no piece cuts into the one beside it, then the shapes.</summary>
    private static void Paint(Vector2 c, float r, float fade)
    {
        var edge = Math.Max(1f, r * 0.13f);
        var dark = U(Edge);
        foreach (var b in bits)
        {
            Vector2 p = c + b.A * r, q = c + b.B * r, s = c + b.C * r;
            if (b.W > 0)
            {
                DL.AddLine(p, q, dark, b.W * r + edge * 2);
                DL.AddCircleFilled(p, b.W * r / 2 + edge, dark, 10); DL.AddCircleFilled(q, b.W * r / 2 + edge, dark, 10);
            }
            else { DL.AddTriangleFilled(p, q, s, dark); DL.AddLine(p, q, dark, edge * 2); DL.AddLine(q, s, dark, edge * 2); DL.AddLine(s, p, dark, edge * 2); }
        }
        foreach (var b in bits)
        {
            Vector2 p = c + b.A * r, q = c + b.B * r;
            Vector4 At(float y) { var v = b.Tint is { } t ? Vector4.Lerp(Vector4.Lerp(t, Vector4.One, 0.35f), t with { X = t.X * 0.7f, Y = t.Y * 0.7f, Z = t.Z * 0.7f }, Math.Clamp((y + 0.6f) / 1.6f, 0, 1)) : Silver(y); return Dim(v, fade); }
            if (b.W > 0)
            {
                // long strokes change colour along the way
                var n = Math.Clamp((int)MathF.Ceiling(Math.Abs(b.B.Y - b.A.Y) / 0.4f), 1, 5);
                for (var i = 0; i < n; i++) DL.AddLine(Vector2.Lerp(p, q, i / (float)n), Vector2.Lerp(p, q, (i + 1) / (float)n), U(At(b.A.Y + (b.B.Y - b.A.Y) * (i + 0.5f) / n)), b.W * r);
            }
            else DL.AddTriangleFilled(p, q, c + b.C * r, U(At((b.A.Y + b.B.Y + b.C.Y) / 3)));
        }
        bits.Clear();
        tint = null;
    }

    /// <summary>Dulled rather than see-through, or the pieces would show through each other.</summary>
    private static Vector4 Dim(Vector4 c, float k) => new(c.X * k, c.Y * k, c.Z * k, c.W);

    private static void Flask(Vector2 c, float r, Vector4 fill, float k)
    {
        // a wide belly narrowing to the neck, with a silver stopper on top
        void Belly(float g, Vector4 col)
        {
            var o = c + new Vector2(0, 0.42f * r);
            DL.AddCircleFilled(o + new Vector2(-0.30f, 0.02f) * r, (0.40f + g) * r, U(col), 20); DL.AddCircleFilled(o + new Vector2(0.30f, 0.02f) * r, (0.40f + g) * r, U(col), 20);
            DL.AddRectFilled(o + new Vector2(-0.32f, 0) * r, o + new Vector2(0.32f, 0.42f + g) * r, U(col));
            DL.AddQuadFilled(c + new Vector2(-0.20f - g, -0.46f) * r, c + new Vector2(0.20f + g, -0.46f) * r, o + new Vector2(0.62f + g, -0.16f) * r, o + new Vector2(-0.62f - g, -0.16f) * r, U(col));
        }
        Belly(0.13f, Edge);
        Belly(0f, Dim(fill, k));
        var low = c + new Vector2(0, 0.62f * r);
        DL.AddQuadFilled(low + new Vector2(-0.50f, -0.02f) * r, low + new Vector2(0.50f, -0.02f) * r, low + new Vector2(0.28f, 0.22f) * r, low + new Vector2(-0.28f, 0.22f) * r, U(Vector4.Lerp(fill, Vector4.One, 0.45f) with { W = k * 0.55f }));
        DL.AddQuadFilled(c + new Vector2(-0.13f, -0.36f) * r, c + new Vector2(0.02f, -0.36f) * r, c + new Vector2(-0.24f, 0.36f) * r, c + new Vector2(-0.46f, 0.30f) * r, U(1, 1, 1, 0.38f * k));
        var top = c + new Vector2(0, -0.66f * r);
        Oval(top, 0.52f * r, 0.27f * r, U(Edge));
        Oval(top, 0.42f * r, 0.18f * r, U(Dim(new(0.66f, 0.76f, 0.96f, 1), k)));
        Oval(top - new Vector2(0, 0.10f * r), 0.24f * r, 0.13f * r, U(Dim(new(0.93f, 0.96f, 1f, 1), k)));
    }

    private static void Oval(Vector2 c, float rx, float ry, uint col)
    {
        for (var i = 0; i < 16; i++)
        {
            float a = i * Pi / 8, b = (i + 1) * Pi / 8;
            DL.AddTriangleFilled(c, c + new Vector2(MathF.Cos(a) * rx, MathF.Sin(a) * ry), c + new Vector2(MathF.Cos(b) * rx, MathF.Sin(b) * ry), col);
        }
    }

    private static void Orb(Vector2 c, float r, Vector4 col, float k)
    {
        DL.AddCircleFilled(c, r * 0.95f, U(Edge), 28);
        for (var i = 0; i < 5; i++)
            DL.AddCircleFilled(c + new Vector2(-0.07f, -0.08f) * r * i, r * (0.82f - 0.13f * i), U(Vector4.Lerp(col with { X = col.X * 0.55f, Y = col.Y * 0.55f, Z = col.Z * 0.55f }, col, i / 4f) with { W = 1 } * new Vector4(k, k, k, 1)), 28);
        DL.AddCircleFilled(c + new Vector2(-0.34f, -0.38f) * r, r * 0.17f, U(1, 1, 1, 0.8f * k), 12);
    }

    /// <summary>A corner of colour, as FFX puts on what somebody wears: warm for weapons, violet for the rest.</summary>
    private static Vector4 Corner(Mark m) => m switch
    {
        Mark.Sword or Mark.Dagger => new(0.16f, 0.30f, 0.95f, 1), Mark.Katana or Mark.Scythe => new(0.80f, 0.14f, 0.20f, 1), Mark.Spear or Mark.Bow => new(0.52f, 0.10f, 0.95f, 1),
        Mark.Rod => new(0.86f, 0.16f, 0.62f, 1), Mark.Claw or Mark.Gun or Mark.Axe => new(0.95f, 0.45f, 0.12f, 1), Mark.Ball => new(0.90f, 0.66f, 0.12f, 1), _ => new(0.20f, 0.62f, 0.66f, 1),
    };

    /// <summary>Draws it around a point, about r to every side.</summary>
    public static void Draw(Mark m, Vector2 c, float r, float k = 1)
    {
        switch (m)
        {
            case Mark.None: return;
            case Mark.Skill:
                // two blades crossed
                Line(-0.78f, -0.78f, 0.40f, 0.40f, 0.24f); Line(0.78f, -0.78f, -0.40f, 0.40f, 0.24f);
                Line(0.16f, 0.72f, 0.74f, 0.14f, 0.17f); Line(-0.16f, 0.72f, -0.74f, 0.14f, 0.17f);
                Line(0.46f, 0.46f, 0.80f, 0.80f, 0.20f); Line(-0.46f, 0.46f, -0.80f, 0.80f, 0.20f);
                break;
            case Mark.Special:
                // two curves back to back with a bar through them
                Arc(0.10f, 0, 0.92f, 0.96f, Pi * 0.70f, Pi * 1.30f, 0.25f); Arc(-0.10f, 0, 0.92f, 0.96f, -Pi * 0.30f, Pi * 0.30f, 0.25f);
                Line(0, -0.72f, 0, 0.72f, 0.27f); Line(-0.78f, 0, 0.78f, 0, 0.22f);
                break;
            case Mark.Black:
                // a diamond with an arm at each corner and a dark gem in it
                foreach (var (x, y) in new[] { (0f, -1f), (1f, 0f), (0f, 1f), (-1f, 0f) }) { Tri(V(0, 0), V(x * 0.74f, y * 0.74f), V(-y * 0.74f, x * 0.74f)); Line(x * 0.66f, y * 0.66f, x * 0.90f, y * 0.90f, 0.18f); }
                Paint(c, r, k);
                DL.AddTriangleFilled(c + V(0, -0.38f) * r, c + V(0.40f, 0.12f) * r, c + V(-0.40f, 0.12f) * r, U(Edge));
                return;
            case Mark.White:
                // a square cut by a diamond, with half of the gem lit
                float o = 0.88f, h = 0.13f;
                foreach (var (x, y) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) }) Quad(V(x * h, y * o), V(x * o, y * o), V(x * o, y * h), V(x * h, y * (o - 0.02f)));
                Tri(V(-0.44f, 0.02f), V(0.44f, 0.02f), V(0, -0.44f));
                break;
            case Mark.Summon:
                // a wing to either side of a light
                foreach (var x in new[] { -1f, 1f })
                {
                    Quad(V(x * 0.20f, 0.10f), V(x * 0.95f, -0.85f), V(x * 0.92f, -0.28f), V(x * 0.34f, 0.32f));
                    Tri(V(x * 0.34f, 0.40f), V(x * 0.84f, -0.06f), V(x * 0.62f, 0.44f));
                    Tri(V(x * 0.22f, 0.54f), V(x * 0.56f, 0.52f), V(x * 0.20f, 0.92f));
                }
                Quad(V(0, -0.62f), V(0.17f, -0.36f), V(0, -0.10f), V(-0.17f, -0.36f));
                break;
            case Mark.Overdrive:
                // four long points out to the corners, and a gem between each pair
                for (var i = 0; i < 4; i++)
                {
                    var (s, q) = MathF.SinCos(i * Pi / 2 + Pi / 4);
                    Tri(V(q * 1.16f, s * 1.16f), V(-s * 0.30f, q * 0.30f), V(s * 0.30f, -q * 0.30f));
                    var (t, u) = MathF.SinCos(i * Pi / 2);
                    Vector2 At(float along, float across) => V(u * along - t * across, t * along + u * across);
                    Quad(At(0.48f, 0), At(0.66f, 0.18f), At(0.96f, 0), At(0.66f, -0.18f));
                }
                Paint(c, r, k);
                DL.AddRectFilled(c - V(0.11f, 0.11f) * r, c + V(0.11f, 0.11f) * r, U(Edge));
                return;
            case Mark.Blitzball or Mark.Ball:
                Orb(c, r, m == Mark.Ball ? new(0.70f, 0.76f, 0.88f, 1) : new(0.42f, 0.80f, 1f, 1), k);
                for (var i = 0; i < 6; i++)
                {
                    var (s, q) = MathF.SinCos(i * Pi / 3 + 0.3f);
                    DL.AddCircleFilled(c + new Vector2(q, s) * r * 0.52f, r * 0.12f, U(Edge with { W = 0.75f }), 8);
                }
                DL.AddCircleFilled(c, r * 0.13f, U(Edge with { W = 0.75f }), 8);
                break;
            case Mark.Potion: Flask(c, r, new(0.10f, 0.50f, 1f, 1), k); return;
            case Mark.Ether: Flask(c, r, new(0.14f, 0.82f, 0.16f, 1), k); return;
            case Mark.Elixir: Flask(c, r, new(0.40f, 0.26f, 0.95f, 1), k); return;
            case Mark.Phoenix: Flask(c, r, new(1f, 0.44f, 0.10f, 1), k); return;
            case Mark.Remedy:
                // a squat jar
                DL.AddRectFilled(c + new Vector2(-0.74f, -0.34f) * r, c + new Vector2(0.74f, 0.92f) * r, U(Edge), 0.30f * r);
                DL.AddRectFilled(c + new Vector2(-0.62f, -0.22f) * r, c + new Vector2(0.62f, 0.80f) * r, U(Dim(new(0.62f, 0.92f, 0.68f, 1), k)), 0.22f * r);
                DL.AddRectFilled(c + new Vector2(-0.46f, -0.02f) * r, c + new Vector2(0.46f, 0.66f) * r, U(Dim(new(0.14f, 0.80f, 0.22f, 1), k)), 0.16f * r);
                Oval(c + new Vector2(0, -0.52f) * r, 0.62f * r, 0.36f * r, U(Edge));
                Oval(c + new Vector2(0, -0.50f) * r, 0.50f * r, 0.24f * r, U(Dim(new(0.70f, 0.78f, 0.96f, 1), k)));
                Oval(c + new Vector2(0, -0.62f) * r, 0.28f * r, 0.15f * r, U(Dim(new(0.94f, 0.97f, 1f, 1), k)));
                return;
            case Mark.Sphere: Orb(c, r, new(0.95f, 0.10f, 0.12f, 1), k); return;
            case Mark.Thrown or Mark.Dagger:
                Quad(V(0.92f, -0.92f), V(0.72f, -0.40f), V(-0.12f, 0.36f), V(-0.36f, 0.12f)); Tri(V(0.92f, -0.92f), V(-0.36f, 0.12f), V(0.40f, -0.72f));
                Line(-0.62f, -0.06f, 0.08f, 0.62f, 0.18f); Line(-0.38f, 0.38f, -0.82f, 0.82f, 0.22f);
                break;
            case Mark.Usable:
                Quad(V(-0.90f, -0.86f), V(0.90f, -0.86f), V(0.90f, -0.14f), V(-0.90f, -0.14f));
                Tri(V(0, 0.04f), V(0.50f, 0.50f), V(-0.50f, 0.50f)); Line(0, 0.44f, 0, 0.88f, 0.26f);
                break;
            case Mark.Key:
                // a small chest
                Quad(V(-0.90f, -0.20f), V(-0.40f, -0.66f), V(0.92f, -0.66f), V(0.46f, -0.20f));
                Quad(V(-0.90f, -0.08f), V(0.46f, -0.08f), V(0.46f, 0.76f), V(-0.90f, 0.76f)); Quad(V(0.58f, -0.12f), V(0.94f, -0.50f), V(0.94f, 0.30f), V(0.58f, 0.70f));
                Paint(c, r, k);
                DL.AddCircleFilled(c + new Vector2(-0.22f, 0.32f) * r, r * 0.30f, U(Dim(new(0.12f, 0.24f, 0.52f, 1), k)), 16);
                DL.AddCircleFilled(c + new Vector2(-0.22f, 0.32f) * r, r * 0.13f, U(Dim(Vector4.One, k)), 12);
                return;
            case Mark.Book:
                Quad(V(-0.40f, -0.62f), V(0.92f, -0.62f), V(0.36f, 0.42f), V(-0.94f, 0.42f)); Quad(V(-0.94f, 0.54f), V(0.36f, 0.54f), V(0.36f, 0.78f), V(-0.94f, 0.78f)); Quad(V(0.46f, 0.46f), V(0.96f, -0.44f), V(0.96f, -0.18f), V(0.46f, 0.74f));
                break;
            case Mark.Sword:
                Quad(V(0.94f, -0.94f), V(0.86f, -0.44f), V(-0.12f, 0.42f), V(-0.42f, 0.12f)); Tri(V(0.94f, -0.94f), V(-0.42f, 0.12f), V(0.44f, -0.86f));
                Line(-0.66f, -0.04f, 0.04f, 0.66f, 0.17f); Line(-0.42f, 0.42f, -0.84f, 0.84f, 0.20f);
                break;
            case Mark.Katana:
                Arc(-0.62f, -1.02f, 1.62f, 1.62f, 0.04f, 1.12f, 0.17f, 9); Line(0.00f, 0.24f, 0.30f, 0.60f, 0.15f); Line(0.06f, 0.46f, -0.72f, 0.90f, 0.20f);
                break;
            case Mark.Spear:
                Line(-0.88f, 0.88f, 0.42f, -0.42f, 0.17f); Quad(V(0.96f, -0.96f), V(0.72f, -0.24f), V(0.36f, -0.36f), V(0.24f, -0.72f)); Line(0.02f, -0.36f, 0.36f, -0.02f, 0.14f);
                break;
            case Mark.Rod:
                Line(-0.86f, 0.88f, 0.22f, -0.20f, 0.19f); Arc(0.48f, -0.46f, 0.36f, 0.36f, 0, Pi * 2, 0.18f, 14); Tri(V(0.72f, -0.94f), V(0.94f, -0.72f), V(0.98f, -0.98f)); Line(0.48f, -0.46f, 0.49f, -0.45f, 0.22f);
                break;
            case Mark.Claw:
                foreach (var x in new[] { -0.46f, 0f, 0.46f }) Tri(V(x - 0.14f, 0.18f), V(x + 0.18f, 0.18f), V(x + 0.34f, -0.92f));
                Quad(V(-0.74f, 0.30f), V(0.74f, 0.30f), V(0.52f, 0.86f), V(-0.52f, 0.86f));
                break;
            case Mark.Axe:
                Line(-0.72f, 0.90f, 0.46f, -0.72f, 0.19f); Quad(V(0.10f, -0.58f), V(0.64f, -0.94f), V(0.94f, 0.16f), V(0.28f, -0.10f));
                break;
            case Mark.Bow:
                Arc(-0.60f, 0.60f, 1.34f, 1.34f, -Pi * 0.52f, 0.06f, 0.19f, 10); Line(-0.62f, -0.70f, 0.70f, 0.62f, 0.07f); Line(-0.80f, 0.80f, 0.66f, -0.66f, 0.12f);
                break;
            case Mark.Gun:
                Quad(V(-0.90f, -0.50f), V(0.92f, -0.50f), V(0.92f, -0.10f), V(-0.90f, -0.02f)); Quad(V(-0.86f, 0.02f), V(-0.32f, 0.02f), V(-0.50f, 0.84f), V(-0.96f, 0.76f)); Arc(-0.12f, 0.02f, 0.24f, 0.28f, 0, Pi, 0.12f, 6);
                break;
            case Mark.Scythe:
                Line(-0.62f, 0.92f, 0.36f, -0.74f, 0.18f); Arc(0.10f, 0.12f, 0.92f, 0.92f, -Pi * 0.62f, -0.02f, 0.21f, 9);
                break;
            case Mark.Shield:
                Arc(0, 0, 0.76f, 0.76f, 0, Pi * 2, 0.21f, 18); Line(0, -0.66f, 0, 0.66f, 0.14f); Line(-0.66f, 0, 0.66f, 0, 0.14f); Arc(0, 0, 0.32f, 0.32f, 0, Pi * 2, 0.13f, 10);
                break;
            case Mark.Helm:
                Arc(0, 0.12f, 0.70f, 0.80f, Pi, Pi * 2, 0.26f, 12); Quad(V(-0.80f, 0.12f), V(-0.42f, 0.12f), V(-0.26f, 0.88f), V(-0.72f, 0.70f)); Quad(V(0.80f, 0.12f), V(0.42f, 0.12f), V(0.26f, 0.88f), V(0.72f, 0.70f)); Line(0, -0.62f, 0, 0.42f, 0.20f); Line(-0.62f, 0.06f, 0.62f, 0.06f, 0.18f);
                break;
            case Mark.Armor:
                Quad(V(-0.52f, -0.30f), V(0.52f, -0.30f), V(0.44f, 0.90f), V(-0.44f, 0.90f)); Quad(V(-0.94f, -0.62f), V(-0.32f, -0.88f), V(-0.40f, -0.20f), V(-0.86f, 0.06f)); Quad(V(0.94f, -0.62f), V(0.32f, -0.88f), V(0.40f, -0.20f), V(0.86f, 0.06f)); Tri(V(-0.30f, -0.40f), V(0.30f, -0.40f), V(0, -0.10f));
                break;
            case Mark.Gloves:
                Quad(V(-0.14f, -0.86f), V(0.82f, -0.30f), V(0.52f, 0.14f), V(-0.42f, -0.40f)); Quad(V(-0.50f, -0.28f), V(0.46f, 0.26f), V(0.12f, 0.86f), V(-0.84f, 0.30f));
                break;
            case Mark.Legs:
                Quad(V(-0.60f, -0.90f), V(0.60f, -0.90f), V(0.64f, -0.50f), V(-0.64f, -0.50f)); Quad(V(-0.64f, -0.38f), V(-0.06f, -0.38f), V(-0.18f, 0.90f), V(-0.56f, 0.90f)); Quad(V(0.64f, -0.38f), V(0.06f, -0.38f), V(0.18f, 0.90f), V(0.56f, 0.90f));
                break;
            case Mark.Boots:
                Quad(V(-0.60f, -0.90f), V(0.08f, -0.90f), V(0.10f, 0.34f), V(-0.62f, 0.34f)); Quad(V(-0.62f, 0.34f), V(0.14f, 0.18f), V(0.92f, 0.62f), V(0.92f, 0.84f)); Quad(V(-0.62f, 0.34f), V(0.92f, 0.60f), V(0.92f, 0.86f), V(-0.62f, 0.86f));
                break;
            case Mark.Earring:
                Arc(0, -0.40f, 0.40f, 0.46f, Pi * 0.72f, Pi * 2.28f, 0.17f, 10); Quad(V(0, 0.04f), V(0.34f, 0.46f), V(0, 0.94f), V(-0.34f, 0.46f));
                break;
            case Mark.Necklace:
                Arc(0, -0.52f, 0.76f, 0.88f, 0.08f, Pi - 0.08f, 0.16f, 12); Quad(V(0, 0.20f), V(0.32f, 0.54f), V(0, 0.94f), V(-0.32f, 0.54f));
                break;
            case Mark.Bangle:
                Arc(0, 0, 0.80f, 0.52f, 0, Pi * 2, 0.30f, 18); Quad(V(0, 0.24f), V(0.22f, 0.50f), V(0, 0.78f), V(-0.22f, 0.50f));
                break;
            case Mark.Ring:
                Arc(0, 0.26f, 0.60f, 0.60f, 0, Pi * 2, 0.21f, 16); Quad(V(0, -0.96f), V(0.40f, -0.62f), V(0, -0.22f), V(-0.40f, -0.62f));
                break;
        }
        Paint(c, r, k);
        if (m < Mark.Sword) return;
        // up in the corner, under nothing
        Vector2 a = c + new Vector2(-1.02f, -1.02f) * r, x1 = a + new Vector2(0.72f * r, 0), y1 = a + new Vector2(0, 0.72f * r);
        DL.AddTriangleFilled(a - new Vector2(0.10f * r), x1 + new Vector2(0.18f, -0.10f) * r, y1 + new Vector2(-0.10f, 0.18f) * r, U(Edge));
        DL.AddTriangleFilled(a, x1, y1, U(Dim(Corner(m), k)));
    }
}
