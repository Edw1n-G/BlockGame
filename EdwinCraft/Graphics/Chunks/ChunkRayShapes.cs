using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Lod;
using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Core.Settings;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Graphics.Chunks;

/// <summary>
/// The blocky terrain as shapes rays can meet: every LOD0 chunk that is resident, and the coarser chunks up to
/// <see cref="LastLevel"/> as <c>lod.comp</c> chose them for the picture, without the octants their children show. Only what
/// is new or changed is built, nearest first and only some per frame. The meshers choose the surfaces, see <see cref="ShadowQuads"/>.
/// Graphics thread only.
/// </summary>
internal sealed class ChunkRayShapes : IDisposable
{
    /// <summary>
    /// Coarsest level with shapes. The next one is smooth and has several times as many triangles, too many for the memory
    /// of most cards, and begins so far away (see <see cref="ReachOf"/>) that the shadows can fade out unseen.
    /// </summary>
    private const int LastLevel = GameSettings.FirstSmoothLodLevel - 1;
    /// <summary>What a frame builds at most: more while no shadows are shown yet. Every single chunk has fewer quads than this.</summary>
    private const int ChunksPerFrame = 128, ChunksPerFrameUnseen = 1024, QuadsPerFrame = 1 << 16;
    /// <summary>Frames until the far chunks to build are known: the culler tells them when the card is done with a frame.</summary>
    private const int FramesUntilDrawn = Gpu.FramesInFlight + 2;
    private const int CornerBytes = 3 * sizeof(float);

    private readonly Gpu _gpu;
    private readonly ChunkMeshFactory _meshes;
    private readonly Shader _program;
    private readonly GpuBuffer _corners, _indices;
    private readonly Dictionary<ChunkCoord, Entry> _shapes = [];
    // Chunks to look at again, with the octants to leave out.
    private readonly Dictionary<ChunkCoord, byte> _waiting = [];
    private readonly List<ChunkCoord> _gone = [];
    private int _frames; // Since the start.
    private CameraOrigin _anchor;
    /// <summary>The <see cref="LodCuller.DrawnVersion"/> that was last looked at.</summary>
    private long _drawnVersion;

    /// <summary>
    /// Whether nearly all shapes have been built once since the start, so that shadows can be shown without some of them
    /// missing. Stays true from then on: what changes later is built within a few frames.
    /// </summary>
    internal bool Complete { get; private set; }

    private sealed class Entry(RayShape shape, byte hidden, long drawnVersion)
    {
        public RayShape Shape { get; } = shape;
        public byte Hidden { get; } = hidden;
        public long DrawnVersion { get; set; } = drawnVersion;
    }


    internal ChunkRayShapes(Gpu gpu, ChunkMeshFactory meshes)
    {
        _gpu = gpu;
        _meshes = meshes;
        _program = new Shader(gpu, Shader.PathOf("ray_faces.comp"));
        _corners = new(gpu, QuadsPerFrame * 4 * CornerBytes);
        var indices = new uint[QuadsPerFrame * 6];
        ReadOnlySpan<uint> quad = [0, 1, 2, 0, 2, 3];
        for (int i = 0; i < indices.Length; i++) indices[i] = (uint)(i / 6 * 4) + quad[i % 6];
        _indices = GpuBuffer.From<uint>(gpu, indices);
    }

    /// <summary>Brings the shapes up to date with the meshes and the far chunks <paramref name="culler"/> last drew.</summary>
    /// <param name="anchor">What places in the <see cref="RayScene"/> are relative to.</param>
    internal void Update(ChunkProvider provider, LodCuller culler, Vector3 player, in CameraOrigin anchor)
    {
        if (_anchor != anchor)
        {
            _anchor = anchor;
            foreach (var (coord, entry) in _shapes) Place(coord, entry.Shape);
        }
        var loaded = provider.LoadedChunks;
        if (_frames++ == 0)
        {
            foreach (var coord in loaded.Keys) if (coord.LodLevel == 0) _waiting[coord] = 0;
        }
        foreach (var coord in culler.Changes)
            if (coord.LodLevel == 0) _waiting[coord] = 0;
            else if (_shapes.TryGetValue(coord, out var entry)) _waiting[coord] = entry.Hidden;
        if (culler.DrawnVersion != _drawnVersion) FollowDrawn(culler);
        if (_waiting.Count > 0) BuildNearest(loaded, player);
        Complete |= _frames > FramesUntilDrawn && _waiting.Count <= ChunksPerFrame;
    }

    private void FollowDrawn(LodCuller culler)
    {
        _drawnVersion = culler.DrawnVersion;
        // What waits for its first shape may not be drawn any more.
        _gone.Clear();
        foreach (var coord in _waiting.Keys) if (coord.LodLevel > 0 && !_shapes.ContainsKey(coord)) _gone.Add(coord);
        foreach (var coord in _gone) _waiting.Remove(coord);
        foreach (var (coord, hidden) in culler.Drawn)
        {
            if (coord.LodLevel > LastLevel) continue;
            if (_shapes.TryGetValue(coord, out var entry)) entry.DrawnVersion = _drawnVersion;
            if (entry?.Hidden != hidden) _waiting[coord] = hidden;
        }
        _gone.Clear();
        foreach (var (coord, entry) in _shapes) if (coord.LodLevel > 0 && entry.DrawnVersion != _drawnVersion) _gone.Add(coord);
        foreach (var coord in _gone)
        {
            Remove(coord);
            _waiting.Remove(coord);
        }
    }

    /// <summary>Forgets every shape; the next <see cref="Update"/> starts over.</summary>
    internal void Clear()
    {
        foreach (var entry in _shapes.Values) entry.Shape.Dispose();
        _shapes.Clear();
        _waiting.Clear();
        _frames = 0;
        Complete = false;
        _drawnVersion = -1;
    }

    private void Remove(ChunkCoord coord)
    {
        if (_shapes.Remove(coord, out var old)) old.Shape.Dispose();
    }

    private void BuildNearest(IReadOnlyDictionary<ChunkCoord, BaseMesher> loaded, Vector3 player)
    {
        // Chunks without a mesh cost nothing; one that gets a mesh later comes back as changed.
        var meshes = new List<(ChunkCoord Coord, ChunkMesh Mesh, byte Hidden, float Distance)>();
        foreach (var (coord, hidden) in _waiting)
        {
            if (loaded.TryGetValue(coord, out var mesher) && mesher.GpuMesh is ChunkMesh { ShadowCount: > 0 } mesh) meshes.Add((coord, mesh, hidden, LodTree.Distance(coord, player)));
            else Remove(coord);
        }
        _waiting.Clear();
        int most = Complete ? ChunksPerFrame : ChunksPerFrameUnseen;
        if (Complete && meshes.Count > most) meshes.Sort((a, b) => a.Distance.CompareTo(b.Distance));

        int quads = 0, count = 0;
        var parts = new List<RayTriangles[]>();
        _program.SetBuffer(1, _corners);
        foreach (var (_, mesh, hidden, _) in meshes)
        {
            int own = mesh.ShadowCount;
            if (count == most || quads + own > QuadsPerFrame) break;
            parts.Add([new(_corners.Slice((ulong)(quads * 4 * CornerBytes), (ulong)(own * 4 * CornerBytes)), CornerBytes, (uint)own * 4, _indices, (uint)own * 6)]);
            _program.SetUniform("uHidden", (int)hidden);
            // Two words to a record.
            int first = mesh.ShadowStart * 2, runStart = 0;
            foreach (var run in mesh.Allocation.Runs)
            {
                int from = Math.Max(first - runStart, 0), used = Math.Min(first + own - runStart, run.UsedFaces * 2) - from;
                runStart += run.UsedFaces * 2;
                if (used <= 0) continue;
                _program.SetBuffer(0, _meshes.FaceBuffer(run.SlabId));
                _program.SetUniform("uFirstWord", run.FirstPage * _meshes.Allocator.FacesPerPage * 2 + from);
                _program.SetUniform("uFirstTarget", quads);
                _program.SetUniform("uQuads", used);
                _gpu.Dispatch(_program, (uint)(used + 63) / 64);
                quads += used;
            }
            count++;
        }
        foreach (var (coord, _, hidden, _) in CollectionsMarshal.AsSpan(meshes)[count..]) _waiting.Add(coord, hidden);
        var built = RayShape.BuildAll(_gpu, parts);
        for (int i = 0; i < count; i++)
        {
            Remove(meshes[i].Coord);
            _shapes.Add(meshes[i].Coord, new(built[i], meshes[i].Hidden, _drawnVersion));
            Place(meshes[i].Coord, built[i]);
        }
    }

    /// <summary>How far around the camera all terrain has shapes, in blocks.</summary>
    internal static float ReachOf(LodTree? tree, int renderDistance) =>
        tree is not { Top: > 0 } ? renderDistance * ChunkData.ChunkSize
        : tree.Top > LastLevel ? Math.Min(tree.RefineDistances[LastLevel + 1], tree.ViewDistance) : tree.ViewDistance;

    // From the chunk's cells to the scene, at its copy nearest the anchor, which is near the player.
    private void Place(ChunkCoord coord, RayShape shape)
    {
        float size = LodTree.Size(coord.LodLevel);
        var half = new Vector3(size / 2);
        var corner = WorldWrap.NearestImage(new Vector3(coord.X, coord.Y, coord.Z) * size + half, _anchor.Position) - half;
        var place = Matrix4x4.CreateScale(size / ChunkData.ChunkSize);
        place.Translation = _anchor.Relative(corner);
        _gpu.Rays!.Keep(shape, place, (byte)ShadowKind.World);
    }

    public void Dispose()
    {
        Clear();
        _program.Dispose();
        _corners.Dispose();
        _indices.Dispose();
    }
}
