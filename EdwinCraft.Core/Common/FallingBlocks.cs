namespace EdwinCraft.Core.Common;

/// <summary>
/// Gravity for loose blocks such as sand: a falling block with air or a fluid under it drops straight down until it
/// rests on something, through water to the bottom. Moves happen at once (no falling animation). Pure logic: the
/// caller passes block access, so it works on any world and in tests.
/// </summary>
public static class FallingBlocks
{
    /// <summary>
    /// Deepest fall. Beyond it a block stays where it is, like over ground that is not loaded, instead of stopping in
    /// mid-air on the way. More than the default vertical render distance (15 chunks), so what one can see, blocks can reach.
    /// </summary>
    public const int MaxFall = 256;

    /// <summary>
    /// Lets the column at (<paramref name="x"/>, <paramref name="z"/>) settle, starting with the block at
    /// <paramref name="startY"/> and going up while the blocks keep falling (a whole stack of sand
    /// comes down when the block under it is removed). Returns how many blocks moved.
    /// </summary>
    /// <param name="block">Block of a cell, or null while its chunk is not loaded. A block that would fall out of the
    /// loaded chunks stays where it is: nobody knows yet where it would land.</param>
    public static int Settle(int x, int startY, int z, Func<int, int, int, ushort?> block,
        Action<int, int, int, ushort> set, Func<ushort, bool> falls, Func<ushort, bool> isFluid)
    {
        int moved = 0;
        for (int y = startY; ; y++)
        {
            if (block(x, y, z) is not { } id || id == 0 || !falls(id)) return moved;
            int landing = y;
            while (true)
            {
                if (block(x, landing - 1, z) is not { } below) return moved;
                if (below != 0 && !isFluid(below)) break;
                if (--landing < y - MaxFall) return moved;
            }
            if (landing == y) return moved;
            ushort left = FluidAround(x, y, z, block, isFluid);
            set(x, landing, z, id);
            set(x, y, z, left);
            moved++;
        }
    }

    // What closes in over a block that sinks away: the fluid beside it, so no hole stays in the water. Not the one
    // below, else a block dropped onto the water from above would leave a cell of water on top of it.
    private static ushort FluidAround(int x, int y, int z, Func<int, int, int, ushort?> block, Func<ushort, bool> isFluid)
    {
        foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            if (block(x + dx, y, z + dz) is { } side && side != 0 && isFluid(side)) return side;
        return 0;
    }
}
