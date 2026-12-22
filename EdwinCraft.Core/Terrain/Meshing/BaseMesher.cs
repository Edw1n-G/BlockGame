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
    protected static readonly int EstimatedFaceWords = EstimatedSurfaceFaces * 2;
    
    public ChunkCoord ChunkPosition { get; protected init; }
    /// <summary>The exact chunk data instance from which this mesh was built.</summary>
    public ChunkData? SourceChunkData { get; protected set; }
    internal long SourceMeshRevision { get; set; }
    internal int ResidentSlot { get; set; }
    
    private List<uint>? _faces;
    protected List<uint> Faces => _faces ?? throw new InvalidOperationException("CPU mesh buffer no longer owned.");
    protected uint _faceCount;

    protected Matrix4x4 model;
    
    internal IChunkGpuMesh? GpuMesh { get; private set; }
    internal Matrix4x4 Model => model;
    internal uint FaceCount => _faceCount;

    private bool _uploaded = false;
    private bool _disposed = false;
    public bool IsEmpty => _faceCount == 0;

    // Borrowed CPU views: valid only until upload or disposal; never retain across pool reuse.
    internal ReadOnlySpan<uint> CpuFaces => !_disposed && !_uploaded
        ? CollectionsMarshal.AsSpan(_faces) : throw new InvalidOperationException("CPU mesh buffer no longer owned.");

    protected readonly ChunkProvider _provider;
    protected readonly BlockRegistry _blockRegistry;
    public ChunkProvider Provider => _provider;

    public BaseMesher(ChunkProvider? provider, BlockRegistry? blockRegistry)
    {
        // Meshers belong to one engine: no fallback to another engine's provider or blocks.
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _blockRegistry = blockRegistry ?? throw new ArgumentNullException(nameof(blockRegistry));
        
        if (_blockRegistry == null)
        {
            throw new InvalidOperationException("BlockRegistry could not be found.");
        }
        
        if (!_provider.FaceListPool.TryDequeue(out var faces))
            faces = new List<uint>(EstimatedFaceWords);
        _faces = faces;
        _faces.Clear();
    }

    /// <summary>Packs local block coordinates, face, full texture layer and four AO levels into two words.</summary>
    protected void AddFace(int x, int y, int z, int face, ushort layer,
        byte ao0 = 0, byte ao1 = 0, byte ao2 = 0, byte ao3 = 0, byte light = 0)
    {
        // Word 0: xyz (12 bits), face (3), layer (16). Word 1: four 2-bit AO levels, then the 4-bit block light
        // in front of the face (zero without lanterns, so ordinary terrain keeps the original layout).
        Faces.Add((uint)x | ((uint)y << 4) | ((uint)z << 8) | ((uint)face << 12) | ((uint)layer << 15));
        Faces.Add((uint)ao0 | ((uint)ao1 << 2) | ((uint)ao2 << 4) | ((uint)ao3 << 6) | ((uint)(light & 15) << 8));
        _faceCount++;
    }

    /// <summary>Appends room for <paramref name="count"/> face records (two words each) and returns it; fill every word.</summary>
    protected Span<uint> AppendFaces(int count)
    {
        int start = Faces.Count;
        CollectionsMarshal.SetCount(Faces, start + count * 2);
        _faceCount += (uint)count;
        return CollectionsMarshal.AsSpan(Faces)[start..];
    }

    /// <summary>Direction groups of the records; default when the mesher does not group them.</summary>
    internal FaceGroups Groups { get; private protected set; }
    /// <summary>First record of the skirts, which come last and are only needed next to a finer level; -1 without skirts.</summary>
    internal int SkirtStart { get; private protected set; } = -1;

    /// <summary>Appends already packed records (two words each) and counts them as faces.</summary>
    protected void AddRecords(ReadOnlySpan<uint> words)
    {
        if (words.Length % 2 != 0) throw new ArgumentException("Records are two words.", nameof(words));
        Faces.AddRange(words);
        _faceCount += (uint)(words.Length / 2);
    }

    /// <summary>Whether the records are smooth triangles (<see cref="SurfaceNets"/>) rather than block faces.</summary>
    protected virtual bool Smooth => false;

    public bool IsUploaded => _uploaded;
    
    /// <summary>Uploads the CPU mesh through the configured factory. Must run on the main thread.</summary>
    public void UploadToGpu()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_uploaded) return;

        if (!IsEmpty)
        {
            var faces = CollectionsMarshal.AsSpan(Faces);
            var factory = _provider.GpuMeshFactory;
            GpuMesh = Smooth ? factory.Create(faces, model, smooth: true, Groups, SkirtStart) : factory.Create(faces, model, Groups);
        }

        ReturnCpuBuffer();
        _uploaded = true;
    }

    /// <summary>
    /// Gives the buffer back early when no face went into it. Most chunks are all air or all rock; waiting for the
    /// renderer, each would keep a buffer from the others.
    /// </summary>
    internal void ReturnUnusedBuffer()
    {
        if (IsEmpty) ReturnCpuBuffer();
    }

    private void ReturnCpuBuffer()
    {
        if (_faces is not { } faces) return;
        faces.Clear();
        _provider.FaceListPool.Enqueue(faces);
        _faces = null;
    }

    /// <summary>Returns CPU storage to its pool or releases the GPU allocation on the graphics thread.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        if (!_uploaded) ReturnCpuBuffer();
        if (GpuMesh is { } mesh)
            mesh.Dispose();
        GpuMesh = null;
        _disposed = true;
    }
}
