using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Jobs;

namespace EdwinCraft.Core.Vegetation;

/// <summary>
/// The trunks that stop bodies on a server. A server and its clients have to agree on them to the block, or players
/// are pulled back at trees, but each client grows its own <see cref="Forest"/>. So these are the trunks the world
/// started with (<see cref="VegetationGenerator"/>), as thick as they were then, without those that were felled or
/// lost their ground; planted trees never stop anyone. Owner-thread only, the trunks are worked out in jobs.
/// </summary>
public sealed class WildTrunks
{
    /// <summary>One block cell of a trunk and the cell its tree stands in.</summary>
    public readonly record struct Cell((int X, int Y, int Z) At, (int X, int Y, int Z) Base);

    /// <summary>Tiles are asked for this far ahead, so that they are there before anyone arrives.</summary>
    private const int Ahead = 32;
    /// <summary>Tiles kept; the one nobody was near for the longest time goes first.</summary>
    public const int MaxTiles = 128;

    private readonly Func<VegetationTile, IReadOnlyList<Cell>?> _take;
    private readonly Func<int, int, int, bool> _isGround;
    private readonly Dictionary<VegetationTile, (IReadOnlyList<Cell> Cells, long Used)> _tiles = [];
    private readonly Dictionary<(int, int, int), Cell> _cells = [];
    private readonly HashSet<(int, int, int)> _felled = [];
    private long _uses;

    /// <param name="isGround">Whether a block holds a tree up.</param>
    public WildTrunks(JobScheduler scheduler, VegetationGenerator generator, Func<int, int, int, bool> isGround)
        : this(new VegetationLoader<IReadOnlyList<Cell>>(scheduler, JobPriority.Streaming, tile => CellsOf(generator.Generate(tile))).Take, isGround) { }

    /// <param name="take">The trunks of a tile, or null while they are being worked out.</param>
    internal WildTrunks(Func<VegetationTile, IReadOnlyList<Cell>?> take, Func<int, int, int, bool> isGround)
    {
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
    public void Fell(int x, int y, int z) => _felled.Add((WorldWrap.Block(x), y, WorldWrap.Block(z)));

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
        while (_tiles.Count > MaxTiles)
        {
            var (oldest, value) = _tiles.MinBy(t => t.Value.Used);
            foreach (var cell in value.Cells)
                if (_cells.TryGetValue(cell.At, out var now) && now == cell) _cells.Remove(cell.At);
            _tiles.Remove(oldest);
        }
    }

    /// <summary>Whether a block cell holds a trunk that stops bodies.</summary>
    public bool IsTrunkCell(int x, int y, int z) =>
        _cells.TryGetValue((WorldWrap.Block(x), y, WorldWrap.Block(z)), out var cell) && !_felled.Contains(cell.Base)
        && _isGround(cell.Base.X, cell.Base.Y - 1, cell.Base.Z);
}
