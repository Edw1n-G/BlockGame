using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Terrain.Structures;

/// <summary>What stands in one region of <see cref="StructurePlacement"/>.</summary>
/// <param name="Path">Ground height of every column that is part of a path.</param>
public sealed record StructureRegion(StructureSite[] Sites, Dictionary<(int X, int Z), int> Path)
{
    public static readonly StructureRegion Empty = new([], new Dictionary<(int, int), int>());

    /// <summary>What the paths are made of; 0 for the usual block of a path.</summary>
    public ushort Paving { get; init; }

    /// <summary>The houses someone lives in. Several of them are a village and know where it meets.</summary>
    public IReadOnlyList<Residence> Residences { get; } = FindResidences(Sites);

    private readonly (int Low, int High) _pathHeights = Path.Count == 0 ? (int.MaxValue, int.MinValue) : (Path.Values.Min(), Path.Values.Max());

    private static IReadOnlyList<Residence> FindResidences(IReadOnlyList<StructureSite> sites)
    {
        var homes = sites.Select(s => s.Residence).OfType<Residence>().ToArray();
        if (homes.Length < 2) return homes;
        var well = sites.FirstOrDefault(s => s.Structure.Definition.Square);
        var square = well == null ? homes[0].Garden : new Vector3(well.X + well.SizeX / 2f, well.FloorY + 1, well.Z + well.SizeZ / 2f);
        homes = Array.ConvertAll(homes, h => h with { Square = square });
        foreach (var site in sites.Where(s => s.Structure.Definition.Garden))
        {
            var field = new VillageField(site.X, site.Z, site.X + site.SizeX - 1, site.Z + site.SizeZ - 1, site.FloorY + 1);
            // The nearest one who has none yet works on it.
            int farmer = Enumerable.Range(0, homes.Length).Where(i => homes[i].Field == null)
                .OrderBy(i => Vector3.DistanceSquared(homes[i].Door, field.Centre)).FirstOrDefault(-1);
            if (farmer >= 0) homes[farmer] = homes[farmer] with { Field = field };
        }
        return homes;
    }

    /// <summary>Whether a box of blocks (last ones included) holds part of a building or path.</summary>
    public bool Meets(int minX, int minY, int minZ, int maxX, int maxY, int maxZ)
    {
        foreach (var site in Sites)
            if (site.Meets(minX, minY, minZ, maxX, maxY, maxZ)) return true;
        // The streets of a city have thousands of columns.
        if (minY > _pathHeights.High || maxY < _pathHeights.Low) return false;
        foreach (var ((x, z), y) in Path)
            if (x >= minX && x <= maxX && z >= minZ && z <= maxZ && y >= minY && y <= maxY) return true;
        return false;
    }
}

/// <summary>How large a village becomes: from how many houses to how many, and how far from its square they stand.</summary>
/// <param name="Attempts">How many places are tried.</param>
internal readonly record struct VillageSize(int MinHouses, int MaxHouses, int Radius, int Attempts);

/// <summary>
/// Turns some houses into villages: more houses of the same biome around a square in front of the first one, all
/// joined by paths one can walk. A house no path reaches is left out, and too few houses make no village. Everything
/// stays inside the region and depends only on the seed and the terrain density, like <see cref="StructurePlacement"/>.
/// </summary>
internal sealed class VillagePlanner(StructurePlacement placement, TerrainGenerator terrain, IReadOnlyList<Structure> structures)
{
    /// <summary>Share of inhabited houses that try to become a village; steep ground stops many.</summary>
    public const float Chance = 0.6f;
    public const int MinHouses = 3, MaxHouses = 6;
    /// <summary>Most fields beside the houses.</summary>
    public const int MaxGardens = 3;
    /// <summary>The ground kept free between two buildings.</summary>
    private const int Gap = 4;
    /// <summary>Largest difference between the floor of the first house and any other.</summary>
    private const int MaxRise = 8;
    private static readonly VillageSize Usual = new(MinHouses, MaxHouses, 34, 40);
    /// <summary>On a planet a road is looked for so far around the houses.</summary>
    private const int RoadMargin = 24;

    /// <summary>The village around a house, or null when it stays alone.</summary>
    /// <param name="planned">Its size where a planet has a settlement; without it, chance decides whether there is a village.</param>
    public StructureRegion? Plan(StructureSite first, VillageSize? planned = null)
    {
        if (!first.Structure.Definition.Inhabited || planned is null && Fraction(first.Seed, 0) >= Chance) return null;
        var size = planned ?? Usual;
        int seed = (int)(first.Seed >> 20);
        var (frontX, frontZ) = first.Front(first.Structure.Definition.SizeX / 2, 11);
        int squareX = first.X + frontX, squareZ = first.Z + frontZ;
        var biome = terrain.Biomes.At(first.X, first.Z);
        var houses = planned is null ? [.. structures.Where(s => s.Definition.Inhabited && s.Definition.Biomes.Contains(biome))] : Homes(structures, biome);
        var sites = new List<StructureSite> { first };

        if (structures.FirstOrDefault(s => s.Definition.Square) is { } square)
            for (int i = 0; i < 9 && sites.Count == 1; i++)
                TryAdd(sites, square, squareX + (i % 3 - 1) * 4 - square.Definition.SizeX / 2, squareZ + (i / 3 - 1) * 4 - square.Definition.SizeZ / 2,
                    squareX, squareZ, first.Seed ^ 0x5A);
        var centre = sites.Count > 1 ? sites[1] : null;

        // The nearest places first, so the houses stand together.
        int wanted = size.MinHouses + (int)(Fraction(first.Seed, 1) * (size.MaxHouses - size.MinHouses + 1)) + sites.Count - 1;
        var spots = Enumerable.Range(0, size.Attempts).Select(i => TerrainGenerator.TreeHash(seed, i, 77))
            .Select(hash => (Hash: hash, X: squareX + (int)(hash % (ulong)(2 * size.Radius)) - size.Radius, Z: squareZ + (int)((hash >> 8) % (ulong)(2 * size.Radius)) - size.Radius))
            .OrderBy(s => (s.X - squareX) * (s.X - squareX) + (s.Z - squareZ) * (s.Z - squareZ));
        foreach (var (hash, x, z) in spots)
        {
            if (sites.Count >= wanted) break;
            TryAdd(sites, houses[(int)((hash >> 20) % (ulong)houses.Length)], x, z, squareX, squareZ, hash);
        }
        if (Houses(sites) < MinHouses) return null;

        // Fields come last, into the gaps, so that they move no house.
        var gardens = structures.Where(s => s.Definition.Garden && s.Definition.Biomes.Contains(planned is null ? biome : HomeLike(structures, biome))).ToList();
        int beside = sites.Count + (int)(Fraction(first.Seed, 2) * MaxGardens) + 1;
        if (gardens.Count > 0)
            foreach (var (hash, x, z) in spots)
            {
                if (sites.Count >= beside) break;
                TryAdd(sites, gardens[(int)((hash >> 30) % (ulong)gardens.Count)], x, z, squareX, squareZ, hash ^ 0x6A);
            }

        var ground = new PathGround(placement, terrain, sites);
        var ways = ground.From(first);
        if (sites.Any(s => s.Structure.Definition.Inhabited && !ways.Reaches(s)) && sites.RemoveAll(s => s.Structure.Definition.Garden) > 0)
        {
            // Perhaps a field is in the way.
            ground = new PathGround(placement, terrain, sites);
            ways = ground.From(first);
        }
        sites.RemoveAll(s => !ways.Reaches(s));
        if (Houses(sites) < MinHouses) return null;
        if (centre is not null && sites.Contains(centre)) ways = ground.From(centre);
        return new StructureRegion([.. sites], ways.Paths(sites));
    }

    /// <summary>The houses people build in a biome; in one without any of its own, those of a land like it.</summary>
    public static Structure[] Homes(IReadOnlyList<Structure> structures, Biome biome)
    {
        var like = HomeLike(structures, biome);
        return [.. structures.Where(s => s.Definition.Inhabited && s.Definition.Biomes.Contains(like))];
    }

    private static Biome HomeLike(IReadOnlyList<Structure> structures, Biome biome) =>
        structures.Any(s => s.Definition.Inhabited && s.Definition.Biomes.Contains(biome)) ? biome : biome switch
        {
            Biome.Savanna or Biome.Badlands => Biome.Desert,
            Biome.Tundra => Biome.Snowy,
            Biome.Autumn => Biome.Forest,
            _ => Biome.Meadow
        };

    private static int Houses(List<StructureSite> sites) => sites.Count(s => s.Structure.Definition.Inhabited);

    private static float Fraction(ulong seed, int salt) => (TerrainGenerator.TreeHash((int)seed, salt, 31) >> 40) / (float)(1 << 24);

    private void TryAdd(List<StructureSite> sites, Structure structure, int x, int z, int squareX, int squareZ, ulong seed)
    {
        int size = Math.Max(structure.Definition.SizeX, structure.Definition.SizeZ);
        var first = sites[0];
        // The whole square that any turn fits into stays in the region, and away from the others and their front gardens.
        if (!SameRegion(x, first.X) || !SameRegion(x + size - 1, first.X) || !SameRegion(z, first.Z) || !SameRegion(z + size - 1, first.Z)) return;
        if (sites.Any(s => s.Meets(x - Gap, int.MinValue, z - Gap, x + size - 1 + Gap, int.MaxValue, z + size - 1 + Gap))) return;
        // With its front to the square, if the ground allows.
        int dx = squareX - (x + size / 2), dz = squareZ - (z + size / 2);
        int turns = Math.Abs(dx) > Math.Abs(dz) ? dx > 0 ? 1 : 3 : dz > 0 ? 2 : 0;
        foreach (int ground in placement.GroundAt(x + size / 2, z + size / 2))
            if (Math.Abs(ground - first.FloorY) <= MaxRise
                && placement.Fit(new StructureSite(structure, x, 0, z, turns, seed), size, ground) is { } site
                && Math.Abs(site.FloorY - first.FloorY) <= MaxRise)
            {
                sites.Add(site);
                return;
            }
    }

    private static bool SameRegion(int a, int b) =>
        (int)Math.Floor(a / (double)StructurePlacement.RegionSize) == (int)Math.Floor(b / (double)StructurePlacement.RegionSize);

    /// <summary>The ground between the buildings, as heights one can walk on.</summary>
    private sealed class PathGround
    {
        private readonly TerrainGenerator _terrain;
        private readonly int _minX, _minZ, _width, _depth;
        private readonly int[] _heights; // int.MinValue where no path may go.

        public PathGround(StructurePlacement placement, TerrainGenerator terrain, List<StructureSite> sites)
        {
            _terrain = terrain;
            int margin = terrain.Planet is null ? 6 : RoadMargin;
            // Inside the region, so that neighbours never need to know about this one.
            int regionX = sites[0].X & -StructurePlacement.RegionSize, regionZ = sites[0].Z & -StructurePlacement.RegionSize;
            _minX = Math.Max(regionX, sites.Min(s => s.X) - margin);
            _minZ = Math.Max(regionZ, sites.Min(s => s.Z) - margin);
            _width = Math.Min(regionX + StructurePlacement.RegionSize, sites.Max(s => s.X + s.SizeX) + margin) - _minX;
            _depth = Math.Min(regionZ + StructurePlacement.RegionSize, sites.Max(s => s.Z + s.SizeZ) + margin) - _minZ;
            int low = sites.Min(s => s.FloorY) - 3, span = sites.Max(s => s.FloorY) + 5 - low;
            var cells = new (int, int, int)[_width * _depth * span];
            for (int x = 0, i = 0; x < _width; x++)
            for (int z = 0; z < _depth; z++)
            for (int k = 0; k < span; k++) cells[i++] = (_minX + x, low + k, _minZ + z);
            var solid = placement.Solid(cells);
            _heights = new int[_width * _depth];
            for (int c = 0; c < _heights.Length; c++)
            {
                int top = span - 1;
                while (top >= 0 && solid[c * span + top]) top--;
                bool open = top == span - 1;
                while (top >= 0 && !solid[c * span + top]) top--;
                _heights[c] = open && top >= 0 && low + top >= terrain.LowestSoilY
                    && low + top >= terrain.WaterAt(_minX + c / _depth, _minZ + c % _depth) ? low + top : int.MinValue;
            }
            foreach (var site in sites)
                for (int x = site.X; x < site.X + site.SizeX; x++)
                for (int z = site.Z; z < site.Z + site.SizeZ; z++) _heights[Index(x, z)] = int.MinValue;
        }

        private int Index(int x, int z) => (x - _minX) * _depth + z - _minZ;

        private int Door(StructureSite site)
        {
            var (x, z) = site.Front(site.Structure.Definition.SizeX / 2, 1);
            (x, z) = (x + site.X - _minX, z + site.Z - _minZ);
            return x >= 0 && z >= 0 && x < _width && z < _depth && _heights[x * _depth + z] != int.MinValue ? x * _depth + z : -1;
        }

        /// <summary>The easiest way to every place from the front of a building, with steps of one block at most.</summary>
        public Ways From(StructureSite start)
        {
            var from = new int[_heights.Length];
            Array.Fill(from, -1);
            var cost = new float[_heights.Length];
            Array.Fill(cost, float.MaxValue);
            var open = new PriorityQueue<int, (float, int)>();
            int door = Door(start);
            if (door >= 0)
            {
                (cost[door], from[door]) = (0, door);
                open.Enqueue(door, (0, door));
            }
            while (open.TryDequeue(out int cell, out var reached))
            {
                if (reached.Item1 > cost[cell]) continue;
                int x = cell / _depth, z = cell % _depth;
                if (x > 0) Step(cell - _depth);
                if (x < _width - 1) Step(cell + _depth);
                if (z > 0) Step(cell - 1);
                if (z < _depth - 1) Step(cell + 1);

                void Step(int next)
                {
                    if (_heights[next] == int.MinValue) return;
                    int rise = Math.Abs(_heights[next] - _heights[cell]);
                    // A turn costs a little: long straight pieces look laid out, staircases across a meadow do not.
                    bool turn = from[cell] != cell && next - cell != cell - from[cell];
                    float total = cost[cell] + 1 + 2 * rise + (turn ? 0.4f : 0);
                    if (rise > 1 || total >= cost[next]) return;
                    (cost[next], from[next]) = (total, cell);
                    open.Enqueue(next, (total, next));
                }
            }
            return new Ways(this, from, cost);
        }

        public sealed class Ways(PathGround ground, int[] from, float[] cost)
        {
            public bool Reaches(StructureSite site) => ground.Door(site) is >= 0 and var door && from[door] >= 0;

            // Where the way to a road of the planet meets it; -1 without one.
            private int NearestRoad()
            {
                int nearest = -1;
                if (ground._terrain.Planet is null) return nearest;
                for (int cell = 0; cell < from.Length; cell++)
                    if (from[cell] >= 0 && (nearest < 0 || cost[cell] < cost[nearest])
                        && ground._terrain.OnPath(ground._minX + cell / ground._depth, ground._minZ + cell % ground._depth)) nearest = cell;
                return nearest;
            }

            /// <summary>The paths to all buildings and to the nearest road, two blocks wide where the ground is even enough.</summary>
            public Dictionary<(int X, int Z), int> Paths(List<StructureSite> sites)
            {
                var path = new Dictionary<(int, int), int>();
                foreach (var site in sites) Lead(ground.Door(site));
                Lead(NearestRoad());
                return path;

                void Lead(int cell)
                {
                    for (; cell >= 0; cell = from[cell] == cell ? -1 : from[cell])
                    {
                        Add(cell, cell);
                        if (cell % ground._depth < ground._depth - 1) Add(cell + 1, cell);
                        if (cell / ground._depth < ground._width - 1) Add(cell + ground._depth, cell);
                    }
                }

                void Add(int cell, int beside)
                {
                    int y = ground._heights[cell];
                    if (y != int.MinValue && Math.Abs(y - ground._heights[beside]) <= 1)
                        path[(ground._minX + cell / ground._depth, ground._minZ + cell % ground._depth)] = y;
                }
            }
        }
    }
}
