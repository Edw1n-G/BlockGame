using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Terrain;

/// <summary>
/// Solid and fluid queries straight from the terrain generator, for code that simulates players without a rendered
/// world (a dedicated server). Chunks are generated on first use and cached; when the cache is full it starts over.
/// <see cref="SetBlock"/> records edits, which survive the cache starting over. Owner-thread only.
/// </summary>
public sealed class TerrainCollision
{
    /// <summary>Chunks kept before the cache is cleared (about 32 MB of blocks).</summary>
    public const int MaxCachedChunks = 4096;

    private readonly TerrainGenerator _generator;
    private readonly bool[] _solid;
    private readonly bool[] _fluid;
    private readonly SlabHalf[] _slabs;
    private readonly Dictionary<ChunkCoord, ChunkData> _chunks = new();
    // Edited cells by chunk, re-applied whenever that chunk is generated again.
    private readonly Dictionary<ChunkCoord, Dictionary<(int X, int Y, int Z), ushort>> _edits = new();

    public TerrainCollision(TerrainGenerator generator, BlockRegistry registry)
    {
        _generator = generator;
        _solid = new bool[registry.BlockCount];
        for (int id = 0; id < _solid.Length; id++) _solid[id] = registry.IsSolid((ushort)id);
        _fluid = registry.FluidTable;
        _slabs = registry.SlabTable;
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
            if (_edits.TryGetValue(coord, out var edits))
                foreach (var ((ex, ey, ez), block) in edits) chunk.SetBlock(ex, ey, ez, block);
        }
        var (lx, ly, lz) = ChunkData.WorldToLocal(x, y, z);
        return chunk.GetBlock(lx, ly, lz);
    }

    /// <summary>Changes a block (a player's edit); kept for the lifetime of this object.</summary>
    public void SetBlock(int x, int y, int z, ushort block)
    {
        GetBlock(x, y, z); // Generates and caches the chunk.
        var coord = ChunkData.WorldToChunkCoord(x, y, z);
        var (lx, ly, lz) = ChunkData.WorldToLocal(x, y, z);
        if (!_edits.TryGetValue(coord, out var edits)) _edits[coord] = edits = new();
        edits[(lx, ly, lz)] = block;
        _chunks[coord].SetBlock(lx, ly, lz, block);
    }

    /// <summary>Cells that stop movement although their block does not, as <see cref="World.ExtraSolid"/> on a client.</summary>
    public Func<int, int, int, bool>? ExtraSolid { get; set; }

    public bool IsSolid(int x, int y, int z) => IsSolidBlock(x, y, z) || ExtraSolid?.Invoke(x, y, z) == true;

    /// <summary>Whether the block itself is solid, without <see cref="ExtraSolid"/>.</summary>
    public bool IsSolidBlock(int x, int y, int z)
    {
        ushort block = GetBlock(x, y, z);
        return block >= _solid.Length || _solid[block];
    }

    public bool IsFluid(int x, int y, int z)
    {
        ushort block = GetBlock(x, y, z);
        return block < _fluid.Length && _fluid[block];
    }

    /// <summary>The half of a cell its block fills when it is a slab, as <see cref="World.SlabAt"/> on a client.</summary>
    public SlabHalf SlabAt(int x, int y, int z)
    {
        ushort block = GetBlock(x, y, z);
        return block < _slabs.Length ? _slabs[block] : SlabHalf.None;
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
