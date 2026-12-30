using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Structures;

namespace EdwinCraft.Core.Terrain.Lod;

/// <summary>
/// Keeps the LOD0 chunks that hold part of a building at half their size (<see cref="LodMipper.Halve"/>), which is what
/// all far levels are made of. A far chunk also needs a thin layer around itself, so without this each of those chunks
/// would be generated for up to eight neighbours, and again for every level. A fixed number of places, of which a new
/// chunk takes over an old one's, bounds the memory. Thread safe: entries never change.
/// </summary>
internal sealed class HalvedChunks
{
    // At 1 KB each about 2 MB when full: a whole city with its surroundings.
    private const int Places = 2048;

    private sealed record Entry(ChunkCoord Chunk, StructureRegion Region, ushort[] Cells);

    private readonly Entry?[] _entries = new Entry?[Places];

    /// <param name="region">What stands there now. The entry counts only for this very one, as buildings are added while the world runs.</param>
    /// <param name="generate">Makes the blocks of the chunk; null for air. Several threads may do so at once.</param>
    public ushort[] Get(ChunkCoord chunk, StructureRegion region, Func<ChunkCoord, ushort[]?> generate)
    {
        // Neighbours never share a place, so one city does not push itself out.
        ref var place = ref _entries[(chunk.X & 15) | (chunk.Z & 15) << 4 | (chunk.Y & 7) << 8];
        if (Volatile.Read(ref place) is { } known && known.Chunk.Equals(chunk) && ReferenceEquals(known.Region, region)) return known.Cells;
        var cells = new ushort[8 * 8 * 8];
        if (generate(chunk) is { } blocks) LodMipper.Halve(blocks, cells);
        Volatile.Write(ref place, new Entry(chunk, region, cells));
        return cells;
    }
}
