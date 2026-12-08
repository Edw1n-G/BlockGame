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
            if (!HasSolidVoxel(densityField.AsSpan(0, densityCount))) return new ChunkData(coord);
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

                            if (globalY > 80 && isTopSolidBlock)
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
                    }
                }
            }
        }
        finally
        {
            // No clearing needed: every value is overwritten before the next read.
            ArrayPool<float>.Shared.Return(densityField);
        }

        return new ChunkData(coord, chunkBlocks);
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
