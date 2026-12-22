namespace EdwinCraft.Core.Blocks;

/// <summary>
/// A slab: half a block, lying on the floor of its cell or hanging under its ceiling. A block file with
/// <c>properties.slab</c> gets both halves as blocks of their own (<see cref="BlockRegistry.SlabOf"/>).
/// </summary>
/// <param name="Full">The whole block that two halves make.</param>
/// <param name="Bottom">The lower half, which is also what a player collects and holds.</param>
/// <param name="Top">The upper half.</param>
public readonly record struct Slab(ushort Full, ushort Bottom, ushort Top);
