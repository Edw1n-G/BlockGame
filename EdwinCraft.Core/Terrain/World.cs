using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Core.Terrain;

public interface IWorld
{
    ChunkProvider Provider { get; }
    bool ModifyBlock(int x, int y, int z, ushort blockId);
    ushort GetBlock(int x, int y, int z);
}

/// <summary>Provides instance-based voxel access and a static facade for the active engine.</summary>
public class World : IWorld
{
    private readonly ChunkProvider _chunkProvider;
    private readonly ushort _fluidId;
    // Per block ID: whether it stops bodies ("isSolid" in its file). Null without a registry: every non-air, non-fluid block is solid.
    private readonly bool[]? _solid;
    // Per block ID: whether it is a fluid (water, lava). Null without a registry: only _fluidId counts.
    private readonly bool[]? _fluid;
    private readonly Blocks.SlabHalf[]? _slabs;

    public World(ChunkProvider provider, EdwinCraft.Core.Blocks.BlockRegistry? registry = null)
    {
        _chunkProvider = provider ?? throw new ArgumentNullException(nameof(provider));
        _fluidId = registry?.FluidId ?? 0;
        if (registry != null)
        {
            _solid = new bool[registry.BlockCount];
            for (int id = 0; id < _solid.Length; id++) _solid[id] = registry.IsSolid((ushort)id);
            _fluid = registry.FluidTable;
            _slabs = registry.SlabTable;
        }
    }

    public ChunkProvider Provider => _chunkProvider;

    public bool SetBlock(int x, int y, int z, ushort blockId)
    {
        return _chunkProvider.ModifyBlock(x, y, z, blockId);
    }

    public ushort GetBlockAt(int x, int y, int z)
    {
        return _chunkProvider.GetBlockAt(x, y, z);
    }

    /// <summary>
    /// Cells that stop movement although their block does not, such as the trunks of natural trees
    /// (<c>Vegetation.Forest.IsTrunkCell</c>). Main thread only, like the bodies that ask.
    /// </summary>
    public Func<int, int, int, bool>? ExtraSolid { get; set; }

    /// <summary>Whether a block stops movement. Unloaded chunks count as solid so bodies wait for terrain.</summary>
    public bool IsSolidForMovement(int x, int y, int z)
    {
        var data = _chunkProvider.GetChunkData(ChunkData.WorldToChunkCoord(x, y, z));
        if (data is null) return true;
        var (lx, ly, lz) = ChunkData.WorldToLocal(x, y, z);
        ushort block = data.GetBlock(lx, ly, lz);
        bool solid = _solid != null ? block >= _solid.Length || _solid[block] : block != 0 && block != _fluidId;
        return solid || ExtraSolid?.Invoke(x, y, z) == true;
    }

    /// <summary>The half of a cell its block fills when it is a slab, for bodies.</summary>
    public Blocks.SlabHalf SlabAt(int x, int y, int z)
    {
        ushort block = GetBlockAt(x, y, z);
        return _slabs != null && block < _slabs.Length ? _slabs[block] : Blocks.SlabHalf.None;
    }

    /// <summary>Whether a loaded block cell holds fluid (water or lava).</summary>
    public bool IsFluid(int x, int y, int z)
    {
        ushort block = GetBlockAt(x, y, z);
        if (_fluid != null) return block < _fluid.Length && _fluid[block];
        return _fluidId != 0 && block == _fluidId;
    }

    /// <inheritdoc/>
    bool IWorld.ModifyBlock(int x, int y, int z, ushort blockId)
    {
        return SetBlock(x, y, z, blockId);
    }

    /// <inheritdoc/>
    ushort IWorld.GetBlock(int x, int y, int z)
    {
        return GetBlockAt(x, y, z);
    }

    // =========================================================================
    // Static facade for the active engine context.
    // =========================================================================

    private static World? _activeInstance;

    /// <summary>Resolves the world from the active context or the explicitly initialized fallback.</summary>
    public static World Current =>
        EngineContext.Current?.World ?? _activeInstance ?? throw new InvalidOperationException("World has not been initialized.");

    public static void Initialize(ChunkProvider provider)
    {
        _activeInstance = new World(provider);
    }

    public static void SetActive(World world)
    {
        _activeInstance = world;
    }

    public static void ModifyBlock(int x, int y, int z, ushort blockId)
    {
        Current.SetBlock(x, y, z, blockId);
    }

    public static ushort GetBlock(int x, int y, int z)
    {
        return Current.GetBlockAt(x, y, z);
    }
}