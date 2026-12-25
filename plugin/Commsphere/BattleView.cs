using System.Numerics;

namespace Commsphere;

/// <summary>Someone standing in the battle, as far as the camera cares: where, how tall, and how thick.</summary>
public readonly record struct Figure(int Id, Vector3 Foot, float Tall, float Wide)
{
    public Vector3 Up(float part) => Foot + new Vector3(0, Tall * part, 0);
    public float Thick => Math.Max(0.3f, Wide * 0.65f);
}

/// <summary>
/// Whether a camera angle is any good, before it's used: off the ground, nothing solid in the way, whoever it's about fully in
/// the picture and not hidden behind somebody else, and not up against anyone. An angle that fails is raised and pulled back
/// until it works, or passed over.
/// </summary>
public sealed class BattleView(Func<Vector3, Vector3, float, float?> hit, float fov, float aspect)
{
    // hit: how far along this way something solid is, or null if there's nothing within the distance
    private const float OffGround = 0.7f, Room = 0.9f;

    public static Vector3 Way(float h, float v) => new(MathF.Sin(h) * MathF.Cos(v), -MathF.Sin(v), MathF.Cos(h) * MathF.Cos(v));

    /// <summary>The nearest good version of an angle: the same way round, as little higher and further back as it takes.</summary>
    public (float V, float D)? Settle(Vector3 focus, float h, float v, float d, float most, IReadOnlyList<Figure> about, IReadOnlyList<Figure> all)
    {
        foreach (var up in new[] { 0f, 0.1f, 0.2f, 0.32f, 0.45f })
            for (var k = d; k <= most; k = k < most && k * 1.15f > most ? most : k * 1.15f + 0.001f)
                switch (Good(focus, h, v - up, k, about, all))
                {
                    case Verdict.Yes: return (v - up, k);
                    case Verdict.Blocked or Verdict.Low: k = most + 1; break;     // further back only makes it worse
                }
        return null;
    }

    /// <summary>
    /// The nearest thing to an angle that there's room for, somewhere cramped: turned as little as it takes, then from closer in,
    /// then from higher up. Heads and shoulders in the picture is enough.
    /// </summary>
    public (float H, float V, float D)? Find(Vector3 focus, float h, float v, float d, float least, IReadOnlyList<Figure> about, IReadOnlyList<Figure> all)
    {
        // which ways are open at all, so the closer look is only taken where it could work
        var ways = new[] { 0f, 0.3f, -0.3f, 0.65f, -0.65f, 1.05f, -1.05f, 1.5f, -1.5f, 2.05f, -2.05f, 2.7f, -2.7f }
            .Select(t => (Turn: t, Room: Math.Min(d, Clear(hit, focus, h + t, v, d)))).Where(x => x.Room >= least).ToList();
        foreach (var part in new[] { 0.95f, 0.72f, 0.52f })
            foreach (var (turn, room) in ways.Where(x => x.Room >= d * part || x.Room >= 7))
                foreach (var up in new[] { 0f, 0.22f })
                {
                    var far = Math.Max(least, Math.Min(room, d * Math.Max(part, 0.6f)) - 0.05f);
                    if (Good(focus, h + turn, v - up, far, about, all, true) == Verdict.Yes) return (h + turn, v - up, far);
                }
        return null;
    }

    /// <summary>How far back a camera can go this way before it, or the edges of its picture, meet something.</summary>
    public static float Clear(Func<Vector3, Vector3, float, float?> hit, Vector3 focus, float h, float v, float d)
    {
        var way = Way(h, v);
        var side = Vector3.Normalize(new Vector3(way.Z, 0, -way.X));
        var over = Vector3.Cross(way, side);
        var free = d;
        if (hit(focus, way, d + 0.45f) is { } mid) free = Math.Min(free, mid - 0.45f);
        foreach (var off in new[] { side, -side, over, -over })
        {
            // from the middle outward, as the picture opens out
            var to = way * d + off * 0.32f;
            var len = to.Length();
            if (hit(focus, to / len, len + 0.15f) is { } at) free = Math.Min(free, at * d / len - 0.25f);
        }
        return Math.Max(0.3f, free);
    }

    public enum Verdict { Yes, Low, Blocked, Cropped, Hidden, Close }

    public Verdict Good(Vector3 focus, float h, float v, float d, IReadOnlyList<Figure> about, IReadOnlyList<Figure> all, bool loose = false)
    {
        var way = Way(h, v);
        var eye = focus + way * d;

        // well clear of whatever's underneath, or the game shoves the camera about
        if (hit(eye + new Vector3(0, 0.05f, 0), -Vector3.UnitY, OffGround) != null || hit(focus, way, d + 0.5f) != null) return Under(focus, eye) ? Verdict.Low : Verdict.Blocked;
        // and a little to each side, so it isn't grazing a wall
        var side = Vector3.Normalize(new Vector3(way.Z, 0, -way.X)) * 0.35f;
        if (hit(focus, Vector3.Normalize(eye + side - focus), d) != null || hit(focus, Vector3.Normalize(eye - side - focus), d) != null) return Verdict.Blocked;

        // from inside a wall, or the wrong side of one, there's nothing in the way until you look back
        if (hit(eye, -way, d - 0.7f) != null) return Verdict.Blocked;
        foreach (var off in new[] { side, -side, new Vector3(0, 0.35f, 0) })
            if (hit(eye, off / 0.35f, 0.4f) != null) return Verdict.Blocked;

        foreach (var b in all)
        {
            var y = Math.Clamp(eye.Y, b.Foot.Y, b.Foot.Y + b.Tall);
            if (Vector3.Distance(eye, new Vector3(b.Foot.X, y, b.Foot.Z)) < b.Wide + Room) return Verdict.Close;
        }

        foreach (var b in about)
        {
            var across = side / 0.35f * b.Wide * 0.8f;
            Vector3[] edges = [b.Up(0.02f), b.Up(1.04f), b.Up(0.5f) + across, b.Up(0.5f) - across];
            if (loose) edges = [b.Up(0.95f), b.Up(0.45f)];
            if (edges.Any(p => !InFrame(eye, focus, p))) return Verdict.Cropped;
            // hidden unless a good part of them shows: head, middle, legs and both sides
            Vector3[] parts = [b.Up(0.92f), b.Up(0.6f), b.Up(0.2f), b.Up(0.6f) + across * 0.8f, b.Up(0.6f) - across * 0.8f];
            if (parts.Count(p => Seen(eye, p, b, all)) < 3) return Verdict.Hidden;
        }
        return Verdict.Yes;
    }

    private bool Under(Vector3 focus, Vector3 eye) => eye.Y < focus.Y;

    /// <summary>Inside the picture, with a margin.</summary>
    public bool InFrame(Vector3 eye, Vector3 look, Vector3 p)
    {
        var f = Vector3.Normalize(look - eye);
        var r = Vector3.Normalize(Vector3.Cross(f, Vector3.UnitY));
        var u = Vector3.Cross(r, f);
        var d = p - eye;
        var z = Vector3.Dot(d, f);
        if (z < 0.3f) return false;
        var t = MathF.Tan(fov / 2) * 0.93f;
        return Math.Abs(Vector3.Dot(d, u)) <= z * t && Math.Abs(Vector3.Dot(d, r)) <= z * t * aspect;
    }

    private bool Seen(Vector3 eye, Vector3 p, Figure whose, IReadOnlyList<Figure> all)
    {
        var d = p - eye;
        var len = d.Length();
        if (hit(eye, d / len, len - 0.15f) != null) return false;
        return all.All(b => b.Id == whose.Id || !Covers(eye, p, b));
    }

    /// <summary>Whether this body stands across the line from the camera to a point.</summary>
    public static bool Covers(Vector3 eye, Vector3 p, Figure b)
    {
        // nearest approach to their upright middle, looking from above; then whether the line passes at a height they fill
        Vector2 a = new(eye.X, eye.Z), e = new Vector2(p.X, p.Z) - a, c = new Vector2(b.Foot.X, b.Foot.Z) - a;
        var l = e.LengthSquared();
        if (l < 0.0001f) return false;
        var t = Vector2.Dot(c, e) / l;
        if (t is <= 0.02f or >= 0.98f || (c - e * t).Length() > b.Thick) return false;
        var y = eye.Y + (p.Y - eye.Y) * t;
        return y > b.Foot.Y && y < b.Foot.Y + b.Tall;
    }
}
