using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Selection;

namespace EdwinCraft.Diagnostics;

/// <summary>Main-thread counts for one rendered target region; empty meshes count only as resident.</summary>
internal sealed class FrameCoverage
{
    public ChunkSelectionRegion Region { get; set; }
    public int Resident { get; private set; }
    public int Drawn { get; private set; }
    public void Reset() { Resident = 0; Drawn = 0; }
    public bool Visit(ChunkCoord coordinate)
    {
        bool inTarget = Region.Contains(coordinate);
        if (inTarget) Resident++;
        return inTarget;
    }
    public void Submit(bool inTarget) { if (inTarget) Drawn++; }
}
