using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Terrain.Generation.Noise;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Meshing;
using System.Buffers;

namespace EdwinCraft.Core.Terrain.Generation;

/// <summary>Builds CPU-side chunk data from 3D density grids on worker threads.</summary>
public class TerrainGenerator
{
    private readonly NoiseCalculator _noiseCalculator;
    private readonly IWorldSettings _settings;
    private readonly ushort _dirtId;
    private readonly ushort _grassId;
    private readonly ushort _stoneId;
    private readonly ushort _snowId;
    private readonly ushort _sandId;
    // Zero when the registry has no tree blocks (headless fallback registry).
    private readonly ushort _logId;
    private readonly ushort _leavesId;
    private readonly ushort _waterId;
    // Zero when lava is off for this world or the content has no lava role.
    private readonly ushort _lavaId;
    // Zero when the content has no cactus block.
    private readonly ushort _cactusId;
    private readonly BlockRegistry _registry;
    // Ore veins from the block files; empty when ores are off for this world.
    private readonly IReadOnlyList<OreVein> _ores = [];
    // By block ID: whether caves may carve it (stone, dirt and ores).
    private readonly bool[] _carvable;

    /// <summary>Air below this world Y fills with water (seas, lakes and flooded caves).</summary>
    public const int SeaLevel = 0;
    /// <summary>Cave cells carved below this world Y fill with lava instead of water or air.</summary>
    public const int LavaLevel = -48;
    /// <summary>Top blocks above this world height are snow, and precipitation above it falls as snow.</summary>
    public const int SnowLine = 80;
    /// <summary>Top blocks from this many blocks below sea level up to <see cref="BeachHeight"/> above it are sand
    /// (beaches and shallow sea floors); deeper sea floors stay dirt.</summary>
    public const int BeachDepth = 6;
    public const int BeachHeight = 1;
    
    public TerrainGenerator(
        NoiseCalculator noiseCalculator,
        IWorldSettings settings,
        BlockRegistry registry)
    {
        _noiseCalculator = noiseCalculator ?? throw new ArgumentNullException(nameof(noiseCalculator));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
        // Blocks come from roles.json (BlockRoles); optional roles that are missing switch their feature off.
        _dirtId = registry.RequireRoleBlock(BlockRoles.Dirt);
        _grassId = registry.RequireRoleBlock(BlockRoles.Grass);
        _stoneId = registry.RequireRoleBlock(BlockRoles.Stone);
        _snowId = registry.RequireRoleBlock(BlockRoles.Snow);
        _sandId = registry.GetRoleBlock(BlockRoles.Sand);
        _logId = registry.GetRoleBlock(BlockRoles.Log);
        _leavesId = registry.GetRoleBlock(BlockRoles.Leaves);
        _cactusId = registry.GetRoleBlock(BlockRoles.Cactus);
        if (_settings.Water) _waterId = registry.GetRoleBlock(BlockRoles.Water);
        if (_settings.Ores) _ores = registry.Ores;
        if (_settings.Lava) _lavaId = registry.GetRoleBlock(BlockRoles.Lava);
        _carvable = new bool[Math.Max(registry.BlockCount, Math.Max(_stoneId, _dirtId) + 1)];
        _carvable[_stoneId] = _carvable[_dirtId] = true;
        foreach (var ore in _ores) _carvable[ore.BlockId] = true;
    }
    
    /// <summary>Whether a top block at this height is beach sand rather than grass or sea-floor dirt.</summary>
    public static bool IsBeach(int globalY) => globalY >= SeaLevel - BeachDepth && globalY <= SeaLevel + BeachHeight;

    /// <summary>Generates blocks for a chunk, returning air outside the configured map bounds.</summary>
    public ChunkData GenerateChunk(ChunkCoord coord)
    {
        int mapSize = _settings.MapSize;
        // A wrap-around world has no outside: coordinates are canonical and the map repeats.
        if (!WorldWrap.Enabled && (Math.Abs(coord.X) > mapSize || Math.Abs(coord.Z) > mapSize))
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
            FillDensity(densityField.AsSpan(0, densityCount), chunkStartX, chunkStartY, chunkStartZ, stepSize);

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
                    Biome biome = _settings.Biomes ? Biomes.At(_settings.Seed, chunkStartX + x * stepSize, chunkStartZ + z * stepSize) : Biome.Meadow;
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

                            if (isTopSolidBlock && biome == Biome.Snowy && globalY >= SeaLevel)
                            {
                                chunkBlocks[blockIndex] = _snowId;
                            }
                            else if (isTopSolidBlock && _sandId != 0 && _waterId != 0 && IsBeach(globalY))
                            {
                                chunkBlocks[blockIndex] = _sandId;
                            }
                            else if (isTopSolidBlock && belowSea && globalY < SeaLevel - 1)
                            {
                                // Sea and lake floors are dirt rather than grass.
                                chunkBlocks[blockIndex] = _dirtId;
                            }
                            else if (globalY > SnowLine && isTopSolidBlock)
                            {
                                chunkBlocks[blockIndex] = _snowId;
                            }
                            else if (isTopSolidBlock)
                            {
                                chunkBlocks[blockIndex] = biome == Biome.Desert && _sandId != 0 ? _sandId : _grassId;
                            }
                            else if (isNearSurface)
                            {
                                chunkBlocks[blockIndex] = biome == Biome.Desert && _sandId != 0 ? _sandId : _dirtId;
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

        // Ores before caves, so tunnels cut through veins and show them in their walls. Only full-resolution chunks
        // get ores: far LOD chunks are too coarse to show a vein.
        if (coord.LodLevel == 0 && _ores.Count > 0)
            OrePlacer.Place(chunkBlocks, _ores, _stoneId, _settings.Seed, coord.X, coord.Y, coord.Z);

        if (_settings.Caves)
            CarveCaves(chunkBlocks, chunkStartX, chunkStartY, chunkStartZ, stepSize);

        if (coord.LodLevel == 0 && _settings.Trees && _logId != 0 && _leavesId != 0)
            PlaceTrees(chunkBlocks, chunkStartX, chunkStartY, chunkStartZ);

        return new ChunkData(coord, chunkBlocks);
    }

    /// <summary>
    /// Generates a smooth far-terrain chunk: samples the density on the chunk's grid points -1..16 (one point beyond
    /// each face, see <see cref="SurfaceNets"/>) and builds its surface, plus a flat water surface at sea level in the
    /// chunk just below it. Surface materials follow the block rules by height, biome and slope: steep faces are stone,
    /// slopes dirt, and tops grass, sand or snow like the blocky terrain. No caves or trees (they are too small to see).
    /// </summary>
    public ChunkData GenerateSmoothChunk(ChunkCoord coord)
    {
        if (!WorldWrap.Enabled && (Math.Abs(coord.X) > _settings.MapSize || Math.Abs(coord.Z) > _settings.MapSize))
            return ChunkData.Smooth(coord, null);
        int step = 1 << coord.LodLevel;
        int startX = coord.X * step * 16, startY = coord.Y * step * 16, startZ = coord.Z * step * 16;
        const int n = SurfaceNets.Points;
        float[] field = ArrayPool<float>.Shared.Rent(SurfaceNets.PointCount);
        try
        {
            var density = field.AsSpan(0, SurfaceNets.PointCount);
            FillDensity(density, startX - step, startY - step, startZ - step, step, n, n, n);
            bool water = _waterId != 0 && startY + 16 * step == SeaLevel;
            if (!water && !SurfaceNets.HasSurface(density)) return ChunkData.Smooth(coord, null);

            var words = new List<uint>(1024);
            SurfaceNets.Build(density, words, (center, normal) =>
                SmoothMaterial(startX + center.X * step, startY + center.Y * step, startZ + center.Z * step, normal.Y));
            if (water)
            {
                // Sea level is the chunk's top plane (local y 16): open water wherever a corner there is air.
                ushort waterLayer = _registry.Get(_waterId, BlockDefinitionLoader.Top);
                for (int x = 0; x < 16; x++)
                for (int z = 0; z < 16; z++)
                {
                    bool open = false;
                    for (int c = 0; c < 4 && !open; c++)
                        open = !IsSolid(density[(x + 1 + (c & 1)) + (16 + 1) * n + (z + 1 + (c >> 1)) * n * n]);
                    if (open) SurfaceNets.AddTopQuad(words, x, 16, z, waterLayer, (uint)((x >= 8 ? 4 : 0) | 2 | (z >= 8 ? 1 : 0)));
                }
            }
            return ChunkData.Smooth(coord, words.Count == 0 ? null : words.ToArray());
        }
        finally
        {
            ArrayPool<float>.Shared.Return(field);
        }
    }

    /// <summary>Texture layer of a smooth surface triangle at a world position with the given normal Y.</summary>
    internal ushort SmoothMaterial(float worldX, float worldY, float worldZ, float normalY)
    {
        // Cliffs and overhangs show rock, slopes earth.
        if (normalY < 0.55f) return _registry.Get(_stoneId, BlockDefinitionLoader.Front);
        Biome biome = _settings.Biomes ? Biomes.At(_settings.Seed, (int)MathF.Floor(worldX), (int)MathF.Floor(worldZ)) : Biome.Meadow;
        int y = (int)MathF.Floor(worldY);
        ushort top;
        if (biome == Biome.Snowy && y >= SeaLevel) top = _snowId;
        else if (_sandId != 0 && _waterId != 0 && IsBeach(y)) top = _sandId;
        else if (_waterId != 0 && y < SeaLevel - 1) top = _dirtId;
        else if (y > SnowLine) top = _snowId;
        else if (biome == Biome.Desert && _sandId != 0) top = _sandId;
        else top = normalY < 0.8f ? _dirtId : _grassId;
        return _registry.Get(top, BlockDefinitionLoader.Top);
    }

    /// <summary>
    /// Samples the density grid (16 x 17 x 16, x fastest) of a chunk. On a wrap-around world, chunks in
    /// the band before the +X/+Z border blend towards the terrain that continues on the other side
    /// (<see cref="WorldWrap.BlendWeight"/>): the generator is sampled again one period back and
    /// mixed per column, so the terrain meets the -border side without a seam. Chunks outside the
    /// band cost nothing extra; band chunks cost two (corners four) noise fills.
    /// </summary>
    internal void FillDensity(Span<float> field, int startX, int startY, int startZ, int stepSize,
        int sizeX = 16, int sizeY = 17, int sizeZ = 16)
    {
        int count = sizeX * sizeY * sizeZ;
        _noiseCalculator.FillNoiseValues(field, startX, startY, startZ, sizeX, sizeY, sizeZ, stepSize);
        if (!WorldWrap.Enabled) return;
        int last = (Math.Max(sizeX, sizeZ) - 1) * stepSize;
        bool blendX = WorldWrap.InBlendBand(startX, startX + last);
        bool blendZ = WorldWrap.InBlendBand(startZ, startZ + last);
        if (!blendX && !blendZ) return;

        int period = WorldWrap.PeriodBlocks;
        float[] other = ArrayPool<float>.Shared.Rent(count * 3);
        try
        {
            Span<float> shiftedX = other.AsSpan(0, count), shiftedZ = other.AsSpan(count, count), shiftedXz = other.AsSpan(2 * count, count);
            if (blendX) _noiseCalculator.FillNoiseValues(shiftedX, startX - period, startY, startZ, sizeX, sizeY, sizeZ, stepSize);
            if (blendZ) _noiseCalculator.FillNoiseValues(shiftedZ, startX, startY, startZ - period, sizeX, sizeY, sizeZ, stepSize);
            if (blendX && blendZ) _noiseCalculator.FillNoiseValues(shiftedXz, startX - period, startY, startZ - period, sizeX, sizeY, sizeZ, stepSize);

            for (int x = 0; x < sizeX; x++)
            {
                float wx = blendX ? WorldWrap.BlendWeight(startX + x * stepSize) : 0;
                for (int z = 0; z < sizeZ; z++)
                {
                    float wz = blendZ ? WorldWrap.BlendWeight(startZ + z * stepSize) : 0;
                    if (wx == 0 && wz == 0) continue;
                    float w00 = (1 - wx) * (1 - wz), w10 = wx * (1 - wz), w01 = (1 - wx) * wz, w11 = wx * wz;
                    for (int y = 0; y < sizeY; y++)
                    {
                        int i = x + y * sizeX + z * sizeX * sizeY;
                        float d = w00 * field[i];
                        if (w10 != 0) d += w10 * shiftedX[i];
                        if (w01 != 0) d += w01 * shiftedZ[i];
                        if (w11 != 0) d += w11 * shiftedXz[i];
                        field[i] = d;
                    }
                }
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(other);
        }
    }

    /// <summary>
    /// Carves tunnels (<see cref="CaveCarver"/>) through stone, dirt and ore. Surface blocks (grass, snow
    /// and sea floors) stay, so most caves open only where cliffs cut them. Carved cells below sea
    /// level fill with water, like other underground air, and those below <see cref="LavaLevel"/> with lava.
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
                if (!_carvable[block]) continue;
                // Keep a dirt block that is the top of a sea floor.
                int y = (i >> 4) & 15;
                if (block == _dirtId && y < 15 && blocks[i + 16] == _waterId && _waterId != 0) continue;
                int globalY = chunkStartY + y * stepSize;
                blocks[i] = _lavaId != 0 && globalY < LavaLevel ? _lavaId
                    : _waterId != 0 && globalY < SeaLevel ? _waterId : (ushort)0;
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
    private void PlaceTrees(ushort[] blocks, int chunkStartX, int chunkStartY, int chunkStartZ)
    {
        for (int x = TreeMargin; x < 16 - TreeMargin; x++)
        for (int z = TreeMargin; z < 16 - TreeMargin; z++)
        {
            ulong hash = TreeHash(_settings.Seed, chunkStartX + x, chunkStartZ + z);
            Biome biome = _settings.Biomes ? Biomes.At(_settings.Seed, chunkStartX + x, chunkStartZ + z) : Biome.Meadow;
            int chance = Biomes.TreeChance(biome);
            if (chance == 0 || hash % (ulong)chance != 0) continue;
            bool pine = biome == Biome.Snowy;
            int trunk = pine ? 6 + (int)((hash >> 32) & 1) : 4 + (int)((hash >> 32) & 1);
            // Highest grass (or, in snowy biomes, snow) block whose tree fits below the chunk top.
            ushort ground = biome == Biome.Snowy ? _snowId : _grassId;
            for (int y = 15 - trunk - 1; y >= 0; y--)
            {
                if (blocks[ChunkData.ToIndex(x, y, z)] != ground) continue;
                if (pine ? TryGrowPine(blocks, x, y + 1, z, trunk) : TryGrowTree(blocks, x, y + 1, z, trunk)) break;
            }
        }
        PlaceBushes(blocks, chunkStartX, chunkStartZ);
        PlaceCacti(blocks, chunkStartX, chunkStartY, chunkStartZ);
    }

    // One desert column in CactusChance gets a cactus attempt.
    internal const int CactusChance = 60;

    /// <summary>
    /// Cacti in deserts: a column of 2-4 cactus blocks on the highest sand of a column, with air above the sand
    /// at or above sea level (so none under water, even in a world without water). They stay inside the chunk and never touch another cactus sideways.
    /// </summary>
    private void PlaceCacti(ushort[] blocks, int chunkStartX, int chunkStartY, int chunkStartZ)
    {
        if (_cactusId == 0 || _sandId == 0 || !_settings.Biomes) return;
        for (int x = 1; x < 15; x++)
        for (int z = 1; z < 15; z++)
        {
            ulong hash = TreeHash(_settings.Seed, chunkStartX + x, chunkStartZ + z);
            if ((hash >> 48) % CactusChance != 0) continue;
            if (Biomes.At(_settings.Seed, chunkStartX + x, chunkStartZ + z) != Biome.Desert) continue;
            int height = 2 + (int)((hash >> 16) % 3);
            for (int y = 14; y >= 0; y--)
            {
                ushort ground = blocks[ChunkData.ToIndex(x, y, z)];
                if (ground == 0) continue;
                if (ground != _sandId || y + height > 15 || chunkStartY + y < SeaLevel) break;
                bool clear = true;
                for (int h = 1; h <= height && clear; h++)
                {
                    clear = blocks[ChunkData.ToIndex(x, y + h, z)] == 0
                        && blocks[ChunkData.ToIndex(x + 1, y + h, z)] != _cactusId && blocks[ChunkData.ToIndex(x - 1, y + h, z)] != _cactusId
                        && blocks[ChunkData.ToIndex(x, y + h, z + 1)] != _cactusId && blocks[ChunkData.ToIndex(x, y + h, z - 1)] != _cactusId;
                }
                if (clear)
                    for (int h = 1; h <= height; h++) blocks[ChunkData.ToIndex(x, y + h, z)] = _cactusId;
                break;
            }
        }
    }

    // One column in BushChance gets a bush attempt (independent of the tree roll).
    internal const int BushChance = 40;
    internal static bool IsBushColumn(ulong hash) => (hash >> 40) % BushChance == 0;

    /// <summary>
    /// Bushes: one leaves block on the highest grass of a column, sometimes with a second one
    /// next to it. They stay inside the chunk and only fill air, so trees keep their canopies.
    /// </summary>
    private void PlaceBushes(ushort[] blocks, int chunkStartX, int chunkStartZ)
    {
        for (int x = 1; x < 15; x++)
        for (int z = 1; z < 15; z++)
        {
            ulong hash = TreeHash(_settings.Seed, chunkStartX + x, chunkStartZ + z);
            int chance = _settings.Biomes ? Biomes.BushChance(Biomes.At(_settings.Seed, chunkStartX + x, chunkStartZ + z)) : BushChance;
            if (chance == 0 || (hash >> 40) % (ulong)chance != 0) continue;
            for (int y = 14; y >= 0; y--)
            {
                ushort ground = blocks[ChunkData.ToIndex(x, y, z)];
                if (ground == 0) continue;
                if (ground != _grassId) break;
                int above = ChunkData.ToIndex(x, y + 1, z);
                if (blocks[above] != 0) break;
                blocks[above] = _leavesId;
                if (((hash >> 20) & 1) == 0) break;
                int nx = ((hash >> 21) & 1) == 0 ? x + 1 : x;
                int nz = nx == x ? z + 1 : z;
                int side = ChunkData.ToIndex(nx, y + 1, nz);
                if (blocks[side] == 0 && blocks[ChunkData.ToIndex(nx, y, nz)] != 0) blocks[side] = _leavesId;
                break;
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

    /// <summary>A narrow pine for snowy biomes: a tall trunk with alternating wide and narrow leaf rings up to a single
    /// leaf on top, all within the tree margin of the chunk.</summary>
    private bool TryGrowPine(ushort[] blocks, int x, int baseY, int z, int trunk)
    {
        int top = baseY + trunk;
        if (top > 15) return false;
        for (int y = baseY; y <= top; y++)
            if (blocks[ChunkData.ToIndex(x, y, z)] != 0) return false;
        for (int y = baseY + 2; y <= top; y++)
        {
            int fromTop = top - y;
            int radius = fromTop == 0 ? 0 : fromTop <= 2 ? 1 : fromTop % 2 == 1 ? 2 : 1;
            for (int dx = -radius; dx <= radius; dx++)
            for (int dz = -radius; dz <= radius; dz++)
            {
                // Round the wide rings, and make the ring just below the tip a plus.
                if (radius == 2 && Math.Abs(dx) == 2 && Math.Abs(dz) == 2) continue;
                if (fromTop == 1 && dx != 0 && dz != 0) continue;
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
