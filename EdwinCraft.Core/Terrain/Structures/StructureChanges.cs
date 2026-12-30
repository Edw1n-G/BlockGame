using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Core.Terrain.Structures;

/// <summary>
/// Brings buildings that were added to a running world (<see cref="StructurePlacement.Add"/>) into the chunks that exist
/// already, loaded or saved; others are generated with them. A chunk that is just being generated is asked again later, and
/// nothing changes while someone stands in the way. A few chunks per tick, so nobody feels a village growing. Tick only.
/// </summary>
/// <param name="pavingAt">Block of the paths in a column (<see cref="StructurePlacement.PavingAt"/>); 0 for none.</param>
/// <param name="isSoil">What a path may be laid over.</param>
public sealed class StructureChanges(ChunkProvider chunks, BlockRegistry registry, Func<int, int, ushort> pavingAt, Func<ushort, bool> isSoil)
{
    private const int ChunksPerTick = 4, TriesPerTick = 32;

    private sealed record Work(ChunkCoord Chunk, StructureSite Site, (int X, int Y, int Z, bool IsGround)[] Path);

    // Only the newest state of a building counts in each chunk.
    private readonly Dictionary<(ChunkCoord Chunk, int X, int Z), Work> _open = [];
    private Queue<(ChunkCoord Chunk, int X, int Z)> _order = new();

    public int Waiting => _open.Count;

    public void Add(StructureSite site, IReadOnlyDictionary<(int X, int Z), int> ways)
    {
        // A path is the ground and the half step that may lie on it.
        var paved = ways.SelectMany(way => new[] { (way.Key.X, Y: way.Value, way.Key.Z, true), (way.Key.X, Y: way.Value + 1, way.Key.Z, false) }).GroupBy(cell => ChunkData.WorldToChunkCoord(cell.X, cell.Y, cell.Z)).ToDictionary(cells => cells.Key, cells => cells.ToArray());
        var touched = new HashSet<ChunkCoord>(paved.Keys);
        for (int cx = site.X >> 4; cx <= (site.X + site.SizeX - 1) >> 4; cx++)
        for (int cy = site.MinY >> 4; cy <= site.MaxY >> 4; cy++)
        for (int cz = site.Z >> 4; cz <= (site.Z + site.SizeZ - 1) >> 4; cz++) touched.Add(new ChunkCoord(cx, cy, cz, 0));
        foreach (var chunk in touched)
        {
            var key = (chunk, site.X, site.Z);
            var cells = paved.GetValueOrDefault(chunk) ?? [];
            if (_open.TryGetValue(key, out var before)) cells = [.. before.Path, .. cells];
            else _order.Enqueue(key);
            _open[key] = new(chunk, site, cells);
        }
    }

    /// <param name="isInTheWay">Whether someone stands where the building goes up.</param>
    public void Tick(Func<StructureSite, bool> isInTheWay)
    {
        int done = 0;
        for (int tries = Math.Min(TriesPerTick, _order.Count); tries > 0 && done < ChunksPerTick; tries--)
        {
            var key = _order.Dequeue();
            var work = _open[key];
            if (!isInTheWay(work.Site) && Do(work))
            {
                _open.Remove(key);
                done++;
            }
            else _order.Enqueue(key);
        }
    }

    /// <summary>Does all that can be done now, before the world is saved.</summary>
    public void Finish()
    {
        _order = new(_order.Where(key =>
        {
            if (!Do(_open[key])) return true;
            _open.Remove(key);
            return false;
        }).ToList());
    }

    private bool Do(Work work) => chunks.Rewrite(work.Chunk, blocks =>
    {
        StructurePlacement.Place(work.Site, work.Chunk.X * 16, work.Chunk.Y * 16, work.Chunk.Z * 16, blocks);
        foreach (var (x, y, z, isGround) in work.Path)
        {
            ushort path = pavingAt(x, z);
            if (path == 0) continue;
            ref ushort ground = ref blocks[ChunkData.ToIndex(x & 15, y & 15, z & 15)];
            if (registry.SlabOf(ground) is { } slab)
            {
                if (ground == slab.Bottom && isSoil(slab.Full)) ground = registry.SlabOf(path) is { } half ? half.Bottom : (ushort)0;
            }
            else if (isGround && isSoil(ground)) ground = path;
        }
    });
}
