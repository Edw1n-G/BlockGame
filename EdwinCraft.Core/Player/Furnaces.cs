using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Player;

/// <summary>How far a furnace is.</summary>
/// <param name="BurnSeconds">Seconds the fire still burns without new fuel; 0 when it is out.</param>
/// <param name="Smelting">The block being worked on; 0 for none.</param>
/// <param name="Progress">Seconds already spent on it.</param>
public readonly record struct FurnaceFire(float BurnSeconds, ushort Smelting, float Progress);

/// <summary>
/// The furnaces of a world. What is in one is kept like the contents of a chest, in <see cref="Chests"/>; this burns the
/// fuel in it, turns its blocks into others and shows the fire by swapping the cold block for the burning one. They go
/// on wherever the players are: a furnace needs its chunk only for the swap, which waits until that is loaded.
/// Runs on the simulation tick, in the local game or on a server.
/// </summary>
/// <param name="getBlock">The block at a cell, null while its chunk is not loaded.</param>
public sealed class Furnaces(Chests chests, Smelting smelting, ushort cold, ushort lit, Func<int, int, int, ushort?> getBlock, Action<int, int, int, ushort> setBlock)
{
    private sealed class State
    {
        public FurnaceFire Fire;
        /// <summary>Whether the world shows the fire; null when that is not known.</summary>
        public bool? Shown;
    }

    // Only those with something to do: a cold one is forgotten until someone puts something in.
    private readonly Dictionary<(int X, int Y, int Z), State> _working = new();
    private readonly List<(int X, int Y, int Z)> _cells = new();

    public Smelting Smelting => smelting;

    /// <summary>Raised after a furnace changed what is in it by itself.</summary>
    public event Action<int, int, int>? Changed;

    public bool IsFurnace(ushort block) => block != 0 && (block == cold || block == lit);

    /// <summary>The fire at a block; all zero for a furnace that does nothing.</summary>
    public FurnaceFire At(int x, int y, int z) => _working.TryGetValue(Cell(x, y, z), out var state) ? state.Fire : default;

    /// <summary>Someone looked into a furnace or moved something: from the next step on it does what it can.</summary>
    public void Wake(int x, int y, int z) => _working.TryAdd(Cell(x, y, z), new State());

    /// <summary>A furnace was broken; its fire is lost. What was in it stays with <see cref="Chests"/>.</summary>
    public void Remove(int x, int y, int z) => _working.Remove(Cell(x, y, z));

    /// <summary>The furnaces worth saving.</summary>
    public IEnumerable<((int X, int Y, int Z) Cell, FurnaceFire Fire)> Working => _working.Select(w => (w.Key, w.Value.Fire));

    /// <summary>Lights a furnace again as it was before the world was closed.</summary>
    public void Restore(int x, int y, int z, FurnaceFire fire) => _working[Cell(x, y, z)] = new State { Fire = fire };

    public void Step(float seconds)
    {
        if (_working.Count == 0) return;
        _cells.Clear();
        _cells.AddRange(_working.Keys);
        foreach (var cell in _cells)
        {
            var state = _working[cell];
            bool changed = false, busy = Burn(chests.At(cell.X, cell.Y, cell.Z), ref state.Fire, seconds, ref changed);
            bool burning = state.Fire.BurnSeconds > 0;
            if (state.Shown != burning) Show(cell, state, burning);
            if (changed) Changed?.Invoke(cell.X, cell.Y, cell.Z);
            if (!busy && state.Shown == false) _working.Remove(cell);
        }
    }

    // Returns whether the fire burns.
    private bool Burn(Inventory contents, ref FurnaceFire fire, float seconds, ref bool changed)
    {
        var recipe = Next(contents, fire.Smelting);
        float burn = fire.BurnSeconds;
        if (burn <= 0 && recipe != null && Fuel(contents) is var fuel and not 0)
        {
            contents.TryTake(fuel);
            burn = smelting.FuelSeconds(fuel);
            changed = true;
        }
        if (burn <= 0)
        {
            // Without a fire everything cools down.
            fire = default;
            return false;
        }
        float progress = recipe != null && recipe.Input == fire.Smelting ? fire.Progress : 0;
        // No further than the fire lasts: the rest needs new fuel in the next step.
        progress += Math.Min(seconds, burn);
        if (recipe != null && progress >= recipe.Seconds)
        {
            contents.TryTake(recipe.Input);
            contents.Add(recipe.Output, recipe.Count);
            changed = true;
            progress -= recipe.Seconds;
        }
        fire = new FurnaceFire(Math.Max(0, burn - seconds), recipe?.Input ?? 0, recipe == null ? 0 : progress);
        // With more to do the next piece of fuel goes on in the next step, before the fire looks out.
        if (fire.BurnSeconds <= 0 && Next(contents, 0) != null && Fuel(contents) is var more and not 0)
        {
            contents.TryTake(more);
            changed = true;
            fire = fire with { BurnSeconds = smelting.FuelSeconds(more) };
        }
        return true;
    }

    // What it is already working on, else the first block with a recipe and room for the result.
    private SmeltingRecipe? Next(Inventory contents, ushort current)
    {
        SmeltingRecipe? first = null;
        foreach (var (block, _) in contents.Items)
        {
            if (smelting.RecipeFor(block) is not { } recipe || contents.Count(recipe.Output) + recipe.Count > Inventory.MaxCount) continue;
            if (block == current) return recipe;
            first ??= recipe;
        }
        return first;
    }

    private ushort Fuel(Inventory contents)
    {
        foreach (var (block, _) in contents.Items)
            if (smelting.FuelSeconds(block) > 0) return block;
        return 0;
    }

    private void Show((int X, int Y, int Z) cell, State state, bool burning)
    {
        if (getBlock(cell.X, cell.Y, cell.Z) is not { } block) return;
        state.Shown = burning;
        ushort wanted = burning && lit != 0 ? lit : cold;
        // Anything else there means the furnace is gone.
        if (!IsFurnace(block)) { state.Fire = default; state.Shown = false; }
        else if (block != wanted) setBlock(cell.X, cell.Y, cell.Z, wanted);
    }

    private static (int X, int Y, int Z) Cell(int x, int y, int z) => (WorldWrap.Block(x), y, WorldWrap.Block(z));
}
