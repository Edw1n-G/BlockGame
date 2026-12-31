using System.Numerics;

namespace EdwinCraft.Core.Blocks;

/// <summary>
/// A block that needs something to hold on to, like a torch: it stands on the floor, hangs from the ceiling or sits on a wall,
/// and falls off with the block that holds it. Its file names a model for each way (<c>properties.model</c>); each is a block of its
/// own (<see cref="BlockRegistry.MountOf"/>).
/// </summary>
/// <param name="Standing">The one on the floor, which players collect and hold.</param>
/// <param name="Hanging">The one under the ceiling, 0 when there is none.</param>
/// <param name="FirstOnWall">The one whose wall is at +X, followed by -X, +Z and -Z; 0 when there are none.</param>
public readonly record struct Mount(ushort Standing, ushort Hanging, ushort FirstOnWall)
{
    /// <summary>The sides a wall can be at, in the order of the blocks.</summary>
    public static ReadOnlySpan<(int X, int Z)> Sides => WallSides;
    private static readonly (int X, int Z)[] WallSides = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <summary>Quarter turns (<see cref="Models.ModelQuad.Turned"/>) that bring a model with its wall at -Z to these sides.</summary>
    internal static ReadOnlySpan<int> Quarters => [3, 1, 2, 0];

    /// <summary>Where the block that holds <paramref name="block"/> (one of these) is.</summary>
    public (int X, int Y, int Z) HolderOf(ushort block)
    {
        if (block == Standing) return (0, -1, 0);
        if (block == Hanging) return (0, 1, 0);
        var (x, z) = Sides[block - FirstOnWall];
        return (x, 0, z);
    }

    /// <summary>The block that is held from this side; 0 when there is none.</summary>
    public ushort HeldFrom(int x, int y, int z)
    {
        if (y != 0) return y < 0 ? Standing : Hanging;
        int side = Sides.IndexOf((x, z));
        return FirstOnWall == 0 || side < 0 ? (ushort)0 : (ushort)(FirstOnWall + side);
    }

    /// <summary>What <paramref name="block"/> (one of these) becomes when what it is part of makes quarter turns that take +X to +Z.</summary>
    public ushort Turned(ushort block, int turns)
    {
        var (x, y, z) = HolderOf(block);
        for (int i = 0; i < turns; i++) (x, z) = (-z, x);
        return HeldFrom(x, y, z);
    }

    /// <summary>
    /// The block for a place, by what is around it: on the floor if it can, else under the ceiling, else on a wall; 0 when nothing holds it.
    /// </summary>
    /// <param name="holds">Whether the block in that direction holds something on the side towards the place (<see cref="BlockRegistry.Holds"/>).</param>
    public ushort Best(Func<int, int, int, bool> holds)
    {
        if (holds(0, -1, 0)) return Standing;
        if (Hanging != 0 && holds(0, 1, 0)) return Hanging;
        if (FirstOnWall != 0)
            foreach (var (x, z) in Sides)
                if (holds(x, 0, z)) return HeldFrom(x, 0, z);
        return 0;
    }
}
