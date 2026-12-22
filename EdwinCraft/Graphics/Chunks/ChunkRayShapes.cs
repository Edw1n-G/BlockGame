using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Graphics.Chunks;

/// <summary>
/// The full-detail chunks around the player as shapes rays can meet. Follows the resident meshes: only a chunk whose mesh
/// changed or that came into reach is built, nearest first and only some per frame. Water and glass let light through and
/// are left out. Graphics thread only.
/// </summary>
internal sealed class ChunkRayShapes : IDisposable
{
    private const int ChunkSize = ChunkData.ChunkSize;
    /// <summary>What a frame builds at most; every single chunk has fewer faces than this.</summary>
    private const int ChunksPerFrame = 32, FacesPerFrame = 1 << 16;
    private const int CornerBytes = 3 * sizeof(float);

    private readonly Gpu _gpu;
    private readonly ChunkMeshFactory _meshes;
    private readonly Shader _program;
    private readonly GpuBuffer _clearLayers, _corners, _indices;
    private readonly Dictionary<ChunkCoord, RayShape> _shapes = [];
    private readonly HashSet<ChunkCoord> _waiting = [];
    private (ChunkCoord Center, int Reach)? _area;

    internal IReadOnlyDictionary<ChunkCoord, RayShape> Shapes => _shapes;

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

    /// <summary>Brings the shapes within <paramref name="radius"/> blocks of <paramref name="player"/> up to date.</summary>
    /// <param name="changed">Chunks whose mesh was published, replaced or removed since the last call.</param>
    internal void Update(ChunkProvider provider, IReadOnlyList<ChunkCoord> changed, ChunkCoord player, float radius)
    {
        int reach = (int)MathF.Ceiling(radius / ChunkSize);
        if (_area != (player, reach)) Move(player, reach);
        foreach (var coord in changed)
            if (coord.LodLevel == 0 && Distance(coord, player) <= reach * reach) _waiting.Add(coord);
        if (_waiting.Count > 0) BuildNearest(provider.LoadedChunks, player);
    }

    /// <summary>Forgets every shape; the next <see cref="Update"/> starts over.</summary>
    internal void Clear()
    {
        foreach (var shape in _shapes.Values) shape.Dispose();
        _shapes.Clear();
        _waiting.Clear();
        _area = null;
    }

    private void Move(ChunkCoord player, int reach)
    {
        _area = (player, reach);
        foreach (var coord in _shapes.Keys.Where(c => Distance(c, player) > reach * reach).ToList())
        {
            _shapes.Remove(coord, out var shape);
            shape!.Dispose();
        }
        _waiting.RemoveWhere(c => Distance(c, player) > reach * reach);
        for (int x = -reach; x <= reach; x++)
        for (int y = -reach; y <= reach; y++)
        for (int z = -reach; z <= reach; z++)
        {
            if (x * x + y * y + z * z > reach * reach) continue;
            var coord = new ChunkCoord(player.X + x, player.Y + y, player.Z + z, 0);
            if (!_shapes.ContainsKey(coord)) _waiting.Add(coord);
        }
    }

    private static int Distance(ChunkCoord a, ChunkCoord b)
    {
        int x = WorldWrap.ChunkDelta(a.X - b.X, 0), y = a.Y - b.Y, z = WorldWrap.ChunkDelta(a.Z - b.Z, 0);
        return x * x + y * y + z * z;
    }

    private void BuildNearest(IReadOnlyDictionary<ChunkCoord, BaseMesher> loaded, ChunkCoord player)
    {
        // Chunks without a mesh cost nothing; one that gets a mesh later comes back as changed.
        var meshes = new List<(ChunkCoord Coord, ChunkMesh Mesh)>();
        foreach (var coord in _waiting)
        {
            if (loaded.TryGetValue(coord, out var mesher) && mesher.GpuMesh is ChunkMesh mesh) meshes.Add((coord, mesh));
            else if (_shapes.Remove(coord, out var old)) old.Dispose();
        }
        _waiting.Clear();
        if (meshes.Count > ChunksPerFrame) meshes.Sort((a, b) => Distance(a.Coord, player).CompareTo(Distance(b.Coord, player)));

        int faces = 0, count = 0;
        var parts = new List<RayTriangles[]>();
        _program.SetBuffer(1, _corners);
        _program.SetBuffer(2, _clearLayers);
        foreach (var (_, mesh) in meshes)
        {
            int own = mesh.Allocation.FaceCount;
            if (count == ChunksPerFrame || faces + own > FacesPerFrame) break;
            parts.Add([new(_corners.Slice((ulong)(faces * 4 * CornerBytes), (ulong)(own * 4 * CornerBytes)), CornerBytes, (uint)own * 4, _indices, (uint)own * 6)]);
            foreach (var run in mesh.Allocation.Runs)
            {
                _program.SetBuffer(0, _meshes.FaceBuffer(run.SlabId));
                _program.SetUniform("uFirstFace", run.FirstPage * _meshes.Allocator.FacesPerPage);
                _program.SetUniform("uFirstTarget", faces);
                _program.SetUniform("uFaces", run.UsedFaces);
                _gpu.Dispatch(_program, (uint)(run.UsedFaces + 63) / 64);
                faces += run.UsedFaces;
            }
            count++;
        }
        foreach (var (coord, _) in CollectionsMarshal.AsSpan(meshes)[count..]) _waiting.Add(coord);
        var built = RayShape.BuildAll(_gpu, parts);
        for (int i = 0; i < count; i++)
        {
            if (_shapes.Remove(meshes[i].Coord, out var old)) old.Dispose();
            _shapes.Add(meshes[i].Coord, built[i]);
        }
    }

    /// <summary>Lowest corner of a chunk at its copy nearest <paramref name="player"/>, as the terrain shader places it.</summary>
    internal static Vector3 CornerOf(ChunkCoord coord, Vector3 player)
    {
        var half = new Vector3(ChunkSize / 2);
        return WorldWrap.NearestImage(new Vector3(coord.X, coord.Y, coord.Z) * ChunkSize + half, player) - half;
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
