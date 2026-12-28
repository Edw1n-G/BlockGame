namespace EdwinCraft.Core.Vegetation.Growth;

public enum TreeChangeKind : byte
{
    /// <summary>The branch with key <see cref="TreeChange.Value"/> was cut; key 0 is the trunk, cut <see cref="TreeChange.Height"/> blocks above the ground.</summary>
    Cut = 0,
    /// <summary>A sapling was planted; <see cref="TreeChange.Value"/> is the roll that picks species and shape (<see cref="TreePlacement.Planted"/>).</summary>
    Plant = 1,
    /// <summary>The tree was dug out with its roots or lost its ground: nothing grows here any more.</summary>
    Remove = 2,
    /// <summary>Something solid is now <see cref="TreeChange.Height"/> blocks above the ground; 0 for open sky.</summary>
    Roof = 3,
}

/// <summary>
/// What someone did to the tree whose trunk stands in cell (X, Y, Z), at <paramref name="Time"/> seconds of the world
/// (<see cref="Common.WorldClock.WeatherSeconds"/>). These are all that is saved and sent of a tree.
/// </summary>
public readonly record struct TreeChange(TreeChangeKind Kind, int X, int Y, int Z, uint Value = 0, float Height = 0, double Time = 0)
{
    /// <summary>Whether its values make sense, for changes that come from a file or the network.</summary>
    public bool IsValid => Kind <= TreeChangeKind.Roof && float.IsFinite(Height) && Height >= 0 && double.IsFinite(Time) && Time >= 0;
}
