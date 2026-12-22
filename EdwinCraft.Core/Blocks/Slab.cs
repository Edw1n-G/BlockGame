namespace EdwinCraft.Core.Blocks;

/// <summary>Which half of its cell a block fills; <see cref="None"/> for every block that is no slab. The values are packed into chunk faces.</summary>
public enum SlabHalf : byte { None, Bottom, Top }

/// <summary>
/// A slab: half a block, lying on the floor of its cell or hanging under its ceiling. A block file with
/// <c>properties.slab</c> gets both halves as blocks of their own (<see cref="BlockRegistry.SlabOf"/>).
/// </summary>
/// <param name="Full">The whole block that two halves make.</param>
/// <param name="Bottom">The lower half, which is also what a player collects and holds.</param>
/// <param name="Top">The upper half.</param>
public readonly record struct Slab(SlabHalf Half, ushort Full, ushort Bottom, ushort Top)
{
    /// <summary>Height of the lower side of a block's body in its cell.</summary>
    public static float Low(SlabHalf half) => half == SlabHalf.Top ? 0.5f : 0f;

    /// <summary>Height of the upper side of a block's body in its cell.</summary>
    public static float High(SlabHalf half) => half == SlabHalf.Bottom ? 0.5f : 1f;
}
