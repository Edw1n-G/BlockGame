using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Selection;
using EdwinCraft.Terrain.Selection;

namespace EdwinCraft.Benchmarks.Workloads;

/// <summary>Fresh planner, shape, scratch lists and active set for initial population.</summary>
public static class SelectionColdWorkload
{
    public static HashSet<ChunkCoord> Populate(ChunkCoord center, int horizontal, int vertical)
    {
        var plan = new ChunkSelectionPlan();
        if (!plan.TryBuild(null, center, horizontal, vertical))
            throw new InvalidOperationException("Unexpected cancellation");
        var active = new HashSet<ChunkCoord>();
        foreach (var coord in plan.Added) active.Add(coord);
        return active;
    }
}
