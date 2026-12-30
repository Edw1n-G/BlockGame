using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Rules;

namespace EdwinCraft.Core.Characters;

/// <summary>A field beside the houses of a village: its columns (last ones included) and the height its plants stand at.</summary>
public readonly record struct VillageField(int MinX, int MinZ, int MaxX, int MaxZ, int Y)
{
    public Vector3 Centre => new((MinX + MaxX + 1) / 2f, Y, (MinZ + MaxZ + 1) / 2f);
}

/// <summary>The plant or other cell someone works on, and where they stand for it.</summary>
/// <param name="Seconds">How long that takes.</param>
/// <param name="Tool">The block they have in their hand for it, 0 for none.</param>
public readonly record struct WorkTask(Vector3 Spot, int X, int Y, int Z, float Seconds, ushort Tool = 0)
{
    public Vector3 Target => new(X + 0.5f, Y, Z + 0.5f);
}

/// <summary>
/// What people who work on a field know and do about its plants: the ripe ones are reaped and sown again at once. The
/// local game gives them its own rules and a server its own, so the new plants grow like those of a player.
/// </summary>
public sealed class FieldWork(Func<int, int, int, bool> isPlant, Func<int, int, int, bool> isRipe, Action<int, int, int> reap)
{
    public bool IsPlant(int x, int y, int z) => isPlant(x, y, z);
    public bool IsRipe(int x, int y, int z) => isRipe(x, y, z);

    /// <summary>Puts a young plant in the place of a ripe one; leaves everything else alone.</summary>
    public void Reap(int x, int y, int z)
    {
        if (isRipe(x, y, z)) reap(x, y, z);
    }

    /// <param name="block">Block of a cell; 0 while its chunk is not loaded.</param>
    /// <param name="place">Puts a block into a cell and lets it grow.</param>
    public static FieldWork In(BlockRegistry registry, Func<int, int, int, ushort> block, Action<int, int, int, ushort> place)
    {
        bool IsPlant(int x, int y, int z) => registry.SeedOf(block(x, y, z)) != 0 && registry.HasTag(block(x, y - 1, z), BlockRules.FieldTag);
        return new FieldWork(IsPlant,
            (x, y, z) => IsPlant(x, y, z) && registry.SlowChangeOf(block(x, y, z)) == null,
            (x, y, z) => place(x, y, z, registry.PlantOf(registry.SeedOf(block(x, y, z)))));
    }
}
