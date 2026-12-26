using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Player;

/// <summary>
/// What is in the chests of a world, by the block they stand in. A chest that nobody looked into yet holds what
/// <paramref name="found"/> says (chests in generated buildings); from then on its contents are kept here, also when
/// it is empty, so the same things are never found twice.
/// </summary>
/// <param name="found">Contents of an untouched chest at a canonical position; null for one that a player placed.</param>
/// <param name="rules">The sizes of the items.</param>
public sealed class Chests(Func<int, int, int, IReadOnlyList<(ushort Block, int Count)>?>? found = null, ItemRules? rules = null)
{
    private readonly Dictionary<(int X, int Y, int Z), Inventory> _contents = new();

    /// <summary>The contents of the chest at a block; the same object every time.</summary>
    public Inventory At(int x, int y, int z)
    {
        var cell = Cell(x, y, z);
        if (_contents.TryGetValue(cell, out var contents)) return contents;
        contents = NewContents();
        foreach (var (block, count) in found?.Invoke(cell.X, cell.Y, cell.Z) ?? []) contents.Add(block, count);
        return _contents[cell] = contents;
    }

    /// <summary>An empty chest.</summary>
    public Inventory NewContents() => new(rules);

    /// <summary>
    /// Moves something between a player and a chest, for the local game and for a server: <paramref name="amount"/> items into
    /// it when positive, out of it when negative. Returns what the player gets: what was taken out, what found no room, or
    /// the other item that had to make room.
    /// </summary>
    /// <param name="slot">The slot in the chest; null for any.</param>
    public static ItemStack Move(Inventory chest, ushort block, int amount, int? slot)
    {
        if (block == 0 || amount == 0) return default;
        if (amount > 0)
        {
            var stack = new ItemStack(block, amount);
            if (slot is { } into) return chest.PutAt(into, stack);
            int left = amount - chest.Fill(block, amount);
            return left == 0 ? default : stack with { Count = left };
        }
        if (slot is { } from) return from >= 0 && from < chest.Slots.Count && chest.Slots[from].Item == block ? chest.TakeAt(from, -amount) : default;
        int taken = Math.Min(-amount, chest.Count(block));
        return taken > 0 && chest.TryTake(block, taken) ? new ItemStack(block, taken) : default;
    }

    /// <summary>Puts blocks in; returns how many had room.</summary>
    public int Put(int x, int y, int z, ushort block, int amount) => At(x, y, z).Fill(block, amount);

    /// <summary>Takes everything out, for a chest that is broken.</summary>
    public IReadOnlyList<(ushort Block, int Count)> Empty(int x, int y, int z)
    {
        var contents = At(x, y, z);
        var all = contents.Items;
        contents.Clear();
        return all;
    }

    /// <summary>The chests worth saving: those with something in them, and the found ones that were emptied.</summary>
    public IEnumerable<((int X, int Y, int Z) Cell, Inventory Contents)> Known => _contents
        .Where(c => c.Value.Items.Count > 0 || found?.Invoke(c.Key.X, c.Key.Y, c.Key.Z) != null).Select(c => (c.Key, c.Value));

    /// <summary>Takes back the contents of a chest from before the world was closed.</summary>
    public void Restore(int x, int y, int z, Inventory contents) => _contents[Cell(x, y, z)] = contents;

    private static (int X, int Y, int Z) Cell(int x, int y, int z) => (WorldWrap.Block(x), y, WorldWrap.Block(z));
}
