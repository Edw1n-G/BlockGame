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
    
    // Taken from the pool with the first face: most chunks have none. Or somebody else's records (UseRecords).
    private List<uint>? _faces;
    private ArraySegment<uint> _records;
    protected List<uint> Faces => _faces ??= TakeBuffer();
    protected uint _faceCount;

    protected Matrix4x4 model;
    
    internal IChunkGpuMesh? GpuMesh { get; private set; }
    internal Matrix4x4 Model => model;
    /// <summary>Faces or, in smooth terrain, quads that are drawn.</summary>
    internal uint FaceCount => _faceCount;
    /// <summary>Records of two words the whole mesh takes on the card.</summary>
    internal int RecordCount => _faceCount == 0 ? 0 : Records.Length / 2;
    // Words before the shadow quads, without the empty one that may lie between; -1 without such quads.
    private int _drawnWords = -1;

    private bool _uploaded = false;
    private bool _disposed = false;
    public bool IsEmpty => _faceCount == 0;

    // Borrowed CPU views: valid only until upload or disposal; never retain across pool reuse.
    private ReadOnlySpan<uint> CpuWords => !_disposed && !_uploaded
        ? Records : throw new InvalidOperationException("CPU mesh buffer no longer owned.");
    internal ReadOnlySpan<uint> CpuFaces => _drawnWords < 0 ? CpuWords : CpuWords[.._drawnWords];
    /// <summary>The quads that cast shadows, see <see cref="ShadowQuads"/>.</summary>
    internal ReadOnlySpan<uint> CpuShadowQuads => _drawnWords < 0 ? [] : CpuWords.Slice(ShadowStart * 2, _shadowCount);
    private int ShadowStart => (_drawnWords + 1) / 2;
    private int _shadowCount;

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
        
    }

    private ReadOnlySpan<uint> Records => _records.Array is null ? CollectionsMarshal.AsSpan(_faces) : _records;

    private List<uint> TakeBuffer()
    {
        if (_disposed || _uploaded) throw new InvalidOperationException("CPU mesh buffer no longer owned.");
        if (!_provider.FaceListPool.TryDequeue(out var faces)) return new List<uint>(EstimatedFaceWords);
        faces.Clear();
        return faces;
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

    /// <summary>Appends room for <paramref name="count"/> faces of <paramref name="words"/> words and returns it; fill every word.</summary>
    protected Span<uint> AppendFaces(int count, int words = 2)
    {
        int start = Faces.Count;
        CollectionsMarshal.SetCount(Faces, start + count * words);
        _faceCount += (uint)count;
        return CollectionsMarshal.AsSpan(Faces)[start..];
    }

    /// <summary>Direction groups of the faces (of the records in smooth terrain); default when the mesher does not group them.</summary>
    internal FaceGroups Groups { get; private protected set; }
    /// <summary>Quads of block models, which follow the direction groups because they may face any way.</summary>
    internal int ModelCount { get; private protected set; }
    /// <summary>How many of them, the first ones, are only needed near the player.</summary>
    internal int ModelDetailCount { get; private protected set; }
    /// <summary>The blocks they belong to (see <c>BlockModels.PackPlaced</c>); null without any.</summary>
    internal uint[]? ModelBlocks { get; private protected set; }
    /// <summary>First record of the skirts, which come last and are only needed next to a finer level; -1 without skirts.</summary>
    internal int SkirtStart { get; private protected set; } = -1;

    /// <summary>
    /// Makes already packed records (two words each) the whole mesh, without copying them: nobody may change the array
    /// until the upload.
    /// </summary>
    protected void UseRecords(ArraySegment<uint> words)
    {
        if (words.Count % 2 != 0) throw new ArgumentException("Records are two words.", nameof(words));
        if (_faceCount != 0) throw new InvalidOperationException("The mesh already has faces.");
        _records = words;
        _faceCount = (uint)(words.Count / SurfaceNets.WordsPerQuad);
    }

    /// <summary>Puts the quads that cast shadows behind the finished faces.</summary>
    /// <param name="parts">Quads of single parts of blocks.</param>
    /// <param name="size">See <see cref="ShadowQuads.Build"/>.</param>
    private protected void AddShadowQuads(in ShadowQuads quads, ReadOnlySpan<uint> parts, int size)
    {
        if (_faceCount == 0) return;
        var words = Faces;
        _drawnWords = words.Count;
        if (words.Count % 2 != 0) words.Add(0);
        words.AddRange(parts);
        quads.Build(words, size);
        _shadowCount = words.Count - ShadowStart * 2;
        if (words.Count % 2 != 0) words.Add(0);
    }

    internal virtual MeshFormat Format => MeshFormat.Faces;

    public bool IsUploaded => _uploaded;
    
    /// <summary>Uploads the CPU mesh through the configured factory. Must run on the main thread.</summary>
    public void UploadToGpu()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_uploaded) return;

        if (!IsEmpty)
        {
            GpuMesh = _provider.GpuMeshFactory.Create(new()
            {
                Words = Records, Model = model, Format = Format, Groups = Groups, SkirtStart = SkirtStart, ModelCount = ModelCount, ModelDetailCount = ModelDetailCount, ModelBlocks = ModelBlocks, ShadowStart = ShadowStart, ShadowCount = _shadowCount
            });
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
        _records = default;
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
