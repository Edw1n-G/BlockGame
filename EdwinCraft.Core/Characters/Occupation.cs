using System.Numerics;

namespace EdwinCraft.Core.Characters;

/// <summary>Where a resident works in the morning; those with a field of their own (<see cref="Residence.Field"/>) are there instead.</summary>
/// <param name="Place">About where they stand.</param>
/// <param name="Around">How far from it, in blocks to each side.</param>
/// <param name="LooksAt">What they work on; null for the ground before them.</param>
/// <param name="Tool">The block they have in their hand, 0 for none.</param>
public readonly record struct Occupation(Vector3 Place, int Around, Vector3? LooksAt, ushort Tool);
