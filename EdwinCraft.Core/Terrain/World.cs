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

    public World(ChunkProvider provider)
    {
        _chunkProvider = provider ?? throw new ArgumentNullException(nameof(provider));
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

    /// <summary>Whether a block stops movement. Unloaded chunks count as solid so bodies wait for terrain.</summary>
    public bool IsSolidForMovement(int x, int y, int z)
    {
        var data = _chunkProvider.GetChunkData(ChunkData.WorldToChunkCoord(x, y, z));
        if (data is null) return true;
        var (lx, ly, lz) = ChunkData.WorldToLocal(x, y, z);
        return data.GetBlock(lx, ly, lz) != 0;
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