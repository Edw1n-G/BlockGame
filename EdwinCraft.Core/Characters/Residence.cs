using System.Numerics;

namespace EdwinCraft.Core.Characters;

/// <summary>
/// A house someone lives in: the spot in front of its door, the one behind it, and the middle of the front garden (feet
/// heights are those of the floor). The door lies on the straight line between them.
/// </summary>
/// <param name="Seed">Tells houses apart and decides who lives there, so it is the same person every time.</param>
public readonly record struct Residence(ulong Seed, Vector3 Garden, Vector3 Door, Vector3 Inside);
