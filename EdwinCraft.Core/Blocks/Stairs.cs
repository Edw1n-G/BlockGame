using System.Numerics;

namespace EdwinCraft.Core.Blocks;

/// <summary>
/// Stairs: half a block with a step at one side. A block file with <c>properties.stairs</c> gets one block for each of the
/// four sides (<see cref="BlockRegistry.StairsOf"/>), with IDs in a row in the order of <see cref="BlockShape"/>.
/// </summary>
/// <param name="First">The block whose step is at +X.</param>
public readonly record struct Stairs(ushort First)
{
    /// <summary>What a player collects and holds.</summary>
    public ushort Item => (ushort)(First + 3);

    /// <summary>The stairs that lead up in the direction someone looks.</summary>
    public ushort LeadingTo(Vector3 direction) => (ushort)(First + (MathF.Abs(direction.X) > MathF.Abs(direction.Z)
        ? direction.X > 0 ? 0 : 1
        : direction.Z > 0 ? 2 : 3));
}
