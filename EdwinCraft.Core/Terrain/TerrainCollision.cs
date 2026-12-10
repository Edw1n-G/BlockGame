using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Terrain;

/// <summary>
/// Solid and fluid queries straight from the terrain generator, for code that simulates players without a rendered
/// world (a dedicated server). Chunks are generated on first use and cached; when the cache is full it starts over.
/// Block edits are not known here yet (they come with replicated edits). Owner-thread only.
/// </summary>
public sealed class TerrainCollision
{
    /// <summary>Chunks kept before the cache is cleared (about 32 MB of blocks).</summary>
    public const int MaxCachedChunks = 4096;

    private readonly TerrainGenerator _generator;
    private readonly bool[] _solid;
    private readonly ushort _fluidId;
    private readonly Dictionary<ChunkCoord, ChunkData> _chunks = new();

    public TerrainCollision(TerrainGenerator generator, BlockRegistry registry)
    {
        _generator = generator;
        _solid = new bool[registry.BlockCount];
        for (int id = 0; id < _solid.Length; id++) _solid[id] = registry.IsSolid((ushort)id);
        _fluidId = registry.FluidId;
    }

    /// <summary>Chunks generated so far (including ones dropped from the cache).</summary>
    public long ChunksGenerated { get; private set; }

    public ushort GetBlock(int x, int y, int z)
    {
        var coord = ChunkData.WorldToChunkCoord(x, y, z);
        if (!_chunks.TryGetValue(coord, out var chunk))
        {
            if (_chunks.Count >= MaxCachedChunks) _chunks.Clear();
            _chunks[coord] = chunk = _generator.GenerateChunk(coord);
            ChunksGenerated++;
        }
        var (lx, ly, lz) = ChunkData.WorldToLocal(x, y, z);
        return chunk.GetBlock(lx, ly, lz);
    }

    public bool IsSolid(int x, int y, int z)
    {
        ushort block = GetBlock(x, y, z);
        return block >= _solid.Length || _solid[block];
    }

    public bool IsFluid(int x, int y, int z)
    {
        return _fluidId != 0 && GetBlock(x, y, z) == _fluidId;
    }

    /// <summary>
    /// Feet height for standing at column (x, z): one above the highest solid block between <paramref name="top"/>
    /// and <paramref name="bottom"/> that has two free cells above it, or null when the column has none.
    /// </summary>
    public int? SurfaceY(int x, int z, int top = 160, int bottom = -64)
    {
        for (int y = top; y >= bottom; y--)
            if (IsSolid(x, y, z) && !IsSolid(x, y + 1, z) && !IsSolid(x, y + 2, z)) return y + 1;
        return null;
    }
}
