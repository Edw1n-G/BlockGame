using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Vegetation;

/// <summary>
/// The trunks that stop bodies on a server. A server and its clients have to agree on them to the block, or players
/// are pulled back at trees, but each client grows its own <see cref="Forest"/>. So these are the trunks the world
/// started with (<see cref="VegetationGenerator"/>), as thick as they were then, and those of planted trees, which grow
/// by their age, without the ones that were felled or lost their ground. Owner-thread only, the trunks of the world's
/// own trees are worked out in jobs.
/// </summary>
public sealed class SharedTrunks
{
    /// <summary>One block cell of a trunk and the cell its tree stands in.</summary>
    public readonly record struct Cell((int X, int Y, int Z) At, (int X, int Y, int Z) Base);

    /// <summary>Tiles are asked for this far ahead, so that they are there before anyone arrives.</summary>
    private const int Ahead = 32;
    /// <summary>Tiles kept besides those that <see cref="Bodies"/> may need; the one nobody was near for the longest time goes first.</summary>
    public const int MaxTiles = 128;
    /// <summary>How many bodies <see cref="Prepare"/> is called for.</summary>
    public int Bodies { get; set; }

    private readonly Func<VegetationTile, IReadOnlyList<Cell>?> _take;
    private readonly Func<int, int, int, bool> _isGround;
    private readonly Dictionary<VegetationTile, (IReadOnlyList<Cell> Cells, long Used)> _tiles = [];
    private readonly Dictionary<(int, int, int), Cell> _cells = [];
    private readonly HashSet<(int, int, int)> _felled = [];
    private long _uses;

    private sealed class PlantedTree(GeneratedPlant plant, double plantedAt)
    {
        public GeneratedPlant Plant { get; } = plant;
        public double PlantedAt { get; set; } = plantedAt;
        public int Step { get; set; } = -1;
        public IReadOnlyList<Cell> Cells { get; set; } = [];
    }

    private readonly Func<int, int, int, uint, GeneratedPlant?>? _planted;
    private readonly Dictionary<(int, int, int), PlantedTree> _plantedTrees = [];
    private readonly Dictionary<(int, int, int), Cell> _plantedCells = [];
    private double _clock, _nextGrowth;

    /// <param name="species">All species of the world, and with <paramref name="biomeAt"/> which one a planted sapling becomes.</param>
    /// <param name="isGround">Whether a block holds a tree up.</param>
    public SharedTrunks(JobScheduler scheduler, VegetationGenerator generator, IReadOnlyList<TreeSpecies> species, Func<int, int, Biome> biomeAt, Func<int, int, int, bool> isGround)
        : this(new VegetationLoader<IReadOnlyList<Cell>>(scheduler, JobPriority.Streaming, tile => CellsOf(generator.Generate(tile))).Take, isGround, Planting(species, biomeAt)) { }

    private static Func<int, int, int, uint, GeneratedPlant?> Planting(IReadOnlyList<TreeSpecies> species, Func<int, int, Biome> biomeAt)
    {
        var trees = TreePlacement.ToPlant(species);
        return (x, y, z, roll) => TreePlacement.Planted(biomeAt(x, z), trees, x, y, z, roll);
    }

    /// <param name="take">The trunks of a tile, or null while they are being worked out.</param>
    /// <param name="planted">The tree a sapling planted in a cell with a roll becomes.</param>
    internal SharedTrunks(Func<VegetationTile, IReadOnlyList<Cell>?> take, Func<int, int, int, bool> isGround, Func<int, int, int, uint, GeneratedPlant?>? planted = null)
    {
        _planted = planted;
        _take = take;
        _isGround = isGround;
    }

    /// <summary>The trunk cells of the trees among <paramref name="plants"/>.</summary>
    public static IReadOnlyList<Cell> CellsOf(IEnumerable<GeneratedPlant> plants)
    {
        var cells = new HashSet<Cell>();
        foreach (var p in plants)
        {
            var trunk = TreeSkeleton.GrowTrunk(p.Species, p.Seed, Tree.StepMaturity(Tree.Step(p.Maturity))).Trunk;
            foreach (var point in TreeSkeleton.TrunkCollisionPoints(trunk))
            {
                var w = new Vector3(p.X + 0.5f, p.Y, p.Z + 0.5f) + point;
                cells.Add(new Cell((WorldWrap.Block((int)MathF.Floor(w.X)), (int)MathF.Floor(w.Y), WorldWrap.Block((int)MathF.Floor(w.Z))), (p.X, p.Y, p.Z)));
            }
        }
        return [.. cells];
    }

    /// <summary>The tree standing in this cell was felled.</summary>
    public void Fell(int x, int y, int z)
    {
        var place = (WorldWrap.Block(x), y, WorldWrap.Block(z));
        _felled.Add(place);
        if (_plantedTrees.Remove(place, out var tree)) SetCells(tree, []);
    }

    /// <summary>A sapling was planted in this cell just now.</summary>
    public void Plant(int x, int y, int z, uint roll)
    {
        Fell(x, y, z); // What stood there before.
        if (_planted?.Invoke(x, y, z, roll) is not { } plant) return;
        var tree = _plantedTrees[(plant.X, plant.Y, plant.Z)] = new PlantedTree(plant, _clock);
        Grow(tree);
    }

    /// <summary>The tree planted in this cell is this old.</summary>
    public void SetAge(int x, int y, int z, double seconds)
    {
        if (!_plantedTrees.TryGetValue((WorldWrap.Block(x), y, WorldWrap.Block(z)), out var tree)) return;
        tree.PlantedAt = _clock - seconds;
        Grow(tree);
    }

    /// <summary>
    /// Lets the planted trees grow. Takes the real time, not that of the simulation, which falls behind on a slow
    /// computer: the trunks have to thicken at the same time on both sides.
    /// </summary>
    public void Advance(double seconds)
    {
        _clock += Math.Max(0, seconds);
        if (_clock < _nextGrowth) return;
        _nextGrowth = _clock + 0.5;
        foreach (var tree in _plantedTrees.Values) Grow(tree);
    }

    private void Grow(PlantedTree tree)
    {
        float maturity = TreeGrowth.MaturityAfter(tree.Plant.Species, _clock - tree.PlantedAt);
        int step = Tree.Step(maturity);
        if (step == tree.Step) return;
        tree.Step = step;
        SetCells(tree, CellsOf([tree.Plant with { Maturity = maturity }]));
    }

    private void SetCells(PlantedTree tree, IReadOnlyList<Cell> cells)
    {
        foreach (var cell in tree.Cells)
            if (_plantedCells.TryGetValue(cell.At, out var now) && now == cell) _plantedCells.Remove(cell.At);
        tree.Cells = cells;
        foreach (var cell in cells) _plantedCells[cell.At] = cell;
    }

    /// <summary>Loads the trunks around a body; call it for every body now and then.</summary>
    public void Prepare(Vector3 feet)
    {
        int x = (int)MathF.Floor(feet.X), y = (int)MathF.Floor(feet.Y), z = (int)MathF.Floor(feet.Z);
        _uses++;
        for (int dx = -Ahead; dx <= Ahead; dx += 2 * Ahead)
        for (int dy = -Ahead; dy <= Ahead; dy += 2 * Ahead)
        for (int dz = -Ahead; dz <= Ahead; dz += 2 * Ahead)
        {
            var tile = VegetationTile.Of(x + dx, y + dy, z + dz);
            if (_tiles.TryGetValue(tile, out var known)) _tiles[tile] = known with { Used = _uses };
            else if (_take(tile) is { } cells)
            {
                _tiles[tile] = (cells, _uses);
                foreach (var cell in cells) _cells[cell.At] = cell;
            }
        }
        while (_tiles.Count > MaxTiles + 8 * Bodies)
        {
            var (oldest, value) = _tiles.MinBy(t => t.Value.Used);
            foreach (var cell in value.Cells)
                if (_cells.TryGetValue(cell.At, out var now) && now == cell) _cells.Remove(cell.At);
            _tiles.Remove(oldest);
        }
    }

    /// <summary>Whether a block cell holds a trunk that stops bodies.</summary>
    public bool IsTrunkCell(int x, int y, int z)
    {
        var at = (WorldWrap.Block(x), y, WorldWrap.Block(z));
        return _cells.TryGetValue(at, out var wild) && !_felled.Contains(wild.Base) && HasGround(wild)
            || _plantedCells.TryGetValue(at, out var planted) && HasGround(planted);
    }

    private bool HasGround(in Cell cell) => _isGround(cell.Base.X, cell.Base.Y - 1, cell.Base.Z);
}
