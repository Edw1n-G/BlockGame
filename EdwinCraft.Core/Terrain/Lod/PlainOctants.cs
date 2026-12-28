using System.Runtime.Intrinsics;
using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Lod;

/// <summary>
/// Which children of a far chunk are nothing but air or nothing but rock, as far as the chunk's own density samples
/// tell. A third of all far chunks are, and need no noise of their own, which is nearly all the work of making them.
/// </summary>
/// <param name="Air">One bit for every child without ground.</param>
/// <param name="Rock">One bit for every child without air. Pockets of dirt in it are not known; nobody sees them.</param>
public readonly record struct PlainOctants(byte Air, byte Rock)
{
    /// <summary>True: only rock, false: only air, null: unknown.</summary>
    public bool? Of(ChunkCoord child)
    {
        int bit = 1 << Index(child.X & 1, child.Y & 1, child.Z & 1);
        return (Rock & bit) != 0 ? true : (Air & bit) != 0 ? false : null;
    }

    private static int Index(int x, int y, int z) => x | y << 1 | z << 2;

    /// <summary>
    /// Reads a field (x + y * sizeX + z * sizeX * sizeY) that starts one sample before the chunk. A child counts as plain
    /// when all samples in and just around it lie on one side of the surface, by more than the density changes from one
    /// to the next. The child's own samples lie halfway between these.
    /// </summary>
    public static PlainOctants From(ReadOnlySpan<float> field, int sizeX, int sizeY, int sizeZ)
    {
        int air = 0, rock = 0;
        for (int child = 0; child < 8; child++)
        {
            int x0 = (child & 1) * 8, y0 = (child >> 1 & 1) * 8, z0 = (child >> 2) * 8;
            if (IsPlain(field, sizeX, sizeY, x0, y0, z0, Math.Min(x0 + 11, sizeX), Math.Min(y0 + 11, sizeY), Math.Min(z0 + 11, sizeZ)) is not { } solid) continue;
            if (solid) rock |= 1 << child; else air |= 1 << child;
        }
        return new((byte)air, (byte)rock);
    }

    private static bool? IsPlain(ReadOnlySpan<float> field, int sizeX, int sizeY, int x0, int y0, int z0, int x1, int y1, int z1)
    {
        int plane = sizeX * sizeY, tail = x1 - Vector256<float>.Count - x0;
        bool solid = field[x0 + y0 * sizeX + z0 * plane] < 0;
        // Flipped to the side that should be positive, so one comparison finds the others and what is no number.
        var flip = Vector256.Create(solid ? -0f : 0f);
        Vector256<float> nearest = Vector256.Create(float.MaxValue), change = Vector256<float>.Zero;
        for (int z = z0; z < z1; z++)
        for (int y = y0; y < y1; y++)
        {
            int row = x0 + y * sizeX + z * plane;
            // A row is a little longer than a vector: two that overlap.
            for (int i = row; ; i = row + tail)
            {
                var d = Vector256.Create(field[i..]);
                var side = d ^ flip;
                if (!Vector256.LessThanAll(side, Vector256.Create(float.PositiveInfinity)) ||
                    !(solid ? Vector256.GreaterThanAll(side, Vector256<float>.Zero) : Vector256.GreaterThanOrEqualAll(side, Vector256<float>.Zero))) return null;
                nearest = Vector256.MinNative(nearest, side);
                if (i > row) change = Vector256.MaxNative(change, Vector256.Abs(d - Vector256.Create(field[(i - 1)..])));
                else change = Vector256.MaxNative(change, Vector256.Abs(d - Vector256.Create(field[(i + 1)..])));
                if (y > y0) change = Vector256.MaxNative(change, Vector256.Abs(d - Vector256.Create(field[(i - sizeX)..])));
                if (z > z0) change = Vector256.MaxNative(change, Vector256.Abs(d - Vector256.Create(field[(i - plane)..])));
                if (i > row) break;
            }
        }
        float least = float.MaxValue, most = 0;
        for (int i = 0; i < Vector256<float>.Count; i++) (least, most) = (MathF.Min(least, nearest[i]), MathF.Max(most, change[i]));
        return least > most ? solid : null;
    }
}
