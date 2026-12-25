using System.Numerics;

namespace Commsphere;

/// <summary>
/// Where people can stand for a battle. The ground's followed from where you are, a step at a time, so a hill is walked up and a
/// wall, a drop or a river bank stops it; then there has to be room for the whole of them, not only the spot under their middle.
/// </summary>
public sealed class Ground(Func<Vector3, Vector3, float, float?> hit)
{
    // hit: how far along this way something solid is, or null if there's nothing within the distance
    private const float Step = 1, Climb = 0.85f;
    private static readonly Vector3 Down = -Vector3.UnitY, Up = Vector3.UnitY;

    /// <summary>The height of the ground at a spot, looked for from a little over the height it's expected at.</summary>
    public float? Height(Vector3 at, float over = 1.4f, float under = 1.6f) => hit(at + new Vector3(0, over, 0), Down, over + under) is { } d ? at.Y + over - d : null;

    /// <summary>Walks there. The spot at the end of it, on the ground, or null if something's in the way.</summary>
    public Vector3? Walk(Vector3 start, Vector3 to)
    {
        var way = to - start;
        way.Y = 0;
        var far = way.Length();
        var at = Height(start) is { } h ? start with { Y = h } : start;
        if (far < 0.05f) return at;
        way /= far;
        var n = Math.Max(1, (int)MathF.Ceiling(far / Step));
        for (var i = 1; i <= n; i++)
        {
            var next = start + way * (far * i / n);
            next.Y = at.Y;
            if (Height(next) is not { } y || Math.Abs(y - at.Y) > Climb * far / n + 0.25f) return null;
            next.Y = y;
            Vector3 a = at + new Vector3(0, 1.1f, 0), b = next + new Vector3(0, 1.1f, 0) - a;
            var len = b.Length();
            if (hit(a, b / len, len + 0.1f) != null) return null;
            at = next;
        }
        return at;
    }

    /// <summary>
    /// How well somebody this big fits here: 1 with nothing near them and the ground flat, less the more it isn't, and 0 if they'd
    /// be in a wall, over an edge or sunk into a slope. Lift is how far up they have to be for the ground not to cover them.
    /// </summary>
    public (float Score, float Lift) Room(Vector3 at, float wide, float tall)
    {
        var score = 1f;
        float high = 0, low = 0;
        var r = Math.Max(0.45f, wide * 0.85f);
        if (hit(at + new Vector3(0, 0.6f, 0), Up, Math.Max(1.2f, tall * 0.95f)) != null) return (0, 0);
        for (var i = 0; i < 8; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.PI / 4);
            var way = new Vector3(sin, 0, cos);
            // the ground out at their edges
            if (Height(at + way * r, 1.2f + r, 1.2f + r) is not { } y) { score -= 0.2f; continue; }
            high = Math.Max(high, y - at.Y);
            low = Math.Min(low, y - at.Y);
            // and nothing standing where they do, low down and further up. Some space around that is better.
            // Looked for along the slope, or the slope itself would be in the way
            var along = Vector3.Normalize(way * r + new Vector3(0, y - at.Y, 0));
            foreach (var up in tall > 2.5f ? new[] { 0.7f, Math.Min(tall * 0.6f, 4) } : [0.8f])
                if (hit(at + new Vector3(0, up, 0), along, r + 0.9f) is { } d)
                {
                    if (d < r + 0.15f) return (0, 0);
                    score -= 0.04f;
                }
        }
        if (high > 0.35f + r * 0.6f || low < -0.6f - r * 0.75f) return (0, 0);
        return (Math.Max(0.05f, score - (high - low) / (r + 0.6f) * 0.5f), Math.Clamp(high * 0.45f, 0, 0.5f));
    }

    public readonly record struct Body(float Wide, float Tall);

    /// <summary>
    /// Everybody's place. You stay where you are and the whole line turns about you, and draws in if it has to, until there's room
    /// for all of it: the way you were facing if that will do, or else the most open way there is. Anyone who still doesn't fit is
    /// put in the nearest place that takes them.
    /// </summary>
    /// <param name="spots">Where they'd stand for a way to face and how close, the ones who matter most first.</param>
    public (Vector3 Way, Vector3?[] At) Choose(Vector3 me, Vector3 way, Func<Vector3, float, Vector3[]> spots, Body[] who, bool turn)
    {
        (float Score, Vector3 Way, float Near) best = (-1, way, 1);
        Vector3?[]? found = null;
        foreach (var near in new[] { 1f, 0.82f, 0.66f })
        {
            foreach (var by in turn ? new[] { 0f, 0.35f, -0.35f, 0.75f, -0.75f, 1.2f, -1.2f, 1.7f, -1.7f, 2.3f, -2.3f, 3.14f } : [0f])
            {
                var to = Vector3.Normalize(Vector3.Transform(way, Quaternion.CreateFromAxisAngle(Up, by)));
                var want = spots(to, near);
                var at = new Vector3?[who.Length];
                var score = 0f;
                for (var i = 0; i < who.Length; i++)
                {
                    if (Walk(me, want[i]) is not { } p) continue;
                    var (fits, lift) = Room(p, who[i].Wide, who[i].Tall);
                    if (fits <= 0) continue;
                    at[i] = p with { Y = p.Y + lift };
                    score += 0.6f + 0.4f * fits;
                }
                score /= Math.Max(1, who.Length);
                // looking back at you there should be some space behind you too, for the camera
                if (hit(me + new Vector3(0, 1.4f, 0), -to, 4) is { } back) score -= 0.03f * (4 - back);
                var worth = score - Math.Abs(by) * 0.035f - (1 - near) * 0.25f;
                if (worth <= best.Score) continue;
                best = (worth, to, near);
                found = at;
                if (by == 0 && near == 1 && score > 0.93f) goto done;
            }
            if (best.Score > 0.8f) break;            // no need to crowd together
        }
        done:
        found ??= new Vector3?[who.Length];
        var places = spots(best.Way, best.Near);
        for (var i = 0; i < who.Length; i++) found[i] ??= Beside(me, best.Way, places[i], who, i, found);
        return (best.Way, found);
    }

    /// <summary>The nearest place to one that's no good, on the same side of you and clear of everyone who has theirs.</summary>
    private Vector3? Beside(Vector3 me, Vector3 way, Vector3 want, Body[] who, int which, Vector3?[] taken)
    {
        (float Score, Vector3 At)? best = null;
        var ahead = Vector3.Dot(want - me, way);
        foreach (var size in new[] { 1f, 0.6f })
        {
            foreach (var far in new[] { 1.2f, 2.4f, 3.8f, 5.5f, 7.5f })
                for (var i = 0; i < 10; i++)
                {
                    var (sin, cos) = MathF.SinCos(i * MathF.Tau / 10 + far);
                    var p = want + new Vector3(sin, 0, cos) * far;
                    var out_ = Vector3.Dot(p - me, way);
                    if (ahead > 2 ? out_ < 2.2f + who[which].Wide : Vector3.Distance(p with { Y = me.Y }, me) < 1.6f) continue;
                    var clear = true;
                    for (var k = 0; k < taken.Length && clear; k++)
                        if (taken[k] is { } t) clear = new Vector2(t.X - p.X, t.Z - p.Z).Length() > (who[k].Wide + who[which].Wide) * size + 0.5f;
                    if (!clear || Walk(me, p) is not { } spot) continue;
                    var (fits, lift) = Room(spot, who[which].Wide * size, who[which].Tall * size);
                    if (fits <= 0) continue;
                    var score = fits - far * 0.08f;
                    if (best == null || score > best.Value.Score) best = (score, spot with { Y = spot.Y + lift });
                }
            if (best != null) return best.Value.At;
        }
        return null;
    }
}
