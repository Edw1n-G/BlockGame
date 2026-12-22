using System.Numerics;
using EdwinCraft.Core.PhysicsSystem;

namespace EdwinCraft.Core.Blocks;

/// <summary>
/// One door in the world: its lowest block and how its leaf hangs. It lies across the way through the gap it stands in,
/// so the walls beside it decide the direction and no block needs to store it.
/// </summary>
/// <param name="Height">1 or 2 blocks; 1 only when the other half is gone.</param>
/// <param name="AlongX">Whether the closed leaf reaches from one X side of the cell to the other (else along Z).</param>
/// <param name="HingeHigh">Whether it hangs on the side with the higher coordinate, like the second half of a double door.</param>
public readonly record struct Door(int X, int Y, int Z, int Height, bool AlongX, bool HingeHigh, bool Open)
{
    /// <summary>How thick a leaf is.</summary>
    public const float Thickness = 3 / 16f;

    /// <summary>Where the leaf turns, at floor height.</summary>
    public Vector3 Hinge => new(X + (AlongX ? HingeHigh ? 1 : 0 : 0.5f), Y, Z + (AlongX ? 0.5f : HingeHigh ? 1 : 0));

    /// <summary>
    /// Turn of the leaf around the Y axis (a leaf along +X turns to -Z for a positive angle), for
    /// <paramref name="swing"/> from 0 (closed) to 1 (open).
    /// </summary>
    public float Angle(float swing)
    {
        const float quarter = MathF.PI / 2;
        float closed = AlongX ? HingeHigh ? -2 * quarter : 0 : HingeHigh ? quarter : -quarter;
        return closed + ((AlongX ? -quarter : 0) - closed) * swing;
    }

    /// <summary>The part of the leaf inside the door's own cells.</summary>
    public AABB Box
    {
        get
        {
            const float half = Thickness / 2;
            var box = new AABB { MinX = X, MinY = Y, MinZ = Z, MaxX = X + 1, MaxY = Y + Height, MaxZ = Z + 1 };
            var hinge = Hinge;
            // Closed it lies on the middle line; open it sticks out from there to the higher side.
            if (AlongX && !Open) (box.MinZ, box.MaxZ) = (hinge.Z - half, hinge.Z + half);
            else if (AlongX) (box.MinX, box.MaxX, box.MinZ) = (Math.Max(X, hinge.X - half), Math.Min(X + 1, hinge.X + half), hinge.Z);
            else if (!Open) (box.MinX, box.MaxX) = (hinge.X - half, hinge.X + half);
            else (box.MinZ, box.MaxZ, box.MinX) = (Math.Max(Z, hinge.Z - half), Math.Min(Z + 1, hinge.Z + half), hinge.X);
            return box;
        }
    }

    /// <summary>The door a block belongs to; null when the block is no door.</summary>
    public static Door? At(int x, int y, int z, Func<int, int, int, ushort> blockAt, BlockRegistry registry)
    {
        ushort block = blockAt(x, y, z);
        if (!registry.IsDoor(block)) return null;
        // Doors on top of each other pair up from the lowest block.
        int below = 0;
        while (below < 64 && registry.IsDoor(blockAt(x, y - below - 1, z))) below++;
        int foot = y - below % 2, height = registry.IsDoor(blockAt(x, foot + 1, z)) ? 2 : 1;

        bool Wall(int wx, int wy, int wz) => blockAt(wx, wy, wz) is var id && (registry.IsSolid(id) || registry.IsDoor(id));
        int alongX = 0, alongZ = 0;
        for (int h = 0; h < height; h++)
        {
            alongX += (Wall(x - 1, foot + h, z) ? 1 : 0) + (Wall(x + 1, foot + h, z) ? 1 : 0);
            alongZ += (Wall(x, foot + h, z - 1) ? 1 : 0) + (Wall(x, foot + h, z + 1) ? 1 : 0);
        }
        bool isAlongX = alongX >= alongZ;
        var (dx, dz) = isAlongX ? (1, 0) : (0, 1);
        bool hingeHigh = registry.IsDoor(blockAt(x - dx, foot, z - dz)) && !registry.IsDoor(blockAt(x + dx, foot, z + dz));
        return new Door(x, foot, z, height, isAlongX, hingeHigh, !registry.IsSolid(blockAt(x, foot, z)));
    }

    /// <summary>Whether a ray hits a box within a distance.</summary>
    public static bool Hits(in AABB box, Vector3 start, Vector3 direction, float distance)
    {
        float near = 0, far = distance;
        return Slab(box.MinX, box.MaxX, start.X, direction.X, ref near, ref far)
            && Slab(box.MinY, box.MaxY, start.Y, direction.Y, ref near, ref far)
            && Slab(box.MinZ, box.MaxZ, start.Z, direction.Z, ref near, ref far);

        static bool Slab(float low, float high, float from, float along, ref float near, ref float far)
        {
            if (MathF.Abs(along) < 1e-8f) return from >= low && from <= high;
            float a = (low - from) / along, b = (high - from) / along;
            near = MathF.Max(near, MathF.Min(a, b));
            far = MathF.Min(far, MathF.Max(a, b));
            return near <= far;
        }
    }
}
