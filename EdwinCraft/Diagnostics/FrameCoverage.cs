using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Selection;

namespace EdwinCraft.Diagnostics;

/// <summary>Main-thread counts for one rendered target region; empty meshes count only as resident.</summary>
internal sealed class FrameCoverage
{
    public ChunkSelectionRegion Region { get; set; }
    public int Resident { get; private set; }
    public int Drawn { get; private set; }
    /// <summary>Terrain draw commands and face records of the frame, after all culling.</summary>
    public long Commands { get; private set; }
    public long Faces { get; private set; }
    public void Work(long commands, long faces) { Commands = commands; Faces = faces; }
    public void Reset() { Resident = 0; Drawn = 0; }
    public bool Visit(ChunkCoord coordinate)
    {
        bool inTarget = Region.Contains(coordinate);
        if (inTarget) Resident++;
        return inTarget;
    }
    public void Submit(bool inTarget) { if (inTarget) Drawn++; }
}
