using EdwinCraft.Core.Common;

namespace EdwinCraft.Benchmarks.Workloads;

public readonly record struct SelectionTarget(ChunkCoord Center, int Horizontal, int Vertical);

public static class SelectionMovementWorkload
{
    public const int Version = 1;
    public static IEnumerable<string> Cases => ["same", "walk-x", "diagonal", "vertical", "teleport", "resize", "burst"];
    public static SelectionTarget Start => new(new ChunkCoord(-4, -2, 3, 0), 20, 15);
    // Every timed path returns to its start, so invocations do equivalent work without iteration setup.
    public static SelectionTarget[] Path(string id)
    {
        var start = Start;
        SelectionTarget At(int x, int y, int z, int h = 20, int v = 15) => new(new ChunkCoord(x,y,z,0),h,v);
        return id switch
        {
            "same" => [start, start],
            "walk-x" => [At(-3,-2,3), start],
            "diagonal" => [At(-3,-1,4), start],
            "vertical" => [At(-4,-1,3), start],
            "teleport" => [At(100,40,-80), start],
            "resize" => [At(-4,-2,3,24,18), start],
            "burst" => Enumerable.Range(1,8).Select(i => At(-4+i,-2+i%3,3+i)).Append(start).ToArray(),
            _ => throw new ArgumentException(id)
        };
    }
}
