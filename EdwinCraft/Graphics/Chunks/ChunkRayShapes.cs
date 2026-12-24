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
/// is new or changed is built, nearest first and only some per frame. Water and glass let light through and are left out.
/// So are the faces that no ray towards the sun can enter the ground by, see <see cref="EntryFaces"/>. Graphics thread only.
/// </summary>
internal sealed class ChunkRayShapes : IDisposable
{
    /// <summary>
    /// Coarsest level with shapes. The next one is smooth and has several times as many triangles, too many for the memory
    /// of most cards, and begins so far away (see <see cref="ReachOf"/>) that the shadows can fade out unseen.
    /// </summary>
    private const int LastLevel = GameSettings.FirstSmoothLodLevel - 1;
    /// <summary>What a frame builds at most: more while no shadows are shown yet. Every single chunk has fewer faces than this.</summary>
    private const int ChunksPerFrame = 128, ChunksPerFrameUnseen = 1024, FacesPerFrame = 1 << 18;
    /// <summary>Frames until the far chunks to build are known: the culler tells them when the card is done with a frame.</summary>
    private const int FramesUntilDrawn = Gpu.FramesInFlight + 2;
    private const int CornerBytes = 3 * sizeof(float);

    private readonly Gpu _gpu;
    private readonly ChunkMeshFactory _meshes;
    private readonly Shader _program;
    private readonly GpuBuffer _clearLayers, _corners, _indices;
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


    internal ChunkRayShapes(Gpu gpu, ChunkMeshFactory meshes, BlockRegistry blocks)
    {
        _gpu = gpu;
        _meshes = meshes;
        _program = new Shader(gpu, Shader.PathOf("ray_faces.comp"));
        _clearLayers = GpuBuffer.From<uint>(gpu, ClearLayers(blocks));
        _corners = new(gpu, FacesPerFrame * 4 * CornerBytes);
        var indices = new uint[FacesPerFrame * 6];
        ReadOnlySpan<uint> quad = [0, 1, 2, 0, 2, 3];
        for (int i = 0; i < indices.Length; i++) indices[i] = (uint)(i / 6 * 4) + quad[i % 6];
        _indices = GpuBuffer.From<uint>(gpu, indices);
    }

    /// <summary>A bit for every texture layer of blocks that light goes through. Slabs, doors and small things only look see-through to the mesher.</summary>
    internal static uint[] ClearLayers(BlockRegistry blocks)
    {
        var layers = new uint[(ushort.MaxValue + 1) / 32];
        foreach (ushort block in blocks.SeeThroughBlocks)
        {
            if (blocks.ShapeOf(block) != BlockShape.Whole || blocks.IsDoor(block)) continue;
            foreach (int face in (ReadOnlySpan<int>)[BlockRegistry.Top, BlockRegistry.Bottom, BlockRegistry.Front, BlockRegistry.Back, BlockRegistry.Left, BlockRegistry.Right])
            {
                int layer = blocks.Get(block, face);
                layers[layer >> 5] |= 1u << (layer & 31);
            }
        }
        return layers;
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
            if (loaded.TryGetValue(coord, out var mesher) && mesher.GpuMesh is ChunkMesh mesh && EntryFaces(mesh) is var (first, end) && end > first) meshes.Add((coord, mesh, hidden, LodTree.Distance(coord, player)));
            else Remove(coord);
        }
        _waiting.Clear();
        int most = Complete ? ChunksPerFrame : ChunksPerFrameUnseen;
        if (Complete && meshes.Count > most) meshes.Sort((a, b) => a.Distance.CompareTo(b.Distance));

        int faces = 0, count = 0;
        var parts = new List<RayTriangles[]>();
        _program.SetBuffer(1, _corners);
        _program.SetBuffer(2, _clearLayers);
        foreach (var (_, mesh, hidden, _) in meshes)
        {
            var (first, end) = EntryFaces(mesh);
            int own = end - first;
            if (count == most || faces + own > FacesPerFrame) break;
            parts.Add([new(_corners.Slice((ulong)(faces * 4 * CornerBytes), (ulong)(own * 4 * CornerBytes)), CornerBytes, (uint)own * 4, _indices, (uint)own * 6)]);
            _program.SetUniform("uHidden", (int)hidden);
            int runStart = 0;
            foreach (var run in mesh.Allocation.Runs)
            {
                int from = Math.Max(first - runStart, 0), used = Math.Min(end - runStart, run.UsedFaces) - from;
                runStart += run.UsedFaces;
                if (used <= 0) continue;
                _program.SetBuffer(0, _meshes.FaceBuffer(run.SlabId));
                _program.SetUniform("uFirstFace", run.FirstPage * _meshes.Allocator.FacesPerPage + from);
                _program.SetUniform("uFirstTarget", faces);
                _program.SetUniform("uFaces", used);
                _gpu.Dispatch(_program, (uint)(used + 63) / 64);
                faces += used;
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

    /// <summary>
    /// The records of a mesh that a ray towards the sun can enter the ground by. It enters every hill through a face that
    /// looks away from the sun; the sun is above the horizon and always somewhat towards +Z (<see cref="DayCycle.SunDirection"/>), so tops
    /// and +Z faces never do. They are the first two groups (see <see cref="FaceGroups"/>); skirts come last.
    /// </summary>
    internal static (int First, int End) EntryFaces(ChunkMesh mesh) => EntryFaces(mesh.Groups, mesh.Allocation.FaceCount);

    internal static (int First, int End) EntryFaces(FaceGroups groups, int faces) => groups.IsGrouped ? (groups.Start(2), groups.Start(6)) : (0, faces);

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
        _clearLayers.Dispose();
        _corners.Dispose();
        _indices.Dispose();
    }
}
