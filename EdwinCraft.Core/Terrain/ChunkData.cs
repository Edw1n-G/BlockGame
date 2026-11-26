using EdwinCraft.Core.Common;
using System.Runtime.CompilerServices;

namespace EdwinCraft.Core.Terrain;

/// <summary>Stores a 16x16x16 chunk; block indices use x * 256 + y * 16 + z.</summary>
public class ChunkData
{
    public const int ChunkSize = 16;
    public const int ChunkArea = 256;
    public const int BlockCount = 4096;
    
    /// <summary>Block IDs in local-coordinate order, or null for an all-air chunk.</summary>
    public ushort[]? Blocks;
    
    public readonly ChunkCoord Coord;
    
    /// <summary>Whether block edits have not yet been reflected in the rendered mesh.</summary>
    public bool IsDirty { get; set; }

    public ChunkData(ChunkCoord coord, ushort[] blocks)
    {
        Coord = coord;
        Blocks = blocks;
    }
    
    public ChunkData(ChunkCoord coord)
    {
        Coord = coord;
        Blocks = null;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ToIndex(int x, int y, int z)
    {
        return x * 256 + y * 16 + z;
    }

    /// <summary>Reads a local block without bounds checks; coordinates must be in 0..15.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ushort GetBlock(int x, int y, int z)
    {
        if (Blocks == null) return 0;
        return Blocks[x * 256 + y * 16 + z];
    }

    /// <summary>Writes a local block without bounds checks; coordinates must be in 0..15.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetBlock(int x, int y, int z, ushort blockId)
    {
        if (Blocks == null)
        {
            if (blockId == 0) return;
            Blocks =  new ushort[BlockCount];
        }
        Blocks[x * 256 + y * 16 + z] = blockId;
        IsDirty = true;
    }

    /// <summary>Reads a local block, returning air for coordinates outside 0..15.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ushort GetBlockSafe(int x, int y, int z)
    {
        if ((uint)x >= 16u || (uint)y >= 16u || (uint)z >= 16u)
            return 0;
        if (Blocks == null) return 0;
        return Blocks[x * 256 + y * 16 + z];
    }

    /// <summary>Writes a local block, returning false for coordinates outside 0..15.</summary>
    public bool SetBlockSafe(int x, int y, int z, ushort blockId)
    {
        if ((uint)x >= 16u || (uint)y >= 16u || (uint)z >= 16u)
            return false;
        if (Blocks == null)
        {
            if (blockId == 0) return true;
            Blocks = new ushort[BlockCount];
        }
        Blocks[x * 256 + y * 16 + z] = blockId;
        IsDirty = true;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsBlock(int x, int y, int z)
    {
        if ((uint)x >= 16u || (uint)y >= 16u || (uint)z >= 16u)
            return false;
        if (Blocks == null) return false;
        return Blocks[x * 256 + y * 16 + z] != 0;
    }

    /// <summary>Maps world coordinates to local coordinates in 0..15, including negative positions.</summary>
    public static (int localX, int localY, int localZ) WorldToLocal(int worldX, int worldY, int worldZ)
    {
        // For 16-block chunks, the low four bits are the nonnegative remainder,
        // including negative world coordinates in two's-complement representation.
        return (worldX & 15, worldY & 15, worldZ & 15);
    }

    /// <summary>Maps world coordinates to the containing chunk using floor division.</summary>
    public static ChunkCoord WorldToChunkCoord(int worldX, int worldY, int worldZ, byte lodLevel = 0)
    {
        // Use floor division for negative world coordinates.
        int chunkX = worldX >= 0 ? worldX / 16 : (worldX - 16 + 1) / 16;
        int chunkY = worldY >= 0 ? worldY / 16 : (worldY - 16 + 1) / 16;
        int chunkZ = worldZ >= 0 ? worldZ / 16 : (worldZ - 16 + 1) / 16;
        return new ChunkCoord(chunkX, chunkY, chunkZ, lodLevel);
    }

    public bool IsEmpty()
    {
        if (Blocks == null) return true;
        for (int i = 0; i < BlockCount; i++)
        {
            if (Blocks[i] != 0) return false;
        }
        return true;
    }
}
