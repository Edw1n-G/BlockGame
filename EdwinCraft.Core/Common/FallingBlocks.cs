namespace EdwinCraft.Core.Common;

/// <summary>
/// Gravity for loose blocks such as sand: a falling block with air under it drops straight down
/// until it rests on something. Moves happen at once (no falling animation). Pure logic: the
/// caller passes block access, so it works on any world and in tests.
/// </summary>
public static class FallingBlocks
{
    /// <summary>A block falls at most this far per settle, so a hole into the void cannot run forever.</summary>
    public const int MaxFall = 64;

    /// <summary>
    /// Lets the column at (<paramref name="x"/>, <paramref name="z"/>) settle, starting with the block at
    /// <paramref name="startY"/> and going up while the blocks keep falling (a whole stack of sand
    /// comes down when the block under it is removed). Returns how many blocks moved.
    /// </summary>
    public static int Settle(int x, int startY, int z, Func<int, int, int, ushort> get,
        Action<int, int, int, ushort> set, Func<ushort, bool> falls)
    {
        int moved = 0;
        for (int y = startY; ; y++)
        {
            ushort id = get(x, y, z);
            if (id == 0 || !falls(id)) return moved;
            int landing = y;
            while (landing - 1 >= y - MaxFall && get(x, landing - 1, z) == 0) landing--;
            if (landing == y) return moved;
            set(x, landing, z, id);
            set(x, y, z, 0);
            moved++;
        }
    }
}
