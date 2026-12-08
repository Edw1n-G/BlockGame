using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Terrain.Generation.Noise;
using EdwinCraft.Core.Settings;
using System.Buffers;

namespace EdwinCraft.Core.Terrain.Generation;

/// <summary>Builds CPU-side chunk data from 3D density grids on worker threads.</summary>
public class TerrainGenerator
{
    private readonly NoiseCalculator _noiseCalculator;
    private readonly GameSettings _settings;
    private readonly ushort _dirtId;
    private readonly ushort _grassId;
    private readonly ushort _stoneId;
    private readonly ushort _snowId;
    // Zero when the registry has no tree blocks (headless fallback registry).
    private readonly ushort _logId;
    private readonly ushort _leavesId;
    private readonly ushort _waterId;

    /// <summary>Air below this world Y fills with water (seas, lakes and flooded caves).</summary>
    public const int SeaLevel = 0;
    
    public TerrainGenerator(
        NoiseCalculator? noiseCalculator = null,
        GameSettings? settings = null,
        BlockRegistry? blockRegistry = null)
    {
        _noiseCalculator = noiseCalculator ?? EngineContext.Current?.NoiseCalculator ?? NoiseCalculator.Instance;
        _settings = settings ?? EngineContext.Current?.Settings ?? GameSettings.Current;

        BlockRegistry registry = blockRegistry ?? EngineContext.Current?.BlockRegistry ?? BlockDefinitionLoader.Current;
        _dirtId = registry.GetBlockId("core:dirt");
        _grassId = registry.GetBlockId("core:grass");
        _stoneId = registry.GetBlockId("core:stone");
        _snowId = registry.GetBlockId("core:snow");
        registry.TryGetBlockId("core:tree_log", out _logId);
        registry.TryGetBlockId("core:tree_leaves", out _leavesId);
        if (_settings.Water) registry.TryGetBlockId("core:water", out _waterId);
    }
    
    /// <summary>Generates blocks for a chunk, returning air outside the configured map bounds.</summary>
    public ChunkData GenerateChunk(ChunkCoord coord)
    {
        int mapSize = _settings.MapSize;
        if (Math.Abs(coord.X) > mapSize || Math.Abs(coord.Z) > mapSize)
        {
            return new ChunkData(coord); // Air chunks outside the map keep border neighbors available for meshing.
        }

        int stepSize = (1 << coord.LodLevel); // lod0 -> 1, lod1 -> 2, lod2 -> 4, lod3 -> 8,lod4 -> 16
        int chunkStartX = coord.X * stepSize * 16;
        int chunkStartY = coord.Y * stepSize * 16;
        int chunkStartZ = coord.Z * stepSize * 16;
        int chunkTopY = chunkStartY + stepSize - 1;

        ushort[] chunkBlocks;
        
        // Sample one extra Y plane to identify surface blocks.
        const int noiseSizeX = 16;
        const int noiseSizeY = 17;
        const int noiseSizeZ = 16;
        const int densityCount = noiseSizeX * noiseSizeY * noiseSizeZ;
        float[] densityField = ArrayPool<float>.Shared.Rent(densityCount);
        try
        {
            _noiseCalculator.FillNoiseValues(
                densityField.AsSpan(0, densityCount),
                chunkStartX,
                chunkStartY,
                chunkStartZ,
                noiseSizeX,
                noiseSizeY,
                noiseSizeZ,
                stepSize);

            // Ignore the extra Y plane: it is sampled only for surface detection.
            // Exit as soon as a solid voxel is found, keeping the usual nonempty
            // generation loop free of a per-voxel allocation check.
            bool belowSea = _waterId != 0 && chunkStartY < SeaLevel;
            if (!HasSolidVoxel(densityField.AsSpan(0, densityCount)))
            {
                if (!belowSea) return new ChunkData(coord);
                // All air: fill the part below sea level with water.
                chunkBlocks = new ushort[ChunkData.BlockCount];
                for (int x = 0; x < 16; x++) for (int y = 0; y < 16; y++) for (int z = 0; z < 16; z++)
                    if (chunkStartY + y * stepSize < SeaLevel) chunkBlocks[ChunkData.ToIndex(x, y, z)] = _waterId;
                return new ChunkData(coord, chunkBlocks);
            }
            chunkBlocks = new ushort[ChunkData.BlockCount];

            for (byte x = 0; x < 16; x++)
            {
                for (byte z = 0; z < 16; z++)
                {
                    for (byte y = 0; y < 16; y++)
                    {
                        int globalY = chunkStartY + y * stepSize;

                        int blockIndex = x * 256 + y * 16 + z;

                        int densityIndex = x + y * noiseSizeX + z * noiseSizeX * noiseSizeY;
                        int aboveIndex = densityIndex + noiseSizeX;

                        float density = densityField[densityIndex];
                        float densityAbove = densityField[aboveIndex];

                        if (IsSolid(density))
                        {
                            bool isTopSolidBlock = !IsSolid(densityAbove);
                            bool isNearSurface = isTopSolidBlock || IsNearSurface(density, densityAbove, stepSize);

                            if (isTopSolidBlock && belowSea && globalY < SeaLevel - 1)
                            {
                                // Sea and lake floors are dirt rather than grass.
                                chunkBlocks[blockIndex] = _dirtId;
                            }
                            else if (globalY > 80 && isTopSolidBlock)
                            {
                                chunkBlocks[blockIndex] = _snowId;
                            }
                            else if (isTopSolidBlock)
                            {
                                chunkBlocks[blockIndex] = _grassId;
                            }
                            else if (isNearSurface)
                            {
                                chunkBlocks[blockIndex] = _dirtId;
                            }
                            else
                            {
                                chunkBlocks[blockIndex] = _stoneId;
                            }
                        }
                        else if (belowSea && globalY < SeaLevel)
                        {
                            chunkBlocks[blockIndex] = _waterId;
                        }
                    }
                }
            }
        }
        finally
        {
            // No clearing needed: every value is overwritten before the next read.
            ArrayPool<float>.Shared.Return(densityField);
        }

        if (_settings.Caves)
            CarveCaves(chunkBlocks, chunkStartX, chunkStartY, chunkStartZ, stepSize);

        if (coord.LodLevel == 0 && _settings.Trees && _logId != 0 && _leavesId != 0)
            PlaceTrees(chunkBlocks, chunkStartX, chunkStartZ);

        return new ChunkData(coord, chunkBlocks);
    }

    /// <summary>
    /// Carves tunnels (<see cref="CaveCarver"/>) through stone and dirt. Surface blocks (grass, snow
    /// and sea floors) stay, so most caves open only where cliffs cut them. Carved cells below sea
    /// level fill with water, like other underground air.
    /// </summary>
    private void CarveCaves(ushort[] blocks, int chunkStartX, int chunkStartY, int chunkStartZ, int stepSize)
    {
        bool[] carve = ArrayPool<bool>.Shared.Rent(ChunkData.BlockCount);
        try
        {
            if (!CaveCarver.Fill(carve.AsSpan(0, ChunkData.BlockCount), _settings.Seed, chunkStartX, chunkStartY, chunkStartZ, stepSize))
                return;
            for (int i = 0; i < ChunkData.BlockCount; i++)
            {
                if (!carve[i]) continue;
                ushort block = blocks[i];
                if (block != _stoneId && block != _dirtId) continue;
                // Keep a dirt block that is the top of a sea floor.
                int y = (i >> 4) & 15;
                if (block == _dirtId && y < 15 && blocks[i + 16] == _waterId && _waterId != 0) continue;
                int globalY = chunkStartY + y * stepSize;
                blocks[i] = _waterId != 0 && globalY < SeaLevel ? _waterId : (ushort)0;
            }
        }
        finally
        {
            ArrayPool<bool>.Shared.Return(carve);
        }
    }

    // One column in TreeChance gets a tree attempt.
    internal const int TreeChance = 48;
    private const int TreeMargin = 2;

    /// <summary>
    /// Grows small trees on grass. Each tree must fit inside this chunk (trunk 4-5 blocks, leaf
    /// radius 2), so generation stays independent per chunk; columns near chunk edges and
    /// surfaces near the chunk top get no trees. Placement is a pure function of seed and position.
    /// </summary>
    private void PlaceTrees(ushort[] blocks, int chunkStartX, int chunkStartZ)
    {
        for (int x = TreeMargin; x < 16 - TreeMargin; x++)
        for (int z = TreeMargin; z < 16 - TreeMargin; z++)
        {
            ulong hash = TreeHash(_settings.Seed, chunkStartX + x, chunkStartZ + z);
            if (hash % TreeChance != 0) continue;
            int trunk = 4 + (int)((hash >> 32) & 1);
            // Highest grass block whose tree fits below the chunk top.
            for (int y = 15 - trunk - 1; y >= 0; y--)
            {
                if (blocks[ChunkData.ToIndex(x, y, z)] != _grassId) continue;
                if (TryGrowTree(blocks, x, y + 1, z, trunk)) break;
            }
        }
    }

    private bool TryGrowTree(ushort[] blocks, int x, int baseY, int z, int trunk)
    {
        for (int y = baseY; y < baseY + trunk; y++)
            if (blocks[ChunkData.ToIndex(x, y, z)] != 0) return false;
        int top = baseY + trunk;
        for (int y = top - 2; y <= top; y++)
        {
            int radius = y == top ? 1 : 2;
            for (int dx = -radius; dx <= radius; dx++)
            for (int dz = -radius; dz <= radius; dz++)
            {
                // Round the canopy: no corners on wide layers, a plus shape on the top layer.
                if (Math.Abs(dx) == radius && Math.Abs(dz) == radius) continue;
                int index = ChunkData.ToIndex(x + dx, y, z + dz);
                if (blocks[index] == 0) blocks[index] = _leavesId;
            }
        }
        for (int y = baseY; y < top; y++) blocks[ChunkData.ToIndex(x, y, z)] = _logId;
        return true;
    }

    internal static ulong TreeHash(int seed, int x, int z)
    {
        // SplitMix64 finalizer over the packed inputs: stable across runs and platforms.
        ulong v = (ulong)(uint)seed * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)x << 32 ^ (uint)z;
        v ^= v >> 30; v *= 0xBF58476D1CE4E5B9UL;
        v ^= v >> 27; v *= 0x94D049BB133111EBUL;
        return v ^ (v >> 31);
    }

    // Density layout is x + y * 16 + z * 16 * 17, including one halo Y plane.
    internal static bool HasSolidVoxel(ReadOnlySpan<float> densityField)
    {
        for (int z = 0; z < 16; z++)
        {
            int start = z * 16 * 17;
            for (int i = start; i < start + ChunkData.ChunkArea; i++)
                if (IsSolid(densityField[i])) return true;
        }
        return false;
    }

    // Solid space is negative, matching the FastNoise2 node editor's terrain preview.
    // NaN compares false and is treated as air.
    internal static bool IsSolid(float density) => density < 0;

    // Estimates the distance to the surface above by extrapolating the vertical density
    // gradient, so the dirt layer depth stays in blocks regardless of the node tree's scale.
    // Without an upward-increasing gradient (overhang interiors) the voxel is treated as deep.
    internal static bool IsNearSurface(float density, float densityAbove, int stepSize)
    {
        float gradient = densityAbove - density;
        return gradient > 0 && -density * stepSize <= SurfaceDepthBlocks * gradient;
    }

    private const float SurfaceDepthBlocks = 4;
    
}
