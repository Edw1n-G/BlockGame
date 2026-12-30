using EdwinCraft.Core.Common;
using System.Collections.Concurrent;

namespace EdwinCraft.Core.Terrain.Chunks;

internal sealed class ChunkBlockAccess(ConcurrentDictionary<ChunkCoord, ChunkData> chunks, Action<ChunkCoord> remesh, Func<Blocks.BlockRegistry?> registry)
{
    private readonly ConcurrentDictionary<ChunkCoord, ChunkData> _chunks = chunks;
    private readonly Action<ChunkCoord> _remeshChunk = remesh;
    private long _editTimestamp;

    // Every chunk an edit remeshes is stamped, so the overlay measures until the whole edit is visible.
    private void RemeshForEdit(ChunkCoord coord)
    {
        if (_chunks.TryGetValue(coord, out var data)) data.StampEdit(_editTimestamp);
        _remeshChunk(coord);
    }

    public bool ModifyBlock(int worldX, int worldY, int worldZ, ushort newBlockId)
    {
        ChunkCoord chunkCoord = ChunkData.WorldToChunkCoord(worldX, worldY, worldZ);
        var (localX, localY, localZ) = ChunkData.WorldToLocal(worldX, worldY, worldZ);

        if (!_chunks.TryGetValue(chunkCoord, out ChunkData? chunkData))
            return false;

        _editTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        ushort oldBlockId = chunkData.GetBlock(localX, localY, localZ);
        chunkData.SetBlock(localX, localY, localZ, newBlockId);
        RemeshForEdit(chunkCoord);

        // Lantern light reaches into every neighbouring chunk, so adding or removing one remeshes all 26.
        if (registry() is { } blocks && (blocks.GetLightEmission(oldBlockId) > 0 || blocks.GetLightEmission(newBlockId) > 0))
        {
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
                if (dx != 0 || dy != 0 || dz != 0)
                    RemeshForEdit(new ChunkCoord(chunkCoord.X + dx, chunkCoord.Y + dy, chunkCoord.Z + dz, chunkCoord.LodLevel));
            return true;
        }

        if (localX == 0)  RemeshForEdit(new ChunkCoord(chunkCoord.X - 1, chunkCoord.Y, chunkCoord.Z, chunkCoord.LodLevel));
        if (localX == 15) RemeshForEdit(new ChunkCoord(chunkCoord.X + 1, chunkCoord.Y, chunkCoord.Z, chunkCoord.LodLevel));
        if (localY == 0)  RemeshForEdit(new ChunkCoord(chunkCoord.X, chunkCoord.Y - 1, chunkCoord.Z, chunkCoord.LodLevel));
        if (localY == 15) RemeshForEdit(new ChunkCoord(chunkCoord.X, chunkCoord.Y + 1, chunkCoord.Z, chunkCoord.LodLevel));
        if (localZ == 0)  RemeshForEdit(new ChunkCoord(chunkCoord.X, chunkCoord.Y, chunkCoord.Z - 1, chunkCoord.LodLevel));
        if (localZ == 15) RemeshForEdit(new ChunkCoord(chunkCoord.X, chunkCoord.Y, chunkCoord.Z + 1, chunkCoord.LodLevel));

        return true;
    }


    /// <summary>
    /// Changes many blocks of a loaded chunk at once: each chunk that shows any of it is meshed once, not once per block.
    /// Returns the cells that changed.
    /// </summary>
    /// <param name="blocks">What it shall hold, in the order of <see cref="ChunkData.ToIndex"/>.</param>
    public List<int> Rewrite(ChunkData chunk, ushort[] blocks)
    {
        var changed = new List<int>();
        var around = new HashSet<(int X, int Y, int Z)>();
        bool light = false;
        var emits = registry();
        for (int x = 0; x < 16; x++)
        for (int y = 0; y < 16; y++)
        for (int z = 0; z < 16; z++)
        {
            int cell = ChunkData.ToIndex(x, y, z);
            ushort before = chunk.GetBlock(x, y, z), after = blocks[cell];
            if (before == after) continue;
            chunk.SetBlock(x, y, z, after);
            changed.Add(cell);
            light |= emits is not null && (emits.GetLightEmission(before) > 0 || emits.GetLightEmission(after) > 0);
            if (x is 0 or 15) around.Add((x == 0 ? -1 : 1, 0, 0));
            if (y is 0 or 15) around.Add((0, y == 0 ? -1 : 1, 0));
            if (z is 0 or 15) around.Add((0, 0, z == 0 ? -1 : 1));
        }
        if (changed.Count == 0) return changed;
        _editTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        var at = chunk.Coord;
        RemeshForEdit(at);
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
        for (int dz = -1; dz <= 1; dz++)
            if ((dx, dy, dz) != (0, 0, 0) && (light || around.Contains((dx, dy, dz)))) RemeshForEdit(new ChunkCoord(at.X + dx, at.Y + dy, at.Z + dz, at.LodLevel));
        return changed;
    }

    public ushort GetBlockAt(int worldX, int worldY, int worldZ)
    {
        ChunkCoord chunkCoord = ChunkData.WorldToChunkCoord(worldX, worldY, worldZ);
        if (!_chunks.TryGetValue(chunkCoord, out ChunkData? chunkData))
            return 0;
        var (localX, localY, localZ) = ChunkData.WorldToLocal(worldX, worldY, worldZ);
        return chunkData.GetBlock(localX, localY, localZ);
    }

}
