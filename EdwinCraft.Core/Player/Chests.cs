using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Player;

/// <summary>
/// What is in the chests of a world, by the block they stand in. A chest that nobody looked into yet holds what
/// <paramref name="found"/> says (chests in generated buildings); from then on its contents are kept here, also when
/// it is empty, so the same things are never found twice.
/// </summary>
/// <param name="found">Contents of an untouched chest at a canonical position; null for one that a player placed.</param>
public sealed class Chests(Func<int, int, int, IReadOnlyList<(ushort Block, int Count)>?>? found = null)
{
    private readonly Dictionary<(int X, int Y, int Z), Inventory> _contents = new();

    /// <summary>The contents of the chest at a block; the same object every time.</summary>
    public Inventory At(int x, int y, int z)
    {
        var cell = Cell(x, y, z);
        if (_contents.TryGetValue(cell, out var contents)) return contents;
        contents = new Inventory();
        foreach (var (block, count) in found?.Invoke(cell.X, cell.Y, cell.Z) ?? []) contents.Add(block, count);
        return _contents[cell] = contents;
    }

    /// <summary>Puts blocks in; returns how many had room.</summary>
    public int Put(int x, int y, int z, ushort block, int amount) => Move(null, At(x, y, z), block, amount);

    /// <summary>Takes up to <paramref name="amount"/> blocks out; returns how many there were.</summary>
    public int Take(int x, int y, int z, ushort block, int amount)
    {
        var contents = At(x, y, z);
        int taken = Math.Clamp(amount, 0, contents.Count(block));
        return taken > 0 && contents.TryTake(block, taken) ? taken : 0;
    }

    /// <summary>Takes everything out, for a chest that is broken.</summary>
    public IReadOnlyList<(ushort Block, int Count)> Empty(int x, int y, int z)
    {
        var contents = At(x, y, z);
        var all = contents.Items;
        contents.Clear();
        return all;
    }

    /// <summary>Moves blocks between two inventories, as many as there are and have room; returns how many. Null has no end of them. The slots are where to take them from and put them first, if that is possible.</summary>
    public static int Move(Inventory? from, Inventory to, ushort block, int amount, int? fromSlot = null, int? toSlot = null)
    {
        if (block == 0) return 0;
        int moved = Math.Min(amount, Inventory.MaxCount - to.Count(block));
        if (from != null) moved = Math.Min(moved, from.Count(block));
        if (moved <= 0) return 0;
        from?.TryTake(block, moved, fromSlot);
        to.Add(block, moved, toSlot);
        return moved;
    }

    /// <summary>The chests worth saving: those with something in them, and the found ones that were emptied.</summary>
    public IEnumerable<((int X, int Y, int Z) Cell, Inventory Contents)> Known => _contents
        .Where(c => c.Value.Items.Count > 0 || found?.Invoke(c.Key.X, c.Key.Y, c.Key.Z) != null).Select(c => (c.Key, c.Value));

    /// <summary>Takes back the contents of a chest from before the world was closed.</summary>
    public void Restore(int x, int y, int z, Inventory contents) => _contents[Cell(x, y, z)] = contents;

    private static (int X, int Y, int Z) Cell(int x, int y, int z) => (WorldWrap.Block(x), y, WorldWrap.Block(z));
}
