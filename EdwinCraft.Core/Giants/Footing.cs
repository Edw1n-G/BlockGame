using System.Numerics;

namespace EdwinCraft.Core.Giants;

/// <summary>Finds places for the feet of giants, and tells how much of a body is in blocks.</summary>
/// <param name="trample">Blocks up to this hardness hold no giant: it steps through leaves, crops and glass.</param>
public sealed class Footing(IGiantGround ground, float trample = Footing.Trample)
{
    public const float Trample = 0.4f;

    /// <summary>Whether a cell holds a foot. Unknown ones do not.</summary>
    public bool Holds(int x, int y, int z) => ground.Hardness(x, y, z) is { } hardness && hardness > trample;

    private static int Floor(float value) => (int)MathF.Floor(value);

    /// <summary>
    /// Height of the ground at a place: the top of the first block that holds, from <paramref name="from"/> down by
    /// <paramref name="depth"/>, with a free cell above it. Null when there is none or the world is not loaded there.
    /// </summary>
    public float? Height(float x, float z, float from, float depth)
    {
        int cx = Floor(x), cz = Floor(z), top = Floor(from), bottom = Floor(from - depth);
        bool free = false;
        for (int y = top; y >= bottom; y--)
        {
            if (ground.Hardness(cx, y, cz) is not { } hardness) return null;
            if (hardness <= trample) free = true;
            else if (free) return y + 1;
        }
        return null;
    }

    /// <summary>
    /// The best place for a foot near <paramref name="wanted"/>: flat, within reach of the hip and with the leg clear of
    /// blocks. Null when there is none.
    /// </summary>
    /// <param name="length">How far the hip may be from it.</param>
    /// <param name="search">How far around it looks.</param>
    /// <param name="climb">Highest difference to the height of <paramref name="wanted"/>.</param>
    /// <param name="yields">How far the hip follows a foot that steps down, as a part of the difference in height.</param>
    /// <param name="others">Where the other feet stand.</param>
    public Vector3? Find(Vector3 wanted, Vector3 hip, float length, float search, float size, float climb, float yields = 0, IEnumerable<Vector3>? others = null)
    {
        Vector3[] taken = others?.ToArray() ?? [];
        Vector3? best = null;
        float least = float.MaxValue;
        for (int ring = 0; ring <= 3; ring++)
        {
            int places = ring == 0 ? 1 : 4 + ring * 2;
            for (int i = 0; i < places; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.Tau / places + ring * 0.4f);
                float off = search * ring / 3, x = wanted.X + sin * off, z = wanted.Z + cos * off;
                if (Height(x, z, wanted.Y + climb + 0.01f, climb * 2) is not { } y) continue;
                var place = new Vector3(x, y, z);
                float distance = Vector3.Distance(hip - new Vector3(0, MathF.Max(0, wanted.Y - y) * yields, 0), place);
                if (distance > length) continue;
                float cost = off + MathF.Abs(y - wanted.Y) * 0.35f + Unevenness(place, size) * 1.2f + MathF.Max(0, distance / length - 0.9f) * 8;
                if (ground.IsFluid(Floor(x), Floor(y), Floor(z))) cost += 1.5f;
                if (ground.Burns(Floor(x), Floor(y), Floor(z)) > 0) cost += 20;
                foreach (var other in taken)
                    if (new Vector2(other.X - x, other.Z - z).Length() is var apart && apart < size * 2) cost += (size * 2 - apart) * 3;
                if (cost >= least) continue;
                cost += Blocked(place + new Vector3(0, 0.5f, 0), hip) * 0.8f;
                if (cost >= least) continue;
                (best, least) = (place, cost);
            }
            // Nothing farther away can be better.
            if (least < search * (ring + 1) / 3) break;
        }
        return best;
    }

    // Share of the foot's edge that would hang in the air or be in a block.
    private float Unevenness(Vector3 place, float size)
    {
        int bad = 0;
        for (int i = 0; i < 4; i++)
        {
            float x = place.X + (i < 2 ? size : -size), z = place.Z + (i % 2 == 0 ? size : -size);
            if (!Holds(Floor(x), Floor(place.Y - 0.1f), Floor(z))) bad++;
            if (Holds(Floor(x), Floor(place.Y + 0.1f), Floor(z))) bad++;
        }
        return bad / 4f;
    }

    /// <summary>Points along a line that are in blocks, looked at twice per block.</summary>
    public int Blocked(Vector3 from, Vector3 to)
    {
        int steps = Math.Max(1, (int)(Vector3.Distance(from, to) * 2)), blocked = 0;
        for (int i = 0; i <= steps; i++)
        {
            var p = Vector3.Lerp(from, to, (float)i / steps);
            if (ground.Hardness(Floor(p.X), Floor(p.Y), Floor(p.Z)) > trample) blocked++;
        }
        return blocked;
    }

    /// <summary>Highest ground on the way of a foot, for how far it has to rise.</summary>
    public float Highest(Vector3 from, Vector3 to, float climb)
    {
        float highest = MathF.Max(from.Y, to.Y), start = highest + climb;
        for (int i = 1; i < 6; i++)
        {
            var p = Vector3.Lerp(from, to, i / 6f);
            if (Height(p.X, p.Z, start, climb) is { } y) highest = MathF.Max(highest, y);
        }
        return highest;
    }

    /// <summary>Adds the cells with something in them that a capsule touches; false when part of it is not loaded.</summary>
    public bool Collect(in Capsule capsule, ICollection<(int X, int Y, int Z)> cells)
    {
        bool known = true;
        var low = Vector3.Min(capsule.From, capsule.To) - new Vector3(capsule.Radius);
        var high = Vector3.Max(capsule.From, capsule.To) + new Vector3(capsule.Radius);
        for (int y = Floor(low.Y); y <= Floor(high.Y); y++)
        for (int x = Floor(low.X); x <= Floor(high.X); x++)
        for (int z = Floor(low.Z); z <= Floor(high.Z); z++)
        {
            if (ground.Hardness(x, y, z) is not { } hardness) known &= !capsule.Touches(x, y, z);
            else if (hardness > 0 && capsule.Touches(x, y, z)) cells.Add((x, y, z));
        }
        return known;
    }
}
