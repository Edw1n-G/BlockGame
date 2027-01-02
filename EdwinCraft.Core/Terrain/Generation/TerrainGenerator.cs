using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Terrain.Generation.Noise;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Meshing;
using System.Buffers;

using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Lod;
using EdwinCraft.Core.Terrain.Caverns;
using EdwinCraft.Core.Terrain.Labyrinths;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Terrain.Planet.Deep;
using EdwinCraft.Core.Vegetation;
using EdwinCraft.Core.Terrain.Structures;

namespace EdwinCraft.Core.Terrain.Generation;

/// <summary>Builds CPU-side chunk data from 3D density grids on worker threads.</summary>
public class TerrainGenerator
{
    private readonly NoiseCalculator _noiseCalculator;
    private readonly IWorldSettings _settings;
    private readonly ushort _dirtId;
    private readonly ushort _grassId;
    private readonly ushort _stoneId;
    private readonly ushort _hardRockId;
    private readonly ushort _snowId;
    private readonly ushort _sandId;
    // Zero when the registry has no tree blocks (headless fallback registry).
    private readonly ushort _logId;
    private readonly ushort _leavesId;
    private readonly ushort _waterId;
    private readonly ushort _pathId, _bridgeId, _skyCrystalId;
    // Zero when lava is off for this world or the content has no lava role.
    private readonly ushort _lavaId;
    // Zero when the content has no cactus block.
    private readonly ushort _cactusId;
    private readonly BlockRegistry _registry;
    // Ore veins from the block files; empty when ores are off for this world.
    private readonly IReadOnlyList<OreVein> _ores = [];
    // By biome; null for those whose ground follows from the block roles.
    private readonly BiomeSurface?[] _surfaces;
    private readonly bool _anyLayers;
    private readonly MeshSourcePool _meshSources = new();
    // By block ID: whether caves may carve it (stone, dirt, ores and the rock of biomes).
    private readonly bool[] _carvable;
    // Stone and the coloured layers that stand in its place.
    private readonly bool[] _rocks;
    // The lower half of each block that has one, else 0.
    private readonly ushort[] _halves;
    // Null in a world without a planet, whose ground is the world graph alone.
    private readonly PlanetGround? _ground;

    /// <summary>Which biome lies where, and where it snows.</summary>
    public BiomeMap Biomes { get; }

    // Null when houses are off for this world or the content has none that its blocks can build.
    public StructurePlacement? Structures { get; }

    // Null when caverns are off for this world or the content has none that its blocks can fill.
    public CavernPlacement? Caverns { get; }

    /// <summary>Null in worlds without a planet, where caverns are off, and where the content has none that its blocks can fill.</summary>
    public LabyrinthPlacement? Labyrinths { get; }
    /// <summary>The world far below a planet; null where there is none.</summary>
    internal DeepBlocks? Deep { get; }

    /// <summary>The floating islands of a planet; null in every other world.</summary>
    internal Planet.PlanetIslands? Islands => _ground?.Islands;

    /// <summary>Air below this world Y fills with water (seas, lakes and flooded caves).</summary>
    public const int SeaLevel = 0;
    /// <summary>Cave cells carved below this world Y fill with lava instead of water or air.</summary>
    public const int LavaLevel = -48;
    /// <summary>Top blocks above this world height are snow, and precipitation above it falls as snow; on a planet that depends on the climate (<see cref="BiomeMap.SnowLineAt"/>).</summary>
    public const int SnowLine = 80;
    /// <summary>Top blocks from this many blocks below sea level up to <see cref="BeachHeight"/> above it are sand
    /// (beaches and shallow sea floors); deeper sea floors stay dirt.</summary>
    public const int BeachDepth = 6;
    public const int BeachHeight = 1;
    
    /// <param name="planet">The map the ground follows; null for a world whose ground is the world graph alone.</param>
    public TerrainGenerator(
        NoiseCalculator noiseCalculator,
        IWorldSettings settings,
        BlockRegistry registry,
        PlanetAtlas? planet = null)
    {
        _noiseCalculator = noiseCalculator ?? throw new ArgumentNullException(nameof(noiseCalculator));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
        Biomes = new BiomeMap(settings, planet is not null && settings.Biomes ? new PlanetClimate(planet, Trees()) : null);
        if (planet is not null)
        {
            Current = new PlanetCurrent(planet);
            Meadows = new PlanetMeadows(planet);
            _ground = new PlanetGround(planet, (values, x, y, z, step, sizeX, sizeY, sizeZ) => FillGraph(values, x, y, z, step, sizeX, sizeY, sizeZ), SampleGraph, settings.Structures);
            Planet = planet;
        }
        // Blocks come from roles.json (BlockRoles); optional roles that are missing switch their feature off.
        _dirtId = registry.RequireRoleBlock(BlockRoles.Dirt);
        _grassId = registry.RequireRoleBlock(BlockRoles.Grass);
        _stoneId = registry.RequireRoleBlock(BlockRoles.Stone);
        _hardRockId = registry.GetRoleBlock(BlockRoles.HardRock);
        _snowId = registry.RequireRoleBlock(BlockRoles.Snow);
        _sandId = registry.GetRoleBlock(BlockRoles.Sand);
        _logId = registry.GetRoleBlock(BlockRoles.Log);
        _leavesId = registry.GetRoleBlock(BlockRoles.Leaves);
        _cactusId = registry.GetRoleBlock(BlockRoles.Cactus);
        _pathId = registry.GetRoleBlock(BlockRoles.Path);
        _bridgeId = registry.GetRoleBlock(BlockRoles.Bridge);
        _skyCrystalId = registry.GetRoleBlock(BlockRoles.SkyCrystal);
        if (_settings.Water) _waterId = registry.GetRoleBlock(BlockRoles.Water);
        if (_settings.Ores) _ores = registry.Ores;
        if (_settings.Lava) _lavaId = registry.GetRoleBlock(BlockRoles.Lava);
        _surfaces = BiomeSurface.Resolve(BiomeSurfaceDefinition.Shipped, registry);
        _anyLayers = _settings.Biomes && _surfaces.Any(s => s?.Layers.Length > 0);
        _carvable = new bool[Math.Max(registry.BlockCount, Math.Max(_stoneId, _dirtId) + 1)];
        _carvable[_stoneId] = _carvable[_dirtId] = true;
        foreach (var ore in _ores) _carvable[ore.BlockId] = true;
        foreach (var surface in _surfaces)
            if (surface is not null)
                foreach (ushort rock in surface.Layers.Append(surface.Under))
                    // Loose sand would hang over a tunnel, and holes in ground that is the same block on top would take the plants' footing.
                    if (!registry.Falls(rock) && !surface.IsOnTop(rock)) _carvable[rock] = true;
        _rocks = new bool[_carvable.Length];
        _rocks[_stoneId] = true;
        foreach (var surface in _surfaces) foreach (ushort rock in surface?.Layers ?? []) _rocks[rock] = true;
        _halves = new ushort[registry.BlockCount];
        for (int id = 1; id < _halves.Length; id++)
            if (registry.SlabOf((ushort)id) is { } half) _halves[half.Full] = half.Bottom;
        if (_settings.Structures && Structure.Resolve(StructureDefinition.Shipped, registry) is { Count: > 0 } structures)
            Structures = new StructurePlacement(this, structures, registry.GetRoleBlock(BlockRoles.Path), registry.GetRoleBlock(BlockRoles.Street));
        if (_settings.Caves && _settings.Caverns && Cavern.Resolve(CavernDefinition.Shipped, registry) is { Count: > 0 } caverns)
            Caverns = new CavernPlacement(this, caverns, _stoneId, registry.IsSolid);
        if (planet is not null && _settings.Caves && _settings.Caverns && _waterId != 0) Deep = DeepBlocks.Of(planet, registry, _waterId);
        if (planet is not null && _settings.Caves && _settings.Caverns && Labyrinth.Resolve(LabyrinthDefinition.Shipped, registry) is { Count: > 0 } labyrinths)
            Labyrinths = new LabyrinthPlacement(this, planet, labyrinths, new LabyrinthBlocks(_stoneId, _waterId, registry.GetRoleBlock(BlockRoles.Chest), registry.IsSolid, registry.IsFluid));
    }
    
    private static List<TreeSpecies> Trees() => [.. TreeSpecies.LoadAll().Where(s => s.Layer == TreeLayer.Tree)];

    /// <summary>Whether a top block at this height is beach sand rather than grass or sea-floor dirt.</summary>
    public static bool IsBeach(int globalY) => globalY >= SeaLevel - BeachDepth && globalY <= SeaLevel + BeachHeight;

    /// <summary>Lowest top block that is grass or snow instead of beach sand or sea floor.</summary>
    internal int LowestSoilY => _waterId == 0 ? int.MinValue : _sandId != 0 ? SeaLevel + BeachHeight + 1 : SeaLevel;

    /// <summary>Lowest top block on which plants may grow. A planet has low land behind its beaches, see <see cref="IsShore"/>.</summary>
    internal int LowestPlantY => Biomes.Climate is null || _waterId == 0 ? LowestSoilY : SeaLevel;

    /// <summary>Whether a top block at least <see cref="LowestPlantY"/> high is beach.</summary>
    internal bool IsShore(int x, int y, int z) => y < LowestSoilY && Biomes.Climate?.IsShoreAt(x, z) == true;

    /// <summary>Whether a block column lies on the map (always on a wrap-around world, for canonical coordinates).</summary>
    internal bool IsOnMap(int x, int z) => WorldWrap.Enabled
        ? WorldWrap.Block(x) == x && WorldWrap.Block(z) == z
        : Math.Abs(x >> 4) <= _settings.MapSize && Math.Abs(z >> 4) <= _settings.MapSize;

    internal IWorldSettings Settings => _settings;

    /// <summary>The highest block of ground in a column above the sea; sea level where there is none.</summary>
    public int GroundAt(int x, int z)
    {
        var (lowest, highest) = GroundSpan(x, z);
        int count = Math.Max(0, highest - lowest + 1);
        float[] places = new float[count * 4];
        Span<float> px = places.AsSpan(0, count), py = places.AsSpan(count, count), pz = places.AsSpan(2 * count, count), density = places.AsSpan(3 * count, count);
        px.Fill(x);
        pz.Fill(z);
        for (int i = 0; i < count; i++) py[i] = highest - i;
        SampleDensity(density, px, py, pz);
        for (int i = 0; i < count; i++) if (IsSolid(density[i])) return highest - i;
        return SeaLevel;
    }

    /// <summary>The ground on which players start on a planet: at its starting village, a little inland where that stands on the beach.</summary>
    public (int X, int Y, int Z) StartOn(PlanetAtlas planet)
    {
        const int reach = 12;
        int village = planet.Start ?? planet.Grid.PointAt(0, 0);
        foreach (var (column, row) in from column in Enumerable.Range(-reach, 2 * reach + 1)
                                      from row in Enumerable.Range(-reach, 2 * reach + 1)
                                      orderby column * column + row * row
                                      select (column, row))
        {
            var (x, z) = planet.Grid.Block(planet.Grid.Offset(village, column, row));
            if (GroundAt(x, z) is var ground && ground > SeaLevel + BeachHeight && ground >= WaterAt(x, z) && Structures?.IsBuilt(x, ground + 1, z) != true) return (x, ground, z);
        }
        var (startX, startZ) = planet.Grid.Block(village);
        return (startX, SeaLevel, startZ);
    }

    /// <summary>Up to which height the water of a river or lake stands at a column; <see cref="int.MinValue"/> where there is none.</summary>
    public int WaterAt(int x, int z) => _waterId == 0 ? PlanetWater.None : _ground?.WaterAt(x, z) ?? PlanetWater.None;

    /// <summary>Whether a road or trail of the planet runs over a column, or at most <paramref name="wider"/> blocks beside it.</summary>
    public bool OnPath(int x, int z, float wider = 0) => _pathId != 0 && _ground?.OnPath(x, z, wider) == true;

    /// <summary>How much higher than elsewhere the land around a block lies, in the middle lands of a planet.</summary>
    internal int LiftAt(float x, float z) => _ground?.LiftIn(WorldWrap.Block((int)MathF.Floor(x)), WorldWrap.Block((int)MathF.Floor(z)), 1) ?? 0;

    /// <summary>Whether a column is a cliff of a planet's plateaus, gorges and needles, where nothing grows.</summary>
    internal bool IsCliff(int x, int z) => _ground?.IsCliff(x, z) == true;

    /// <summary>Whether a closed rim of a planet may lie at most <paramref name="reach"/> blocks from a place, seen from above.</summary>
    internal bool MayBeRim(System.Numerics.Vector3 at, float reach) =>
        _ground?.Relief.MayBeRim((int)MathF.Floor(at.X - reach), (int)MathF.Floor(at.Z - reach), (int)MathF.Ceiling(2 * reach)) == true;

    /// <summary>Whether a plant or step at a block would stand in or over the mouth of a cavern or labyrinth, or right beside it.</summary>
    public bool IsMouth(int x, int y, int z) => Caverns?.Blocks(x, y, z, 1) == true || Labyrinths?.Blocks(x, y, z, 1) == true;

    /// <summary>What an untouched chest at a block (canonical coordinates) holds; null when the world has made none there.</summary>
    public IReadOnlyList<(ushort Block, int Count)>? LootAt(int x, int y, int z, ushort chest) => Structures?.LootAt(x, y, z, chest) ?? Labyrinths?.LootAt(x, y, z);

    /// <summary>The map the ground follows; null in a world without one.</summary>
    public PlanetAtlas? Planet { get; }

    /// <summary>Which way the rivers and lakes of the planet move; null in a world without them.</summary>
    public PlanetCurrent? Current { get; }

    /// <summary>How well grass grows on a planet; null in every other world.</summary>
    public PlanetMeadows? Meadows { get; }

    // Caves under a river lie deeper than this.
    private const int DeepestBed = 16;

    /// <summary>What a river or lake carries something with that swims at a place, in blocks per second along X and Z.</summary>
    public Vector2 CurrentAt(Vector3 at)
    {
        if (Current is null || WaterAt((int)MathF.Floor(at.X), (int)MathF.Floor(at.Z)) is not (var water and not PlanetWater.None)) return Vector2.Zero;
        return at.Y > water - DeepestBed ? Current.At(at.X, at.Z) : Vector2.Zero;
    }

    // Highest ground that is searched where the graph alone makes it.
    private const int HighestSearched = 192;

    /// <summary>Between which heights to look for the ground of a column, sea floors left out. The upper end is open air on a planet.</summary>
    internal (int Lowest, int Highest) GroundSpan(int x, int z)
    {
        int lowest = Math.Max(LowestSoilY, SeaLevel);
        if (_ground is null) return (lowest, HighestSearched);
        var span = _ground.SpanAt(x, z);
        return (Math.Max(lowest, span.Lowest), span.Highest + 8);
    }

    /// <summary>Whether a chunk lies completely outside a map that ends (a wrap-around world has no outside).</summary>
    private bool IsOutsideMap(ChunkCoord coord)
    {
        if (WorldWrap.Enabled) return false;
        int mapSize = _settings.MapSize, level = coord.LodLevel;
        return Outside(coord.X) || Outside(coord.Z);
        // LOD0 chunks the node covers: [c << level, (c + 1) << level).
        bool Outside(int c) => c << level > mapSize || ((c + 1) << level) - 1 < -mapSize;
    }

    /// <summary>
    /// Generates blocks for a chunk, returning air outside the configured map bounds. Far chunks (LOD 1 and up) also
    /// sample the cells around them, so they mesh without waiting for neighbors (<see cref="ChunkData.BorderAir"/>).
    /// <paramref name="edits"/> tells where LOD0 chunks were edited; far chunks up to <see cref="LodMipper.MaxEditLevel"/> mip those in
    /// (<see cref="LodMipper"/>) instead of the generated terrain.
    /// <paramref name="allSolid"/>: whether a far chunk is known to lie deep in rock (true) or up in the air (false), see
    /// <see cref="PlainOctants"/>; that saves sampling the noise.
    /// </summary>
    /// <param name="side">Which side of the closed rock a far chunk is for; what nobody sees from there is left out.</param>
    public ChunkData GenerateChunk(ChunkCoord coord, IEditedTerrain? edits = null, bool? allSolid = null, DeepSide side = DeepSide.Both)
    {
        bool far = coord.LodLevel > 0;
        if (IsOutsideMap(coord))
            // Air chunks outside the map keep border neighbors available for meshing.
            return far ? ChunkData.Far(coord, null, null, uniform: true) : new ChunkData(coord);

        int stepSize = 1 << coord.LodLevel; // lod0 -> 1, lod1 -> 2, lod2 -> 4, ...
        int chunkStartX = coord.X * stepSize * 16;
        int chunkStartY = coord.Y * stepSize * 16;
        int chunkStartZ = coord.Z * stepSize * 16;
        if (far && Deep is not null && side.Hides(coord)) return ChunkData.Far(coord, null, null, uniform: true);
        if (far) return GenerateFarChunk(coord, chunkStartX, chunkStartY, chunkStartZ, stepSize, coord.LodLevel <= LodMipper.MaxEditLevel ? edits : null, allSolid, deep: side != DeepSide.Above);
        if (Deep is not null && chunkStartY < DeepMap.Plate) return GenerateDeepChunk(coord, chunkStartX, chunkStartY, chunkStartZ);

        var chunkBlocks = BuildTerrain(16, chunkStartX, chunkStartY, chunkStartZ, 1, null, out bool solid, out _, out _, out var onRock);
        if (solid && chunkBlocks is not null)
        {
            // Ores before caves, so tunnels cut through veins and show them in their walls. Only full-resolution chunks
            // get ores: far LOD chunks are too coarse to show a vein.
            if (_ores.Count > 0)
                OrePlacer.Place(chunkBlocks, _ores, _stoneId, _settings.Seed, coord.X, coord.Y, coord.Z, _ground?.LiftIn(chunkStartX, chunkStartZ, 16) ?? 0);

            if (_settings.Caves)
                CarveCaves(chunkBlocks, 16, chunkStartX, chunkStartY, chunkStartZ, 1);
            Caverns?.Place(coord, chunkBlocks);
            // Its walls close the caves that run into it.
            Deep?.Place(chunkBlocks, 16, chunkStartX, chunkStartY, chunkStartZ, 1);

            if (_settings.Trees && _logId != 0 && _leavesId != 0)
                PlaceTrees(chunkBlocks, chunkStartX, chunkStartY, chunkStartZ);
        }
        // Also in the open, where stones stand around its mouth.
        Labyrinths?.Place(coord, ref chunkBlocks);
        if (_ground is not null) AddHalfSteps(_ground, onRock, ref chunkBlocks, chunkStartX, chunkStartY, chunkStartZ);
        // Last, so nothing grows or digs into a house. It may stand in a chunk that was all air.
        Structures?.Place(coord, ref chunkBlocks);
        return chunkBlocks is null ? new ChunkData(coord) : new ChunkData(coord, chunkBlocks);
    }

    // Below the closed rock nothing follows from the land above.
    private ChunkData GenerateDeepChunk(ChunkCoord coord, int startX, int startY, int startZ)
    {
        ushort[]? blocks = new ushort[ChunkData.BlockCount];
        Deep!.Place(blocks, 16, startX, startY, startZ, 1);
        if (_ores.Count > 0) OrePlacer.Place(blocks, _ores, _stoneId, _settings.Seed, coord.X, coord.Y, coord.Z, 0);
        Labyrinths?.Place(coord, ref blocks);
        return new ChunkData(coord, blocks!);
    }

    private ChunkData GenerateFarChunk(ChunkCoord coord, int startX, int startY, int startZ, int step,
        IEditedTerrain? edits, bool? allSolid, bool deep)
    {
        const int n = RowMasks.Size;
        var cells = BuildTerrain(n, startX - step, startY - step, startZ - step, step, allSolid, out bool solid, out bool uniform, out var plain, out _);
        if (cells is not null && solid && _settings.Caves) CarveCaves(cells, n, startX, startY, startZ, step);
        if (cells is not null && Deep?.MayShapeIn(startX - step, startY - step, startZ - step, n * step, deep) == true && Deep.Place(cells, n, startX - step, startY - step, startZ - step, step, deep))
            // The density, from which both follow, knows nothing of it.
            (uniform, plain) = (false, default);
        // Houses reach far terrain the way edits do: from the real blocks of their chunks. Coarser cells would only
        // show a lump.
        var built = Structures is not null && step <= 8 ? new WithStructures(this, edits) : null;
        edits = built ?? edits;
        // Edits may build into the air or dig out a whole node, so its finer level is no longer the same.
        if (edits is not null && EditsAround(coord, edits) &&
            LodMipper.Overlay(ref cells, n, startX - step, startY - step, startZ - step, step, edits.Edited, built is null ? null : built.Halved))
            uniform = false;
        if (cells is null) return ChunkData.Far(coord, null, null, uniform, plain);

        var blocks = _meshSources.TakeBlocks();
        for (int x = 0; x < 16; x++)
        for (int y = 0; y < 16; y++)
            cells.AsSpan(((x + 1) * n + y + 1) * n + 1, 16).CopyTo(blocks.AsSpan(ChunkData.ToIndex(x, y, 0)));
        if (blocks.AsSpan().IndexOfAnyExcept((ushort)0) < 0)
        {
            _meshSources.Return(blocks, null, null);
            return ChunkData.Far(coord, null, null, uniform, plain);
        }
        var air = _meshSources.TakeAir();
        RowMasks.BuildAir(cells, air);
        return ChunkData.Far(coord, blocks, air, uniform, plain, SolidParts.Of(blocks, _registry.PassesLight), _meshSources);
    }

    /// <summary>The edited chunks and those that hold a house.</summary>
    private sealed class WithStructures(TerrainGenerator generator, IEditedTerrain? edits) : IEditedTerrain
    {
        public ChunkData? Edited(ChunkCoord coord) => edits?.Edited(coord);

        /// <summary>A chunk with part of a building at half its size; null for the others.</summary>
        public ushort[]? Halved(ChunkCoord coord) => !generator.Structures!.AnyWithin(coord) ? null
            : generator._halvedChunks.Get(coord, generator.Structures.RegionOf(coord), chunk => generator.GenerateChunk(chunk).Blocks);

        public bool AnyWithin(ChunkCoord node) => edits?.AnyWithin(node) == true || generator.Structures!.AnyWithin(node);
    }

    private readonly HalvedChunks _halvedChunks = new();
    [ThreadStatic] private static ushort[]? _farCells;

    // Far chunks are cut out of a larger cube that is only needed while they are made: each worker keeps one.
    private static ushort[] FarCells(int size)
    {
        var cells = _farCells ??= new ushort[size * size * size];
        cells.AsSpan().Clear();
        return cells;
    }

    /// <summary>
    /// Fills a cube of <paramref name="size"/>³ cells (x * size² + y * size + z) with terrain and water; null when all of
    /// it is air. The cube of a far chunk is used again for the thread's next one. <paramref name="allSolid"/>: see <see cref="GenerateChunk"/>. <paramref name="solid"/>: whether it holds more than water. <paramref name="uniform"/>: see
    /// <see cref="IsUniform"/>.
    /// </summary>
    private ushort[]? BuildTerrain(int size, int startX, int startY, int startZ, int stepSize, bool? allSolid,
        out bool solid, out bool uniform, out PlainOctants plain, out List<int>? halfStepsOnRock)
    {
        // Sample one extra Y plane to identify surface blocks.
        int sizeY = size + 1, densityCount = size * sizeY * size;
        float[] densityField = ArrayPool<float>.Shared.Rent(densityCount);
        try
        {
            var field = densityField.AsSpan(0, densityCount);
            bool floating = stepSize > 1 && _ground?.MayFloatIn(startX, startY, startZ, size * stepSize) == true;
            if (allSolid is { } rock) field.Fill(rock ? -1f : 1f);
            else if (stepSize == 1 && IsSurelyAir(startX, startY, startZ, size)) field.Fill(1f);
            else FillDensity(field, startX, startY, startZ, stepSize, size, sizeY, size, DensityUse.Blocks, water: stepSize > 1);
            // Only far levels have finer ones to ask for.
            uniform = stepSize > 1 && !floating && IsUniform(field, size, sizeY, size, startY, stepSize);
            plain = stepSize > 1 && !floating ? PlainOctants.From(field, size, sizeY, size) : default;

            // Ignore the extra Y plane: it is sampled only for surface detection.
            // Exit as soon as a solid voxel is found, keeping the usual nonempty
            // generation loop free of a per-voxel allocation check.
            // On far levels rivers and lakes are part of the ground.
            int highestWater = PlanetWater.None;
            var water = _ground is not null && _waterId != 0 && allSolid is null ? _ground.WaterIn(startX, startZ, stepSize, size, out highestWater) : default;
            ReadOnlySpan<bool> paved = _ground is not null && _pathId != 0 && allSolid is null ? _ground.PavedIn(startX, startZ, stepSize, size) : default;
            bool belowSea = _waterId != 0 && startY < Math.Max(SeaLevel, highestWater);
            solid = HasSolidVoxel(field, size);
            halfStepsOnRock = stepSize == 1 ? _ground?.HalfStepsOnRock(field, startX, startZ, size) : null;
            if (!solid && !belowSea) return null;
            var blocks = size == ChunkData.ChunkSize ? new ushort[ChunkData.BlockCount] : FarCells(size);
            if (!solid)
            {
                // All air: fill the part below sea level, and what stands in lakes, with water.
                for (int x = 0; x < size; x++) for (int y = 0; y < size; y++)
                {
                    int globalY = startY + y * stepSize;
                    if (globalY < SeaLevel) blocks.AsSpan((x * size + y) * size, size).Fill(_waterId);
                    else if (globalY < highestWater)
                        for (int z = 0; z < size; z++)
                            if (InRiver(water, paved, z * size + x, globalY) is var block and not 0) blocks[(x * size + y) * size + z] = block;
                }
                return blocks;
            }
            // Rock in coloured layers shows on cliffs, also where a chunk behind one is solid.
            bool layered = _anyLayers && startY + size * stepSize > SeaLevel;
            if (!floating && IsAllStone(field, size, stepSize) && !(layered && MayBeLayered(startX, startZ, size * stepSize)))
            {
                blocks.AsSpan().Fill(_stoneId);
                Harden(blocks, size, startX, startZ, stepSize);
                return blocks;
            }

            var islands = _ground is not null && allSolid is null ? _ground.IslandsIn(startX, startZ, stepSize, size) : default;
            FillBlocks(field, blocks, size, startX, startY, startZ, stepSize, layered, water, highestWater, paved, islands);
            Harden(blocks, size, startX, startZ, stepSize);
            if (!islands.IsEmpty && _skyCrystalId != 0) AddCrystals(blocks, size, startX, startY, startZ, stepSize, islands);
            return blocks;
        }
        finally
        {
            // No clearing needed: every value is overwritten before the next read.
            ArrayPool<float>.Shared.Return(densityField);
        }
    }

    // The rims of a planet are of hard rock all the way down, so that nobody digs through or under them without good tools.
    // Caves and ores take only the rock they know and leave it alone.
    private void Harden(ushort[] blocks, int size, int startX, int startZ, int step)
    {
        if (_hardRockId == 0 || _ground?.Relief.MayBeRim(startX, startZ, size * step) != true) return;
        for (int x = 0; x < size; x++)
        for (int z = 0; z < size; z++)
        {
            if (!_ground.Relief.IsRim(startX + x * step, startZ + z * step)) continue;
            for (int i = x * size * size + z, end = i + size * size; i < end; i += size)
                if (_rocks[blocks[i]]) blocks[i] = _hardRockId;
        }
    }

    /// <summary>Gives every cell of a field with ground its block; <paramref name="blocks"/> is all air before.</summary>
    /// <param name="layered">Whether deep rock may be coloured.</param>
    /// <param name="water">Per column (z * size + x) up to where a river or lake stands; empty without any.</param>
    /// <param name="paved">Per column whether a road or trail runs there; empty without any.</param>
    /// <param name="islands">Per column the floating island above; empty without any.</param>
    private void FillBlocks(ReadOnlySpan<float> field, ushort[] blocks, int size, int startX, int startY, int startZ, int step, bool layered,
        ReadOnlySpan<int> water, int highestWater, ReadOnlySpan<bool> paved, ReadOnlySpan<(float Low, float High)> islands)
    {
        const byte unknown = 255;
        // Of a column (x * size + z); only cells at the surface ask for it, and most columns have none.
        Span<byte> biomes = stackalloc byte[size * size];
        Span<GroundCover> grounds = stackalloc GroundCover[size * size];
        biomes.Fill(unknown);
        grounds.Fill(new GroundCover((Biome)unknown, 0, 0, false));
        var sampler = Biomes.Near();
        uint all = (1u << size) - 1;
        for (int z = 0; z < size; z++)
        {
            int slab = z * size * (size + 1);
            uint above = RowOf(field.Slice(slab, size), default, 0).Solid;
            for (int y = 0; y < size; y++)
            {
                int row = slab + y * size, globalY = startY + y * step;
                uint solid = above;
                (above, uint near) = RowOf(field.Slice(row + size, size), field.Slice(row, size), step);
                uint top = solid & ~above;
                near &= solid & above;
                uint deep = solid & ~top & ~near;
                for (uint left = deep; left != 0; left &= left - 1)
                {
                    int x = BitOperations.TrailingZeroCount(left);
                    ushort rock = _stoneId;
                    if (layered && _surfaces[BiomeOf(biomes, x)] is { } inside) rock = inside.RockAt(globalY) ?? _stoneId;
                    blocks[(x * size + y) * size + z] = rock;
                }
                for (uint left = near; left != 0; left &= left - 1)
                {
                    int x = BitOperations.TrailingZeroCount(left);
                    bool floating = IsFloating(islands, z * size + x, globalY, step);
                    var ground = GroundOf(grounds, x, floating);
                    blocks[(x * size + y) * size + z] = ground.HasThinSoil ? BareRock(ground, globalY)
                        : _surfaces[(int)ground.Biome] is { } surface ? surface.RockAt(globalY) ?? surface.Under
                        : ground.Biome == Biome.Desert && _sandId != 0 ? _sandId : _dirtId;
                }
                for (uint left = top; left != 0; left &= left - 1)
                {
                    int x = BitOperations.TrailingZeroCount(left);
                    bool floating = IsFloating(islands, z * size + x, globalY, step);
                    int standing = water.IsEmpty || floating ? PlanetWater.None : water[z * size + x];
                    // Not the bed, but the rock above it where a river runs into a cliff or below an arch.
                    if (standing != PlanetWater.None && globalY > standing + step) standing = PlanetWater.None;
                    bool path = !paved.IsEmpty && paved[z * size + x] && !floating;
                    blocks[(x * size + y) * size + z] = standing == PlanetWater.None ? path ? _pathId : TopBlock(GroundOf(grounds, x, floating), startX + x * step, globalY, startZ + z * step)
                        : step > 1 ? path && _bridgeId != 0 ? _bridgeId : _waterId
                        : _sandId != 0 && standing - globalY <= SandyBed ? _sandId : _dirtId;
                }
                if (_waterId == 0 || globalY >= Math.Max(SeaLevel, highestWater)) continue;
                for (uint left = ~solid & all; left != 0; left &= left - 1)
                {
                    int x = BitOperations.TrailingZeroCount(left);
                    if (globalY < SeaLevel) blocks[(x * size + y) * size + z] = _waterId;
                    else if (InRiver(water, paved, z * size + x, globalY) is var block and not 0) blocks[(x * size + y) * size + z] = block;
                }
            }

            byte BiomeOf(Span<byte> known, int x)
            {
                ref byte biome = ref known[x * size + z];
                if (biome == unknown) biome = (byte)sampler.At(startX + x * step, startZ + z * step);
                return biome;
            }

            GroundCover GroundOf(Span<GroundCover> known, int x, bool floating)
            {
                ref var ground = ref known[x * size + z];
                if ((byte)ground.Biome == unknown) ground = sampler.GroundAt(startX + x * step, startZ + z * step);
                return floating ? OnIsland(ground) : ground;
            }
        }
    }

    private static bool IsFloating(ReadOnlySpan<(float Low, float High)> islands, int column, int y, int step) =>
        !islands.IsEmpty && y + step > islands[column].Low;

    // What the crystals below hold up is level land, whatever lies on the ground far down, and warmer than the air around it.
    private static GroundCover OnIsland(in GroundCover ground) => ground with { Slope = 0, Shore = false, SnowLine = ground.SnowLine + IslandWarmth };
    private const float IslandWarmth = 160;

    // On the lower side of floating islands.
    private void AddCrystals(ushort[] blocks, int size, int startX, int startY, int startZ, int step, ReadOnlySpan<(float Low, float High)> islands)
    {
        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++)
        {
            var (low, high) = islands[z * size + x];
            if (low >= high || _ground!.Islands.CrystalAt(startX + x * step, startZ + z * step) is not (var thick and > 0)) continue;
            // From the lowest solid block up, as far as there is rock above it.
            int first = Math.Max(0, (int)MathF.Ceiling((low - 0.5f - startY) / step));
            for (int y = first; y < size && startY + y * step < MathF.Min(low + Math.Max(thick, step), high - 3); y++)
            {
                ref ushort block = ref blocks[(x * size + y) * size + z];
                if (block != 0) block = _skyCrystalId;
            }
        }
    }

    /// <summary>
    /// Lays half blocks where the ground goes up (<see cref="PlanetGround.HalfStepsIn"/>), each of the block it lies on. Only in
    /// full resolution: from the first far level on nobody could tell. Such a step may lie alone in a chunk of air.
    /// </summary>
    /// <param name="onRock">Cells of the density where <see cref="PlanetGround.HalfStepsOnRock"/> found one.</param>
    private void AddHalfSteps(PlanetGround planet, List<int>? onRock, ref ushort[]? blocks, int startX, int startY, int startZ)
    {
        const int size = ChunkData.ChunkSize;
        var sampler = Biomes.Near();
        var steps = planet.HalfStepsIn(startX, startZ, size);
        for (int i = 0; i < steps.Length; i++)
            if (steps[i] >= Math.Max(startY, SeaLevel) && steps[i] < startY + size) Lay(ref blocks, ref sampler, i % size, steps[i] - startY, i / size, onRock: false);
        if (onRock is null) return;
        foreach (int i in onRock)
            if (startY + i / size % (size + 1) is var y && y >= SeaLevel) Lay(ref blocks, ref sampler, i % size, y - startY, i / size / (size + 1), onRock: true);

        void Lay(ref ushort[]? blocks, ref BiomeMap.Sampler sampler, int x, int y, int z, bool onRock)
        {
            if (blocks is not null && blocks[ChunkData.ToIndex(x, y, z)] != 0) return;
            int worldX = startX + x, worldY = startY + y, worldZ = startZ + z;
            ushort ground;
            if (y > 0) ground = blocks is null ? (ushort)0 : blocks[ChunkData.ToIndex(x, y - 1, z)];
            else
            {
                // It lies in the chunk below. What a tunnel may have taken away is left alone.
                if (onRock)
                {
                    float below = 0;
                    planet.Sample(new(ref below), [worldX], [worldY - 1], [worldZ]);
                    if (below >= 0) return;
                }
                var paved = _pathId != 0 ? planet.PavedIn(startX, startZ, 1, size) : default;
                ground = !paved.IsEmpty && paved[z * size + x] ? _pathId : TopBlock(sampler.GroundAt(worldX, worldZ), worldX, worldY - 1, worldZ);
                if (worldY <= CaveCarver.MaxY + planet.LiftIn(startX, startZ, size) && _carvable[ground]) return;
            }
            if (_halves[ground] == 0) return;
            if (Structures is not null) ground = Structures.GroundUnder(worldX, worldY, worldZ, ground);
            if (_halves[ground] is not (var half and not 0) || IsMouth(worldX, worldY, worldZ)) return;
            blocks ??= new ushort[ChunkData.BlockCount];
            blocks[ChunkData.ToIndex(x, y, z)] = half;
        }
    }

    // The water of a river or lake above its bed, and the bridge on it.
    private ushort InRiver(ReadOnlySpan<int> water, ReadOnlySpan<bool> paved, int column, int y) =>
        y < water[column] ? _waterId : y == water[column] && !paved.IsEmpty && paved[column] ? _bridgeId : (ushort)0;

    private ushort BareRock(in GroundCover ground, int y) => _surfaces[(int)ground.Biome]?.RockAt(y) ?? _stoneId;

    private ushort TopBlock(in GroundCover ground, int x, int y, int z)
    {
        var biome = ground.Biome;
        if (biome == Biome.Snowy && y >= SeaLevel) return _snowId;
        if (_sandId != 0 && _waterId != 0 && IsBeach(y) && (ground.Shore || y < SeaLevel)) return y >= SeaLevel && y > ground.SnowLine ? _snowId : _sandId;
        // Sea and lake floors are dirt rather than grass.
        if (_waterId != 0 && y < SeaLevel - 1) return _dirtId;
        if (ground.IsBare(y)) return BareRock(ground, y);
        if (y > ground.SnowLine) return _snowId;
        return _surfaces[(int)biome]?.TopAt(_settings.Seed, x, z) ?? (biome == Biome.Desert && _sandId != 0 ? _sandId : _grassId);
    }

    /// <summary>
    /// Which samples of a row are solid, one bit each; and with the row below it, which of those are
    /// <see cref="IsNearSurface"/> given this one above them.
    /// </summary>
    private static (uint Solid, uint NearBelow) RowOf(ReadOnlySpan<float> row, ReadOnlySpan<float> below, int step)
    {
        uint solid = 0, near = 0;
        Vector256<float> negativeStep = Vector256.Create((float)-step), depth = Vector256.Create(SurfaceDepthBlocks);
        for (int i = 0; i < row.Length; i += 8)
        {
            // The last vector goes over some samples again.
            int at = Math.Min(i, row.Length - 8);
            var d = Vector256.Create(row[at..]);
            solid |= Vector256.LessThan(d, Vector256<float>.Zero).ExtractMostSignificantBits() << at;
            if (below.IsEmpty) continue;
            var under = Vector256.Create(below[at..]);
            var gradient = d - under;
            near |= (Vector256.GreaterThan(gradient, Vector256<float>.Zero) & Vector256.LessThanOrEqual(under * negativeStep, depth * gradient)).ExtractMostSignificantBits() << at;
        }
        return (solid, near);
    }

    // Distance between the samples of IsSurelyAir.
    private const int CoarseStep = 4;
    // Rivers and lakes have sand on their bed down to this depth, earth below.
    private const int SandyBed = 3;
    // Farther levels have triangles so much wider than a road that it would look like a field.
    private const int WidestPathStep = 32;

    /// <summary>
    /// Whether a full-resolution chunk holds no ground, found with a tenth of the samples: half of all chunks around a
    /// player are plain air, and sampling the density is most of the work of loading them. All samples of a coarse grid
    /// must lie outside the ground by more than the density changes between two of them, and the lowest layer must be
    /// free, which catches hilltops that only just reach in. In 400,000 chunks of the world
    /// before the current default one a single block was missed. Pure function of the position, so all sides leave out the same ones.
    /// </summary>
    internal bool IsSurelyAir(int startX, int startY, int startZ, int size)
    {
        // A planet knows its heights.
        if (_ground is not null) return _ground.IsAir(startX, startY, startZ, size);
        int points = size / CoarseStep + 1;
        Span<float> coarse = stackalloc float[points * points * points];
        FillDensity(coarse, startX, startY, startZ, CoarseStep, points, points, points);
        float nearest = float.MaxValue, change = 0;
        for (int z = 0, i = 0; z < points; z++)
        for (int y = 0; y < points; y++)
        for (int x = 0; x < points; x++, i++)
        {
            float d = coarse[i];
            // Also false for NaN.
            if (!(d >= 0) || !float.IsFinite(d)) return false;
            nearest = MathF.Min(nearest, d);
            if (x > 0) change = MathF.Max(change, MathF.Abs(d - coarse[i - 1]));
            if (y > 0) change = MathF.Max(change, MathF.Abs(d - coarse[i - points]));
            if (z > 0) change = MathF.Max(change, MathF.Abs(d - coarse[i - points * points]));
        }
        if (nearest <= change) return false;
        Span<float> bottom = stackalloc float[size * size];
        FillDensity(bottom, startX, startY, startZ, 1, size, 1, size);
        foreach (float d in bottom) if (!(d >= 0)) return false;
        return true;
    }

    // Biomes are far larger than the distance between two samples, but a thin tongue of one may be missed in between.
    private bool MayBeLayered(int startX, int startZ, int length)
    {
        int step = Math.Max(1, Math.Min(length / 2, 32));
        var biomes = Biomes.Near();
        for (int x = 0; x <= length; x += step)
        for (int z = 0; z <= length; z += step)
            if (_surfaces[(int)biomes.At(startX + x, startZ + z)]?.Layers.Length > 0) return true;
        return false;
    }

    /// <summary>
    /// Whether finer levels can show no surface inside this field either, so the LOD tree need not look for one. All
    /// samples lie on one side, and even the closest is farther from zero than the density changes between neighboring
    /// samples: at twice the largest step, a crossing cannot hide between them unless the terrain is far rougher than
    /// anything sampled here. Never true where the sea surface passes through.
    /// </summary>
    internal bool IsUniform(ReadOnlySpan<float> field, int sizeX, int sizeY, int sizeZ, int startY, int step)
    {
        bool solid = IsSolid(field[0]);
        float nearest = float.MaxValue;
        int start = 0;
        if (field.Length >= Vector256<float>.Count)
        {
            // Most fields hold both sides: find that out quickly.
            var least = Vector256.Create(float.MaxValue);
            for (; start <= field.Length - Vector256<float>.Count; start += Vector256<float>.Count)
            {
                var d = Vector256.Create(field[start..]);
                if (Vector256.LessThan(d, Vector256<float>.Zero).ExtractMostSignificantBits() != (solid ? 0xFFu : 0)) return false;
                if (!Vector256.LessThanAll(Vector256.Abs(d), Vector256.Create(float.PositiveInfinity))) return false;
                least = Vector256.MinNative(least, Vector256.Abs(d));
            }
            for (int i = 0; i < Vector256<float>.Count; i++) nearest = Math.Min(nearest, least[i]);
        }
        foreach (float d in field[start..])
        {
            if (!float.IsFinite(d) || IsSolid(d) != solid) return false;
            nearest = Math.Min(nearest, MathF.Abs(d));
        }
        int topY = startY + (sizeY - 1) * step;
        if (!solid && _waterId != 0 && startY <= SeaLevel && topY >= SeaLevel) return false;
        float limit = nearest / 2;
        for (int z = 0, i = 0; z < sizeZ; z++)
        for (int y = 0; y < sizeY; y++, i += sizeX)
        {
            if (Changes(field.Slice(i, sizeX - 1), field.Slice(i + 1, sizeX - 1), limit) ||
                y > 0 && Changes(field.Slice(i, sizeX), field.Slice(i - sizeX, sizeX), limit) ||
                z > 0 && Changes(field.Slice(i, sizeX), field.Slice(i - sizeX * sizeY, sizeX), limit)) return false;
        }
        return true;
    }

    private static bool Changes(ReadOnlySpan<float> a, ReadOnlySpan<float> b, float limit)
    {
        int i = 0;
        for (; i <= a.Length - Vector256<float>.Count; i += Vector256<float>.Count)
            if (Vector256.GreaterThanAny(Vector256.Abs(Vector256.Create(a[i..]) - Vector256.Create(b[i..])), Vector256.Create(limit))) return true;
        for (; i < a.Length; i++) if (MathF.Abs(a[i] - b[i]) > limit) return true;
        return false;
    }

    /// <summary>
    /// Generates a smooth far-terrain chunk: samples the density on the chunk's grid points -1..16 (one point beyond
    /// each face, see <see cref="SurfaceNets"/>) and builds its surface, plus a flat water surface at sea level in the
    /// chunk just below it. Surface materials follow the block rules by height, biome and slope: steep faces are stone,
    /// slopes dirt, and tops grass, sand or snow like the blocky terrain. No caves (they are too small to see); trees are drawn separately (Vegetation).
    /// Edited LOD0 chunks (<paramref name="edits"/>) replace the density by their share of solid blocks up to
    /// <see cref="LodMipper.MaxEditLevel"/>.
    /// </summary>
    public ChunkData GenerateSmoothChunk(ChunkCoord coord, IEditedTerrain? edits = null, bool? allSolid = null, DeepSide side = DeepSide.Both)
    {
        if (IsOutsideMap(coord) || Deep is not null && side.Hides(coord)) return ChunkData.Smooth(coord, default, uniform: true);
        int step = 1 << coord.LodLevel;
        int startX = coord.X * step * 16, startY = coord.Y * step * 16, startZ = coord.Z * step * 16;
        const int n = SurfaceNets.Points;
        float[] field = ArrayPool<float>.Shared.Rent(SurfaceNets.PointCount);
        try
        {
            var density = field.AsSpan(0, SurfaceNets.PointCount);
            bool editsAround = edits is not null && coord.LodLevel <= LodMipper.MaxEditLevel && EditsAround(coord, edits);
            // Edits are mixed with the real densities around them.
            if (allSolid is { } rock && !editsAround) density.Fill(rock ? -1f : 1f);
            else FillDensity(density, startX - step, startY - step, startZ - step, step, n, n, n, editsAround ? DensityUse.Exact : DensityUse.Surface, water: true);
            bool floating = _ground?.MayFloatIn(startX - step, startY - step, startZ - step, n * step) == true
                // So coarse a level shows nothing of the deep world, but finer ones do.
                || Deep?.MayShapeIn(startX - step, startY - step, startZ - step, n * step, side != DeepSide.Above) == true;
            var plain = floating ? default : PlainOctants.From(density, n, n, n);
            bool edited = editsAround &&
                LodMipper.OverlayDensity(density, n, startX - step, startY - step, startZ - step, step, edits!.Edited);
            var solid = SolidParts.OfDensity(density, n);
            bool water = _waterId != 0 && startY + 16 * step == SeaLevel;
            if (!water && !SurfaceNets.HasSurface(density))
                return ChunkData.Smooth(coord, default, !edited && !floating && IsUniform(density, n, n, n, startY - step, step), plain: plain, solid: solid);

            var words = _smoothWords ??= new(8192);
            var sea = _seaWords ??= [];
            words.Clear();
            sea.Clear();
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
                    if (open) SurfaceNets.AddTopQuad(sea, x, 16, z, waterLayer);
                }
            }
            // Grouped by direction so a renderer can skip the groups facing away; skirts come last, so it can leave
            // them out where no finer level is next to the chunk.
            var biomes = Biomes.Near();
            var (groups, skirtStart) = SurfaceNets.Build(density, words, (center, normal) =>
                SmoothMaterial(ref biomes, step, startX + center.X * step, startY + center.Y * step, startZ + center.Z * step, normal.Y),
                skirts: true, top: CollectionsMarshal.AsSpan(sea));
            if (words.Count == 0) return ChunkData.Smooth(coord, default, plain: plain, solid: solid);
            var kept = _meshSources.TakeWords(words.Count);
            words.CopyTo(kept);
            return ChunkData.Smooth(coord, new(kept, 0, words.Count), skirtStart: skirtStart, groups: groups, plain: plain, solid: solid, pool: _meshSources);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(field);
        }
    }

    // Triangles pile up here before a chunk gets an array of just their size; each worker keeps its lists.
    [ThreadStatic] private static List<uint>? _smoothWords, _seaWords;

    /// <summary>Whether the node or one of its 26 neighbors (whose cells the node's border samples reach) has edits.</summary>
    private static bool EditsAround(ChunkCoord coord, IEditedTerrain edits)
    {
        int level = coord.LodLevel;
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
        for (int dz = -1; dz <= 1; dz++)
            if (edits.AnyWithin(new ChunkCoord(WorldWrap.Chunk(coord.X + dx, level), coord.Y + dy, WorldWrap.Chunk(coord.Z + dz, level), coord.LodLevel)))
                return true;
        return false;
    }

    /// <summary>Texture layer of a smooth surface triangle at a world position with the given normal Y.</summary>
    private ushort SmoothMaterial(ref BiomeMap.Sampler biomes, int step, float worldX, float worldY, float worldZ, float normalY)
    {
        int x = (int)MathF.Floor(worldX), y = (int)MathF.Floor(worldY), z = (int)MathF.Floor(worldZ);
        if (_ground?.Islands.At(worldX, worldZ) is var (low, high) && low < high && worldY > low - step)
        {
            if (normalY < 0.55f)
                return _registry.Get(normalY < 0.1f && _skyCrystalId != 0 && _ground.Islands.CrystalAt(x, z) > 0 ? _skyCrystalId : _surfaces[(int)biomes.At(x, z)]?.RockAt(y) ?? _stoneId, BlockDefinitionLoader.Front);
            return _registry.Get(TopBlock(OnIsland(biomes.GroundAt(x, z)), x, y, z), BlockDefinitionLoader.Top);
        }
        // The triangles are wider than most rivers, so these are drawn a little wider to have no gaps.
        if (_waterId != 0 && _ground?.ShowsWater(worldX, worldZ, MathF.Min(step * 0.35f, 10)) == true) return _registry.Get(_waterId, BlockDefinitionLoader.Top);
        if (_pathId != 0 && step <= WidestPathStep && _ground?.OnPath(worldX, worldZ, step * 0.2f) == true) return _registry.Get(_pathId, BlockDefinitionLoader.Top);
        // Cliffs and overhangs show rock, slopes earth.
        bool hard = _hardRockId != 0 && _ground?.Relief.IsRim(worldX, worldZ) == true;
        if (normalY < 0.55f) return _registry.Get(hard ? _hardRockId : _surfaces[(int)biomes.At(x, z)]?.RockAt(y) ?? _stoneId, BlockDefinitionLoader.Front);
        var ground = biomes.GroundAt(x, z);
        Biome biome = ground.Biome;
        var surface = _surfaces[(int)biome];
        ushort top;
        if (biome == Biome.Snowy && y >= SeaLevel) top = _snowId;
        else if (_sandId != 0 && _waterId != 0 && IsBeach(y) && (ground.Shore || y < SeaLevel)) top = y >= SeaLevel && y > ground.SnowLine ? _snowId : _sandId;
        else if (_waterId != 0 && y < SeaLevel - 1) top = _dirtId;
        else if (ground.IsBare(y)) top = BareRock(ground, y);
        else if (y > ground.SnowLine) top = _snowId;
        else if (surface is not null) top = normalY < 0.8f ? ground.HasThinSoil ? BareRock(ground, y) : surface.RockAt(y) ?? surface.Under : surface.TopAt(_settings.Seed, x, z);
        else if (biome == Biome.Desert && _sandId != 0) top = _sandId;
        else top = normalY >= 0.8f ? _grassId : ground.HasThinSoil ? _stoneId : _dirtId;
        return _registry.Get(hard && _rocks[top] ? _hardRockId : top, BlockDefinitionLoader.Top);
    }

    /// <summary>Samples the density grid (16 x 17 x 16, x fastest) of a chunk.</summary>
    /// <param name="water">Whether the rivers and lakes of a planet count as ground.</param>
    internal void FillDensity(Span<float> field, int startX, int startY, int startZ, int stepSize,
        int sizeX = 16, int sizeY = 17, int sizeZ = 16, DensityUse use = DensityUse.Exact, bool water = false)
    {
        if (_ground is null) FillGraph(field, startX, startY, startZ, stepSize, sizeX, sizeY, sizeZ, use);
        else _ground.Fill(field, startX, startY, startZ, stepSize, sizeX, sizeY, sizeZ, water && _waterId != 0);
    }

    /// <summary>
    /// Samples the world graph. On a wrap-around world, chunks in
    /// the band before the +X/+Z border blend towards the terrain that continues on the other side
    /// (<see cref="WorldWrap.BlendWeight"/>): the generator is sampled again one period back and
    /// mixed per column, so the terrain meets the -border side without a seam. Chunks outside the
    /// band cost nothing extra; band chunks cost two (corners four) noise fills.
    /// </summary>
    private void FillGraph(Span<float> field, int startX, int startY, int startZ, int stepSize,
        int sizeX, int sizeY, int sizeZ, DensityUse use = DensityUse.Exact)
    {
        int count = sizeX * sizeY * sizeZ, last = (Math.Max(sizeX, sizeZ) - 1) * stepSize;
        bool blendX = WorldWrap.Enabled && WorldWrap.InBlendBand(startX, startX + last);
        bool blendZ = WorldWrap.Enabled && WorldWrap.InBlendBand(startZ, startZ + last);
        // What is mixed has to be exact on both sides.
        if (blendX || blendZ) use = DensityUse.Exact;
        _noiseCalculator.FillNoiseValues(field, startX, startY, startZ, sizeX, sizeY, sizeZ, stepSize, use);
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

    /// <summary>Whether there is rock at single blocks, given by a number each. See <see cref="SampleDensity"/>.</summary>
    internal bool[] SampleSolid(int count, Func<int, (float X, float Y, float Z)> blockAt)
    {
        var solid = new bool[count];
        // In parts: a village asks for a million blocks at once, and the pool would keep arrays of that size for every worker.
        const int part = 1024;
        Span<float> x = stackalloc float[part], y = stackalloc float[part], z = stackalloc float[part], density = stackalloc float[part];
        for (int first = 0; first < count; first += part)
        {
            int length = Math.Min(part, count - first);
            for (int i = 0; i < length; i++) (x[i], y[i], z[i]) = blockAt(first + i);
            SampleDensity(density[..length], x[..length], y[..length], z[..length]);
            for (int i = 0; i < length; i++) solid[first + i] = IsSolid(density[i]);
        }
        return solid;
    }

    /// <summary>
    /// The density at single block positions (canonical X and Z), the same as in <see cref="FillDensity"/>. Tells where
    /// the ground is without generating chunks.
    /// </summary>
    internal void SampleDensity(Span<float> result, ReadOnlySpan<float> x, ReadOnlySpan<float> y, ReadOnlySpan<float> z)
    {
        if (_ground is null) SampleGraph(result, x, y, z);
        else _ground.Sample(result, x, y, z);
    }

    // With the same seam blending as FillGraph.
    private void SampleGraph(Span<float> result, ReadOnlySpan<float> x, ReadOnlySpan<float> y, ReadOnlySpan<float> z)
    {
        _noiseCalculator.FillNoiseValues(result, x, y, z);
        if (!WorldWrap.Enabled) return;
        bool blendX = false, blendZ = false;
        for (int i = 0; i < x.Length; i++)
        {
            blendX |= WorldWrap.BlendWeight((int)x[i]) != 0;
            blendZ |= WorldWrap.BlendWeight((int)z[i]) != 0;
        }
        if (!blendX && !blendZ) return;
        int count = x.Length, period = WorldWrap.PeriodBlocks;
        var other = new float[count * 3];
        Span<float> shiftedX = other.AsSpan(0, count), shiftedZ = other.AsSpan(count, count), shiftedXz = other.AsSpan(2 * count, count);
        if (blendX) _noiseCalculator.FillNoiseValues(shiftedX, x, y, z, -period);
        if (blendZ) _noiseCalculator.FillNoiseValues(shiftedZ, x, y, z, 0, -period);
        if (blendX && blendZ) _noiseCalculator.FillNoiseValues(shiftedXz, x, y, z, -period, -period);
        for (int i = 0; i < count; i++)
        {
            float wx = WorldWrap.BlendWeight((int)x[i]), wz = WorldWrap.BlendWeight((int)z[i]);
            if (wx == 0 && wz == 0) continue;
            result[i] = (1 - wx) * (1 - wz) * result[i] + wx * (1 - wz) * shiftedX[i]
                + (1 - wx) * wz * shiftedZ[i] + wx * wz * shiftedXz[i];
        }
    }

    /// <summary>
    /// Carves tunnels (<see cref="CaveCarver"/>) through stone, dirt and ore. Surface blocks (grass, snow
    /// and sea floors) stay, so most caves open only where cliffs cut them. Carved cells below sea
    /// level fill with water, like other underground air, and those below <see cref="LavaLevel"/> with lava. On a planet
    /// both lie deeper (<see cref="PlanetGround.UndergroundSea"/>), as its seas stand at many heights.
    /// </summary>
    /// <param name="size">16, or 18 for a far chunk with its border cells.</param>
    private void CarveCaves(ushort[] blocks, int size, int chunkStartX, int chunkStartY, int chunkStartZ, int stepSize)
    {
        int count = blocks.Length, firstY = chunkStartY - (size - 16) / 2 * stepSize;
        // From far away nobody looks into the dry caves deep down, and their walls would be most of the mesh.
        bool shallow = _ground is not null && stepSize > 1;
        if (shallow && firstY + size * stepSize <= SeaLevel) return;
        int water = _ground is null ? SeaLevel : PlanetGround.UndergroundSea, lava = _ground is null ? LavaLevel : PlanetGround.UndergroundLava;
        int waterBottom = _ground is null ? int.MinValue : PlanetGround.UndergroundSeaBottom;
        bool[] carve = ArrayPool<bool>.Shared.Rent(count);
        try
        {
            if (!CaveCarver.Fill(carve.AsSpan(0, count), _settings.Seed, chunkStartX, chunkStartY, chunkStartZ, stepSize, border: size > 16, hallsAt: _ground is null ? null : water,
                    lift: _ground?.LiftIn(chunkStartX, chunkStartZ, 16 * stepSize) ?? 0))
                return;
            int side = (size - 16) / 2 * stepSize;
            var banks = _ground is null ? default : _ground.BanksIn(chunkStartX - side, chunkStartZ - side, stepSize, size);
            var beside = _ground is null ? default : _ground.WaterBesideIn(chunkStartX - side, chunkStartZ - side, stepSize, size);
            var mouths = stepSize == 1 ? Labyrinths?.MouthsNear(chunkStartX, chunkStartY, chunkStartZ) : null;
            for (int i = 0; i < count; i++)
            {
                if (!carve[i]) continue;
                ushort block = blocks[i];
                if (!_carvable[block]) continue;
                // Keep a dirt block that is the top of a sea floor.
                int y = i / size % size;
                if (block == _dirtId && y < size - 1 && blocks[i + size] == _waterId && _waterId != 0) continue;
                int globalY = firstY + y * stepSize;
                if (shallow && globalY < SeaLevel) continue;
                if (_ground is not null && globalY is < PlanetGround.Mantle or >= PlanetGround.UndergroundSeaBed and < PlanetGround.UndergroundSeaBottom) continue;
                if (mouths is not null && IsNear(mouths, chunkStartX + i / size / size, globalY, chunkStartZ + i % size)) continue;
                // A tunnel would open the bed or bank of a river.
                if (!banks.IsEmpty && globalY > banks[i % size * size + i / size / size] - RockUnderWater) continue;
                // Nor may it run out into one that opens in a cliff beside it.
                if (!beside.IsEmpty && beside[i % size * size + i / size / size] is not PlanetWater.None and var level && globalY <= level && globalY > level - RockUnderWater) continue;
                blocks[i] = _lavaId != 0 && globalY < lava ? _lavaId
                    : _waterId != 0 && globalY < water && globalY >= waterBottom ? _waterId : (ushort)0;
            }
        }
        finally
        {
            ArrayPool<bool>.Shared.Return(carve);
        }

        static bool IsNear(List<System.Numerics.Vector3> mouths, int x, int y, int z)
        {
            foreach (var mouth in mouths)
                if (System.Numerics.Vector3.DistanceSquared(mouth, new(x, y, z)) < LabyrinthPlacement.CavesKeepAway * LabyrinthPlacement.CavesKeepAway) return true;
            return false;
        }
    }

    // So many blocks below rivers and lakes there are no tunnels.
    private const int RockUnderWater = 20;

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
        // Natural trees are not blocks: Vegetation.Forest places them once the terrain is loaded.
        if (!_settings.NaturalTrees)
        for (int x = TreeMargin; x < 16 - TreeMargin; x++)
        for (int z = TreeMargin; z < 16 - TreeMargin; z++)
        {
            ulong hash = TreeHash(_settings.Seed, chunkStartX + x, chunkStartZ + z);
            Biome biome = Biomes.At(chunkStartX + x, chunkStartZ + z);
            int chance = Generation.Biomes.TreeChance(biome);
            if (chance == 0 || hash % (ulong)chance != 0) continue;
            bool pine = biome == Biome.Snowy;
            int trunk = pine ? 6 + (int)((hash >> 32) & 1) : 4 + (int)((hash >> 32) & 1);
            // Highest grass (or, in snowy biomes, snow) block whose tree fits below the chunk top.
            ushort ground = biome == Biome.Snowy ? _snowId : _grassId;
            for (int y = 15 - trunk - 1; y >= 0; y--)
            {
                if (blocks[ChunkData.ToIndex(x, y, z)] != ground) continue;
                if (Structures?.Blocks(chunkStartX + x, chunkStartY + y + 1, chunkStartZ + z, 0) == true) break;
                if (pine ? TryGrowPine(blocks, x, y + 1, z, trunk) : TryGrowTree(blocks, x, y + 1, z, trunk)) break;
            }
        }
        // Natural trees bring mesh bushes (Content/Core/Trees/bush.json) instead of leaf-block ones.
        if (!_settings.NaturalTrees) PlaceBushes(blocks, chunkStartX, chunkStartZ);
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
            Biome biome = Biomes.At(chunkStartX + x, chunkStartZ + z);
            if (Generation.Biomes.Family(biome) != Biome.Desert) continue;
            ushort sand = _surfaces[(int)biome]?.Top ?? _sandId;
            int height = 2 + (int)((hash >> 16) % 3);
            for (int y = 14; y >= 0; y--)
            {
                ushort ground = blocks[ChunkData.ToIndex(x, y, z)];
                if (ground == 0) continue;
                if (ground != _sandId && ground != sand || y + height > 15 || chunkStartY + y < SeaLevel) break;
                // Not in a doorway or a cavern's mouth.
                if (Structures?.Blocks(chunkStartX + x, chunkStartY + y + 1, chunkStartZ + z, 2) == true) break;
                if (IsMouth(chunkStartX + x, chunkStartY + y + 1, chunkStartZ + z)) break;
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
            int chance = _settings.Biomes ? Generation.Biomes.BushChance(Biomes.At(chunkStartX + x, chunkStartZ + z)) : BushChance;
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
    internal static bool HasSolidVoxel(ReadOnlySpan<float> densityField, int size = 16)
    {
        for (int z = 0; z < size; z++)
        {
            int start = z * size * (size + 1);
            for (int i = start; i < start + size * size; i++)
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

    internal const float SurfaceDepthBlocks = 4;

    /// <summary>
    /// Whether no cell of the field is air, a top block or near the surface: most chunks underground. The same tests as
    /// <see cref="IsSolid"/> and <see cref="IsNearSurface"/>, several cells at a time.
    /// </summary>
    internal static bool IsAllStone(ReadOnlySpan<float> field, int size, int stepSize)
    {
        int plane = size * (size + 1);
        for (int z = 0; z < size; z++)
        {
            var cells = field.Slice(z * plane, size * size);
            var above = field.Slice(z * plane + size, size * size);
            int i = 0;
            for (; i <= cells.Length - Vector<float>.Count; i += Vector<float>.Count)
            {
                var d = new Vector<float>(cells[i..]);
                var up = new Vector<float>(above[i..]);
                if (!Vector.LessThanAll(d, Vector<float>.Zero) || !Vector.LessThanAll(up, Vector<float>.Zero)) return false;
                var gradient = up - d;
                var near = Vector.GreaterThan(gradient, Vector<float>.Zero) & Vector.LessThanOrEqual(-d * stepSize, SurfaceDepthBlocks * gradient);
                if (near != Vector<int>.Zero) return false;
            }
            for (; i < cells.Length; i++)
                if (!IsSolid(cells[i]) || !IsSolid(above[i]) || IsNearSurface(cells[i], above[i], stepSize)) return false;
        }
        return true;
    }
    
}
