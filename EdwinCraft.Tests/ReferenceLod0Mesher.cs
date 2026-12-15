using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Chunks;
using System.Numerics;
using System.Runtime.CompilerServices;

using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Meshing;

namespace EdwinCraft.Tests;

/// <summary>
/// The original LOD0 mesher: six neighbor lookups per block and a block lookup per AO sample. Slow and simple, kept as
/// the reference the bitmask <see cref="Lod0Mesher"/> must match face for face.
/// </summary>
public class ReferenceLod0Mesher : BaseMesher
{
    private ushort[] _blockData = [];
    private ushort[]?[] _neighborCache = new ushort[27][]; // Cache neighbor block arrays once because face and AO queries reuse them frequently.
    // See-through blocks (water, glass): faces of other blocks next to them are kept, faces between two blocks of the
    // same kind are not, and they do not darken ambient occlusion. Indexed by block ID; empty when there are none.
    private bool[] _seeThrough = [];
    // Lantern light around this chunk; null when no emitter is within the 3x3x3 neighbourhood.
    private BlockLight? _light;

    // Block arrays read through ChunkData.Blocks are never mutated afterwards (edits copy first),
    // so whether one holds a see-through block can be cached per array.
    private static readonly ConditionalWeakTable<ushort[], SeeThroughScan> SeeThroughScans = new();
    private sealed record SeeThroughScan(ushort[] Ids, bool Contains);

    internal static bool ContainsSeeThrough(ushort[]? blocks, ushort[] ids)
    {
        if (blocks == null || ids.Length == 0) return false;
        if (SeeThroughScans.TryGetValue(blocks, out var scan) && ReferenceEquals(scan.Ids, ids)) return scan.Contains;
        bool contains = ids.Length == 1 ? blocks.AsSpan().Contains(ids[0]) : blocks.AsSpan().IndexOfAny(ids) >= 0;
        SeeThroughScans.AddOrUpdate(blocks, new SeeThroughScan(ids, contains));
        return contains;
    }

    // Generic flags let the JIT compile a mesher for chunks without see-through blocks with the original comparisons.
    private interface ISeeThroughMode { static abstract bool Enabled { get; } }
    private struct Opaque : ISeeThroughMode { public static bool Enabled => false; }
    private struct WithSeeThrough : ISeeThroughMode { public static bool Enabled => true; }
    
    // The shader converts the packed AO level (0..3) to brightness.
    
    public ReferenceLod0Mesher(ChunkCoord position, ChunkData chunkData, ChunkProvider provider, BlockRegistry blockRegistry)
        : this(position, chunkData, provider, blockRegistry, null) { }

    internal ReferenceLod0Mesher(ChunkCoord position, ChunkData chunkData, ChunkProvider? provider,
        BlockRegistry? blockRegistry, Action? snapshotsCaptured)
    : base(provider, blockRegistry)
    {
        this.ChunkPosition = position;
        SourceChunkData = chunkData;
        // Capture before borrowing blocks: an edit during capture conservatively rejects this build.
        SourceMeshRevision = chunkData.MeshRevision;
        if (chunkData.Blocks is not { } blocks) return;
        this._blockData = blocks;
        var registry = _blockRegistry;
        ushort[] seeThroughIds = registry.SeeThroughIdArray;
        _seeThrough = registry.SeeThroughTable;
        CreateNeighborCache();
        snapshotsCaptured?.Invoke();
        if (registry.LightEmitters.Length > 0)
        {
            bool[] seeThrough = _seeThrough;
            _light = BlockLight.Compute(_neighborCache, EmitterIds(registry), registry.GetLightEmission,
                id => id == 0 || (id < seeThrough.Length && seeThrough[id]));
        }
        // See-through blocks only change faces toward face neighbors (and AO), so scan this chunk and those six.
        bool any = ContainsSeeThrough(_blockData, seeThroughIds);
        for (int i = 0; !any && i < FaceNeighborSlots.Length; i++)
            any = ContainsSeeThrough(_neighborCache[FaceNeighborSlots[i]], seeThroughIds);
        if (any) BuildMeshData<WithSeeThrough>();
        else BuildMeshData<Opaque>();
    }
    
    private void CreateNeighborCache()
    {
        for (int idx = 0; idx < 27; idx++)
        {
            int dx = idx / 9 - 1;
            int dy = (idx / 3) % 3 - 1;
            int dz = idx % 3 - 1;

            int cacheIndex = idx;

            // Reuse this chunk's block array for the center cache entry.
            if (dx == 0 && dy == 0 && dz == 0)
            {
                _neighborCache[cacheIndex] = _blockData;
                continue;
            }

            ChunkCoord neighborCoord = new ChunkCoord(
                ChunkPosition.X + dx, 
                ChunkPosition.Y + dy, 
                ChunkPosition.Z + dz,
                0
            );

            if (_provider.Chunkdata.TryGetValue(neighborCoord, out var neighborChunk))
            {
                _neighborCache[cacheIndex] = neighborChunk.Blocks;
            }
            else
            {
                _neighborCache[cacheIndex] = null;
            }
        }
    }
    
    // One shared emitter array per registry, so BlockLight's per-array scan cache stays valid across meshes.
    private static readonly ConditionalWeakTable<BlockRegistry, ushort[]> EmitterArrays = new();
    internal static ushort[] EmitterIds(BlockRegistry registry) =>
        EmitterArrays.GetValue(registry, r => r.LightEmitters.ToArray());


    // Neighbor cache slots (dx+1)*9 + (dy+1)*3 + (dz+1) of the six face neighbors.
    private static readonly int[] FaceNeighborSlots = [4, 22, 10, 16, 12, 14];

    private void BuildMeshData<TMode>() where TMode : struct, ISeeThroughMode
    {
        Faces.Clear();
        _faceCount = 0;
        
        ushort[] data = _blockData;
        for (int idx = 0; idx < 16 * 16 * 16; idx++)
        {
            if (data[idx] == 0) continue;

            int x = idx >> 8;         // idx / 256
            int y = (idx >> 4) & 0xF; // (idx / 16) % 16
            int z = idx & 0xF;        // idx % 16

            // Interior blocks do not need neighbor-chunk lookups.
            if (x > 0 && x < 15 && y > 0 && y < 15 && z > 0 && z < 15)
            {
                ushort self = data[idx];
                if (IsOpen<TMode>(self, data[idx + 16]))  CreateCubeFace<TMode>(x, y, z, BlockDefinitionLoader.Top);     // y+1
                if (IsOpen<TMode>(self, data[idx - 16]))  CreateCubeFace<TMode>(x, y, z, BlockDefinitionLoader.Bottom);  // y-1
                if (IsOpen<TMode>(self, data[idx + 1]))   CreateCubeFace<TMode>(x, y, z, BlockDefinitionLoader.Front);   // z+1
                if (IsOpen<TMode>(self, data[idx - 1]))   CreateCubeFace<TMode>(x, y, z, BlockDefinitionLoader.Back);    // z-1
                if (IsOpen<TMode>(self, data[idx - 256])) CreateCubeFace<TMode>(x, y, z, BlockDefinitionLoader.Left);    // x-1
                if (IsOpen<TMode>(self, data[idx + 256])) CreateCubeFace<TMode>(x, y, z, BlockDefinitionLoader.Right);   // x+1
            }
            // Boundary blocks may need neighbor-chunk data.
            else
            {
                ushort self = data[idx];
                if (IsOpen<TMode>(self, BlockAt(x, y + 1, z))) CreateCubeFace<TMode>(x, y, z, BlockDefinitionLoader.Top);
                if (IsOpen<TMode>(self, BlockAt(x, y - 1, z))) CreateCubeFace<TMode>(x, y, z, BlockDefinitionLoader.Bottom);
                if (IsOpen<TMode>(self, BlockAt(x, y, z + 1))) CreateCubeFace<TMode>(x, y, z, BlockDefinitionLoader.Front);
                if (IsOpen<TMode>(self, BlockAt(x, y, z - 1))) CreateCubeFace<TMode>(x, y, z, BlockDefinitionLoader.Back);
                if (IsOpen<TMode>(self, BlockAt(x - 1, y, z))) CreateCubeFace<TMode>(x, y, z, BlockDefinitionLoader.Left);
                if (IsOpen<TMode>(self, BlockAt(x + 1, y, z))) CreateCubeFace<TMode>(x, y, z, BlockDefinitionLoader.Right);
            }
        }
        
        
        model = Matrix4x4.CreateTranslation(new Vector3(ChunkPosition.X * 16, ChunkPosition.Y * 16, ChunkPosition.Z * 16));
        _neighborCache = [];
        _blockData = [];
        _seeThrough = [];
        _light?.Dispose();
        _light = null;
    }
    
    private void CreateCubeFace<TMode>(int x, int y, int z, int face) where TMode : struct, ISeeThroughMode
    {
        int id = _blockData[x * 256 + y * 16 + z];
        ushort textureLayer = _blockRegistry.Get(id, face);
        
        byte ao0 = CalcAoLevel<TMode>(x, y, z, face, 0);
        byte ao1 = CalcAoLevel<TMode>(x, y, z, face, 1);
        byte ao2 = CalcAoLevel<TMode>(x, y, z, face, 2);
        byte ao3 = CalcAoLevel<TMode>(x, y, z, face, 3);
        
        byte light = 0;
        if (_light != null)
        {
            // The light of the open cell the face looks into.
            var (dx, dy, dz) = FaceDirections[face];
            light = _light.At(x + dx, y + dy, z + dz);
        }
        AddFace(x, y, z, face, textureLayer, ao0, ao1, ao2, ao3, light);
    }
    // Unit offsets of the face directions: top, bottom, +Z, -Z, -X, +X.
    private static readonly (int, int, int)[] FaceDirections = [(0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1), (-1, 0, 0), (1, 0, 0)];

    /// <summary>
    /// Whether a face of <paramref name="self"/> toward <paramref name="neighbor"/> is visible: toward air, or toward a
    /// see-through block of another kind (glass next to stone keeps the stone face; glass next to glass has none).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsOpen<TMode>(ushort self, ushort neighbor) where TMode : struct, ISeeThroughMode =>
        neighbor == 0 || (TMode.Enabled && neighbor != self && _seeThrough[neighbor]);

    /// <summary>Whether a block occludes light for ambient occlusion (any non-air, non-see-through block).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsBlock<TMode>(int x, int y, int z) where TMode : struct, ISeeThroughMode
    {
        ushort id = BlockAt(x, y, z);
        return id != 0 && (!TMode.Enabled || !_seeThrough[id]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ushort BlockAt(int x, int y, int z)
    {
        // All coordinates are in 0..15 exactly when their combined high bits are zero.
        // A negative coordinate retains its sign bit and fails the unsigned comparison.
        if ((uint)(x | y | z) < 16u)
        {
            return _blockData[x * 256 + y * 16 + z];
        }

        // Consult the neighbor cache only when coordinates leave this chunk.
        return BlockAtNeighbor(x, y, z);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private ushort BlockAtNeighbor(int x, int y, int z)
    {
        // Face/AO queries are at most one block outside the chunk (-1..16).
        // Arithmetic shifts map these to neighbor offsets -1/0/1, including -1.
        int cx = (x >> 4) + 1;
        int cy = (y >> 4) + 1;
        int cz = (z >> 4) + 1;

        var neighborData = _neighborCache[cx * 9 + cy * 3 + cz];
        return neighborData != null ? neighborData[(x & 15) * 256 + (y & 15) * 16 + (z & 15)] : (ushort)0;
    }
    
    // Signed bytes suffice because AO offsets are limited to -1, 0, and 1.
    private static readonly sbyte[] AoOffsets = new sbyte[]
    {
        // Face 0: Top (+Y)
             -1, 1, 0,  0, 1, 1 ,  -1, 1, 1 ,
             1, 1, 0,   0, 1, 1 ,  1, 1, 1 ,
             1, 1, 0,   0, 1, -1 ,  1, 1, -1 ,
             -1, 1, 0,  0, 1, -1 ,  -1, 1, -1 ,
        // Face 1: Bottom (-Y)
             -1, -1, 0 ,  0, -1, -1 ,  -1, -1, -1 ,
             1, -1, 0 ,  0, -1, -1 ,  1, -1, -1 ,
             1, -1, 0 ,  0, -1, 1 ,  1, -1, 1 ,
             -1, -1, 0 ,  0, -1, 1 ,  -1, -1, 1 ,
        // Face 2: Front (+Z)
             -1, 0, 1 ,  0, -1, 1 ,  -1, -1, 1 ,
             1, 0, 1 ,  0, -1, 1 ,  1, -1, 1 ,
             1, 0, 1 ,  0, 1, 1 ,  1, 1, 1 ,
             -1, 0, 1 ,  0, 1, 1 ,  -1, 1, 1 ,
        
        // Face 3: Back (-Z)
             1, 0, -1 ,  0, -1, -1 ,  1, -1, -1 ,
             -1, 0, -1 ,  0, -1, -1 ,  -1, -1, -1 ,
             -1, 0, -1 ,  0, 1, -1 ,  -1, 1, -1 ,
             1, 0, -1 ,  0, 1, -1 ,  1, 1, -1 ,
        
        // Face 4: Left (-X)
             -1, 0, -1 ,  -1, -1, 0 ,  -1, -1, -1 ,
             -1, 0, 1 ,  -1, -1, 0 ,  -1, -1, 1 ,
             -1, 0, 1 ,  -1, 1, 0 ,  -1, 1, 1 ,
             -1, 0, -1 ,  -1, 1, 0 ,  -1, 1, -1 ,
        
        // Face 5: Right (+X)
             1, 0, 1 ,  1, -1, 0 ,  1, -1, 1 ,
             1, 0, -1 ,  1, -1, 0,  1, -1, -1 ,
             1, 0, -1 ,  1, 1, 0 ,  1, 1, -1 ,
             1, 0, 1 ,  1, 1, 0 ,  1, 1, 1 ,
    };
    
    /// <summary>Computes a vertex's AO level in 0..3 from its two side samples and corner sample.</summary>
    private byte CalcAoLevel<TMode>(int x, int y, int z, int face, int vertex) where TMode : struct, ISeeThroughMode
    {
        int offsetIndex = (face * 4 + vertex) * 9;
        bool side1 = IsBlock<TMode>(x + AoOffsets[offsetIndex], y + AoOffsets[offsetIndex+1], z + AoOffsets[offsetIndex+2]);
        bool side2 = IsBlock<TMode>(x + AoOffsets[offsetIndex+3], y + AoOffsets[offsetIndex+4], z + AoOffsets[offsetIndex+5]);
        
        if (side1 && side2) return 3;
        
        bool corner = IsBlock<TMode>(x + AoOffsets[offsetIndex+6], y + AoOffsets[offsetIndex+7], z + AoOffsets[offsetIndex+8]);
        
        return (byte)((side1 ? 1 : 0) + (side2 ? 1 : 0) + (corner ? 1 : 0));
    }
}
