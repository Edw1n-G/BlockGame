namespace EdwinCraft.Core.Giants;

/// <summary>The world as a giant feels it.</summary>
public interface IGiantGround
{
    /// <summary>
    /// How hard the block in a cell is: 0 for one that stops nothing (air, water), infinite for one that no giant breaks,
    /// and null where the world is not loaded.
    /// </summary>
    float? Hardness(int x, int y, int z);

    bool IsFluid(int x, int y, int z);

    /// <summary>Damage per second of a cell, like lava's.</summary>
    float Burns(int x, int y, int z);

    /// <summary>Breaks the block in a cell.</summary>
    void Break(int x, int y, int z);
}
