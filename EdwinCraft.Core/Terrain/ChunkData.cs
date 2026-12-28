using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Chunks;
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
    // Null for an all-air chunk, a ushort[] or, while the chunk rests, PackedBlocks.
    private object? _blocks;
    private long _lastUse = Environment.TickCount64;
    private bool _blocksShared;
    private long _meshRevision;
    internal long MeshRevision => Volatile.Read(ref _meshRevision);
    internal void InvalidateMesh() => Interlocked.Increment(ref _meshRevision);
    private long _editStamp;
    private MeshSourcePool? _pool;

    /// <summary>Remembers when the oldest player edit not yet visible in an uploaded mesh happened.</summary>
    internal void StampEdit(long timestamp) => Interlocked.CompareExchange(ref _editStamp, timestamp, 0);

    /// <summary>Returns and clears the oldest unseen edit's timestamp; 0 when no edit is waiting.</summary>
    internal long TakeEditStamp() => Interlocked.Exchange(ref _editStamp, 0);

    /// <summary>Immutable borrowed snapshot, or null for an all-air chunk. Never modify the returned array.</summary>
    internal ushort[]? Blocks => ReadBlocks();

    /// <summary>
    /// Like <see cref="Blocks"/>, for reading many chunks one after the other: the blocks of a resting chunk go into
    /// <paramref name="buffer"/>, which the caller may use again once it is done with them.
    /// </summary>
    internal ushort[]? ReadBlocks(ushort[]? buffer = null)
    {
        lock (_blockGate)
        {
            _lastUse = Environment.TickCount64;
            if (_blocks is PackedBlocks packed) return Unpack(packed, buffer);
            _blocksShared = true;
            return (ushort[]?)_blocks;
        }
    }

    private static ushort[] Unpack(PackedBlocks packed, ushort[]? buffer = null)
    {
        buffer ??= GC.AllocateUninitializedArray<ushort>(BlockCount);
        packed.Unpack(buffer);
        return buffer;
    }

    /// <summary>
    /// Packs the blocks when nobody has asked for all of them for a while: they are only needed again when something near
    /// changes. False when it is too early.
    /// </summary>
    internal bool Rest(long unusedMilliseconds)
    {
        lock (_blockGate)
        {
            if (Environment.TickCount64 - _lastUse < unusedMilliseconds) return false;
            if (_blocks is ushort[] blocks && PackedBlocks.Pack(blocks) is { } packed)
            {
                Volatile.Write(ref _blocks, packed);
                _blocksShared = false;
            }
            return true;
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
    /// A smooth far-terrain chunk (see <c>SurfaceNets</c>): no blocks, only its packed triangles (empty when it has no
    /// surface). It needs no neighbors to mesh.
    /// </summary>
    /// <param name="skirtStart">Word at which the skirt triangles start (they come last); null without skirts.</param>
    /// <param name="groups">Direction groups of the triangles before the skirts (see <c>SurfaceNets.Build</c>).</param>
    /// <param name="pool">Where the array of <paramref name="triangles"/> came from, to give it back once it is meshed.</param>
    internal static ChunkData Smooth(ChunkCoord coord, ArraySegment<uint> triangles, bool uniform = false, int? skirtStart = null,
        Meshing.FaceGroups groups = default, PlainOctants plain = default, SolidParts solid = default, MeshSourcePool? pool = null) =>
        new(coord) { PlainOctants = plain, SolidParts = solid, IsSmooth = true, SmoothTriangles = triangles.Count == 0 ? ArraySegment<uint>.Empty : triangles, IsUniform = uniform, MeshesAlone = true, SmoothGroups = triangles.Count == 0 ? default : groups,
            SmoothSkirtStart = skirtStart is { } start && start < triangles.Count ? start : null, _pool = pool };

    /// <summary>A blocky far-terrain chunk that knows which cells around it are air (see <see cref="BorderAir"/>).</summary>
    internal static ChunkData Far(ChunkCoord coord, ushort[]? blocks, uint[]? borderAir, bool uniform, PlainOctants plain = default, SolidParts solid = default, MeshSourcePool? pool = null) =>
        new(coord) { PlainOctants = plain, SolidParts = solid, _blocks = blocks, BorderAir = borderAir, IsUniform = uniform, MeshesAlone = true, _pool = pool };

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
        var (blocks, air, words) = (_blocks as ushort[], BorderAir, SmoothTriangles.Count > 0 ? SmoothTriangles.Array : null);
        _blocks = null;
        BorderAir = null;
        SmoothTriangles = ArraySegment<uint>.Empty;
        _pool?.Return(blocks, air, words);
        _pool = null;
    }

    /// <summary>Whether no finer level shows a surface in here either, so the LOD tree stops at this chunk.</summary>
    public bool IsUniform { get; private init; }

    /// <summary>What a far chunk's samples already tell about its eight children.</summary>
    internal PlainOctants PlainOctants { get; private init; }

    /// <summary>Where a far chunk is mostly solid; stays when what it was meshed from goes. Empty for LOD0, which keeps its blocks.</summary>
    internal SolidParts SolidParts { get; private init; }

    /// <summary>Whether this is a smooth far-terrain chunk (no blocks; see <see cref="Smooth"/>).</summary>
    public bool IsSmooth { get; private init; }
    /// <summary>Packed triangles of a smooth chunk, four words each; empty when it has no surface.</summary>
    public ArraySegment<uint> SmoothTriangles { get; private set; } = ArraySegment<uint>.Empty;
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
        object? blocks = Volatile.Read(ref _blocks);
        int index = x * 256 + y * 16 + z;
        return blocks is ushort[] plain ? plain[index] : blocks is PackedBlocks packed ? packed[index] : (ushort)0;
    }

    /// <summary>Writes a local block without bounds checks; coordinates must be in 0..15.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetBlock(int x, int y, int z, ushort blockId)
    {
        lock (_blockGate)
        {
            _lastUse = Environment.TickCount64;
            var blocks = _blocks is PackedBlocks packed ? Unpack(packed) : (ushort[]?)_blocks;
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
            for (int i = 0; i < BlockCount && _blocks != null; i++)
            {
                if (GetBlock(i >> 8, i >> 4 & 15, i & 15) != 0) return false;
            }
            return true;
        }
    }
}
