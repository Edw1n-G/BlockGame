using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Chunks;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace EdwinCraft.Core.Terrain.Meshing;

/// <summary>Meshes full-resolution chunks with per-vertex ambient occlusion.</summary>
public class Lod0Mesher : BaseMesher
{
    private ushort[] _blockData = [];
    private ushort[]?[] _neighborCache = new ushort[27][]; // Cache neighbor block arrays once because face and AO queries reuse them frequently.
    // Fluid (water) is see-through: solid faces next to it are kept, fluid faces only border air,
    // and fluid does not darken ambient occlusion. 0 when the registry has no fluid.
    private ushort _fluidId;
    // Lantern light around this chunk; null when no emitter is within the 3x3x3 neighbourhood.
    private BlockLight? _light;

    // Block arrays read through ChunkData.Blocks are never mutated afterwards (edits copy first),
    // so whether one holds fluid can be cached per array.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ushort[], FluidScan> FluidScans = new();
    private sealed record FluidScan(ushort FluidId, bool Contains);

    private static bool ContainsFluid(ushort[]? blocks, ushort fluidId)
    {
        if (blocks == null || fluidId == 0) return false;
        if (FluidScans.TryGetValue(blocks, out var scan) && scan.FluidId == fluidId) return scan.Contains;
        bool contains = blocks.AsSpan().Contains(fluidId);
        FluidScans.AddOrUpdate(blocks, new FluidScan(fluidId, contains));
        return contains;
    }

    // Generic flags let the JIT compile a fluid-free mesher with the original comparisons.
    private interface IFluidMode { static abstract bool Enabled { get; } }
    private struct NoFluid : IFluidMode { public static bool Enabled => false; }
    private struct WithFluid : IFluidMode { public static bool Enabled => true; }
    
    // The shader converts the packed AO level (0..3) to brightness.
    
    public Lod0Mesher(ChunkCoord position, ChunkData chunkData, ChunkProvider? provider = null, BlockRegistry? blockRegistry = null)
        : this(position, chunkData, provider, blockRegistry, null) { }

    internal Lod0Mesher(ChunkCoord position, ChunkData chunkData, ChunkProvider? provider,
        BlockRegistry? blockRegistry, Action? snapshotsCaptured)
    : base(provider, blockRegistry)
    {
        this.ChunkPosition = position;
        SourceChunkData = chunkData;
        // Capture before borrowing blocks: an edit during capture conservatively rejects this build.
        SourceMeshRevision = chunkData.MeshRevision;
        if (chunkData.Blocks is not { } blocks) return;
        this._blockData = blocks;
        _fluidId = _blockRegistry.FluidId;
        CreateNeighborCache();
        snapshotsCaptured?.Invoke();
        var registry = _blockRegistry;
        if (registry.LightEmitters.Length > 0)
        {
            ushort fluidId = _fluidId;
            _light = BlockLight.Compute(_neighborCache, EmitterIds(registry), registry.GetLightEmission, id => id == 0 || id == fluidId);
        }
        // Fluid only changes faces toward face neighbors (and AO), so scan this chunk and those six.
        bool fluid = ContainsFluid(_blockData, _fluidId);
        for (int i = 0; !fluid && i < FaceNeighborSlots.Length; i++)
            fluid = ContainsFluid(_neighborCache[FaceNeighborSlots[i]], _fluidId);
        if (fluid) BuildMeshData<WithFluid>();
        else BuildMeshData<NoFluid>();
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
    private static ushort[] EmitterIds(BlockRegistry registry) =>
        EmitterArrays.GetValue(registry, r => r.LightEmitters.ToArray());

    // Neighbor cache slots (dx+1)*9 + (dy+1)*3 + (dz+1) of the six face neighbors.
    private static readonly int[] FaceNeighborSlots = [4, 22, 10, 16, 12, 14];

    private void BuildMeshData<TFluid>() where TFluid : struct, IFluidMode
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
                if (IsOpen<TFluid>(self, data[idx + 16]))  CreateCubeFace<TFluid>(x, y, z, BlockDefinitionLoader.Top);     // y+1
                if (IsOpen<TFluid>(self, data[idx - 16]))  CreateCubeFace<TFluid>(x, y, z, BlockDefinitionLoader.Bottom);  // y-1
                if (IsOpen<TFluid>(self, data[idx + 1]))   CreateCubeFace<TFluid>(x, y, z, BlockDefinitionLoader.Front);   // z+1
                if (IsOpen<TFluid>(self, data[idx - 1]))   CreateCubeFace<TFluid>(x, y, z, BlockDefinitionLoader.Back);    // z-1
                if (IsOpen<TFluid>(self, data[idx - 256])) CreateCubeFace<TFluid>(x, y, z, BlockDefinitionLoader.Left);    // x-1
                if (IsOpen<TFluid>(self, data[idx + 256])) CreateCubeFace<TFluid>(x, y, z, BlockDefinitionLoader.Right);   // x+1
            }
            // Boundary blocks may need neighbor-chunk data.
            else
            {
                ushort self = data[idx];
                if (IsOpen<TFluid>(self, BlockAt(x, y + 1, z))) CreateCubeFace<TFluid>(x, y, z, BlockDefinitionLoader.Top);
                if (IsOpen<TFluid>(self, BlockAt(x, y - 1, z))) CreateCubeFace<TFluid>(x, y, z, BlockDefinitionLoader.Bottom);
                if (IsOpen<TFluid>(self, BlockAt(x, y, z + 1))) CreateCubeFace<TFluid>(x, y, z, BlockDefinitionLoader.Front);
                if (IsOpen<TFluid>(self, BlockAt(x, y, z - 1))) CreateCubeFace<TFluid>(x, y, z, BlockDefinitionLoader.Back);
                if (IsOpen<TFluid>(self, BlockAt(x - 1, y, z))) CreateCubeFace<TFluid>(x, y, z, BlockDefinitionLoader.Left);
                if (IsOpen<TFluid>(self, BlockAt(x + 1, y, z))) CreateCubeFace<TFluid>(x, y, z, BlockDefinitionLoader.Right);
            }
        }
        
        
        model = Matrix4x4.CreateTranslation(new Vector3(ChunkPosition.X * 16, ChunkPosition.Y * 16, ChunkPosition.Z * 16));
        _neighborCache = [];
        _blockData = [];
        _light?.Dispose();
        _light = null;
    }
    
    private void CreateCubeFace<TFluid>(int x, int y, int z, int face) where TFluid : struct, IFluidMode
    {
        int id = _blockData[x * 256 + y * 16 + z];
        ushort textureLayer = _blockRegistry.Get(id, face);
        
        byte ao0 = CalcAoLevel<TFluid>(x, y, z, face, 0);
        byte ao1 = CalcAoLevel<TFluid>(x, y, z, face, 1);
        byte ao2 = CalcAoLevel<TFluid>(x, y, z, face, 2);
        byte ao3 = CalcAoLevel<TFluid>(x, y, z, face, 3);
        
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

    /// <summary>Whether a face of <paramref name="self"/> toward <paramref name="neighbor"/> is visible.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsOpen<TFluid>(ushort self, ushort neighbor) where TFluid : struct, IFluidMode =>
        neighbor == 0 || (TFluid.Enabled && neighbor == _fluidId && self != _fluidId);

    /// <summary>Whether a block occludes light for ambient occlusion (any non-air, non-fluid block).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsBlock<TFluid>(int x, int y, int z) where TFluid : struct, IFluidMode
    {
        ushort id = BlockAt(x, y, z);
        return id != 0 && (!TFluid.Enabled || id != _fluidId);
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
    private byte CalcAoLevel<TFluid>(int x, int y, int z, int face, int vertex) where TFluid : struct, IFluidMode
    {
        int offsetIndex = (face * 4 + vertex) * 9;
        bool side1 = IsBlock<TFluid>(x + AoOffsets[offsetIndex], y + AoOffsets[offsetIndex+1], z + AoOffsets[offsetIndex+2]);
        bool side2 = IsBlock<TFluid>(x + AoOffsets[offsetIndex+3], y + AoOffsets[offsetIndex+4], z + AoOffsets[offsetIndex+5]);
        
        if (side1 && side2) return 3;
        
        bool corner = IsBlock<TFluid>(x + AoOffsets[offsetIndex+6], y + AoOffsets[offsetIndex+7], z + AoOffsets[offsetIndex+8]);
        
        return (byte)((side1 ? 1 : 0) + (side2 ? 1 : 0) + (corner ? 1 : 0));
    }
}
