using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Vegetation;
using EdwinCraft.Graphics.Chunks;
using EdwinCraft.Graphics.Passes;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>
/// Draws the plants of distant <see cref="VegetationTile"/>s: 8 bytes each in one GPU buffer, a picture of a real tree
/// mesh per plant, one indirect draw for all tiles in view. The pictures are taken once at the start with
/// <see cref="TreeRenderer"/>. Main thread only.
/// </summary>
public sealed unsafe class FarPlantRenderer : IDisposable
{
    private const int PictureSize = 128;
    private const int VerticesPerPlant = 6;
    /// <summary>
    /// Depth pull as a multiple of the cell size over distance. A cell is at most 1 / (8 * Lod1Distance) of its distance
    /// wide (see <see cref="Core.Settings.GameSettings.Lod1Distance"/>).
    /// </summary>
    private const float PullCells = 2f;

    private readonly GL _gl;
    private readonly Shader _shader;
    private readonly uint _pictures, _tileBuffer, _commandBuffer, _emptyArray;
    private uint _plantBuffer;
    private readonly Vector4[] _extents;
    private readonly RangeAllocator _space = new();
    private int _capacity = 1 << 18;
    // Each stored tile has a slot in the tile buffer, and its plants carry the slot's number.
    private readonly Stack<int> _freeSlots = new();
    private int _slots;
    private uint[] _commands = new uint[256 * 4];

    private int _drawnTiles;
    // Middle and half size of each listed tile's plants, relative to the player.
    private readonly List<(Vector3 Middle, Vector3 Half)> _bounds = [];
    private readonly List<OcclusionBox> _boxes = [];

    public FarPlantRenderer(GL gl, TreeRenderer trees, PlantSprites sprites)
    {
        _gl = gl;
        string dir = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader");
        _shader = new Shader(gl, Path.Combine(dir, "fartree.vert"), Path.Combine(dir, "fartree.frag"));
        _extents = new Vector4[PlantSprites.MaxCount];
        _pictures = TakePictures(trees, sprites);
        _plantBuffer = NewPlantBuffer(_capacity);
        _tileBuffer = gl.CreateBuffer();
        _gl.NamedBufferData(_tileBuffer, FarPlant.MaxTiles * (nuint)sizeof(Vector4), null, GLEnum.DynamicDraw);
        _commandBuffer = gl.CreateBuffer();
        _emptyArray = gl.CreateVertexArray();
    }

    private uint NewPlantBuffer(int plants)
    {
        uint buffer = _gl.CreateBuffer();
        _gl.NamedBufferData(buffer, (nuint)plants * FarPlant.SizeInBytes, null, GLEnum.DynamicDraw);
        return buffer;
    }

    // ---- pictures ----

    private uint TakePictures(TreeRenderer trees, PlantSprites sprites)
    {
        uint levels = (uint)BitOperations.Log2(PictureSize) + 1, layers = (uint)Math.Max(1, sprites.Count);
        uint pictures = _gl.CreateTexture(TextureTarget.Texture2DArray);
        _gl.TextureStorage3D(pictures, levels, SizedInternalFormat.Rgba8, PictureSize, PictureSize, layers);
        uint depth = _gl.CreateRenderbuffer();
        _gl.NamedRenderbufferStorage(depth, InternalFormat.DepthComponent24, PictureSize, PictureSize);
        uint framebuffer = _gl.CreateFramebuffer();
        _gl.NamedFramebufferRenderbuffer(framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, depth);

        Span<int> viewport = stackalloc int[4];
        _gl.GetInteger(GetPName.Viewport, viewport);
        int previous = _gl.GetInteger(GetPName.DrawFramebufferBinding);
        bool depthTest = _gl.IsEnabled(EnableCap.DepthTest), blend = _gl.IsEnabled(EnableCap.Blend), scissor = _gl.IsEnabled(EnableCap.ScissorTest);
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
        _gl.Viewport(0, 0, PictureSize, PictureSize);
        _gl.Enable(EnableCap.DepthTest);
        _gl.Disable(EnableCap.Blend);
        _gl.Disable(EnableCap.ScissorTest);
        _gl.DepthMask(true);
        _gl.ColorMask(true, true, true, true);
        DepthConvention.EndWorld(_gl);
        for (int i = 0; i < sprites.Count; i++) TakePicture(trees, sprites.Skeleton(i), i, framebuffer, pictures);
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)previous);
        _gl.Viewport(viewport[0], viewport[1], (uint)viewport[2], (uint)viewport[3]);
        if (!depthTest) _gl.Disable(EnableCap.DepthTest);
        if (blend) _gl.Enable(EnableCap.Blend);
        if (scissor) _gl.Enable(EnableCap.ScissorTest);
        _gl.DeleteFramebuffer(framebuffer);
        _gl.DeleteRenderbuffer(depth);

        _gl.GenerateTextureMipmap(pictures);
        _gl.TextureParameter(pictures, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
        _gl.TextureParameter(pictures, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        _gl.TextureParameter(pictures, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        _gl.TextureParameter(pictures, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        return pictures;
    }

    private void TakePicture(TreeRenderer trees, TreeSkeleton skeleton, int layer, uint framebuffer, uint pictures)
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

        _gl.NamedFramebufferTextureLayer(framebuffer, FramebufferAttachment.ColorAttachment0, pictures, 0, layer);
        // Around the crown the picture has the leaves' colour, so filtering at the edge does not darken it.
        var leaf = skeleton.Species.LeafRgb * 0.6f;
        _gl.ClearColor(leaf.X, leaf.Y, leaf.Z, 0);
        _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        if (trees.Upload(Vector3.Zero, vertices, indices) is not { } mesh) return;
        var eye = new Vector3(0, 0, deep + 1);
        var view = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY);
        var projection = Matrix4x4.CreateOrthographicOffCenter(-half, half, bottom, top, 0.1f, 2 * deep + 2);
        trees.FadeEnd = 0;
        trees.Draw([(mesh, Matrix4x4.Identity)], eye, view, projection, 1, Vector3.Zero, 0, 0, 0, 0, null);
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
        _gl.NamedBufferSubData(_tileBuffer, (nint)slot * sizeof(Vector4), (nuint)sizeof(Vector4), &origin);
        foreach (ref var plant in plants) plant = plant.InTile(slot);
        int start = _space.Allocate(Rounded(plants.Length));
        while (_space.End > _capacity) Grow();
        fixed (FarPlant* p = plants)
            _gl.NamedBufferSubData(_plantBuffer, (nint)start * FarPlant.SizeInBytes, (nuint)plants.Length * FarPlant.SizeInBytes, p);
        return (start, slot);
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
        uint larger = NewPlantBuffer(_capacity * 2);
        _gl.CopyNamedBufferSubData(_plantBuffer, larger, 0, 0, (nuint)_capacity * FarPlant.SizeInBytes);
        _gl.DeleteBuffer(_plantBuffer);
        _plantBuffer = larger;
        _capacity *= 2;
    }

    /// <summary>Starts the list of tiles to draw.</summary>
    public void Begin()
    {
        _drawnTiles = 0;
        _bounds.Clear();
    }

    /// <summary>Adds a tile's plants to the list, with the box around them relative to the player.</summary>
    public void Draw(int start, int count, Vector3 middle, Vector3 half)
    {
        _bounds.Add((middle, half));
        int c = _drawnTiles * 4;
        if (c == _commands.Length) Array.Resize(ref _commands, _commands.Length * 2);
        _commands[c] = VerticesPerPlant;
        _commands[c + 1] = (uint)count;
        _commands[c + 2] = 0;
        _commands[c + 3] = (uint)start;
        _drawnTiles++;
    }

    /// <summary>
    /// Draws the list. The meshes near <paramref name="player"/> end at <paramref name="nearEnd"/> blocks (vertical
    /// distance counting <paramref name="nearVertical"/> times), the plants at <paramref name="farEnd"/>.
    /// </summary>
    public void End(in FrameContext frame, Vector3 player, float nearEnd, float nearVertical, float farEnd, int lod1Distance)
    {
        if (_drawnTiles == 0) return;
        fixed (uint* p = _commands) _gl.NamedBufferData(_commandBuffer, (nuint)(_drawnTiles * 4 * sizeof(uint)), p, GLEnum.StreamDraw);
        var center = WorldWrap.NearestImage(player, frame.ViewerPosition) - frame.ViewerPosition;
        float depthPull = PullCells / (8f * lod1Distance);
        if (frame.Occlusion is { } occlusion)
        {
            _boxes.Clear();
            foreach (var (middle, half) in _bounds) _boxes.Add(OcclusionBox.Around(middle + center, half, depthPull));
            occlusion.Cull(_commandBuffer, 4, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_boxes));
        }
        var viewRotation = frame.View;
        viewRotation.M41 = viewRotation.M42 = viewRotation.M43 = 0;
        _shader.Use();
        _shader.SetUniform("uViewRotation", viewRotation);
        _shader.SetUniform("uProjection", frame.Projection);
        _shader.SetUniform("uExtents[0]", _extents);
        _shader.SetUniform("uPlayer", player);
        _shader.SetUniform("uCenter", center);
        _shader.SetUniform("uPeriod", (float)WorldWrap.PeriodBlocks);
        _shader.SetUniform("uNearEnd", nearEnd);
        _shader.SetUniform("uNearVertical", nearVertical);
        _shader.SetUniform("uFarEnd", farEnd);
        _shader.SetUniform("uDepthPull", depthPull);
        _shader.SetUniform("uPictures", 0);
        _shader.SetUniform("uDaylight", frame.Daylight);
        _shader.SetUniform("uFogColor", frame.FogColor);
        _shader.SetUniform("uFogStart", frame.FogStart);
        _shader.SetUniform("uFogEnd", frame.FogEnd);
        _gl.BindTextureUnit(0, _pictures);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 0, _plantBuffer);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 1, _tileBuffer);
        _gl.BindBuffer(BufferTargetARB.DrawIndirectBuffer, _commandBuffer);
        bool cull = _gl.IsEnabled(EnableCap.CullFace);
        _gl.Disable(EnableCap.CullFace);
        _gl.BindVertexArray(_emptyArray);
        _gl.MultiDrawArraysIndirect(PrimitiveType.Triangles, null, (uint)_drawnTiles, 0);
        _gl.BindVertexArray(0);
        _gl.BindBuffer(BufferTargetARB.DrawIndirectBuffer, 0);
        if (cull) _gl.Enable(EnableCap.CullFace);
    }

    public void Dispose()
    {
        _gl.DeleteTexture(_pictures);
        _gl.DeleteBuffer(_plantBuffer);
        _gl.DeleteBuffer(_tileBuffer);
        _gl.DeleteBuffer(_commandBuffer);
        _gl.DeleteVertexArray(_emptyArray);
        _shader.Dispose();
    }
}
