using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Lod;
using System.Runtime.CompilerServices;

namespace EdwinCraft.Core.Terrain;

/// <summary>Stores a 16x16x16 chunk; block indices use x * 256 + y * 16 + z.</summary>
public class ChunkData
{
    public const int ChunkSize = 16;
    public const int ChunkArea = 256;
    public const int BlockCount = 4096;
    
    private readonly object _blockGate = new();
    private ushort[]? _blocks;
    private bool _blocksShared;
    private long _meshRevision;
    internal long MeshRevision => Volatile.Read(ref _meshRevision);
    internal void InvalidateMesh() => Interlocked.Increment(ref _meshRevision);
    private long _editStamp;

    /// <summary>Remembers when the oldest player edit not yet visible in an uploaded mesh happened.</summary>
    internal void StampEdit(long timestamp) => Interlocked.CompareExchange(ref _editStamp, timestamp, 0);

    /// <summary>Returns and clears the oldest unseen edit's timestamp; 0 when no edit is waiting.</summary>
    internal long TakeEditStamp() => Interlocked.Exchange(ref _editStamp, 0);

    /// <summary>Immutable borrowed snapshot, or null for an all-air chunk. Never modify the returned array.</summary>
    internal ushort[]? Blocks
    {
        get
        {
            lock (_blockGate)
            {
                _blocksShared = true;
                return _blocks;
            }
        }
    }
    
    public readonly ChunkCoord Coord;

    /// <summary>Names of the blocks that were unknown when the chunk was loaded, by index (see <c>BlockRoles.Placeholder</c>); null for none.</summary>
    internal IReadOnlyDictionary<int, string>? LostBlocks { get; init; }
    
    /// <summary>Whether block edits have not yet been reflected in the rendered mesh.</summary>
    public bool IsDirty { get; set; }

    /// <summary>Whether blocks changed since generation or loading, so the chunk must be saved on unload.</summary>
    public bool HasEdits => Volatile.Read(ref _hasEdits);
    private bool _hasEdits;
    private int _editVersion;
    private int _savedVersion;

    /// <summary>Whether edits happened since the last <see cref="MarkSaved"/> (or since loading).</summary>
    public bool HasUnsavedEdits => Volatile.Read(ref _editVersion) != Volatile.Read(ref _savedVersion);

    /// <summary>Edit counter to pass to <see cref="MarkSaved"/>; read it before taking the save snapshot.</summary>
    public int EditVersion => Volatile.Read(ref _editVersion);

    /// <summary>Records that the edits up to <paramref name="editVersion"/> are saved.</summary>
    public void MarkSaved(int editVersion) => Volatile.Write(ref _savedVersion, editVersion);

    /// <summary>Takes ownership of the supplied array; the caller must not modify it afterwards.</summary>
    public ChunkData(ChunkCoord coord, ushort[] blocks)
    {
        Coord = coord;
        _blocks = blocks;
    }
    
    public ChunkData(ChunkCoord coord)
    {
        Coord = coord;
    }

    /// <summary>
    /// A smooth far-terrain chunk (see <c>SurfaceNets</c>): no blocks, only its packed triangles (null when it has no
    /// surface). It needs no neighbors to mesh.
    /// </summary>
    /// <param name="skirtStart">Word at which the skirt triangles start (they come last); null without skirts.</param>
    /// <param name="groups">Direction groups of the triangles before the skirts (see <c>SurfaceNets.Build</c>).</param>
    public static ChunkData Smooth(ChunkCoord coord, uint[]? triangles, bool uniform = false, int? skirtStart = null,
        Meshing.FaceGroups groups = default, PlainOctants plain = default) =>
        new(coord) { PlainOctants = plain, IsSmooth = true, SmoothTriangles = triangles, IsUniform = uniform, MeshesAlone = true, SmoothGroups = triangles is null ? default : groups,
            SmoothSkirtStart = triangles is null ? null : skirtStart is { } start && start < triangles.Length ? start : null };

    /// <summary>A blocky far-terrain chunk that knows which cells around it are air (see <see cref="BorderAir"/>).</summary>
    internal static ChunkData Far(ChunkCoord coord, ushort[]? blocks, uint[]? borderAir, bool uniform, PlainOctants plain = default) =>
        new(coord) { PlainOctants = plain, _blocks = blocks, BorderAir = borderAir, IsUniform = uniform, MeshesAlone = true };

    /// <summary>Whether the chunk carries everything its mesh needs, so it does not wait for its 26 neighbors.</summary>
    public bool MeshesAlone { get; private init; }
    /// <summary>Air bits of the chunk and the cells around it, as <c>RowMasks</c> lays them out; null without blocks.</summary>
    internal uint[]? BorderAir { get; private set; }
    /// <summary>Whether <see cref="ReleaseMeshSource"/> ran: there is nothing left to mesh.</summary>
    internal bool MeshSourceReleased { get; private set; }

    /// <summary>
    /// Drops what a far chunk was meshed from once its mesh is on the GPU. Far chunks are never edited, so they mesh once,
    /// and over a hundred thousand of them would keep a second copy of all far geometry in RAM.
    /// </summary>
    internal void ReleaseMeshSource()
    {
        if (!MeshesAlone) return;
        MeshSourceReleased = true;
        _blocks = null;
        BorderAir = null;
        SmoothTriangles = null;
    }

    /// <summary>Whether no finer level shows a surface in here either, so the LOD tree stops at this chunk.</summary>
    public bool IsUniform { get; private init; }

    /// <summary>What a far chunk's samples already tell about its eight children.</summary>
    internal PlainOctants PlainOctants { get; private init; }

    /// <summary>Whether this is a smooth far-terrain chunk (no blocks; see <see cref="Smooth"/>).</summary>
    public bool IsSmooth { get; private init; }
    /// <summary>Packed triangles of a smooth chunk, four words each; null when it has no surface.</summary>
    public uint[]? SmoothTriangles { get; private set; }
    /// <summary>Word of <see cref="SmoothTriangles"/> at which the skirts start (see <c>SurfaceNets</c>); null without skirts.</summary>
    public int? SmoothSkirtStart { get; private init; }
    /// <summary>Direction groups (in records) of <see cref="SmoothTriangles"/> before the skirts; default when ungrouped.</summary>
    public Meshing.FaceGroups SmoothGroups { get; private init; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ToIndex(int x, int y, int z)
    {
        return x * 256 + y * 16 + z;
    }

    /// <summary>Reads a local block without bounds checks; coordinates must be in 0..15.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ushort GetBlock(int x, int y, int z)
    {
        var blocks = Volatile.Read(ref _blocks);
        return blocks == null ? (ushort)0 : blocks[x * 256 + y * 16 + z];
    }

    /// <summary>Writes a local block without bounds checks; coordinates must be in 0..15.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetBlock(int x, int y, int z, ushort blockId)
    {
        lock (_blockGate)
        {
            var blocks = _blocks;
            if (blocks == null && blockId == 0) return;
            // Builders share snapshots without copying. Only the first edit after a
            // snapshot needs a private buffer; bulk writes before publication stay cheap.
            if (blocks == null) blocks = new ushort[BlockCount];
            else if (_blocksShared) blocks = (ushort[])blocks.Clone();
            blocks[x * 256 + y * 16 + z] = blockId;
            Volatile.Write(ref _blocks, blocks);
            _blocksShared = false;
            IsDirty = true;
            Volatile.Write(ref _hasEdits, true);
            Interlocked.Increment(ref _editVersion);
            InvalidateMesh();
        }
    }

    /// <summary>Reads a local block, returning air for coordinates outside 0..15.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ushort GetBlockSafe(int x, int y, int z)
    {
        if ((uint)x >= 16u || (uint)y >= 16u || (uint)z >= 16u)
            return 0;
        return GetBlock(x, y, z);
    }

    /// <summary>Writes a local block, returning false for coordinates outside 0..15.</summary>
    public bool SetBlockSafe(int x, int y, int z, ushort blockId)
    {
        if ((uint)x >= 16u || (uint)y >= 16u || (uint)z >= 16u)
            return false;
        SetBlock(x, y, z, blockId);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsBlock(int x, int y, int z)
    {
        if ((uint)x >= 16u || (uint)y >= 16u || (uint)z >= 16u)
            return false;
        return GetBlock(x, y, z) != 0;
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
        lock (_blockGate)
        {
            if (_blocks == null) return true;
            for (int i = 0; i < BlockCount; i++)
            {
                if (_blocks[i] != 0) return false;
            }
            return true;
        }
    }
}
