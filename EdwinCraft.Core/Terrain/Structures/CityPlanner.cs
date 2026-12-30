using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Core.Terrain.Structures;

/// <summary>
/// Lays out the cities of a planet. Streets about 32 blocks apart divide the ground into quarters. The city grows from
/// its market over the quarters that are dry and level enough, so it follows the coast and the hills. A wall runs around
/// it, open where there is water, with gates for the roads. Houses stand side by side along the streets.
/// Like <see cref="StructurePlacement"/>, the result depends only on the seed and the ground. Thread safe.
/// </summary>
/// <param name="street">Block of the streets.</param>
internal sealed class CityPlanner(TerrainGenerator terrain, IReadOnlyList<Structure> structures, ushort street)
{
    /// <summary>So many quarters a city has at most, and at least; with fewer there is none.</summary>
    public const int MostQuarters = 19, FewestQuarters = 7;
    /// <summary>Blocks on the lower and on the upper side of a street's middle line that belong to it.</summary>
    internal const int StreetBelow = 3, StreetAbove = 3;

    private readonly Structure[] _buildings = [.. structures.Where(s => s.Definition.City is not null)];
    private readonly Structure[] _gardens = [.. structures.Where(s => s.Definition.Garden)];

    /// <param name="owns">Whether a region belongs to this city alone.</param>
    public CityPlan? Plan(PlanetPlace place, Func<(int X, int Z), bool> owns)
    {
        var (x, z) = terrain.Planet!.Grid.Block(place.Point);
        var biome = terrain.Biomes.At(x, z);
        var buildings = _buildings.Where(s => s.Definition.Biomes.Contains(biome)).ToArray();
        if (!CityUse.AlongStreets.Any(use => buildings.Any(b => b.Definition.City == use))) return null;
        return new Draft(terrain, buildings, [.. _gardens.Where(s => s.Definition.Biomes.Contains(biome))], street, owns, x, z).Finish();
    }

    /// <summary>
    /// One city while it is planned. Its coordinates go on over the border of the planet; only the finished plan has
    /// canonical ones. Directions are the quarter turns of a building that looks there: 0 is -z, 1 +x, 2 +z, 3 -x.
    /// </summary>
    private sealed class Draft
    {
        private const int RegionSize = StructurePlacement.RegionSize;
        /// <summary>Half the width of the area that is looked at.</summary>
        private const int Half = 256;
        private const int StreetsPerRegion = 4, StreetShift = 4;
        private const int Water = int.MinValue, Unknown = int.MaxValue;
        /// <summary>The wall lies so far outside the middle of the outermost street, and is so thick.</summary>
        private const int WallAway = 4, WallDepth = 4, TowerAway = 2, GateAway = 3, WallPiece = 8, ShortestWall = 14;
        /// <summary>So far in front of a gate nobody may build later.</summary>
        private const int Forecourt = 24;
        /// <summary>Steeper quarters are left out: the most blocks between their lowest and highest ground.</summary>
        private const int MostRelief = 13;
        private const float LeastLand = 0.8f;
        /// <summary>A building may stand so much deeper than the ground behind it, besides its slope.</summary>
        private const int MostCut = 5;
        /// <summary>One in so many lots stays free.</summary>
        private const int FreeLots = 9;
        /// <summary>So far from the last street the water may begin, and so much of it stays free behind a pier.</summary>
        private const int LongestBeach = 64, ClearWater = 6, MostPiers = 4, LongestBridge = 24;

        private readonly TerrainGenerator _terrain;
        private readonly Structure[] _buildings, _gardens;
        private readonly ushort _street;
        private readonly Func<(int X, int Z), bool> _owns;
        private readonly int _placeX, _placeZ, _left, _top, _seed;
        private readonly int[] _height = new int[4 * Half * Half];
        private readonly bool[] _taken = new bool[4 * Half * Half];
        private readonly int[] _linesX, _linesZ;
        private readonly List<StructureSite> _sites = [];
        private readonly List<CityLot> _lots = [];
        private readonly HashSet<(int X, int Z)> _paved = [];
        private readonly List<Box> _forecourts = [];
        private HashSet<(int I, int J)> _quarters = [];
        private int _rolls;

        public Draft(TerrainGenerator terrain, Structure[] buildings, Structure[] gardens, ushort street, Func<(int X, int Z), bool> owns, int x, int z)
        {
            (_terrain, _buildings, _gardens, _street, _owns, _placeX, _placeZ) = (terrain, buildings, gardens, street, owns, x, z);
            (_left, _top) = (x - Half, z - Half);
            _seed = (int)(TerrainGenerator.TreeHash(terrain.Settings.Seed ^ 0xC17E, x, z) >> 32);
            Array.Fill(_height, Unknown);
            _linesX = Lines(_left, 1);
            _linesZ = Lines(_top, 2);
        }

        /// <summary>The middles of the streets along one axis. One runs on every border of a region, so that no building crosses it.</summary>
        private int[] Lines(int from, int salt)
        {
            var lines = new List<int>();
            const int apart = RegionSize / StreetsPerRegion;
            for (int at = (from + apart) & -apart; at < from + 2 * Half - apart; at += apart)
                lines.Add(at % RegionSize == 0 ? at : at + (int)(TerrainGenerator.TreeHash(_seed, at, salt) >> 40) % (2 * StreetShift + 1) - StreetShift);
            return [.. lines];
        }

        public CityPlan? Finish()
        {
            if (Grow() is not { } market) return null;
            var square = Inside(market);
            PaveStreets(square);
            var outside = Outside();
            BuildWalls(outside);
            BuildPiers(outside);
            FurnishMarket(square);
            BuildLandmarks(market);
            foreach (var quarter in _quarters.OrderBy(q => Away(q, market)).ThenBy(q => q)) if (quarter != market) BuildQuarter(quarter);
            return Cut(square);
        }

        // ---- The ground ----

        private int Cell(int x, int z) => (z - _top) * 2 * Half + x - _left;

        /// <summary>The highest block of ground in a column, or <see cref="Water"/>.</summary>
        private int Height(int x, int z)
        {
            ref int height = ref _height[Cell(x, z)];
            if (height != Unknown) return height;
            int atX = WorldWrap.Block(x), atZ = WorldWrap.Block(z), ground = _terrain.GroundAt(atX, atZ);
            return height = ground < _terrain.LowestSoilY || ground < _terrain.WaterAt(atX, atZ) ? Water : ground;
        }

        private bool OnRoad(int x, int z, float wider = 0) => _terrain.OnPath(WorldWrap.Block(x), WorldWrap.Block(z), wider);

        private ulong Roll() => TerrainGenerator.TreeHash(_seed, _rolls++, 0x0C17);

        // ---- Quarters ----

        private readonly record struct Box(int X, int Z, int EndX, int EndZ)
        {
            public int SizeX => EndX - X;
            public int SizeZ => EndZ - Z;
        }

        /// <summary>A quarter without its streets.</summary>
        private Box Inside((int I, int J) q) => new(_linesX[q.I] + StreetAbove, _linesZ[q.J] + StreetAbove, _linesX[q.I + 1] - StreetBelow, _linesZ[q.J + 1] - StreetBelow);

        private int Away((int I, int J) a, (int I, int J) b)
        {
            int x = Middle(_linesX, a.I) - Middle(_linesX, b.I), z = Middle(_linesZ, a.J) - Middle(_linesZ, b.J);
            return (int)MathF.Sqrt(x * x + z * z);
        }

        private static int Middle(int[] lines, int i) => (lines[i] + lines[i + 1]) / 2;

        private static (int I, int J) Beside((int I, int J) q, int direction) => direction switch
        {
            0 => (q.I, q.J - 1), 1 => (q.I + 1, q.J), 2 => (q.I, q.J + 1), _ => (q.I - 1, q.J)
        };

        private readonly record struct Ground(float Land, int Relief);

        private Ground Survey((int I, int J) q)
        {
            const int step = 4, around = 16; // The wall around it belongs to the city, too.
            var box = Inside(q);
            if (box.X - around < _left || box.Z - around < _top || box.EndX + around >= _left + 2 * Half || box.EndZ + around >= _top + 2 * Half) return default;
            foreach (int x in new[] { box.X - around, box.EndX + around })
                foreach (int z in new[] { box.Z - around, box.EndZ + around })
                    if (!_owns(RegionOf(x, z))) return default;
            int land = 0, all = 0, low = int.MaxValue, high = int.MinValue;
            for (int x = box.X; x < box.EndX; x += step)
            for (int z = box.Z; z < box.EndZ; z += step, all++)
            {
                if (Height(x, z) is var y && y == Water) continue;
                land++;
                (low, high) = (Math.Min(low, y), Math.Max(high, y));
            }
            return new Ground(land / (float)all, land == 0 ? int.MaxValue : high - low);
        }

        /// <summary>Chooses the quarter of the market and those around it.</summary>
        private (int I, int J)? Grow()
        {
            var ground = new Dictionary<(int I, int J), Ground>();
            for (int i = 0; i < _linesX.Length - 1; i++)
                for (int j = 0; j < _linesZ.Length - 1; j++)
                    if (Survey((i, j)) is var g && g.Land >= LeastLand && g.Relief <= MostRelief) ground[(i, j)] = g;
            int FromPlace((int I, int J) q) => (int)MathF.Sqrt(Square(Middle(_linesX, q.I) - _placeX) + Square(Middle(_linesZ, q.J) - _placeZ));
            (int I, int J)? best = null;
            // The market lies level and near the place on the map, but not on the smaller side of a river.
            foreach (var market in ground.Where(g => g.Value.Land >= 1).OrderBy(g => FromPlace(g.Key) + 9 * g.Value.Relief).ThenBy(g => g.Key).Select(g => g.Key).Take(12))
            {
                var quarters = From(market, ground);
                if (quarters.Count < FewestQuarters || quarters.Count <= _quarters.Count) continue;
                (best, _quarters) = (market, quarters);
                if (quarters.Count == MostQuarters) break;
            }
            return best;
        }

        private static float Square(int a) => (float)a * a;

        private HashSet<(int I, int J)> From((int I, int J) market, Dictionary<(int I, int J), Ground> ground)
        {
            var grown = new HashSet<(int, int)>();
            var open = new PriorityQueue<(int I, int J), (float, int, int)>();
            var seen = new HashSet<(int, int)> { market };
            open.Enqueue(market, (0, 0, 0));
            while (grown.Count < MostQuarters && open.TryDequeue(out var q, out _))
            {
                grown.Add(q);
                for (int d = 0; d < 4; d++)
                    if (Beside(q, d) is var next && ground.TryGetValue(next, out var g) && seen.Add(next))
                        open.Enqueue(next, (Away(next, market) + 4 * g.Relief + 80 * (1 - g.Land), next.I, next.J));
            }
            return grown;
        }

        // ---- Streets ----

        private void PaveStreets(Box square)
        {
            foreach (var (i, j) in _quarters)
            {
                int x0 = _linesX[i] - StreetBelow, x1 = _linesX[i + 1] + StreetAbove, z0 = _linesZ[j] - StreetBelow, z1 = _linesZ[j + 1] + StreetAbove;
                const int wide = StreetBelow + StreetAbove;
                Pave(x0, z0, x1, z0 + wide);
                Pave(x0, z1 - wide, x1, z1);
                Pave(x0, z0, x0 + wide, z1);
                Pave(x1 - wide, z0, x1, z1);
                // The road of the planet goes through the quarter.
                for (int x = x0; x < x1; x++)
                for (int z = z0; z < z1; z++)
                    if (OnRoad(x, z)) _paved.Add((x, z));
            }
            Pave(square.X, square.Z, square.EndX, square.EndZ);
        }

        private void Pave(int x0, int z0, int x1, int z1)
        {
            for (int x = x0; x < x1; x++)
            for (int z = z0; z < z1; z++) _paved.Add((x, z));
        }

        // ---- Buildings ----

        private Structure[] For(string use) => [.. _buildings.Where(b => b.Definition.City == use)];

        private static Structure? Pick(Structure[] kinds, ulong roll)
        {
            float pick = (roll >> 40) / (float)(1 << 24) * kinds.Sum(k => k.Definition.Weight);
            foreach (var kind in kinds) if ((pick -= kind.Definition.Weight) < 0) return kind;
            return kinds.LastOrDefault();
        }

        /// <summary>The lowest corner and the end of a building that has its front on a line and begins <paramref name="along"/> it.</summary>
        private static Box Footprint(int width, int depth, int direction, int front, int along) => direction switch
        {
            0 => new(along, front, along + width, front + depth),
            1 => new(front - depth + 1, along, front + 1, along + width),
            2 => new(along, front - depth + 1, along + width, front + 1),
            _ => new(front, along, front + depth, along + width)
        };

        /// <summary>The height of the street in front of a building's middle, when the ground below fits. Null when it does not or something is in the way.</summary>
        private int? Floor(Box box, int direction, int slope, bool onStreet = false)
        {
            int middleX = box.X + box.SizeX / 2, middleZ = box.Z + box.SizeZ / 2;
            int floor = direction switch
            {
                0 => Height(middleX, box.Z - 1), 1 => Height(box.EndX, middleZ), 2 => Height(middleX, box.EndZ), _ => Height(box.X - 1, middleZ)
            };
            if (floor == Water) return null;
            for (int x = box.X; x < box.EndX; x++)
            for (int z = box.Z; z < box.EndZ; z++)
                if (_taken[Cell(x, z)] || Height(x, z) is var y && (y == Water || y < floor - StructurePlacement.FoundationDepth - slope || y > floor + MostCut + slope)
                    || !onStreet && OnRoad(x, z, 1)) return null;
            return floor;
        }

        private void Add(Structure structure, Box box, int direction, int floor)
        {
            _sites.Add(new StructureSite(structure, box.X, floor - structure.Definition.Sunk, box.Z, direction, Roll()));
            Take(box);
        }

        private void Take(Box box)
        {
            for (int x = box.X; x < box.EndX; x++)
            for (int z = box.Z; z < box.EndZ; z++) _taken[Cell(x, z)] = true;
        }

        private bool TryBuild(Structure structure, int direction, int front, int along, bool onStreet = false)
        {
            var d = structure.Definition;
            var box = Footprint(d.SizeX, d.SizeZ, direction, front, along);
            if (Floor(box, direction, d.Slope, onStreet) is not { } floor) return false;
            Add(structure, box, direction, floor);
            return true;
        }

        /// <summary>The line on which the fronts stand on one side of a quarter, and from where to where.</summary>
        private static (int Front, int From, int To) Row(Box quarter, int direction) => direction switch
        {
            0 => (quarter.Z, quarter.X, quarter.EndX),
            1 => (quarter.EndX - 1, quarter.Z, quarter.EndZ),
            2 => (quarter.EndZ - 1, quarter.X, quarter.EndX),
            _ => (quarter.X, quarter.Z, quarter.EndZ)
        };

        /// <summary>Puts one building on a side of a quarter, as near to its middle as possible.</summary>
        private bool TryCentre(Structure structure, (int I, int J) quarter, int direction)
        {
            var (front, from, to) = Row(Inside(quarter), direction);
            int width = structure.Definition.SizeX, depth = structure.Definition.SizeZ, room = to - from - width;
            var box = Inside(quarter);
            if (room < 0 || depth > (direction % 2 == 0 ? box.SizeZ : box.SizeX)) return false;
            for (int i = 0; i <= room; i++)
                if (TryBuild(structure, direction, front, from + room / 2 + (i % 2 == 0 ? i / 2 : -(i + 1) / 2) is var at && at >= from && at <= from + room ? at : from)) return true;
            return false;
        }

        private void FurnishMarket(Box square)
        {
            int middleX = (square.X + square.EndX) / 2, middleZ = (square.Z + square.EndZ) / 2;
            if (For(CityUse.Fountain).FirstOrDefault() is { } fountain)
                TryBuild(fountain, 2, middleZ + fountain.Definition.SizeZ / 2, middleX - fountain.Definition.SizeX / 2, onStreet: true);
            var stalls = For(CityUse.Stall);
            if (stalls.Length == 0) return;
            // A ring of stalls that look at the fountain, with ways between them.
            for (int d = 0; d < 4; d++)
            {
                int reach = (d % 2 == 0 ? square.SizeZ : square.SizeX) / 2 - 2;
                foreach (int side in new[] { -1, 1 })
                {
                    var stall = Pick(stalls, Roll())!;
                    int width = stall.Definition.SizeX, depth = stall.Definition.SizeZ, middle = d % 2 == 0 ? middleX : middleZ;
                    int along = side < 0 ? middle - 1 - width : middle + 2;
                    // Its back is at the edge of the square, on the side it looks away from.
                    int front = d switch { 0 => middleZ + reach - depth, 1 => middleX - reach + depth, 2 => middleZ - reach + depth, _ => middleX + reach - depth };
                    TryBuild(stall, d, front, along, onStreet: true);
                }
            }
        }

        private void BuildLandmarks((int I, int J) market)
        {
            // Around the market, looking at it.
            var free = Enumerable.Range(0, 4).Where(d => _quarters.Contains(Beside(market, d))).OrderBy(d => TerrainGenerator.TreeHash(_seed, d, 5)).ToList();
            foreach (string use in new[] { CityUse.Hall, CityUse.Temple, CityUse.Inn })
            {
                if (Pick(For(use), Roll()) is not { } building) continue;
                int side = free.FindIndex(d => TryCentre(building, Beside(market, d), (d + 2) % 4));
                if (side >= 0) free.RemoveAt(side);
                else TryAnywhere(building, _quarters.Where(q => q != market).OrderBy(q => Away(q, market)).ThenBy(q => q));
            }
            // The keep stands high, the stores where goods come in.
            if (Pick(For(CityUse.Keep), Roll()) is { } keep)
                TryAnywhere(keep, _quarters.Where(q => q != market && Away(q, market) > 45).OrderByDescending(q => Height(Middle(_linesX, q.I), Middle(_linesZ, q.J))).ThenBy(q => q));
            if (Pick(For(CityUse.Store), Roll()) is { } store)
                TryAnywhere(store, _quarters.Where(q => q != market).OrderBy(q => Height(Middle(_linesX, q.I), Middle(_linesZ, q.J))).ThenBy(q => q));
        }

        private void TryAnywhere(Structure building, IEnumerable<(int I, int J)> quarters)
        {
            foreach (var quarter in quarters)
                for (int d = 0; d < 4; d++)
                    if (TryCentre(building, quarter, d)) return;
        }

        private void BuildQuarter((int I, int J) quarter)
        {
            var box = Inside(quarter);
            var kinds = _buildings.Where(b => CityUse.AlongStreets.Contains(b.Definition.City)).ToArray();
            foreach (var lamp in For(CityUse.Lamp).Take(1))
            {
                TryBuild(lamp, 0, box.Z - 1, box.X - 1, onStreet: true);
                TryBuild(lamp, 2, box.EndZ, box.EndX, onStreet: true);
            }
            int first = (int)(Roll() >> 60);
            for (int side = 0; side < 4; side++)
            {
                int direction = (first + side) % 4;
                var (front, from, to) = Row(box, direction);
                for (int along = from; along < to;)
                {
                    ulong roll = Roll();
                    int next = along + 1;
                    // The one that was picked, or else whatever fits into the gap.
                    foreach (var kind in kinds.OrderBy(k => k != Pick(kinds, roll)).ThenByDescending(k => k.Definition.SizeX))
                    {
                        var d = kind.Definition;
                        if (along + d.SizeX > to || d.SizeZ > (direction % 2 == 0 ? box.SizeZ : box.SizeX)) continue;
                        var place = Footprint(d.SizeX, d.SizeZ, direction, front, along);
                        if (Floor(place, direction, d.Slope) is not { } floor) continue;
                        if (roll % FreeLots == 0)
                        {
                            _lots.Add(new CityLot(WorldWrap.Block(place.X), WorldWrap.Block(place.Z), place.SizeX, place.SizeZ, floor, direction, d.City!));
                            Take(place);
                        }
                        else Add(kind, place, direction, floor);
                        next = along + d.SizeX + (roll / FreeLots % 4 == 0 ? 1 : 0);
                        break;
                    }
                    along = next;
                }
            }
            // A bed of vegetables in the yard.
            foreach (var garden in _gardens.OrderBy(g => TerrainGenerator.TreeHash(_seed, quarter.I * 64 + quarter.J, g.Definition.SizeX)))
                if (TryBuild(garden, 0, (box.Z + box.EndZ - garden.Definition.SizeZ) / 2, (box.X + box.EndX - garden.Definition.SizeX) / 2)) break;
        }

        // ---- Walls ----

        /// <summary>A straight piece of the outline: outside of the street on <paramref name="Line"/>, seen from the city.</summary>
        private readonly record struct Run(int Direction, int Line, int From, int To, bool TowerAtFrom, bool TowerAtTo, int[] Joints)
        {
            public bool Outwards => Direction is 1 or 2;
            /// <summary>The lowest block across the wall of something that begins so far from the street and is so deep.</summary>
            public int Across(int away, int depth) => Outwards ? Line + away : Line - away - depth;
            public Box Footprint(int along, int width, int away, int depth) => Direction % 2 == 0
                ? new(along, Across(away, depth), along + width, Across(away, depth) + depth)
                : new(Across(away, depth), along, Across(away, depth) + depth, along + width);
        }

        private void BuildWalls(HashSet<(int I, int J)> outside)
        {
            var towers = For(CityUse.Tower);
            var gates = For(CityUse.Gate);
            if (For(CityUse.Wall).FirstOrDefault() is not { } wall) return;
            var runs = Enumerable.Range(0, 4).SelectMany(d => Runs(d, outside)).ToList();

            // First the gates, then the towers and what is left is wall.
            var openings = runs.Select(_ => new List<(int From, int To)>()).ToArray();
            var gated = new HashSet<int>();
            if (gates.FirstOrDefault() is { } gate)
            {
                for (int r = 0; r < runs.Count; r++)
                    foreach (int middle in RoadsThrough(runs[r]))
                        if (TryGate(r, middle)) gated.Add(runs[r].Direction);
                for (int d = 0; d < 4; d++)
                {
                    if (gated.Contains(d)) continue;
                    var ends = runs.Select((run, r) => (run, r)).Where(e => e.run.Direction == d).SelectMany(e => e.run.Joints.Select(joint => (e.r, Joint: joint)))
                        .OrderBy(e => Math.Abs(e.Joint - (d % 2 == 0 ? _placeX : _placeZ))).ThenBy(e => e.r);
                    foreach (var (r, joint) in ends) if (TryGate(r, joint)) break;
                }

                bool TryGate(int r, int middle)
                {
                    var run = runs[r];
                    int width = gate.Definition.SizeX, depth = gate.Definition.SizeZ, from = Math.Clamp(middle - width / 2, run.From, Math.Max(run.From, run.To - width));
                    // Beside a border of regions, not across it.
                    int border = (int)Math.Floor((from + width - 1) / (double)RegionSize) * RegionSize;
                    if (from < border) from = border - from > width / 2 && border - width >= run.From ? border - width : border;
                    if (from < run.From || from + width > run.To || openings[r].Any(o => from < o.To + WallPiece && from + width > o.From - WallPiece)) return false;
                    var box = run.Footprint(from, width, GateAway, depth);
                    if (WallFloor(box, gate.Definition.Slope) is not { } floor) return false;
                    Add(gate, box, run.Direction, floor);
                    openings[r].Add((from, from + width));
                    var way = run.Footprint(from + width / 2 - StreetBelow, StreetBelow + StreetAbove, 0, GateAway + depth + 5);
                    Pave(way.X, way.Z, way.EndX, way.EndZ);
                    _forecourts.Add(run.Footprint(from, width, GateAway + depth, Forecourt));
                    return true;
                }
            }

            for (int r = 0; r < runs.Count; r++)
            {
                var run = runs[r];
                if (towers.FirstOrDefault() is { } tower)
                {
                    int width = tower.Definition.SizeX;
                    if (run.TowerAtFrom) TryTower(run.From - width);
                    if (run.TowerAtTo) TryTower(run.To);
                    foreach (int joint in run.Joints)
                        if ((joint - run.From) / width > 3 && (run.To - joint) / width > 4 && openings[r].All(o => joint >= o.To + WallPiece || joint + width <= o.From - WallPiece) && TryTower(joint))
                            openings[r].Add((joint, joint + width));

                    bool TryTower(int along)
                    {
                        var box = run.Footprint(along, width, TowerAway, tower.Definition.SizeZ);
                        if (!_owns(RegionOf(box.X, box.Z)) || WallFloor(box, tower.Definition.Slope) is not { } floor) return false;
                        Add(tower, box, run.Direction, floor);
                        return true;
                    }
                }
                // Between two gaps the ground left, a short stump of wall would guard nothing.
                var pieces = new List<(Box Box, int At, int End, int Floor)>();
                bool held = true;
                for (int at = run.From; at < run.To;)
                {
                    int hole = openings[r].FindIndex(o => at >= o.From && at < o.To);
                    if (hole >= 0)
                    {
                        at = openings[r][hole].To;
                        Raise(true);
                        continue;
                    }
                    int end = Math.Min(run.To, (at & -WallPiece) + WallPiece);
                    foreach (var o in openings[r]) if (o.From > at) end = Math.Min(end, o.From);
                    var box = run.Footprint(at, end - at, WallAway, WallDepth);
                    if (WallFloor(box, wall.Definition.Slope) is { } floor) pieces.Add((box, at, end, floor));
                    else Raise(false);
                    at = end;
                }
                Raise(true);

                void Raise(bool holds)
                {
                    if (held && holds || pieces.Count > 0 && pieces[^1].End - pieces[0].At >= ShortestWall)
                        foreach (var (box, at, end, floor) in pieces)
                        {
                            // The pattern goes on from piece to piece; two of the four turns count it backwards.
                            int start = run.Direction is 0 or 1 ? at : -(end - 1), period = wall.Definition.SizeX;
                            Add(wall.Repeated((start % period + period) % period, end - at), box, run.Direction, floor);
                        }
                    pieces.Clear();
                    held = holds;
                }
            }
        }

        // ---- Harbour ----

        /// <summary>Up to where the water stands in a column; null on land.</summary>
        private int? OpenWater(int x, int z)
        {
            int level = Math.Max(TerrainGenerator.SeaLevel, _terrain.WaterAt(WorldWrap.Block(x), WorldWrap.Block(z)));
            return IsSolid(x, level - 1, z) ? null : level;
        }

        private bool IsSolid(int x, int y, int z)
        {
            Span<float> density = stackalloc float[1];
            _terrain.SampleDensity(density, [WorldWrap.Block(x)], [y], [WorldWrap.Block(z)]);
            return TerrainGenerator.IsSolid(density[0]);
        }

        /// <summary>
        /// The block that is paved where nobody would build: the sand of the beach, or the surface of narrow water, which
        /// the street crosses there. Null in open water.
        /// </summary>
        private int? PavedLow(int x, int z)
        {
            // A bridge of the planet's road lies on the water, a street in its surface.
            if (OpenWater(x, z) is { } level) return OnRoad(x, z) ? level : Crosses(1, 0) || Crosses(0, 1) ? level - 1 : null;
            int y = Math.Max(_terrain.LowestSoilY, TerrainGenerator.SeaLevel);
            for (int lowest = y - 4; y >= lowest; y--) if (IsSolid(x, y, z)) return y;
            return null;

            bool Crosses(int stepX, int stepZ)
            {
                int width = 1;
                foreach (int way in new[] { -1, 1 })
                    for (int i = way; ; i += way, width++)
                    {
                        var at = (X: x + i * stepX, Z: z + i * stepZ);
                        if (width > LongestBridge || !_paved.Contains(at)) return false;
                        if (Height(at.X, at.Z) != Water) break;
                    }
                return true;
            }
        }

        /// <summary>Piers at the ends of the streets that lead to the shore, some with a boat beside them.</summary>
        private void BuildPiers(HashSet<(int I, int J)> outside)
        {
            if (For(CityUse.Pier).FirstOrDefault() is not { } pier) return;
            var boats = For(CityUse.Boat);
            int width = pier.Definition.SizeX, depth = pier.Definition.SizeZ, built = 0;
            var tried = new HashSet<(int, int, int)>();
            foreach (var q in _quarters.OrderBy(q => q))
                for (int d = 0; d < 4 && built < MostPiers; d++)
                {
                    if (!outside.Contains(Beside(q, d))) continue;
                    bool outwards = d is 1 or 2, alongX = d % 2 == 0;
                    int sign = outwards ? 1 : -1, line = alongX ? _linesZ[q.J + (outwards ? 1 : 0)] : _linesX[q.I + (outwards ? 1 : 0)];
                    int[] streets = alongX ? _linesX : _linesZ;
                    int first = alongX ? q.I : q.J;
                    if (!IsShore(d, line, streets[first], streets[first + 1])) continue;
                    foreach (int middle in new[] { streets[first], streets[first + 1] })
                    {
                        (int X, int Z) At(int along, int away) => alongX ? (along, line + sign * away) : (line + sign * away, along);
                        if (!tried.Add((d, line, middle))) continue;
                        // From the street down the beach to the water.
                        int shore = -StreetAbove;
                        while (shore < LongestBeach && OpenWater(At(middle, shore).X, At(middle, shore).Z) is null) shore++;
                        if (shore == LongestBeach) continue;
                        if (Moor(pier, middle - width / 2, shore - 2, 2) is not { } level) continue;
                        built++;
                        var way = Enumerable.Range(-StreetAbove, shore + StreetAbove).SelectMany(away => Enumerable.Range(-1, 3).Select(aside => At(middle + aside, away)));
                        foreach (var cell in way) _paved.Add(cell);
                        ulong roll = Roll();
                        if (Pick(boats, roll) is { } boat && roll % 3 != 0)
                            Moor(boat, (roll & 8) == 0 ? middle + width / 2 + 2 : middle - width / 2 - 1 - boat.Definition.SizeX, shore + 1, 0);

                        // On open water in one region, apart from its first rows, which may lie on the beach.
                        int? Moor(Structure structure, int along, int away, int ashore)
                        {
                            int length = structure.Definition.SizeZ, wide = structure.Definition.SizeX;
                            var box = Footprint(wide, length, d, line + sign * (away + length - 1), along);
                            if (box.X <= _left || box.Z <= _top || box.EndX >= _left + 2 * Half || box.EndZ >= _top + 2 * Half) return null;
                            if (RegionOf(box.X, box.Z) is var region && (region != RegionOf(box.EndX - 1, box.EndZ - 1) || !_owns(region))) return null;
                            int? level = null;
                            for (int i = 0; i < wide; i++)
                            for (int j = 0; j < length + ClearWater; j++)
                            {
                                var (x, z) = At(along + i, away + j);
                                if (j < length && _taken[Cell(x, z)] || OnRoad(x, z, 1)) return null;
                                if (OpenWater(x, z) is not { } here)
                                {
                                    if (j < ashore + 2) continue;
                                    return null;
                                }
                                if ((level ??= here) != here) return null;
                            }
                            if (level is null) return null;
                            Add(structure, box, d, level.Value);
                            return level;
                        }
                    }
                }
        }

        /// <summary>The height on which a wall stands: that of most ground below it. Null in water and where something stands.</summary>
        private int? WallFloor(Box box, int slope)
        {
            int low = int.MaxValue, high = int.MinValue, sum = 0;
            for (int x = box.X; x < box.EndX; x++)
            for (int z = box.Z; z < box.EndZ; z++)
            {
                int y = Height(x, z);
                if (y == Water || _taken[Cell(x, z)]) return null;
                (low, high, sum) = (Math.Min(low, y), Math.Max(high, y), sum + y);
            }
            int floor = (int)MathF.Round(sum / (float)(box.SizeX * box.SizeZ));
            return low < floor - StructurePlacement.FoundationDepth - slope || high > floor + MostCut + slope ? null : floor;
        }

        /// <summary>The quarters from which one gets away without crossing the city; the others are ponds and hills inside it.</summary>
        private HashSet<(int I, int J)> Outside()
        {
            var outside = new HashSet<(int I, int J)> { (-1, -1) };
            var open = new Queue<(int I, int J)>(outside);
            while (open.TryDequeue(out var q))
                for (int d = 0; d < 4; d++)
                    if (Beside(q, d) is var next && next.I >= -1 && next.J >= -1 && next.I <= _linesX.Length && next.J <= _linesZ.Length
                        && !_quarters.Contains(next) && outside.Add(next)) open.Enqueue(next);
            return outside;
        }

        private IEnumerable<Run> Runs(int direction, HashSet<(int I, int J)> outside)
        {
            bool acrossZ = direction % 2 == 0;
            var along = acrossZ ? _linesX : _linesZ;
            var across = acrossZ ? _linesZ : _linesX;
            (int, int) Quarter(int step, int row) => acrossZ ? (step, row) : (row, step);
            bool Inner(int step, int row) => !outside.Contains(Quarter(step, row));
            for (int row = 0; row < across.Length - 1; row++)
            {
                int beyond = direction is 1 or 2 ? row + 1 : row - 1, line = across[Math.Max(row, beyond)];
                bool Walled(int step) => step >= 0 && step < along.Length - 1 && _quarters.Contains(Quarter(step, row)) && !Inner(step, beyond) && !IsShore(direction, line, along[step], along[step + 1]);
                for (int step = 0; step < along.Length - 1; step++)
                {
                    if (!Walled(step) || Walled(step - 1)) continue;
                    int last = step;
                    while (Walled(last + 1)) last++;
                    // A corner has its tower outside of both streets, or in the notch between two quarters. Towards the open water the wall ends in one.
                    int from = End(step - 1, along[step], -1), to = End(last + 1, along[last + 1], 1);
                    yield return new Run(direction, line, from, to, true, true, [.. along[(step + 1)..(last + 1)]]);
                    step = last;
                }

                int End(int next, int corner, int way)
                {
                    const int width = 8;
                    if (Inner(next, row) && !Inner(next, beyond)) return corner - way * width; // The shore.
                    bool notch = Inner(next, row) && Inner(next, beyond);
                    // Where the tower begins, seen from this wall.
                    return notch ? corner - way * (TowerAway + width) : corner + way * TowerAway;
                }
            }
        }

        /// <summary>Whether most of what lies in front of a side of a quarter is water: there the city is open.</summary>
        private bool IsShore(int direction, int line, int from, int to)
        {
            int water = 0, all = 0, sign = direction is 1 or 2 ? 1 : -1;
            for (int along = from; along < to; along += 4)
            for (int away = 6; away <= 22; away += 4, all++)
            {
                int across = line + sign * away;
                if ((direction % 2 == 0 ? Height(along, across) : Height(across, along)) == Water) water++;
            }
            return water > 0.45f * all;
        }

        /// <summary>Where roads of the planet cross a wall. One that runs along below it comes in at one end and goes out at the other.</summary>
        private IEnumerable<int> RoadsThrough(Run run)
        {
            const int longest = 14;
            int across = run.Across(WallAway, WallDepth) + WallDepth / 2, since = 0;
            for (int at = run.From; at <= run.To; at++)
            {
                bool road = at < run.To && (run.Direction % 2 == 0 ? OnRoad(at, across) : OnRoad(across, at));
                if (road) since++;
                else if (since > 0)
                {
                    if (since <= longest) yield return at - since / 2;
                    else
                    {
                        yield return at - since;
                        yield return at;
                    }
                    since = 0;
                }
            }
        }

        // ---- The plan ----

        private static (int X, int Z) RegionOf(int x, int z) =>
            ((int)Math.Floor(WorldWrap.Block(x) / (double)RegionSize), (int)Math.Floor(WorldWrap.Block(z) / (double)RegionSize));

        private CityPlan Cut(Box square)
        {
            var paths = new Dictionary<(int, int), Dictionary<(int X, int Z), int>>();
            foreach (var (x, z) in _paved)
            {
                if (Height(x, z) is var y && y == Water)
                {
                    if (PavedLow(x, z) is not { } low) continue;
                    y = low;
                }
                var region = RegionOf(x, z);
                if (!_owns(region)) continue;
                if (!paths.TryGetValue(region, out var path)) paths[region] = path = [];
                path[(WorldWrap.Block(x), WorldWrap.Block(z))] = y;
            }
            var sites = _sites.ToLookup(s => RegionOf(s.X, s.Z), s => s with { X = WorldWrap.Block(s.X), Z = WorldWrap.Block(s.Z) });
            var regions = paths.Keys.Union(sites.Select(s => s.Key)).ToDictionary(r => r,
                r => new StructureRegion([.. sites[r]], paths.GetValueOrDefault(r) ?? []) { Paving = _street });
            return new CityPlan(regions, _lots, GroundOf(square), [.. _quarters.Order().Select(q =>
                GroundOf(new Box(_linesX[q.I] - StreetBelow, _linesZ[q.J] - StreetBelow, _linesX[q.I + 1] + StreetAbove, _linesZ[q.J + 1] + StreetAbove)))],
                [.. _forecourts.Select(GroundOf)]);

            static CityGround GroundOf(Box box) => new(WorldWrap.Block(box.X), WorldWrap.Block(box.Z), box.SizeX, box.SizeZ);
        }
    }
}
