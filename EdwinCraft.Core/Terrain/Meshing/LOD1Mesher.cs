using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Chunks;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace EdwinCraft.Core.Terrain.Meshing;

/// <summary>Meshes LOD 1 chunks, where each block covers 2x2x2 world blocks.</summary>
public class Lod1Mesher : BaseMesher
{
    private ushort[] _blockData = [];
    private ushort[]?[] _neighborCache = new ushort[27][];
    
    public Lod1Mesher(ChunkCoord position, ChunkData chunkData, ChunkProvider? provider = null, BlockRegistry? blockRegistry = null)
        : this(position, chunkData, provider, blockRegistry, null) { }

    internal Lod1Mesher(ChunkCoord position, ChunkData chunkData, ChunkProvider? provider,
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
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dz = -1; dz <= 1; dz++)
                {
                    int cacheIndex = (dx + 1) * 9 + (dy + 1) * 3 + (dz + 1);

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
                        1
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
        }
    }
    
    private void BuildMeshData()
    {
        
        // BaseMesher clears rented lists; only grow their retained capacity when needed.
        _vertices.EnsureCapacity(EstimatedVertexBytes);
        _indices.EnsureCapacity(EstimatedIndices);
        
        ushort[] data = _blockData;

        for (int x = 0; x < 16; x++)
        {
            for (int y = 0; y < 16; y++)
            {
                for (int z = 0; z < 16; z++)
                {
                    int idx = x * 256 + y * 16 + z;

                    if (data[idx] == 0) continue;

                    if (!IsBlock(x, y + 1, z)) CreateCubeFace(x, y, z, BlockDefinitionLoader.Top);
                    if (!IsBlock(x, y - 1, z)) CreateCubeFace(x, y, z, BlockDefinitionLoader.Bottom);
                    if (!IsBlock(x, y, z + 1)) CreateCubeFace(x, y, z, BlockDefinitionLoader.Front);
                    if (!IsBlock(x, y, z - 1)) CreateCubeFace(x, y, z, BlockDefinitionLoader.Back);
                    if (!IsBlock(x - 1, y, z)) CreateCubeFace(x, y, z, BlockDefinitionLoader.Left);
                    if (!IsBlock(x + 1, y, z)) CreateCubeFace(x, y, z, BlockDefinitionLoader.Right);
                }
            }
        }
        
        _indicesCount = (uint)_indices.Count;
        // Scale local blocks by two before translating to world coordinates.
        model = Matrix4x4.CreateScale(2f) * Matrix4x4.CreateTranslation(
            new Vector3(ChunkPosition.X * 16 * 2, ChunkPosition.Y * 16 * 2, ChunkPosition.Z * 16 * 2));
        // Release local references; the provider retains the block data.
        _neighborCache = [];
        _blockData = [];
    }
    
    private void CreateCubeFace(int x, int y, int z, int face)
    {
        int id = _blockData[x * 256 + y * 16 + z];
        ushort textureLayer = _blockRegistry.Get(id, face);
        
        switch (face)
        {
            case BlockDefinitionLoader.Top:
                AddVertex(x,     y + 1, z + 1, textureLayer);
                AddVertex(x + 1, y + 1, z + 1, textureLayer);
                AddVertex(x + 1, y + 1, z,     textureLayer);
                AddVertex(x,     y + 1, z,     textureLayer);
                break;
            case BlockDefinitionLoader.Bottom:
                AddVertex(x,     y, z,     textureLayer);
                AddVertex(x + 1, y, z,     textureLayer);
                AddVertex(x + 1, y, z + 1, textureLayer);
                AddVertex(x,     y, z + 1, textureLayer);
                break;
            case BlockDefinitionLoader.Front:
                AddVertex(x,     y,     z + 1, textureLayer);
                AddVertex(x + 1, y,     z + 1, textureLayer);
                AddVertex(x + 1, y + 1, z + 1, textureLayer);
                AddVertex(x,     y + 1, z + 1, textureLayer);
                break;
            case BlockDefinitionLoader.Back:
                AddVertex(x + 1, y,     z, textureLayer);
                AddVertex(x,     y,     z, textureLayer);
                AddVertex(x,     y + 1, z, textureLayer);
                AddVertex(x + 1, y + 1, z, textureLayer);
                break;
            case BlockDefinitionLoader.Left:
                AddVertex(x, y,     z,     textureLayer);
                AddVertex(x, y,     z + 1, textureLayer);
                AddVertex(x, y + 1, z + 1, textureLayer);
                AddVertex(x, y + 1, z,     textureLayer);
                break;
            case BlockDefinitionLoader.Right:
                AddVertex(x + 1, y,     z + 1, textureLayer);
                AddVertex(x + 1, y,     z,     textureLayer);
                AddVertex(x + 1, y + 1, z,     textureLayer);
                AddVertex(x + 1, y + 1, z + 1, textureLayer);
                break;
        }
        
        AddIndices((uint)(_vertexCount - 4));
        
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsBlock(int x, int y, int z)
    {
        // An unsigned comparison checks both the lower and upper coordinate bounds.
        if ((uint)x < 16u && (uint)y < 16u && (uint)z < 16u)
        {
            return _blockData[x * 256 + y * 16 + z] != 0; 
        }

        // Consult the neighbor cache only when coordinates leave this chunk.
        return IsBlockNeighbor(x, y, z);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool IsBlockNeighbor(int x, int y, int z)
    {
        int cx = 1;
        int cy = 1;
        int cz = 1;

        // Wrap local coordinates and select the corresponding neighbor.
        if (x < 0)       { cx = 0; x += 16; }
        else if (x > 15) { cx = 2; x -= 16; }

        if (y < 0)       { cy = 0; y += 16; }
        else if (y > 15) { cy = 2; y -= 16; }

        if (z < 0)       { cz = 0; z += 16; }
        else if (z > 15) { cz = 2; z -= 16; }

        var neighborData = _neighborCache[cx * 9 + cy * 3 + cz];

        if (neighborData != null)
        {
            return neighborData[x * 256 + y * 16 + z] != 0;
        }

        return false;
    }
}
