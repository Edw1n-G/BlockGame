using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain.Lod;

/// <summary>
/// Which children of a far chunk are nothing but air or nothing but rock, as far as the chunk's own density samples
/// tell. A third of all far chunks are, and need no noise of their own, which is nearly all the work of making them.
/// </summary>
/// <param name="Air">One bit for every child without ground.</param>
/// <param name="Rock">One bit for every child without air.</param>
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
        int plane = sizeX * sizeY;
        bool solid = field[x0 + y0 * sizeX + z0 * plane] < 0;
        float nearest = float.MaxValue, change = 0;
        for (int z = z0; z < z1; z++)
        for (int y = y0; y < y1; y++)
        for (int x = x0, i = x0 + y * sizeX + z * plane; x < x1; x++, i++)
        {
            float d = field[i];
            if (!float.IsFinite(d) || d < 0 != solid) return null;
            nearest = MathF.Min(nearest, MathF.Abs(d));
            if (x > x0) change = MathF.Max(change, MathF.Abs(d - field[i - 1]));
            if (y > y0) change = MathF.Max(change, MathF.Abs(d - field[i - sizeX]));
            if (z > z0) change = MathF.Max(change, MathF.Abs(d - field[i - plane]));
        }
        return nearest > change ? solid : null;
    }
}
