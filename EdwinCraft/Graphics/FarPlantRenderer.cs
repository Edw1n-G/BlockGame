using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Vegetation;
using EdwinCraft.Graphics.Chunks;
using EdwinCraft.Graphics.Passes;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>
/// Draws the plants of distant <see cref="VegetationTile"/>s: 8 bytes each in one GPU buffer, a picture of a real tree
/// mesh per plant, one indirect draw for all tiles in view. The pictures are taken once at the start with
/// <see cref="TreeRenderer"/>. Main thread only.
/// </summary>
public sealed unsafe class FarPlantRenderer : IDisposable
{
    private const int PictureSize = 128;
    // Two triangles that start with the same corner, see fartree.vert.
    private static readonly uint[] Corners = [0, 1, 2, 0, 2, 3];
    /// <summary>
    /// Depth pull as a multiple of the cell size over distance. A cell is at most 1 / (8 * Lod1Distance) of its distance
    /// wide (see <see cref="Core.Settings.GameSettings.Lod1Distance"/>).
    /// </summary>
    private const float PullCells = 2f;

    private readonly Gpu _gpu;
    private readonly Shader _shader;
    private readonly GpuTexture _pictures;
    private readonly GpuBuffer _tileBuffer;
    private GpuBuffer _plantBuffer;
    private readonly GpuBuffer _corners;
    private readonly Vector4[] _extents;
    private readonly RangeAllocator _space = new();
    private int _capacity = 1 << 18;
    // Each stored tile has a slot in the tile buffer, and its plants carry the slot's number.
    private readonly Stack<int> _freeSlots = new();
    private int _slots;
    private readonly List<DrawIndexedIndirectCommand> _commands = [];
    // Middle and half size of each listed tile's plants, relative to the player.
    private readonly List<(Vector3 Middle, Vector3 Half)> _bounds = [];
    private readonly List<OcclusionBox> _boxes = [];

    public FarPlantRenderer(Gpu gpu, TreeRenderer trees, PlantSprites sprites)
    {
        _gpu = gpu;
        _shader = new Shader(gpu, Shader.PathOf("fartree.vert"), Shader.PathOf("fartree.frag"));
        _extents = new Vector4[PlantSprites.MaxCount];
        _pictures = TakePictures(trees, sprites);
        _plantBuffer = NewPlantBuffer(_capacity);
        _corners = GpuBuffer.From<uint>(gpu, Corners);
        _tileBuffer = new(gpu, FarPlant.MaxTiles * (ulong)sizeof(Vector4));
    }

    private GpuBuffer NewPlantBuffer(int plants) => new(_gpu, (ulong)plants * FarPlant.SizeInBytes);

    // ---- pictures ----

    private GpuTexture TakePictures(TreeRenderer trees, PlantSprites sprites)
    {
        var sampling = new Sampling(Filter.Nearest, Filter.Linear, SamplerMipmapMode.Linear);
        var pictures = new GpuTexture(_gpu, Format.R8G8B8A8Srgb, PictureSize, PictureSize, sampling, GpuTexture.MipsFor(PictureSize, PictureSize),
            layers: (uint)Math.Max(1, sprites.Count), usage: ImageUsageFlags.ColorAttachmentBit);
        using var depth = new GpuTexture(_gpu, GpuTexture.DepthFormat, PictureSize, PictureSize, Sampling.Nearest, usage: ImageUsageFlags.DepthStencilAttachmentBit);
        for (int i = 0; i < sprites.Count; i++) TakePicture(trees, sprites.Skeleton(i), i, new RenderTarget(pictures, depth, layer: (uint)i));
        // Taken while a world opens, between two frames.
        _gpu.SetTarget(null);
        pictures.GenerateMips();
        return pictures;
    }

    private void TakePicture(TreeRenderer trees, TreeSkeleton skeleton, int layer, RenderTarget picture)
    {
        var vertices = new List<TreeVertex>();
        var indices = new List<uint>();
        TreeMesher.Build([new TreeMeshInput(skeleton, Vector3.Zero, 0)], 1, vertices, indices);
        float half = 0.05f, bottom = 0, top = 0.1f, deep = 1;
        foreach (var v in vertices)
        {
            half = MathF.Max(half, MathF.Abs(v.Position.X));
            bottom = MathF.Min(bottom, v.Position.Y);
            top = MathF.Max(top, v.Position.Y);
            deep = MathF.Max(deep, MathF.Abs(v.Position.Z));
        }
        _extents[layer] = new Vector4(half, bottom, top, 0) / skeleton.Height;

        _gpu.SetTarget(picture);
        // Around the crown the picture has the leaves' colour, so filtering at the edge does not darken it.
        var leaf = skeleton.Species.LeafRgb * 0.6f;
        _gpu.Clear(new Vector4(HdrPostProcess.ToLinear(leaf), 0));
        if (trees.Upload(Vector3.Zero, vertices, indices) is not { } mesh) return;
        var eye = new Vector3(0, 0, deep + 1);
        var view = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY);
        var projection = DepthConvention.Reverse(Matrix4x4.CreateOrthographicOffCenter(-half, half, bottom, top, 0.1f, 2 * deep + 2));
        trees.FadeEnd = 0;
        trees.Draw([(mesh, Matrix4x4.Identity)], eye, view, projection, SceneLight.Day, Vector3.Zero, 0, 0, 0, 0, null);
        trees.Delete(mesh);
    }

    // ---- tiles ----

    /// <summary>
    /// Stores a tile's plants (and writes the tile's slot into them); returns the index of the first one and the slot,
    /// or null when every slot is taken.
    /// </summary>
    public (int Start, int Slot)? Add(VegetationTile tile, Span<FarPlant> plants)
    {
        if (!_freeSlots.TryPop(out int slot))
        {
            if (_slots == FarPlant.MaxTiles) return null;
            slot = _slots++;
        }
        var origin = new Vector4(tile.X, tile.Y, tile.Z, 0) * VegetationTile.Size;
        _tileBuffer.Write<Vector4>([origin], (ulong)(slot * sizeof(Vector4)));
        foreach (ref var plant in plants) plant = plant.InTile(slot);
        int start = _space.Allocate(Rounded(plants.Length));
        while (_space.End > _capacity) Grow();
        _plantBuffer.Write<FarPlant>(plants, (ulong)start * FarPlant.SizeInBytes);
        return (start, slot);
    }

    /// <summary>
    /// The shape that casts the shadows of a tile's plants: a pyramid without a base for each, relative to the middle of the
    /// tile. Null on a card that cannot trace rays.
    /// </summary>
    public RayShape? BuildShape(VegetationTile tile, ReadOnlySpan<FarPlant> plants)
    {
        if (_gpu.Rays == null || plants.IsEmpty) return null;
        var corners = new Vector3[plants.Length * 5];
        var indices = new uint[plants.Length * 12];
        for (int i = 0; i < plants.Length; i++)
        {
            var (x, y, z) = plants[i].Cell(tile);
            var extents = _extents[plants[i].Sprite] * plants[i].Height;
            Pyramid(new Vector3(x, y, z) + new Vector3(0.5f, 0, 0.5f) - MiddleOf(tile), extents.X, extents.Z, corners.AsSpan(i * 5, 5));
            for (int side = 0; side < 4; side++)
                (indices[i * 12 + side * 3], indices[i * 12 + side * 3 + 1], indices[i * 12 + side * 3 + 2]) = ((uint)(i * 5), (uint)(i * 5 + 1 + side), (uint)(i * 5 + 1 + (side + 1) % 4));
        }
        return RayShape.Build(_gpu, new RayTriangles(_gpu.Upload<Vector3>(corners), 3 * sizeof(float), (uint)corners.Length, _gpu.Upload<uint>(indices), (uint)indices.Length));
    }

    internal static Vector3 MiddleOf(VegetationTile tile) => (new Vector3(tile.X, tile.Y, tile.Z) + new Vector3(0.5f)) * VegetationTile.Size;

    // The tip, then the four corners around the lower crown. Narrower than the crown, which lets light through.
    private static void Pyramid(Vector3 foot, float halfWidth, float top, Span<Vector3> corners)
    {
        const float width = 0.8f, bottom = 0.25f;
        corners[0] = foot + new Vector3(0, top, 0);
        for (int i = 0; i < 4; i++)
            corners[1 + i] = foot + new Vector3(i is 0 or 3 ? -halfWidth * width : halfWidth * width, top * bottom, i < 2 ? -halfWidth * width : halfWidth * width);
    }

    public void Remove(int start, int count, int slot)
    {
        _space.Free(start, Rounded(count));
        _freeSlots.Push(slot);
    }

    // Freed ranges are reused by length, so tiles take one of few lengths.
    private static int Rounded(int count) => (count + 127) & ~127;

    private void Grow()
    {
        var larger = NewPlantBuffer(_capacity * 2);
        _gpu.Copy(_plantBuffer, larger);
        _plantBuffer.Dispose();
        _plantBuffer = larger;
        _capacity *= 2;
    }

    /// <summary>Starts the list of tiles to draw.</summary>
    public void Begin()
    {
        _commands.Clear();
        _bounds.Clear();
    }

    /// <summary>Adds a tile's plants to the list, with the box around them relative to the player.</summary>
    public void Draw(int start, int count, Vector3 middle, Vector3 half)
    {
        _bounds.Add((middle, half));
        _commands.Add(new((uint)Corners.Length, (uint)count, 0, 0, (uint)start));
    }

    /// <summary>
    /// Draws the list. The meshes near <paramref name="player"/> end at <paramref name="nearEnd"/> blocks (vertical
    /// distance counting <paramref name="nearVertical"/> times), the plants at <paramref name="farEnd"/>.
    /// </summary>
    public void End(in FrameContext frame, Vector3 player, float nearEnd, float nearVertical, float farEnd, int lod1Distance)
    {
        if (_commands.Count == 0) return;
        var commands = _gpu.Upload<DrawIndexedIndirectCommand>(CollectionsMarshal.AsSpan(_commands));
        var center = WorldWrap.NearestImage(player, frame.ViewerPosition) - frame.ViewerPosition;
        float depthPull = PullCells / (8f * lod1Distance);
        if (frame.Occlusion is { } occlusion)
        {
            _boxes.Clear();
            foreach (var (middle, half) in _bounds) _boxes.Add(OcclusionBox.Around(middle + center, half, depthPull));
            occlusion.Cull(commands, sizeof(DrawIndexedIndirectCommand) / sizeof(uint), CollectionsMarshal.AsSpan(_boxes));
        }
        var viewRotation = frame.View;
        viewRotation.M41 = viewRotation.M42 = viewRotation.M43 = 0;
        _shader.SetUniform("uViewRotation", viewRotation);
        _shader.SetUniform("uProjection", frame.Projection);
        _shader.SetUniform("uExtents", _extents);
        _shader.SetUniform("uPlayer", player);
        _shader.SetUniform("uCenter", center);
        _shader.SetUniform("uPeriod", (float)WorldWrap.PeriodBlocks);
        _shader.SetUniform("uNearEnd", nearEnd);
        _shader.SetUniform("uNearVertical", nearVertical);
        _shader.SetUniform("uFarEnd", farEnd);
        _shader.SetUniform("uDepthPull", depthPull);
        frame.Light.SetOn(_shader);
        _shader.SetUniform("uFogColor", frame.FogColor);
        _shader.SetUniform("uFogStart", frame.FogStart);
        _shader.SetUniform("uFogEnd", frame.FogEnd);
        _shader.SetTexture("uPictures", _pictures);
        _shader.SetBuffer(0, _plantBuffer);
        _shader.SetBuffer(1, _tileBuffer);
        _gpu.DrawIndexedIndirect(_shader, DrawState.TwoSided, null, _corners, commands, _commands.Count);
    }

    public void Dispose()
    {
        _pictures.Dispose();
        _plantBuffer.Dispose();
        _corners.Dispose();
        _tileBuffer.Dispose();
        _shader.Dispose();
    }
}
