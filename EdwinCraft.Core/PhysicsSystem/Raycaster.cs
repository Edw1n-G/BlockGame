using EdwinCraft.Core.Terrain.Chunks;
using Silk.NET.Maths;

namespace EdwinCraft.Core.PhysicsSystem;

/// <summary>Traverses voxel cells to find the first non-air block along a ray.</summary>
public class Raycaster
{
    private readonly ChunkProvider _chunkProvider;
    // Rays pass through fluids (water, lava) so blocks under them can be edited. Without a registry nothing is skipped.
    private readonly bool[] _fluid;
    private readonly EdwinCraft.Core.Blocks.BlockRegistry? _registry;

    public Raycaster(ChunkProvider chunkProvider, EdwinCraft.Core.Blocks.BlockRegistry? registry = null)
    {
        _chunkProvider = chunkProvider;
        _fluid = registry?.FluidTable ?? [];
        _registry = registry;
    }

    /// <summary>Casts an Amanatides-Woo voxel ray from world coordinates, up to the requested distance.</summary>
    public BlockResult CastBlockRay(Vector3D<float> start, Vector3D<float> direction, float maxDistance)
    {
        direction = Vector3D.Normalize(direction);

        // Floor the start position so negative coordinates select the correct voxel.
        int x = (int)MathF.Floor(start.X);
        int y = (int)MathF.Floor(start.Y);
        int z = (int)MathF.Floor(start.Z);

        int stepX = MathF.Sign(direction.X);
        int stepY = MathF.Sign(direction.Y);
        int stepZ = MathF.Sign(direction.Z);

        // Ray distance needed to cross one voxel along each axis.
        float tDeltaX = stepX != 0 ? MathF.Abs(1.0f / direction.X) : float.PositiveInfinity;
        float tDeltaY = stepY != 0 ? MathF.Abs(1.0f / direction.Y) : float.PositiveInfinity;
        float tDeltaZ = stepZ != 0 ? MathF.Abs(1.0f / direction.Z) : float.PositiveInfinity;

        // Ray distance to the first voxel boundary on each axis.
        float tMaxX = ComputeTMax(start.X, stepX, tDeltaX);
        float tMaxY = ComputeTMax(start.Y, stepY, tDeltaY);
        float tMaxZ = ComputeTMax(start.Z, stepZ, tDeltaZ);

        Vector3D<int> hitNormal = new Vector3D<int>(0, 0, 0);
        float distanceTravelled = 0.0f;

        while (distanceTravelled <= maxDistance)
        {
            ushort blockId = _chunkProvider.GetBlockAt(x, y, z);

            // Every nonzero block ID except fluids is treated as solid.
            if (blockId != 0 && (blockId >= _fluid.Length || !_fluid[blockId]) && !PassesDoor(x, y, z, blockId, start, direction, maxDistance)
                && MeetsSlab(y, blockId, start.Y, direction.Y, distanceTravelled, MathF.Min(tMaxX, MathF.Min(tMaxY, tMaxZ)), maxDistance, ref hitNormal, out float height))
            {
                return new BlockResult
                {
                    Hit = true, HitPosition = new Vector3D<int>(x, y, z), HitNormal = hitNormal, HitHeight = height
                };
            }

            if (tMaxX < tMaxY)
            {
                if (tMaxX < tMaxZ)
                {
                    x += stepX;
                    distanceTravelled = tMaxX;
                    tMaxX += tDeltaX;
                    hitNormal = new Vector3D<int>(-stepX, 0, 0);
                }
                else
                {
                    z += stepZ;
                    distanceTravelled = tMaxZ;
                    tMaxZ += tDeltaZ;
                    hitNormal = new Vector3D<int>(0, 0, -stepZ);
                }
            }
            else
            {
                if (tMaxY < tMaxZ)
                {
                    y += stepY;
                    distanceTravelled = tMaxY;
                    tMaxY += tDeltaY;
                    hitNormal = new Vector3D<int>(0, -stepY, 0);
                }
                else
                {
                    z += stepZ;
                    distanceTravelled = tMaxZ;
                    tMaxZ += tDeltaZ;
                    hitNormal = new Vector3D<int>(0, 0, -stepZ);
                }
            }
        }

        return new BlockResult { Hit = false };
    }

    // Whether the ray meets the block's body between entering its cell and leaving it. A slab fills only half of the cell:
    // the ray may come in through the empty half and go on, or land on the slab's inner side.
    private bool MeetsSlab(int y, ushort block, float startY, float directionY, float enter, float leave, float maxDistance,
        ref Vector3D<int> normal, out float height)
    {
        height = Math.Clamp(startY + directionY * enter - y, 0, 1);
        var half = _registry?.SlabHalfOf(block) ?? Blocks.SlabHalf.None;
        if (half == Blocks.SlabHalf.None) return true;
        float low = Blocks.Slab.Low(half), high = Blocks.Slab.High(half);
        if (height >= low && height <= high) return true;
        float side = height < low ? low : high, distance = (y + side - startY) / directionY;
        // Behind the ray, level with it, or beyond this cell.
        if (!(distance >= enter && distance <= MathF.Min(leave, maxDistance))) return false;
        height = side;
        normal = new Vector3D<int>(0, -MathF.Sign(directionY), 0);
        return true;
    }

    // Through an open door and beside a leaf the ray goes on.
    private bool PassesDoor(int x, int y, int z, ushort block, Vector3D<float> start, Vector3D<float> direction, float distance) =>
        _registry?.IsDoor(block) == true && EdwinCraft.Core.Blocks.Door.At(x, y, z, _chunkProvider.GetBlockAt, _registry) is { } door
        && !EdwinCraft.Core.Blocks.Door.Hits(door.Box, new(start.X, start.Y, start.Z), new(direction.X, direction.Y, direction.Z), distance);

    /// <summary>Computes the ray distance to the first voxel boundary on one axis.</summary>
    float ComputeTMax(float startCoord, int step, float tDelta)
    {
        if (step == 0) return float.PositiveInfinity;

        float floorVal = MathF.Floor(startCoord);
        float frac = startCoord - floorVal;

        if (step > 0)
            return (floorVal + 1.0f - startCoord) * tDelta;

        // On a boundary moving in the negative direction the ray leaves the current cell at once
        // (distance 0). Counting a full cell here made every hit one block farther than it is.
        return frac * tDelta;
    }
}
