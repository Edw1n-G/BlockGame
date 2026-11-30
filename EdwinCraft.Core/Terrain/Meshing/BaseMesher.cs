using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Terrain.Chunks;
using System.Numerics;
using System.Runtime.InteropServices;

namespace EdwinCraft.Core.Terrain.Meshing;

/// <summary>Owns pooled CPU mesh buffers and delegates main-thread GPU uploads to the configured factory.</summary>
public class BaseMesher : IDisposable
{
    /// <summary>Estimated visible-face count used to size initial mesh buffers.</summary>
    protected static readonly int EstimatedSurfaceFaces = 6 * 16 * 16;
    protected static readonly int EstimatedVertexBytes = EstimatedSurfaceFaces * 4 * ChunkVertexFormat.VertexStride;
    protected static readonly int EstimatedIndices = EstimatedSurfaceFaces * 6;
    
    public ChunkCoord ChunkPosition;
    /// <summary>The exact chunk data instance from which this mesh was built.</summary>
    public ChunkData? SourceChunkData { get; protected set; }
    internal long SourceMeshRevision { get; set; }
    
    protected List<uint> _indices;
    protected List<byte> _vertices;
    
    protected int _vertexCount;
    /// <summary>Index count retained for drawing after the CPU list has returned to its pool.</summary>
    protected uint _indicesCount;
    
    protected Matrix4x4 model;
    
    internal IChunkGpuMesh? GpuMesh { get; private set; }
    internal Matrix4x4 Model => model;
    internal uint IndexCount => _indicesCount;

    private bool _uploaded = false;
    private bool _disposed = false;
    public bool IsEmpty => _indicesCount == 0;

    // Borrowed CPU views: valid only until upload or disposal; never retain across pool reuse.
    internal ReadOnlySpan<byte> CpuVertices => !_disposed && !_uploaded
        ? CollectionsMarshal.AsSpan(_vertices) : throw new InvalidOperationException("CPU mesh buffers no longer owned.");
    internal ReadOnlySpan<uint> CpuIndices => !_disposed && !_uploaded
        ? CollectionsMarshal.AsSpan(_indices) : throw new InvalidOperationException("CPU mesh buffers no longer owned.");
    
    protected readonly ChunkProvider _provider;
    protected readonly BlockRegistry _blockRegistry;
    public ChunkProvider Provider => _provider;

    public BaseMesher(ChunkProvider? provider = null, BlockRegistry? blockRegistry = null)
    {
        _provider = provider ?? EngineContext.Current?.ChunkProvider ?? ChunkProvider.Current;
        _blockRegistry = blockRegistry ?? EngineContext.Current?.BlockRegistry ?? BlockDefinitionLoader.Current;
        
        if (_blockRegistry == null)
        {
            throw new InvalidOperationException("BlockRegistry could not be found.");
        }
        
        if (!_provider.VertexListPool.TryDequeue(out var vertices))
        {
            // Reserve an initial capacity on pool misses to reduce list growth.
            vertices = new List<byte>(60_000);
        }
        _vertices = vertices;
        _vertices.Clear();

        if (!_provider.IndexListPool.TryDequeue(out var indices))
        {
            indices = new List<uint>(10_000);
        }
        _indices = indices;
        _indices.Clear();
    }
    
    /// <summary>Adds a quad's indices without selecting an AO-dependent diagonal.</summary>
    protected void AddIndices(uint baseIndex)
    {
        _indices.Add(baseIndex);     _indices.Add(baseIndex + 1); _indices.Add(baseIndex + 2);
        _indices.Add(baseIndex);     _indices.Add(baseIndex + 2); _indices.Add(baseIndex + 3);
    }
    
    protected void AddVertex(float x, float y, float z, ushort layer, byte aoLevel)
    {
        // Write float bytes directly to avoid temporary arrays.
        int ix = BitConverter.SingleToInt32Bits(x);
        _vertices.Add((byte)(ix));
        _vertices.Add((byte)(ix >> 8));
        _vertices.Add((byte)(ix >> 16));
        _vertices.Add((byte)(ix >> 24));
        
        // Y Float
        int iy = BitConverter.SingleToInt32Bits(y);
        _vertices.Add((byte)(iy));
        _vertices.Add((byte)(iy >> 8));
        _vertices.Add((byte)(iy >> 16));
        _vertices.Add((byte)(iy >> 24));
        
        // Z Float
        int iz = BitConverter.SingleToInt32Bits(z);
        _vertices.Add((byte)(iz));
        _vertices.Add((byte)(iz >> 8));
        _vertices.Add((byte)(iz >> 16));
        _vertices.Add((byte)(iz >> 24));
        
        // Texture layer (ushort), AO (byte), and one padding byte complete the 16-byte vertex.
        _vertices.Add((byte)layer);
        _vertices.Add((byte)(layer >> 8));
        _vertices.Add(aoLevel);
        _vertices.Add(0);
        
        _vertexCount++;
    }
    
    protected void AddVertex(float x, float y, float z, ushort layer) => AddVertex(x, y, z, layer, 0);

    public bool IsUploaded => _uploaded;
    
    /// <summary>Uploads the CPU mesh through the configured factory. Must run on the main thread.</summary>
    public void UploadToGpu()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_uploaded) return;

        if (IsEmpty)
        {
            _indicesCount = 0;
            
            this._vertices?.Clear();
            this._indices?.Clear();
            
            if (this._vertices != null) _provider.VertexListPool.Enqueue(this._vertices);
            if (this._indices != null) _provider.IndexListPool.Enqueue(this._indices);
            
            this._vertices = null!;
            this._indices = null!;
            _uploaded = true;
            return; 
        }
        
        _indicesCount = (uint)_indices.Count;
        
        var vertices = CollectionsMarshal.AsSpan(_vertices);
        var indices = CollectionsMarshal.AsSpan(_indices);
        var factory = _provider.GpuMeshFactory;
        if (_provider.VramPool.TryDequeue(out var pooled))
        {
            GpuMesh = pooled.Mesh;
            factory.Update(GpuMesh, vertices, indices);
        }
        else
        {
            GpuMesh = factory.Create(vertices, indices);
        }

        // GPU upload is complete; return the cleared CPU lists to their pools.
        this._vertices.Clear();
        this._indices.Clear();
        
        _provider.VertexListPool.Enqueue(_vertices);
        _provider.IndexListPool.Enqueue(_indices);
        
        this._vertices = null!;
        this._indices = null!;
        _uploaded = true;
    }

    /// <summary>Returns owned CPU lists or a reusable uploaded mesh to the provider's pools.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        
        // Return lists to pool if never uploaded
        if (!_uploaded)
        {
            if (_vertices != null)
            {
                _vertices.Clear();
                _provider.VertexListPool.Enqueue(_vertices);
                _vertices = null!;
            }
            if (_indices != null)
            {
                _indices.Clear();
                _provider.IndexListPool.Enqueue(_indices);
                _indices = null!;
            }
        }
        
        if (GpuMesh is { } mesh)
            _provider.VramPool.Enqueue(new PooledMeshBuffer(mesh));
        GpuMesh = null;

        _disposed = true;
    }
}
