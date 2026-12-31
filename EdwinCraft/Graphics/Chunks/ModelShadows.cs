using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Core.Blocks.Models;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Lod;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics.Chunks;

/// <summary>
/// The blocks that are 3D models as sun rays meet them: one shape for each model, put into the <see cref="RayScene"/> once
/// for every block of a resident LOD0 chunk, turned as it is drawn. A field so costs a few bytes per plant, not its
/// triangles. The shapes do not sway in the wind. Graphics thread only.
/// </summary>
internal sealed class ModelShadows : IDisposable
{
    /// <summary>
    /// More blocks than this cast no shadows, the farthest chunks first: the scene is built anew each frame, at a cost for each.
    /// It is a closed field of 64 by 64 blocks, below whose far plants hardly any ground is seen.
    /// </summary>
    internal const int MostBlocks = 1 << 12;
    /// <summary>After so many blocks of way the nearest are chosen again.</summary>
    private const float ChooseAgain = 8;

    private readonly Gpu _gpu;
    private readonly BlockModels _models;
    private readonly Dictionary<BlockModel, RayShape> _shapes = [];
    private readonly Dictionary<ChunkCoord, uint[]> _chunks = [];
    private readonly List<AccelerationStructureInstanceKHR> _things = [];
    private readonly List<(ChunkCoord Coord, uint[] Blocks, float Distance)> _sorted = [];
    private bool _started, _changed, _tooMany;
    private Vector3 _chosenAt;
    private CameraOrigin _anchor;
    private ulong _addresses; // Of all shapes together: they move when they are made compact.

    internal ModelShadows(Gpu gpu, BlockModels models) => (_gpu, _models) = (gpu, models);

    /// <summary>Follows the meshes; call each frame, also at night.</summary>
    internal void Update(ChunkProvider provider, LodCuller culler, Vector3 player, in CameraOrigin anchor)
    {
        if (!_models.Any) return;
        var loaded = provider.LoadedChunks;
        if (!_started)
        {
            _started = true;
            foreach (var coord in loaded.Keys) Look(coord);
        }
        foreach (var coord in culler.Changes) Look(coord);
        if (_anchor != anchor) (_anchor, _changed) = (anchor, true);
        if (_tooMany && Vector3.Distance(player, _chosenAt) > ChooseAgain) _changed = true;
        ulong addresses = 0;
        foreach (var shape in _shapes.Values) addresses = addresses * 31 + shape.Address;
        if (!_changed && addresses == _addresses) return;
        LayOut(player);
        _changed = false;
        _addresses = 0;
        foreach (var shape in _shapes.Values) _addresses = _addresses * 31 + shape.Address;

        void Look(ChunkCoord coord)
        {
            if (coord.LodLevel != 0) return;
            if (loaded.TryGetValue(coord, out var mesher) && mesher.GpuMesh is ChunkMesh { ModelBlocks: { Length: > 0 } blocks }) _chunks[coord] = blocks;
            else if (!_chunks.Remove(coord)) return;
            _changed = true;
        }
    }

    /// <summary>Puts the blocks into the next build of the scene.</summary>
    internal void Cast() => _gpu.Rays!.Add(CollectionsMarshal.AsSpan(_things));

    private void LayOut(Vector3 player)
    {
        _things.Clear();
        _sorted.Clear();
        int all = 0;
        foreach (var (coord, blocks) in _chunks)
        {
            _sorted.Add((coord, blocks, LodTree.Distance(coord, player)));
            all += blocks.Length;
        }
        (_tooMany, _chosenAt) = (all > MostBlocks, player);
        if (_tooMany) _sorted.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        var half = new Vector3(ChunkData.ChunkSize / 2f);
        foreach (var (coord, blocks, _) in _sorted)
        {
            if (_things.Count + blocks.Length > MostBlocks) break;
            var corner = _anchor.Relative(WorldWrap.NearestImage(new Vector3(coord.X, coord.Y, coord.Z) * ChunkData.ChunkSize + half, _anchor.Position) - half);
            foreach (uint word in blocks)
            {
                var (cell, turn, block) = BlockModels.UnpackPlaced(word);
                if (_models.Of(block)?.Model is not { } model) continue;
                _things.Add(RayScene.Describe(ShapeOf(model), PlaceOf(corner + cell, turn), (byte)ShadowKind.Models));
            }
        }
    }

    /// <summary>From a model's cell to the scene, turned like <see cref="ModelQuad.Turned"/>.</summary>
    internal static Matrix4x4 PlaceOf(Vector3 corner, int turn)
    {
        var (cos, sin) = (turn & 3) switch { 0 => (1f, 0f), 1 => (0f, 1f), 2 => (-1f, 0f), _ => (0f, -1f) };
        var middle = new Vector3(0.5f, 0, 0.5f);
        var place = new Matrix4x4(cos, 0, -sin, 0, 0, 1, 0, 0, sin, 0, cos, 0, 0, 0, 0, 1);
        place.Translation = corner + middle - Vector3.Transform(middle, place);
        return place;
    }

    private RayShape ShapeOf(BlockModel model)
    {
        if (_shapes.TryGetValue(model, out var shape)) return shape;
        var corners = new Vector3[model.Quads.Count * 4];
        var indices = new uint[model.Quads.Count * 6];
        ReadOnlySpan<uint> quad = [0, 1, 2, 0, 2, 3];
        for (int i = 0; i < model.Quads.Count; i++)
        {
            for (int c = 0; c < 4; c++) corners[i * 4 + c] = model.Quads[i].Corners[c].Position;
            for (int c = 0; c < 6; c++) indices[i * 6 + c] = (uint)(i * 4) + quad[c];
        }
        using var cornerBuffer = GpuBuffer.From<Vector3>(_gpu, corners);
        using var indexBuffer = GpuBuffer.From<uint>(_gpu, indices);
        return _shapes[model] = RayShape.Build(_gpu, new RayTriangles(cornerBuffer, 3 * sizeof(float), (uint)corners.Length, indexBuffer, (uint)indices.Length));
    }

    /// <summary>Forgets the chunks; the next <see cref="Update"/> starts over.</summary>
    internal void Clear()
    {
        _chunks.Clear();
        _things.Clear();
        _started = false;
    }

    public void Dispose()
    {
        foreach (var shape in _shapes.Values) shape.Dispose();
        _shapes.Clear();
    }
}
