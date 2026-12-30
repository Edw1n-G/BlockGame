using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Terrain.Structures;

/// <summary>The ground between the buildings, as heights one can walk on.</summary>
internal sealed class PathGround
{
    private readonly TerrainGenerator _terrain;
    private readonly int _minX, _minZ, _width, _depth;
    private readonly int[] _heights; // int.MinValue where no path may go.

    /// <summary>The ground around the buildings of a village.</summary>
    /// <param name="margin">Blocks around them.</param>
    public static PathGround Between(StructurePlacement placement, TerrainGenerator terrain, List<StructureSite> sites, int margin)
    {
        // Inside the region, so that neighbours never need to know about this one.
        int regionX = sites[0].X & -StructurePlacement.RegionSize, regionZ = sites[0].Z & -StructurePlacement.RegionSize;
        int minX = Math.Max(regionX, sites.Min(s => s.X) - margin), minZ = Math.Max(regionZ, sites.Min(s => s.Z) - margin);
        int width = Math.Min(regionX + StructurePlacement.RegionSize, sites.Max(s => s.X + s.SizeX) + margin) - minX;
        int depth = Math.Min(regionZ + StructurePlacement.RegionSize, sites.Max(s => s.Z + s.SizeZ) + margin) - minZ;
        int low = sites.Min(s => s.FloorY) - 3;
        return new PathGround(placement, terrain, sites, (minX, minZ), (width, depth), low, sites.Max(s => s.FloorY) + 5 - low);
    }

    /// <param name="low">Lowest ground a path may run on.</param>
    /// <param name="span">Blocks from there up to where it must be open.</param>
    public PathGround(StructurePlacement placement, TerrainGenerator terrain, IEnumerable<StructureSite> sites, (int X, int Z) corner, (int X, int Z) size, int low, int span)
    {
        _terrain = terrain;
        ((_minX, _minZ), (_width, _depth)) = (corner, size);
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
            for (int x = Math.Max(_minX, site.X); x < Math.Min(_minX + _width, site.X + site.SizeX); x++)
            for (int z = Math.Max(_minZ, site.Z); z < Math.Min(_minZ + _depth, site.Z + site.SizeZ); z++) _heights[Index(x, z)] = int.MinValue;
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
            foreach (var site in sites) Lead(path, ground.Door(site));
            Lead(path, NearestRoad());
            return path;
        }

        /// <summary>The path to the nearest of some columns; null when it reaches none.</summary>
        public Dictionary<(int X, int Z), int>? PathTo(IEnumerable<(int X, int Z)> columns)
        {
            int nearest = -1;
            foreach (var (x, z) in columns)
                if (x >= ground._minX && z >= ground._minZ && x < ground._minX + ground._width && z < ground._minZ + ground._depth
                    && ground.Index(x, z) is var cell && from[cell] >= 0 && (nearest < 0 || cost[cell] < cost[nearest])) nearest = cell;
            if (nearest < 0) return null;
            var path = new Dictionary<(int, int), int>();
            Lead(path, nearest);
            return path;
        }

        private void Lead(Dictionary<(int, int), int> path, int cell)
        {
            for (; cell >= 0; cell = from[cell] == cell ? -1 : from[cell])
            {
                Add(cell, cell);
                if (cell % ground._depth < ground._depth - 1) Add(cell + 1, cell);
                if (cell / ground._depth < ground._width - 1) Add(cell + ground._depth, cell);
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
