using System.Numerics;

namespace EdwinCraft.Core.Characters;

/// <summary>Someone on a journey along a road (<see cref="Npc.Journey"/>), told anew as the journey goes on.</summary>
/// <param name="Spot">A spot <see cref="Lead"/> blocks ahead of where they are to be. Its height does not matter.</param>
/// <param name="Speed">Blocks per second of the journey.</param>
/// <param name="Carries">What they have in their hand, 0 for nothing.</param>
public readonly record struct Travel(Vector3 Spot, float Speed, ushort Carries)
{
    public const float Lead = 2;
}
