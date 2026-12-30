using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Terrain.Structures;

/// <summary>A place for a new building and the path that leads there.</summary>
/// <param name="Path">Ground heights of the path's columns; empty where the settlement has no paths.</param>
public sealed record BuildingSpot(StructureSite Site, IReadOnlyDictionary<(int X, int Z), int> Path);

/// <summary>
/// Finds room for what a settlement builds after the world was made: near its middle first, on ground as even as the
/// houses of the first day needed, off the roads and paths, and where a path can reach it. Reads only the terrain
/// density and what stands already, so no chunk has to be loaded. Takes milliseconds; may be used by any thread.
/// </summary>
public sealed class BuildingGround(StructurePlacement placement, TerrainGenerator terrain)
{
    /// <summary>How far from the middle one still builds.</summary>
    public const int Reach = 130;
    private const int Nearest = 12, Places = 260, MostPaths = 6;
    // A city grows in front of its walls.
    private const int CityReach = 230, NearestToMarket = 50, CityPlaces = 700;
    // How far around a building the roads of the planet are looked for, and how closely.
    private const int RoadStep = 5;
    // The ground kept free between two buildings.
    private const int Gap = 3;
    // How much higher or lower than the middle: some, and more the further away.
    private const int MaxRise = 8, RisePer = 10;
    // What is looked at around a building and the path it is to be joined to.
    private const int PathMargin = 10, MostPathWidth = 110;

    /// <summary>The middle of a settlement: its square, or its first house.</summary>
    /// <param name="City">Its plan, if it is a city that has one: then the middle is that of the market.</param>
    public readonly record struct Middle(int X, int Y, int Z, (int X, int Z) Region, Biome Biome, CityPlan? City = null);

    /// <summary>The middle of what was planned at a place of the planet; null where nothing found room and so nothing grows.</summary>
    public Middle? MiddleOf(int x, int z)
    {
        (x, z) = (WorldWrap.Block(x), WorldWrap.Block(z));
        var region = (StructurePlacement.Region(x), StructurePlacement.Region(z));
        if (placement.CityIn(region) is { } city)
        {
            int marketX = WorldWrap.Block(city.Market.X + city.Market.SizeX / 2), marketZ = WorldWrap.Block(city.Market.Z + city.Market.SizeZ / 2);
            // All of the market is paved.
            if (placement.InRegion(StructurePlacement.Region(marketX), StructurePlacement.Region(marketZ)).Path.TryGetValue((marketX, marketZ), out int y))
                return new Middle(marketX, y, marketZ, region, terrain.Biomes.At(x, z), city);
        }
        var sites = placement.InRegion(region.Item1, region.Item2).Sites;
        if ((sites.FirstOrDefault(s => s.Structure.Definition.Square) ?? sites.FirstOrDefault()) is not { } site) return null;
        return new Middle(site.X + site.SizeX / 2, site.GroundY, site.Z + site.SizeZ / 2, region, terrain.Biomes.At(site.X, site.Z));
    }

    /// <summary>
    /// The free lot nearest to the market of a city on which one of the city's buildings for a use fits; null when there is
    /// none. It stands on the street, so it needs no path.
    /// </summary>
    /// <param name="use">One of <see cref="CityUse"/>.</param>
    public BuildingSpot? FindLot(in Middle middle, string use, ulong roll, Func<StructureSite, bool> isFree)
    {
        if (middle.City is not { } city) return null;
        var (marketX, marketZ, biome) = (middle.X, middle.Z, middle.Biome);
        var kinds = placement.Structures.Where(s => s.Definition.City == use && s.Definition.Biomes.Contains(biome)).ToArray();
        foreach (var lot in city.Lots.OrderBy(lot => Square(lot.X - marketX) + Square(lot.Z - marketZ)))
        {
            // What the lot was made for fits any other building of its size as well.
            var (width, depth) = lot.Turns % 2 == 0 ? (lot.SizeX, lot.SizeZ) : (lot.SizeZ, lot.SizeX);
            var fit = kinds.Where(s => s.Definition.SizeX <= width && s.Definition.SizeZ <= depth).ToArray();
            if (fit.Length == 0) continue;
            var region = placement.InRegion(StructurePlacement.Region(lot.X), StructurePlacement.Region(lot.Z));
            if (region.Sites.Any(s => s.Meets(lot.X, int.MinValue, lot.Z, lot.X + lot.SizeX - 1, int.MaxValue, lot.Z + lot.SizeZ - 1))) continue;
            var structure = fit[(int)((roll >> 40) % (ulong)fit.Length)];
            int aside = (width - structure.Definition.SizeX) / 2, behind = depth - structure.Definition.SizeZ;
            // Its front stays on the street, the rest of the lot is yard.
            var (x, z) = lot.Turns switch { 0 => (aside, 0), 1 => (behind, aside), 2 => (aside, behind), _ => (0, aside) };
            // Several lots may get one in the same round.
            ulong seed = TerrainGenerator.TreeHash((int)roll, lot.X, lot.Z);
            var site = new StructureSite(structure, lot.X + x, lot.FloorY - structure.Definition.Sunk, lot.Z + z, lot.Turns, seed);
            if (isFree(site)) return new BuildingSpot(site, new Dictionary<(int, int), int>());
        }
        return null;
    }

    private static long Square(int way) => (long)WorldWrap.Block(way) * WorldWrap.Block(way);

    /// <summary>The nearest place where the building fits; null when there is none.</summary>
    /// <param name="roll">Decides which places are tried, so that not everything stands in the same pattern.</param>
    /// <param name="isFree">Whether nothing of a player would be lost there.</param>
    public BuildingSpot? Find(in Middle middle, Structure structure, ulong roll, Func<StructureSite, bool> isFree)
    {
        int size = Math.Max(structure.Definition.SizeX, structure.Definition.SizeZ), paths = 0;
        float turn = (roll & 0xFFFF) / 65536f * MathF.Tau;
        var (nearest, reach, places) = middle.City is null ? (Nearest, Reach, Places) : (NearestToMarket, CityReach, CityPlaces);
        for (int i = 0; i < places; i++)
        {
            // A sunflower's pattern: even everywhere, from the middle outwards.
            float away = nearest + (reach - nearest) * MathF.Sqrt(i / (float)places), angle = turn + i * 2.399963f;
            int x = WorldWrap.Block(middle.X + (int)(MathF.Cos(angle) * away) - size / 2);
            int z = WorldWrap.Block(middle.Z + (int)(MathF.Sin(angle) * away) - size / 2);
            if (!IsRoom(middle, x, z, size)) continue;
            int dx = WorldWrap.Block(middle.X - x - size / 2), dz = WorldWrap.Block(middle.Z - z - size / 2);
            // With its front to the middle, if the ground allows.
            int turns = Math.Abs(dx) > Math.Abs(dz) ? dx > 0 ? 1 : 3 : dz > 0 ? 2 : 0;
            foreach (int ground in placement.GroundAt(x + size / 2, z + size / 2))
            {
                if (Math.Abs(ground - middle.Y) > MaxRise + away / RisePer) continue;
                if (placement.Fit(new StructureSite(structure, x, 0, z, turns, roll), size, ground) is not { } site || !isFree(site)) continue;
                var ways = WaysNear(middle, site);
                // Far in front of a city nothing stands alone in the meadow; others will build along the way until it gets there.
                if (ways.Count == 0 && middle.City is not null) break;
                if (PathTo(site, ways) is { } path) return new BuildingSpot(site, path);
                if (++paths == MostPaths) return null;
                break;
            }
        }
        return null;
    }

    private bool IsRoom(in Middle middle, int x, int z, int size)
    {
        if (middle.City?.IsOutside(x, z, size, size) == false) return false;
        var region = (X: StructurePlacement.Region(x), Z: StructurePlacement.Region(z));
        if (region != (StructurePlacement.Region(x + size - 1), StructurePlacement.Region(z + size - 1))) return false;
        if (!terrain.IsOnMap(x, z) || !terrain.IsOnMap(x + size, z + size) || !placement.MayGrowInto(middle.Region, region)) return false;
        foreach (var (_, other) in Regions(x - Gap, z - Gap, x + size - 1 + Gap, z + size - 1 + Gap))
            foreach (var site in other.Sites)
                if (site.Meets(x - Gap, int.MinValue, z - Gap, x + size - 1 + Gap, int.MaxValue, z + size - 1 + Gap)) return false;
        var path = placement.InRegion(region.X, region.Z).Path;
        if (path.Count > 0)
            for (int px = x; px < x + size; px++)
            for (int pz = z; pz < z + size; pz++)
                if (path.ContainsKey((px, pz))) return false;
        return true;
    }

    // The columns around a building that belong to a path or road one may join.
    private List<(int X, int Z, int Y)> WaysNear(in Middle middle, StructureSite site)
    {
        int midX = site.X + site.SizeX / 2, midZ = site.Z + site.SizeZ / 2;
        const int half = MostPathWidth / 2;
        var columns = new List<(int X, int Z, int Y)>();
        foreach (var (at, region) in Regions(midX - half, midZ - half, midX + half, midZ + half))
            if (placement.MayGrowInto(middle.Region, at))
                foreach (var ((x, z), y) in region.Path)
                    if (Math.Abs(x - midX) <= half && Math.Abs(z - midZ) <= half && middle.City?.IsInside(x, z, 1, 1) != true) columns.Add((x, z, y));
        // The streets lie behind the walls. What leads to a gate is the road, or the way of someone who built before.
        if (middle.City is not null)
            for (int x = midX - half; x <= midX + half; x += RoadStep)
            for (int z = midZ - half; z <= midZ + half; z += RoadStep)
                if (terrain.IsOnMap(x, z) && terrain.OnPath(x, z) && !middle.City.IsInside(x, z, 1, 1)) columns.Add((x, z, terrain.GroundAt(x, z)));
        return columns;
    }

    // Null when there are paths and none can be reached.
    private Dictionary<(int X, int Z), int>? PathTo(StructureSite site, List<(int X, int Z, int Y)> columns)
    {
        int midX = site.X + site.SizeX / 2, midZ = site.Z + site.SizeZ / 2;
        // An outpost has none, and what lies apart is reached over the meadow.
        if (columns.Count == 0) return [];
        var near = columns.MinBy(c => (c.X - midX) * (c.X - midX) + (c.Z - midZ) * (c.Z - midZ));
        int minX = Math.Min(site.X, near.X) - PathMargin, minZ = Math.Min(site.Z, near.Z) - PathMargin;
        int maxX = Math.Max(site.X + site.SizeX, near.X) + PathMargin, maxZ = Math.Max(site.Z + site.SizeZ, near.Z) + PathMargin;
        int low = Math.Min(site.GroundY, near.Y) - 4, high = Math.Max(site.GroundY, near.Y) + 6;
        var sites = Regions(minX, minZ, maxX, maxZ).SelectMany(r => r.Region.Sites).Append(site);
        var ground = new PathGround(placement, terrain, sites, (minX, minZ), (maxX - minX + 1, maxZ - minZ + 1), low, high - low);
        var path = ground.From(site).PathTo(columns.Select(c => (c.X, c.Z)));
        // What a river or another settlement lies between stays as it is.
        if (path is null) return null;
        foreach (var cell in path.Keys.Where(cell => WorldWrap.Block(cell.X) != cell.X || WorldWrap.Block(cell.Z) != cell.Z).ToList()) path.Remove(cell);
        return path;
    }

    // What stands in the regions a box of columns meets.
    private IEnumerable<((int X, int Z) At, StructureRegion Region)> Regions(int minX, int minZ, int maxX, int maxZ)
    {
        const int size = StructurePlacement.RegionSize;
        for (int x = StructurePlacement.Region(minX); x <= StructurePlacement.Region(maxX); x++)
        for (int z = StructurePlacement.Region(minZ); z <= StructurePlacement.Region(maxZ); z++)
        {
            var at = (X: StructurePlacement.Region(WorldWrap.Block(x * size)), Z: StructurePlacement.Region(WorldWrap.Block(z * size)));
            yield return (at, placement.InRegion(at.X, at.Z));
        }
    }
}
