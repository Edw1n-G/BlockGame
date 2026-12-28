using EdwinCraft.Core.Blocks;

namespace EdwinCraft.Core.Rules;

/// <summary>
/// Lets fluids run into cells that become empty, one cell at a time (<see cref="BlockRules"/> reports the cells and
/// ticks it; on a server the server does, for everyone). A connected body of <see cref="EndlessCells"/> cells or more (sea, lava lake) never runs dry: it fills the
/// opening, falls down shafts and spreads up to the block's <c>flow</c> range over the floor. A smaller one keeps its
/// amount: its highest cell moves to the bottom, so a pond drains through a hole and a puddle can be cleared away.
/// Fluids are always whole blocks and never rise. Where one kind would touch another, stone forms.
/// </summary>
/// <param name="block">Block of a cell, or null while its chunk is not loaded.</param>
/// <param name="set">Changes a cell.</param>
/// <param name="stone">What two kinds of fluid turn into; 0 leaves the cell empty.</param>
/// <param name="changesPerSecond">Most cells that change per second.</param>
public sealed class FluidFlow(BlockRegistry registry, Func<int, int, int, ushort?> block, Action<int, int, int, ushort> set, ushort stone,
    double changesPerSecond = FluidFlow.ChangesPerSecond)
{
    /// <summary>Cells a body needs to count as endless. A spill over a flat floor (at most 113 cells at range 7) stays below.</summary>
    public const int EndlessCells = 128;
    /// <summary>Changes per second in a local game.</summary>
    public const int ChangesPerSecond = 30;
    // Changes that may be saved up between ticks, and how many cells wait at most.
    private const int Burst = 4, MaxWaiting = 4096;

    private readonly record struct Cell(int X, int Y, int Z)
    {
        public Cell Below => this with { Y = Y - 1 };
        public Cell Above => this with { Y = Y + 1 };
        public ReadOnlySpan<Cell> Beside => new[] { this with { X = X + 1 }, this with { X = X - 1 }, this with { Z = Z + 1 }, this with { Z = Z - 1 } };
    }

    // Fluid 0: an opening that takes whatever is above or beside it. Otherwise the cell the fluid spreads into from From.
    private readonly record struct Step(Cell Cell, ushort Fluid, int Range, Cell From);

    private readonly PriorityQueue<Step, (double Due, long Order)> _waiting = new();
    private readonly HashSet<Cell> _body = [];
    private readonly Queue<Cell> _front = new();
    private double _now, _budget;
    private long _order;

    /// <summary>Whether anything still flows.</summary>
    public bool Busy => _waiting.Count > 0;

    /// <summary>A cell that has just become empty.</summary>
    public void Open(int x, int y, int z)
    {
        var cell = new Cell(x, y, z);
        if (Source(cell) is { } source) Wait(new Step(cell, 0, 0, source), registry.GetFlowSeconds(At(source)));
    }

    /// <summary>A fluid that has just been put at a cell; it falls when there is nothing under it, and turns to stone beside another one.</summary>
    public void Placed(int x, int y, int z)
    {
        var cell = new Cell(x, y, z);
        if (stone != 0 && Meets(cell, At(cell))) set(x, y, z, stone);
        else if (block(x, y - 1, z) == 0) Open(x, y - 1, z);
    }

    /// <summary>Runs the steps that are due and returns how many cells changed.</summary>
    public int Tick(double seconds)
    {
        if (_waiting.Count == 0) return 0;
        _now += seconds;
        _budget = Math.Min(_budget + seconds * changesPerSecond, Burst);
        int changed = 0;
        while (_budget >= 1 && _waiting.TryPeek(out var step, out var priority) && priority.Due <= _now)
        {
            _waiting.Dequeue();
            int cells = Run(step);
            _budget -= cells;
            changed += cells;
        }
        return changed;
    }

    private int Run(Step step)
    {
        if (block(step.Cell.X, step.Cell.Y, step.Cell.Z) != 0) return 0; // Filled meanwhile, or no longer loaded.
        if (step.Fluid != 0) return At(step.From) == step.Fluid ? Fill(step.Cell, step.Fluid, step.Range) : 0;

        if (Source(step.Cell) is not { } source) return 0;
        ushort fluid = At(source);
        if (Endless(source, fluid)) return Fill(step.Cell, fluid, registry.GetFlowRange(fluid));

        // A small body: its highest cell (of those, the farthest) moves to the bottom of the opening.
        var bottom = step.Cell;
        while (block(bottom.X, bottom.Y - 1, bottom.Z) == 0) bottom = bottom.Below;
        var taken = _body.OrderByDescending(c => c.Y).ThenByDescending(c => Math.Abs(c.X - bottom.X) + Math.Abs(c.Z - bottom.Z))
            .ThenBy(c => c.X).ThenBy(c => c.Z).First();
        if (taken.Y <= bottom.Y) return 0;
        set(taken.X, taken.Y, taken.Z, 0);
        set(bottom.X, bottom.Y, bottom.Z, Meets(bottom, fluid) ? stone : fluid);
        Open(step.Cell.X, step.Cell.Y, step.Cell.Z);
        return 2;
    }

    private int Fill(Cell cell, ushort fluid, int range)
    {
        if (Meets(cell, fluid))
        {
            if (stone != 0) set(cell.X, cell.Y, cell.Z, stone);
            return stone != 0 ? 1 : 0;
        }
        set(cell.X, cell.Y, cell.Z, fluid);
        double delay = registry.GetFlowSeconds(fluid);
        ushort? below = block(cell.X, cell.Y - 1, cell.Z);
        if (below == 0) Wait(new Step(cell.Below, fluid, range, cell), delay);
        // Over a floor only: on top of other fluid it would lie as a second layer.
        else if (range > 0 && below is { } floor && !registry.IsFluid(floor))
            foreach (var side in cell.Beside)
                if (block(side.X, side.Y, side.Z) == 0) Wait(new Step(side, fluid, range - 1, cell), delay);
        return 1;
    }

    private void Wait(Step step, double delay)
    {
        if (_waiting.Count < MaxWaiting) _waiting.Enqueue(step, (_now + delay, _order++));
    }

    private ushort At(Cell cell) => block(cell.X, cell.Y, cell.Z) ?? 0;

    // The flowing fluid that would run into an empty cell: from above, else from a side.
    private Cell? Source(Cell cell)
    {
        if (Flows(cell.Above)) return cell.Above;
        foreach (var side in cell.Beside)
            if (Flows(side)) return side;
        return null;
    }

    private bool Flows(Cell cell) => At(cell) is var id && id != 0 && registry.IsFluid(id) && registry.GetFlowRange(id) > 0;

    // Whether a different fluid touches the cell.
    private bool Meets(Cell cell, ushort fluid)
    {
        bool Other(Cell c) => At(c) is var id && id != 0 && id != fluid && registry.IsFluid(id);
        if (Other(cell.Above) || Other(cell.Below)) return true;
        foreach (var side in cell.Beside)
            if (Other(side)) return true;
        return false;
    }

    // Walks the connected cells of one fluid until there are enough; _body holds them all when it returns false.
    private bool Endless(Cell start, ushort fluid)
    {
        _body.Clear();
        _front.Clear();
        _body.Add(start);
        _front.Enqueue(start);
        while (_front.TryDequeue(out var cell))
        {
            Visit(cell.Below);
            Visit(cell.Above);
            foreach (var side in cell.Beside) Visit(side);
            if (_body.Count >= EndlessCells) return true;
        }
        return false;

        void Visit(Cell next)
        {
            if (At(next) == fluid && _body.Add(next)) _front.Enqueue(next);
        }
    }
}
