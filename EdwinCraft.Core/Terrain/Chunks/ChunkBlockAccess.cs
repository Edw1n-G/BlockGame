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


    public ushort GetBlockAt(int worldX, int worldY, int worldZ)
    {
        ChunkCoord chunkCoord = ChunkData.WorldToChunkCoord(worldX, worldY, worldZ);
        if (!_chunks.TryGetValue(chunkCoord, out ChunkData? chunkData))
            return 0;
        var (localX, localY, localZ) = ChunkData.WorldToLocal(worldX, worldY, worldZ);
        return chunkData.GetBlock(localX, localY, localZ);
    }

}
