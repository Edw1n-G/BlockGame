using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Chunks;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Buffers.Binary;

namespace EdwinCraft.Core.Terrain.Meshing;

/// <summary>Meshes full-resolution chunks with per-vertex ambient occlusion.</summary>
public class Lod0Mesher : BaseMesher
{
    private ushort[] _blockData = [];
    private ushort[]?[] _neighborCache = new ushort[27][]; // Cache neighbor block arrays once because face and AO queries reuse them frequently.
    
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
        CreateNeighborCache();
        snapshotsCaptured?.Invoke();
        BuildMeshData();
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
    
    private void BuildMeshData()
    {
        _vertices.Clear();
        _indices.Clear();
        _vertexCount = 0;
        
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
                if (data[idx + 16] == 0)   CreateCubeFace(x, y, z, BlockDefinitionLoader.Top);     // y+1
                if (data[idx - 16] == 0)   CreateCubeFace(x, y, z, BlockDefinitionLoader.Bottom);  // y-1
                if (data[idx + 1] == 0)    CreateCubeFace(x, y, z, BlockDefinitionLoader.Front);   // z+1
                if (data[idx - 1] == 0)    CreateCubeFace(x, y, z, BlockDefinitionLoader.Back);    // z-1
                if (data[idx - 256] == 0)  CreateCubeFace(x, y, z, BlockDefinitionLoader.Left);    // x-1
                if (data[idx + 256] == 0)  CreateCubeFace(x, y, z, BlockDefinitionLoader.Right);   // x+1
            }
            // Boundary blocks may need neighbor-chunk data.
            else
            {
                if (!IsBlock(x, y + 1, z)) CreateCubeFace(x, y, z, BlockDefinitionLoader.Top);
                if (!IsBlock(x, y - 1, z)) CreateCubeFace(x, y, z, BlockDefinitionLoader.Bottom);
                if (!IsBlock(x, y, z + 1)) CreateCubeFace(x, y, z, BlockDefinitionLoader.Front);
                if (!IsBlock(x, y, z - 1)) CreateCubeFace(x, y, z, BlockDefinitionLoader.Back);
                if (!IsBlock(x - 1, y, z)) CreateCubeFace(x, y, z, BlockDefinitionLoader.Left);
                if (!IsBlock(x + 1, y, z)) CreateCubeFace(x, y, z, BlockDefinitionLoader.Right);
            }
        }
        
        _indicesCount = (uint)_indices.Count;
        
        model = Matrix4x4.CreateTranslation(new Vector3(ChunkPosition.X * 16, ChunkPosition.Y * 16, ChunkPosition.Z * 16));
        _neighborCache = [];
        _blockData = [];
    }
    
    // Write into an already reserved face; this helper must not resize the pooled list.
    // Explicit little-endian writes preserve the existing GPU byte layout and zero padding.
    private static void WriteVertex(Span<byte> vertex, float x, float y, float z, ushort layer, byte aoLevel)
    {
        BinaryPrimitives.WriteSingleLittleEndian(vertex, x);
        BinaryPrimitives.WriteSingleLittleEndian(vertex.Slice(4), y);
        BinaryPrimitives.WriteSingleLittleEndian(vertex.Slice(8), z);
        BinaryPrimitives.WriteUInt16LittleEndian(vertex.Slice(12), layer);
        vertex[14] = aoLevel;
        vertex[15] = 0;
    }

    private void CreateCubeFace(int x, int y, int z, int face)
    {
        int id = _blockData[x * 256 + y * 16 + z];
        ushort textureLayer = _blockRegistry.Get(id, face);
        
        byte ao0 = CalcAoLevel(x, y, z, face, 0);
        byte ao1 = CalcAoLevel(x, y, z, face, 1);
        byte ao2 = CalcAoLevel(x, y, z, face, 2);
        byte ao3 = CalcAoLevel(x, y, z, face, 3);
        
        // Reserve the entire quad before borrowing its span. No list growth while it is live.
        int offset = _vertices.Count;
        CollectionsMarshal.SetCount(_vertices, checked(offset + 64));
        Span<byte> faceVertices = CollectionsMarshal.AsSpan(_vertices).Slice(offset, 64);

        switch (face)
        {
            case BlockDefinitionLoader.Top:
                WriteVertex(faceVertices.Slice(0, 16), x,     y + 1, z + 1, textureLayer, ao0);
                WriteVertex(faceVertices.Slice(16, 16), x + 1, y + 1, z + 1, textureLayer, ao1);
                WriteVertex(faceVertices.Slice(32, 16), x + 1, y + 1, z,     textureLayer, ao2);
                WriteVertex(faceVertices.Slice(48, 16), x,     y + 1, z,     textureLayer, ao3);
                break;
            case BlockDefinitionLoader.Bottom:
                WriteVertex(faceVertices.Slice(0, 16), x,     y, z,     textureLayer, ao0);
                WriteVertex(faceVertices.Slice(16, 16), x + 1, y, z,     textureLayer, ao1);
                WriteVertex(faceVertices.Slice(32, 16), x + 1, y, z + 1, textureLayer, ao2);
                WriteVertex(faceVertices.Slice(48, 16), x,     y, z + 1, textureLayer, ao3);
                break;
            case BlockDefinitionLoader.Front:
                WriteVertex(faceVertices.Slice(0, 16), x,     y,     z + 1, textureLayer, ao0);
                WriteVertex(faceVertices.Slice(16, 16), x + 1, y,     z + 1, textureLayer, ao1);
                WriteVertex(faceVertices.Slice(32, 16), x + 1, y + 1, z + 1, textureLayer, ao2);
                WriteVertex(faceVertices.Slice(48, 16), x,     y + 1, z + 1, textureLayer, ao3);
                break;
            case BlockDefinitionLoader.Back:
                WriteVertex(faceVertices.Slice(0, 16), x + 1, y,     z, textureLayer, ao0);
                WriteVertex(faceVertices.Slice(16, 16), x,     y,     z, textureLayer, ao1);
                WriteVertex(faceVertices.Slice(32, 16), x,     y + 1, z, textureLayer, ao2);
                WriteVertex(faceVertices.Slice(48, 16), x + 1, y + 1, z, textureLayer, ao3);
                break;
            case BlockDefinitionLoader.Left:
                WriteVertex(faceVertices.Slice(0, 16), x, y,     z,     textureLayer, ao0);
                WriteVertex(faceVertices.Slice(16, 16), x, y,     z + 1, textureLayer, ao1);
                WriteVertex(faceVertices.Slice(32, 16), x, y + 1, z + 1, textureLayer, ao2);
                WriteVertex(faceVertices.Slice(48, 16), x, y + 1, z,     textureLayer, ao3);
                break;
            case BlockDefinitionLoader.Right:
                WriteVertex(faceVertices.Slice(0, 16), x + 1, y,     z + 1, textureLayer, ao0);
                WriteVertex(faceVertices.Slice(16, 16), x + 1, y,     z,     textureLayer, ao1);
                WriteVertex(faceVertices.Slice(32, 16), x + 1, y + 1, z,     textureLayer, ao2);
                WriteVertex(faceVertices.Slice(48, 16), x + 1, y + 1, z + 1, textureLayer, ao3);
                break;
        }
        
        uint baseIdx = (uint)_vertexCount;
        _vertexCount += 4;
        if (ao0 + ao2 > ao1 + ao3)
        {
            _indices.Add(baseIdx + 1); _indices.Add(baseIdx + 2); _indices.Add(baseIdx + 3);
            _indices.Add(baseIdx + 1); _indices.Add(baseIdx + 3); _indices.Add(baseIdx);
        }
        else
        {
            _indices.Add(baseIdx);     _indices.Add(baseIdx + 1); _indices.Add(baseIdx + 2);
            _indices.Add(baseIdx);     _indices.Add(baseIdx + 2); _indices.Add(baseIdx + 3);
        }
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsBlock(int x, int y, int z)
    {
        // All coordinates are in 0..15 exactly when their combined high bits are zero.
        // A negative coordinate retains its sign bit and fails the unsigned comparison.
        if ((uint)(x | y | z) < 16u)
        {
            return _blockData[x * 256 + y * 16 + z] != 0;
        }

        // Consult the neighbor cache only when coordinates leave this chunk.
        return IsBlockNeighbor(x, y, z);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool IsBlockNeighbor(int x, int y, int z)
    {
        // Face/AO queries are at most one block outside the chunk (-1..16).
        // Arithmetic shifts map these to neighbor offsets -1/0/1, including -1.
        int cx = (x >> 4) + 1;
        int cy = (y >> 4) + 1;
        int cz = (z >> 4) + 1;

        var neighborData = _neighborCache[cx * 9 + cy * 3 + cz];

        if (neighborData != null)
        {
            return neighborData[(x & 15) * 256 + (y & 15) * 16 + (z & 15)] != 0;
        }

        return false;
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
    private byte CalcAoLevel(int x, int y, int z, int face, int vertex)
    {
        int offsetIndex = (face * 4 + vertex) * 9;
        bool side1 = IsBlock(x + AoOffsets[offsetIndex], y + AoOffsets[offsetIndex+1], z + AoOffsets[offsetIndex+2]);
        bool side2 = IsBlock(x + AoOffsets[offsetIndex+3], y + AoOffsets[offsetIndex+4], z + AoOffsets[offsetIndex+5]);
        
        if (side1 && side2) return 3;
        
        bool corner = IsBlock(x + AoOffsets[offsetIndex+6], y + AoOffsets[offsetIndex+7], z + AoOffsets[offsetIndex+8]);
        
        return (byte)((side1 ? 1 : 0) + (side2 ? 1 : 0) + (corner ? 1 : 0));
    }
}
