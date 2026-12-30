using System.Collections.Concurrent;
using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Core.Terrain.Structures;

/// <summary>A building at its place: lowest corner, height of its lowest layer (the floor unless it is sunk) and quarter turns.</summary>
public sealed record StructureSite(Structure Structure, int X, int FloorY, int Z, int Turns, ulong Seed)
{
    /// <summary>How many of its layers stand already, from the lowest; above them its place is cleared. Fewer than it has while it is being built.</summary>
    public int Layers { get; init; } = int.MaxValue;
    public bool IsComplete => Layers >= Structure.Definition.SizeY;

    public int SizeX => Turns % 2 == 0 ? Structure.Definition.SizeX : Structure.Definition.SizeZ;
    public int SizeZ => Turns % 2 == 0 ? Structure.Definition.SizeZ : Structure.Definition.SizeX;
    /// <summary>Height of the floor at ground level; sunk layers lie below it.</summary>
    public int GroundY => FloorY + Structure.Definition.Sunk;
    /// <summary>Lowest block it may change.</summary>
    public int MinY => Math.Min(FloorY, GroundY - Foundation);
    /// <summary>Blocks below the floor that are filled where the ground is lower.</summary>
    public int Foundation => StructurePlacement.FoundationDepth + Structure.Definition.Slope;
    /// <summary>Highest block it may change: its own, or the ground that is dug away above a low one, which would hang over it.</summary>
    public int MaxY => Math.Max(FloorY + Structure.Definition.SizeY - 1, GroundY + StructurePlacement.MaxCut + Structure.Definition.Slope);

    /// <summary>Whether a box of blocks (last ones included) meets the building.</summary>
    public bool Meets(int minX, int minY, int minZ, int maxX, int maxY, int maxZ) =>
        minX < X + SizeX && maxX >= X && minZ < Z + SizeZ && maxZ >= Z && minY <= MaxY && maxY >= MinY;

    /// <summary>
    /// A column seen from the front: <paramref name="along"/> it from its corner and <paramref name="away"/> from it
    /// (1 is the first block outside, 0 the front row, negative numbers go inside). Counted from the site's corner.
    /// </summary>
    public (int X, int Z) Front(int along, int away) => Turns switch
    {
        0 => (along, -away),
        1 => (SizeX - 1 + away, along),
        2 => (along, SizeZ - 1 + away),
        _ => (-away, along)
    };

    /// <summary>Where the one who lives here goes; null for a building without a resident. <see cref="StructureRegion.Residences"/> also knows the village.</summary>
    public Residence? Residence
    {
        get
        {
            if (!Structure.Definition.Inhabited || !IsComplete) return null;
            Vector3 Feet(int away)
            {
                var (x, z) = Front(Structure.Definition.SizeX / 2, away);
                return new Vector3(X + x + 0.5f, FloorY + 1, Z + z + 0.5f);
            }
            return new Residence(Seed, Feet(6), Feet(2), Feet(-3));
        }
    }

    /// <summary>Block at a position inside the footprint, counted from the lowest corner: -1 leaves the terrain. Above the highest layer there is air.</summary>
    public int At(int x, int y, int z)
    {
        if (y >= Structure.Definition.SizeY) return 0;
        int id = Whole(x, y, z);
        if (Structure.Definition.Decay == 0 || y == 0 || id <= 0) return id;
        // What a ruin's column carries falls with it: above a window or the cut-off top nothing hangs in the air.
        if (y > (Structure.Definition.SizeY - 1) * (1 - Structure.Definition.Decay * Missing(x, z))) return 0;
        for (int below = y - 1; below > 0; below--)
            if (Whole(x, below, z) == 0) return 0;
        return id;
    }

    /// <summary>What is in a chest at a position inside the footprint, counted from the lowest corner, when it is found.</summary>
    public IReadOnlyList<(ushort Block, int Count)> LootAt(int x, int y, int z)
    {
        var loot = new List<(ushort, int)>();
        for (int entry = 0; entry < Structure.Loot.Count; entry++)
        {
            var (block, count, chance) = Structure.Loot[entry];
            // One roll per entry and place, by its line in the file: block ids shift when blocks are added, and a chest
            // someone has looked into would hold other things after an update. Its upper half decides whether, its lower half how many.
            ulong roll = TerrainGenerator.TreeHash((int)Seed ^ entry * 7919, x * 64 + y, z);
            if ((roll >> 40) / (float)(1 << 24) < chance) loot.Add((block, 1 + (int)(roll % (ulong)count)));
        }
        return loot;
    }

    private int Whole(int x, int y, int z)
    {
        var d = Structure.Definition;
        int id = Turns switch
        {
            0 => Structure.At(x, y, z, 0),
            1 => Structure.At(z, y, d.SizeZ - 1 - x, 1),
            2 => Structure.At(d.SizeX - 1 - x, y, d.SizeZ - 1 - z, 2),
            _ => Structure.At(d.SizeX - 1 - z, y, x, 3)
        };
        return y < Layers ? id : Math.Min(id, 0);
    }

    // How much of a ruin's column is gone, 0 to 1. Neighbouring columns break off at similar heights.
    private float Missing(int x, int z)
    {
        const int cell = 3;
        float Corner(int cx, int cz) => (TerrainGenerator.TreeHash((int)Seed, cx, cz) >> 40) / (float)(1 << 24);
        float fx = x % cell / (float)cell, fz = z % cell / (float)cell;
        float near = float.Lerp(Corner(x / cell, z / cell), Corner(x / cell + 1, z / cell), fx);
        float far = float.Lerp(Corner(x / cell, z / cell + 1), Corner(x / cell + 1, z / cell + 1), fx);
        return float.Lerp(near, far, fz);
    }
}

/// <summary>
/// Where buildings stand: the world is divided into regions of <see cref="RegionSize"/> blocks, and some hold one
/// building, or a village around it (<see cref="VillagePlanner"/>), on open ground, cut into a slope or raised on a
/// foundation, with the front at ground level. Like the trees, this is a pure function of the world seed and the terrain
/// density, so near chunks, far levels, the server and every client agree without loading anything. What settlements
/// build later is added on top (<see cref="Add"/>). Thread safe.
/// </summary>
/// <param name="path">Block of a village's paths; 0 for none.</param>
/// <param name="street">Block of a city's streets; 0 for the one of paths.</param>
public sealed class StructurePlacement(TerrainGenerator terrain, IReadOnlyList<Structure> structures, ushort path = 0, ushort street = 0)
{
    public const int RegionSize = 1 << RegionShift;
    private const int RegionShift = 7;
    /// <summary>Share of regions that look for a place for a house; many find none.</summary>
    public const float Chance = 0.5f;
    /// <summary>Share of the regions left without a house that look for a place for a landmark.</summary>
    public const float LandmarkChance = 0.5f;
    private const int Attempts = 8, LandmarkAttempts = 24;
    /// <summary>Blocks below the floor that are filled where the ground is lower, without the building's slope.</summary>
    public const int FoundationDepth = 5;
    /// <summary>How far the ground may rise above the floor behind or beside the front.</summary>
    internal const int MaxCut = 4;
    /// <summary>Blocks in front of the door that must be open ground too, not a wall of earth.</summary>
    private const int Yard = 3;
    // The step of the search for ground: thinner layers go unnoticed.
    private const int Step = 8;
    /// <summary>Open air needed above the roof.</summary>
    private const int Headroom = 6;

    private readonly ConcurrentDictionary<(int X, int Z), PlacedRegion> _regions = new();
    /// <summary>Share of the regions outside the settlements of a planet that look for a place for a lonely house or ruin.</summary>
    public const float LonelyChance = 0.15f;
    /// <summary>Around the middle of a town and a city, so many blocks belong to it.</summary>
    private const int TownRadius = 110, CityRadius = 220;
    private const int SettlementAttempts = 60, MostPlans = 8;

    private readonly IReadOnlyList<Structure> _buildings = [.. structures.Where(s => !s.Definition.Outpost && !s.Definition.Grown && s.Definition.City is null)];
    private readonly Structure[] _outposts = [.. structures.Where(s => s.Definition.Outpost)];
    private readonly Dictionary<(int X, int Z), PlanetPlace> _settled = Settled(terrain.Planet);
    private readonly CityPlanner? _cityPlanner = terrain.Planet is null ? null : new CityPlanner(terrain, structures, street != 0 ? street : path);
    private readonly ConcurrentDictionary<int, Lazy<CityPlan?>> _cities = new();
    private readonly Structure[] _houses = [.. structures.Where(s => !s.Definition.Landmark && !s.Definition.Outpost && !s.Definition.Grown && s.Definition.City is null)];
    private readonly Structure[] _landmarks = terrain.Settings.Landmarks ? [.. structures.Where(s => s.Definition.Landmark)] : [];

    /// <summary>All buildings that may be put up, also those the generator leaves to the settlements.</summary>
    public IReadOnlyList<Structure> Structures => structures;

    /// <summary>What was planned for a region from the seed, and that together with what was built since.</summary>
    private sealed record PlacedRegion(Lazy<StructureRegion> Planned, Lazy<StructureRegion> Now);

    /// <summary>What stands in a region (<see cref="RegionSize"/> blocks, canonical coordinates).</summary>
    public StructureRegion InRegion(int x, int z) => (_regions.TryGetValue((x, z), out var known) ? known : Plan(x, z)).Now.Value;

    /// <summary>The region of a full-resolution chunk. The same object for as long as nothing is built there.</summary>
    internal StructureRegion RegionOf(ChunkCoord chunk) => InRegion(Region(chunk.X * 16), Region(chunk.Z * 16));

    // On its own: what the functions below hold on to would be made anew for every question, and each plant asks.
    private PlacedRegion Plan(int x, int z) => _regions.GetOrAdd((x, z), region =>
    {
        var planned = new Lazy<StructureRegion>(() =>
            _settled.TryGetValue(region, out var place) && (CityOf(place)?.Regions.GetValueOrDefault(region) ?? Settle(region.X, region.Z, place)) is { } settlement ? settlement
            // Landmarks take what the houses leave.
            : (Find(region.X, region.Z, _houses, 0x40B5E, Attempts, terrain.Planet is null ? Chance : LonelyChance)
                ?? Find(region.X, region.Z, _landmarks, 0x1A7D3, LandmarkAttempts, LandmarkChance)) is not { } site ? StructureRegion.Empty
            : (terrain.Planet is null ? new VillagePlanner(this, terrain, _buildings).Plan(site) : null) ?? new StructureRegion([site], StructureRegion.Empty.Path));
        return new(planned, planned);
    });

    // What was built while the world ran, by region. Only changed under its own lock; readers see whole regions.
    private readonly Dictionary<(int X, int Z), (StructureSite[] Sites, Dictionary<(int X, int Z), int> Path)> _grown = [];

    /// <summary>
    /// Puts up a building that was not planned, or puts it in the place of an added one with the same corner, and lays
    /// paths. Chunks that are generated from now on hold it; those that exist have to be told. False, and nothing
    /// happens, when something else stands there by now. May be called from any thread.
    /// </summary>
    /// <param name="ways">Ground heights of new path columns, in any region.</param>
    public bool Add(StructureSite site, IReadOnlyDictionary<(int X, int Z), int>? ways = null)
    {
        var home = (X: Region(site.X), Z: Region(site.Z));
        lock (_grown)
        {
            // Two settlements may have looked at the same place at once.
            if (!IsFree(site)) return false;
            var here = _grown.GetValueOrDefault(home, ([], []));
            _grown[home] = ([.. here.Sites.Where(s => (s.X, s.Z) != (site.X, site.Z)), site], here.Path);
            foreach (var way in (ways ?? new Dictionary<(int, int), int>()).GroupBy(cell => (X: Region(cell.Key.X), Z: Region(cell.Key.Z))))
            {
                var there = _grown.GetValueOrDefault(way.Key, ([], []));
                var path = new Dictionary<(int, int), int>(there.Path);
                foreach (var (cell, ground) in way) path[cell] = ground;
                _grown[way.Key] = (there.Sites, path);
                if (way.Key != home) Join(way.Key);
            }
            Join(home);
        }
        return true;
    }

    // Under the lock. Lazy, so that a world with many settlements need not plan them all when it starts.
    private void Join((int X, int Z) region)
    {
        var planned = Plan(region.X, region.Z).Planned;
        var (sites, path) = _grown[region];
        _regions[region] = new(planned, new(() =>
        {
            var before = planned.Value;
            if (path.Count == 0) return new StructureRegion([.. before.Sites, .. sites], before.Path) { Paving = before.Paving };
            var ways = new Dictionary<(int, int), int>(before.Path);
            foreach (var (cell, ground) in path) ways.TryAdd(cell, ground);
            return new StructureRegion([.. before.Sites, .. sites], ways) { Paving = before.Paving };
        }));
    }

    private bool IsFree(StructureSite site) => !_grown.TryGetValue((Region(site.X), Region(site.Z)), out var here)
        || here.Sites.All(s => (s.X, s.Z) == (site.X, site.Z) || !s.Meets(site.X, int.MinValue, site.Z, site.X + site.SizeX - 1, int.MaxValue, site.Z + site.SizeZ - 1));

    /// <summary>Whether a settlement whose middle is in one region may build in another: one of its own, or one where nothing was planned.</summary>
    internal bool MayGrowInto((int X, int Z) middle, (int X, int Z) region) => region == middle
        || (_settled.TryGetValue(region, out var place) ? _settled.TryGetValue(middle, out var own) && own.Point == place.Point
            : Plan(region.X, region.Z).Planned.Value is { Sites.Length: 0 });

    /// <summary>The city a region (canonical) belongs to; null in all others.</summary>
    internal CityPlan? CityIn((int X, int Z) region) => _settled.TryGetValue(region, out var place) ? CityOf(place) : null;

    /// <summary>What a path in this column (canonical coordinates) is made of; 0 for nothing.</summary>
    public ushort PavingAt(int x, int z) => PavingOf(InRegion(Region(x), Region(z)));

    private ushort PavingOf(StructureRegion region) => region.Paving != 0 ? region.Paving : path;

    /// <summary>The city at a place, planned as a whole when someone first asks; null for other places and where the ground allows none.</summary>
    public CityPlan? CityOf(PlanetPlace place) => place.Kind != PlaceKind.City || _cityPlanner is null ? null
        : _cities.GetOrAdd(place.Point, _ => new(() => _cityPlanner.Plan(place, region => _settled.TryGetValue(region, out var owner) && owner == place))).Value;

    // Which regions belong to which settlement: one for a village or outpost, several around the middle of a town or city.
    private static Dictionary<(int X, int Z), PlanetPlace> Settled(PlanetAtlas? planet)
    {
        var settled = new Dictionary<(int, int), PlanetPlace>();
        if (planet is null) return settled;
        foreach (var place in planet.Places.Where(p => p.Kind <= PlaceKind.Outpost).OrderBy(p => p.Kind))
        {
            var (x, z) = planet.Grid.Block(place.Point);
            settled.TryAdd((Region(x), Region(z)), place);
            int radius = place.Kind switch { PlaceKind.City => CityRadius, PlaceKind.Town => TownRadius, _ => 0 };
            for (int rx = Region(x - radius); rx <= Region(x + radius); rx++)
            for (int rz = Region(z - radius); rz <= Region(z + radius); rz++)
            {
                int dx = (rx << RegionShift) + RegionSize / 2 - x, dz = (rz << RegionShift) + RegionSize / 2 - z;
                if (dx * dx + dz * dz <= radius * radius) settled.TryAdd((Region(WorldWrap.Block(rx << RegionShift)), Region(WorldWrap.Block(rz << RegionShift))), place);
            }
        }
        return settled;
    }

    /// <summary>The part of a planet's settlement in a region: a village as near to its middle as the ground allows. Null when nothing fits.</summary>
    private StructureRegion? Settle(int regionX, int regionZ, PlanetPlace place)
    {
        bool outpost = place.Kind == PlaceKind.Outpost;
        var (middleX, middleZ) = terrain.Planet!.Grid.Block(place.Point);
        int minX = regionX * RegionSize, minZ = regionZ * RegionSize;
        // The other side of the border is as near.
        middleX = minX + Math.Clamp(WorldWrap.Block(middleX - minX), 0, RegionSize - 1);
        middleZ = minZ + Math.Clamp(WorldWrap.Block(middleZ - minZ), 0, RegionSize - 1);
        var biome = terrain.Biomes.At(middleX, middleZ);
        var kinds = outpost ? _outposts : VillagePlanner.Homes(_buildings, biome);
        if (kinds.Length == 0) return null;
        var size = place.Kind switch
        {
            // Farms and hamlets in front of the walls; where no city fits, it is a cluster of villages.
            PlaceKind.City => CityOf(place) is null ? new VillageSize(8, 12, 56, 160) : new VillageSize(3, 5, 44, 90),
            PlaceKind.Town => new VillageSize(6, 10, 52, 130),
            _ => new VillageSize(5, 9, 48, 110)
        };
        StructureSite? alone = null;
        int plans = 0;
        for (int attempt = 0; attempt < SettlementAttempts && plans < MostPlans; attempt++)
        {
            ulong hash = TerrainGenerator.TreeHash(terrain.Settings.Seed ^ 0x5E77 + attempt * 7919, regionX, regionZ);
            int away = outpost ? 3 + attempt / 6 : 10 + attempt / 2;
            var structure = kinds[(int)((hash >> 40) % (ulong)kinds.Length)];
            int width = Math.Max(structure.Definition.SizeX, structure.Definition.SizeZ);
            int x = Math.Clamp(middleX + (int)(hash % (ulong)(2 * away + 1)) - away - width / 2, minX, minX + RegionSize - width);
            int z = Math.Clamp(middleZ + (int)((hash >> 16) % (ulong)(2 * away + 1)) - away - width / 2, minZ, minZ + RegionSize - width);
            foreach (int ground in GroundAt(x + width / 2, z + width / 2))
            {
                if (Fit(new StructureSite(structure, x, 0, z, (int)(hash >> 32 & 3), hash), width, ground) is not { } site) continue;
                alone ??= site;
                if (outpost) return new StructureRegion([site], StructureRegion.Empty.Path);
                plans++;
                if (new VillagePlanner(this, terrain, _buildings).Plan(site, size) is { } village) return village;
                break;
            }
        }
        return alone is null ? null : new StructureRegion([alone], StructureRegion.Empty.Path);
    }

    /// <summary>Whether a block (canonical coordinates) lies in the box of a building.</summary>
    internal bool IsBuilt(int x, int y, int z) => InRegion(Region(x), Region(z)).Sites.Any(site => site.Meets(x, y, z, x, y, z));

    /// <summary>
    /// What half a block on the ground of a column may be: the ground's own block, the path of a village where one runs, or 0
    /// (nothing) in a building.
    /// </summary>
    /// <param name="y">The cell above the ground.</param>
    internal ushort GroundUnder(int x, int y, int z, ushort ground)
    {
        var region = InRegion(Region(x), Region(z));
        foreach (var site in region.Sites) if (site.Meets(x, y, z, x, y, z)) return 0;
        ushort paving = PavingOf(region);
        return paving != 0 && region.Path.TryGetValue((x, z), out int paved) && paved == y - 1 ? paving : ground;
    }

    /// <summary>Whether a chunk of any level holds part of a building.</summary>
    public bool AnyWithin(ChunkCoord node)
    {
        int size = 16 << node.LodLevel;
        int x = node.X * size, y = node.Y * size, z = node.Z * size;
        for (int rx = Region(x); rx <= Region(x + size - 1); rx++)
        for (int rz = Region(z); rz <= Region(z + size - 1); rz++)
            if (InRegion(rx, rz).Meets(x, y, z, x + size - 1, y + size - 1, z + size - 1)) return true;
        return false;
    }

    /// <summary>The inhabited houses whose door is at most <paramref name="distance"/> blocks from a place.</summary>
    public IEnumerable<Residence> ResidencesNear(Vector3 place, float distance)
    {
        int x = (int)MathF.Floor(place.X), z = (int)MathF.Floor(place.Z), reach = (int)distance + StructureDefinition.MaxWidth;
        for (int rx = Region(x - reach); rx <= Region(x + reach); rx++)
        for (int rz = Region(z - reach); rz <= Region(z + reach); rz++)
            foreach (var home in InRegion(rx, rz).Residences)
                if (Vector3.Distance(home.Door, place) <= distance) yield return home;
    }

    /// <summary>What an untouched chest at this block (canonical coordinates) holds; null when no building has a <paramref name="chest"/> there.</summary>
    public IReadOnlyList<(ushort Block, int Count)>? LootAt(int x, int y, int z, ushort chest)
    {
        foreach (var site in InRegion(Region(x), Region(z)).Sites)
            if (y >= site.FloorY && site.Meets(x, y, z, x, y, z) && site.At(x - site.X, y - site.FloorY, z - site.Z) == chest)
                return site.LootAt(x - site.X, y - site.FloorY, z - site.Z);
        return null;
    }

    /// <summary>Whether a plant at this block (canonical coordinates) would grow into a building or on a path.</summary>
    public bool Blocks(int x, int y, int z, int distance)
    {
        if (terrain.OnPath(x, z, distance)) return true;
        for (int rx = Region(x - distance); rx <= Region(x + distance); rx++)
        for (int rz = Region(z - distance); rz <= Region(z + distance); rz++)
            foreach (var site in InRegion(rx, rz).Sites)
                // Trees below it on a slope still reach its walls.
                if (site.Meets(x - distance, y - 4, z - distance, x + distance, y + 12, z + distance)) return true;
        return InRegion(Region(x), Region(z)).Path.TryGetValue((x, z), out int ground) && Math.Abs(ground + 1 - y) <= 1;
    }

    /// <summary>Writes the part of a building that lies in a full-resolution chunk; makes the blocks when it was all air.</summary>
    public void Place(ChunkCoord coord, ref ushort[]? blocks)
    {
        int cx = coord.X * 16, cy = coord.Y * 16, cz = coord.Z * 16;
        // A region is a whole number of chunks and a building stays inside its region.
        var region = InRegion(Region(cx), Region(cz));
        ushort paving = PavingOf(region);
        if (paving != 0 && blocks is not null && region.Path.Count > 0)
            for (int x = cx; x < cx + 16; x++)
            for (int z = cz; z < cz + 16; z++)
            {
                if (!region.Path.TryGetValue((x, z), out int ground) || ground < cy || ground > cy + 15) continue;
                ref ushort top = ref blocks[ChunkData.ToIndex(x - cx, ground - cy, z - cz)];
                if (top != 0) top = paving; // A cave may have opened the ground.
            }
        foreach (var site in region.Sites)
            if (site.Meets(cx, cy, cz, cx + 15, cy + 15, cz + 15)) Place(site, cx, cy, cz, blocks ??= new ushort[ChunkData.BlockCount]);
    }

    /// <summary>Writes the part of a building that lies in the full-resolution chunk with this lowest corner.</summary>
    internal static void Place(StructureSite site, int cx, int cy, int cz, ushort[] blocks)
    {
        for (int x = Math.Max(cx, site.X); x < Math.Min(cx + 16, site.X + site.SizeX); x++)
        for (int z = Math.Max(cz, site.Z); z < Math.Min(cz + 16, site.Z + site.SizeZ); z++)
        {
            int ground = site.GroundY;
            // Beside the floor only an overhanging roof is put up; the ground is neither filled nor cut there.
            bool floor = site.At(x - site.X, ground - site.FloorY, z - site.Z) >= 0;
            for (int y = Math.Max(cy, site.MinY); y <= Math.Min(cy + 15, site.MaxY); y++)
            {
                ref ushort block = ref blocks[ChunkData.ToIndex(x - cx, y - cy, z - cz)];
                int id = y < site.FloorY ? -1 : site.At(x - site.X, y - site.FloorY, z - site.Z);
                if (y >= ground)
                {
                    if (id > 0 || id == 0 && floor) block = (ushort)id;
                }
                else if (id >= 0) block = (ushort)id; // A room under the earth.
                else if (floor && block == 0 && y >= ground - site.Foundation) block = site.Structure.Foundation;
            }
        }
    }

    /// <summary>The region a block (canonical coordinates) belongs to, along one axis.</summary>
    internal static int Region(int block) => block >> RegionShift;

    private StructureSite? Find(int regionX, int regionZ, Structure[] kinds, int salt, int attempts, float chance)
    {
        if (kinds.Length == 0) return null;
        int seed = terrain.Settings.Seed;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            ulong hash = TerrainGenerator.TreeHash(seed ^ salt + attempt * 7919, regionX, regionZ);
            if (attempt == 0 && (hash >> 40) / (float)(1 << 24) >= chance) return null;
            int x = regionX * RegionSize + (int)(hash % (RegionSize - StructureDefinition.MaxWidth));
            int z = regionZ * RegionSize + (int)((hash >> 8) % (RegionSize - StructureDefinition.MaxWidth));
            var biome = terrain.Biomes.At(x, z);
            if (Pick(kinds, biome, (hash >> 16 & 0xFFFF) / 65536f) is not { } structure) continue;
            int size = Math.Max(structure.Definition.SizeX, structure.Definition.SizeZ);
            if (!terrain.IsOnMap(x - Yard, z - Yard) || !terrain.IsOnMap(x + size + Yard, z + size + Yard)) continue;
            foreach (int ground in GroundAt(x + size / 2, z + size / 2))
                if (Fit(new StructureSite(structure, x, 0, z, (int)(hash >> 32 & 3), hash), size, ground) is { } site) return site;
        }
        return null;
    }

    private static Structure? Pick(Structure[] kinds, Biome biome, float roll)
    {
        float total = kinds.Where(s => s.Definition.Biomes.Contains(biome)).Sum(s => s.Definition.Weight);
        float pick = roll * total;
        foreach (var s in kinds)
            if (s.Definition.Biomes.Contains(biome) && (pick -= s.Definition.Weight) < 0) return s;
        return null;
    }

    /// <summary>Highest solid block of every layer of ground in a column (the terrain has floating islands), top first.</summary>
    internal List<int> GroundAt(int x, int z)
    {
        var (lowest, highest) = terrain.GroundSpan(x, z);
        int count = Math.Max(0, highest - lowest) / Step + 1;
        var solid = Solid(Enumerable.Range(0, count).Select(i => (x, lowest + i * Step, z)).ToArray());
        var found = new List<int>();
        for (int i = count - 2; i >= 0; i--)
        {
            if (!solid[i] || solid[i + 1]) continue;
            int y = lowest + i * Step;
            for (int half = Step / 2; half > 0; half /= 2)
                if (Solid([(x, y + half, z)])[0]) y += half;
            found.Add(y);
        }
        return found;
    }

    /// <summary>
    /// Turns the building until its front (the side of the first row in its file) opens onto the ground around
    /// <paramref name="ground"/> and the rest fits the slope; null when no turn does.
    /// </summary>
    internal StructureSite? Fit(StructureSite site, int size, int ground)
    {
        // Ground heights of a square that holds every turn, and the yard around it.
        int fill = site.Foundation, cut = MaxCut + site.Structure.Definition.Slope, span = fill + cut + 2;
        int low = ground - fill, side = size + 2 * Yard;
        if (!MayFit(site, low, low + span - 1)) return null;
        var solid = SolidBox(site.X - Yard, low, site.Z - Yard, side, span, side);
        int? Height(int x, int z) // Counted from the site's corner; null when it lies outside the span.
        {
            int column = ((x + Yard) * side + z + Yard) * span;
            if (!solid[column] || solid[column + span - 1]) return null;
            int top = 0;
            while (solid[column + top + 1]) top++;
            return low + top;
        }

        bool HangsOver((int X, int Z) place)
        {
            int column = ((place.X + Yard) * side + place.Z + Yard) * span, top = 0;
            while (top < span && solid[column + top]) top++;
            while (top < span && !solid[column + top]) top++;
            return top < span;
        }

        for (int turn = 0; turn < 4; turn++)
        {
            var turned = site with { Turns = (site.Turns + turn) % 4 };
            int width = turned.SizeX, depth = turned.SizeZ;
            int front = site.Structure.Definition.SizeX;
            int? HeightAt((int X, int Z) place) => Height(place.X, place.Z);
            if (HeightAt(turned.Front(front / 2, 1)) is not { } floor) continue;
            bool fits = true;
            for (int along = 1; along < front - 1 && fits; along++)
                for (int away = 1; away <= Yard && fits; away++)
                {
                    var place = turned.Front(along, away);
                    fits = HeightAt(place) is { } y && y <= floor + 1 && y >= terrain.WaterAt(WorldWrap.Block(site.X + place.X), WorldWrap.Block(site.Z + place.Z));
                }
            // Rock may hang over the way in.
            for (int away = 1; away <= Yard && fits; away++)
                fits = !HangsOver(turned.Front(front / 2, away));
            for (int x = 0; x < width && fits; x++)
                for (int z = 0; z < depth && fits; z++)
                    fits = Height(x, z) is { } y && y >= terrain.LowestSoilY && y >= floor - fill && y <= floor + cut
                        && y >= terrain.WaterAt(site.X + x, site.Z + z) && !terrain.OnPath(site.X + x, site.Z + z, 1);
            if (fits && IsOpenAbove(turned, floor) && IsRockBelow(turned, floor)) return turned with { FloorY = floor - site.Structure.Definition.Sunk };
        }
        return null;
    }

    /// <summary>
    /// Nine columns that every turn covers, before all of them are looked at: most places fail here already. Never says
    /// no to a place that would fit.
    /// </summary>
    private bool MayFit(StructureSite site, int low, int high)
    {
        int reach = Math.Min(site.SizeX, site.SizeZ) - 1;
        var ends = new (int, int, int)[18];
        for (int c = 0; c < 9; c++)
        {
            int x = site.X + c % 3 * reach / 2, z = site.Z + c / 3 * reach / 2;
            (ends[c], ends[c + 9]) = ((x, low, z), (x, high, z));
        }
        var solid = Solid(ends);
        for (int c = 0; c < 9; c++)
            if (!solid[c] || solid[c + 9]) return false;
        return true;
    }

    private bool IsOpenAbove(StructureSite site, int floor)
    {
        var above = new List<(int, int, int)>();
        for (int y = floor + MaxCut + site.Structure.Definition.Slope + 1; y <= floor + site.Structure.Definition.SizeY + Headroom; y += 2)
        for (int c = 0; c < 9; c++)
            above.Add((site.X + c % 3 * (site.SizeX - 1) / 2, y, site.Z + c / 3 * (site.SizeZ - 1) / 2));
        return !Solid([.. above]).Contains(true);
    }

    // The floating islands are thin in places: a sunk room must not hang out below.
    private bool IsRockBelow(StructureSite site, int floor)
    {
        int sunk = site.Structure.Definition.Sunk;
        if (sunk == 0) return true;
        var below = new List<(int, int, int)>();
        for (int y = floor - sunk - 1; y < floor - 1; y += 3)
        for (int c = 0; c < 9; c++)
            below.Add((site.X + c % 3 * (site.SizeX - 1) / 2, y, site.Z + c / 3 * (site.SizeZ - 1) / 2));
        return !Solid([.. below]).Contains(false);
    }

    private bool[] Solid((int X, int Y, int Z)[] cells) => terrain.SampleSolid(cells.Length, i => cells[i]);

    /// <summary>Whether the blocks of a box are rock, column by column along Z and then X, each from below.</summary>
    internal bool[] SolidBox(int x, int y, int z, int sizeX, int sizeY, int sizeZ) =>
        terrain.SampleSolid(sizeX * sizeY * sizeZ, i => (x + i / (sizeY * sizeZ), y + i % sizeY, z + i / sizeY % sizeZ));
}
