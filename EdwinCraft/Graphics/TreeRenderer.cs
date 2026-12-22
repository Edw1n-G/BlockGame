using System.Numerics;
using EdwinCraft.Core.Vegetation;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>An uploaded tree batch: one vertex and index buffer holding the trees of one region at one detail level.</summary>
public sealed class TreeBatchMesh
{
    internal uint Vao, Vbo, Ebo;
    public int IndexCount { get; internal set; }
    /// <summary>World position the vertices are relative to.</summary>
    public Vector3 Origin { get; init; }
    /// <summary>Box around the vertices, relative to <see cref="Origin"/>, without wind.</summary>
    public Vector3 BoundsMin { get; init; }
    public Vector3 BoundsMax { get; init; }

    /// <summary>Farthest the wind moves a vertex (tree.vert, at the strongest rain).</summary>
    public const float WindReach = 0.6f;

    /// <summary>
    /// Whether any of the batch can be in <paramref name="frustum"/>, at its copy nearest <paramref name="viewer"/> on a
    /// wrap-around world.
    /// </summary>
    public bool IsVisible(in Frustum frustum, Vector3 viewer)
    {
        var center = EdwinCraft.Core.Common.WorldWrap.NearestImage(Origin, viewer) + (BoundsMin + BoundsMax) / 2;
        return frustum.IntersectsBox(center, (BoundsMax - BoundsMin) / 2 + new Vector3(WindReach));
    }

    /// <summary><see cref="IsVisible"/> for a tree turned around <see cref="Origin"/> (falling): a sphere that holds every angle.</summary>
    public bool IsVisibleTurned(in Frustum frustum, Vector3 viewer) =>
        frustum.IntersectsSphere(EdwinCraft.Core.Common.WorldWrap.NearestImage(Origin, viewer), TurnedReach);

    /// <summary>
    /// Box for the occlusion test, relative to <paramref name="viewer"/>; for a tree turned around <see cref="Origin"/> it
    /// holds every angle.
    /// </summary>
    public OcclusionBox OcclusionBox(Vector3 viewer, bool turned)
    {
        var origin = EdwinCraft.Core.Common.WorldWrap.NearestImage(Origin, viewer) - viewer;
        return turned
            ? Graphics.OcclusionBox.Around(origin, new Vector3(TurnedReach))
            : Graphics.OcclusionBox.Around(origin + (BoundsMin + BoundsMax) / 2, (BoundsMax - BoundsMin) / 2 + new Vector3(WindReach));
    }

    private float TurnedReach => Vector3.Max(Vector3.Abs(BoundsMin), Vector3.Abs(BoundsMax)).Length() + WindReach;

    /// <summary>Smallest box around the vertices.</summary>
    internal static (Vector3 Min, Vector3 Max) BoundsOf(ReadOnlySpan<TreeVertex> vertices)
    {
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (ref readonly var v in vertices)
        {
            min = Vector3.Min(min, v.Position);
            max = Vector3.Max(max, v.Position);
        }
        return (min, max);
    }
}

/// <summary>What to light up on the aimed tree: tree number in its batch, branch range and strength.</summary>
public readonly record struct TreeHighlight(TreeBatchMesh Batch, int Tree, int FirstBranch, int LastBranch, float Strength);

/// <summary>
/// Draws tree batches built by <see cref="TreeMesher"/>: bark and leaf cards from one small texture array
/// (<see cref="TreeTextures"/>), alpha-tested, both sides of every card, camera-relative positions, wind in the vertex
/// shader. Main thread only.
/// </summary>
public sealed class TreeRenderer : IDisposable
{
    private readonly GL _gl;
    private readonly Shader _shader;
    private readonly uint _texture;
    private readonly uint _commandBuffer;
    private readonly List<DrawElementsIndirectCommand> _commands = [];
    private readonly List<OcclusionBox> _boxes = [];

    public TreeRenderer(GL gl)
    {
        _gl = gl;
        string dir = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader");
        _shader = new Shader(gl, Path.Combine(dir, "tree.vert"), Path.Combine(dir, "tree.frag"));
        _texture = CreateTextures();
        _commandBuffer = gl.CreateBuffer();
    }

    private unsafe uint CreateTextures()
    {
        byte[] data = TreeTextures.Generate();
        uint texture = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2DArray, texture);
        _gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        fixed (byte* p = data)
            _gl.TexImage3D(TextureTarget.Texture2DArray, 0, InternalFormat.Rgba8, TreeTextures.Size, TreeTextures.Size,
                TreeTextures.LayerCount, 0, PixelFormat.Rgba, PixelType.UnsignedByte, p);
        _gl.GenerateMipmap(TextureTarget.Texture2DArray);
        // Crisp texels up close; mipmaps keep distant crowns from shimmering.
        _gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.NearestMipmapLinear);
        _gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        _gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
        _gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
        _gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMaxLevel, 3);
        return texture;
    }

    /// <summary>Uploads a built batch; null when it has no triangles.</summary>
    public unsafe TreeBatchMesh? Upload(Vector3 origin, List<TreeVertex> vertices, List<uint> indices)
    {
        if (indices.Count == 0) return null;
        var (min, max) = TreeBatchMesh.BoundsOf(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(vertices));
        var mesh = new TreeBatchMesh { Origin = origin, IndexCount = indices.Count, BoundsMin = min, BoundsMax = max };
        mesh.Vao = _gl.GenVertexArray();
        mesh.Vbo = _gl.GenBuffer();
        mesh.Ebo = _gl.GenBuffer();
        _gl.BindVertexArray(mesh.Vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, mesh.Vbo);
        var vertexSpan = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(vertices);
        fixed (TreeVertex* p = vertexSpan)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(vertices.Count * TreeVertex.SizeInBytes), p, BufferUsageARB.StaticDraw);
        _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, mesh.Ebo);
        var indexSpan = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(indices);
        fixed (uint* p = indexSpan)
            _gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(indices.Count * sizeof(uint)), p, BufferUsageARB.StaticDraw);
        uint stride = TreeVertex.SizeInBytes;
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(1, 4, VertexAttribPointerType.Byte, true, stride, (void*)12);
        _gl.EnableVertexAttribArray(2);
        _gl.VertexAttribPointer(2, 4, VertexAttribPointerType.UnsignedByte, true, stride, (void*)16);
        _gl.EnableVertexAttribArray(3);
        _gl.VertexAttribPointer(3, 2, VertexAttribPointerType.Float, false, stride, (void*)20);
        _gl.EnableVertexAttribArray(4);
        _gl.VertexAttribIPointer(4, 4, VertexAttribIType.UnsignedShort, stride, (void*)28);
        _gl.BindVertexArray(0);
        return mesh;
    }

    public void Delete(TreeBatchMesh mesh)
    {
        _gl.DeleteBuffer(mesh.Vbo);
        _gl.DeleteBuffer(mesh.Ebo);
        _gl.DeleteVertexArray(mesh.Vao);
        mesh.IndexCount = 0;
    }

    /// <summary>Distance where trees end (they dither out over the last <see cref="FadeBand"/> blocks); 0 draws all.</summary>
    public float FadeEnd { get; set; }
    public const float FadeBand = 40f;
    /// <summary>Where the fade distance counts from (the player); vertical distance counts <see cref="FadeVertical"/> times.</summary>
    public Vector3 FadeCenter { get; set; }
    public float FadeVertical { get; set; }

    /// <summary>
    /// Draws <paramref name="batches"/> (each with an extra model transform, identity for standing trees) with the camera
    /// at <paramref name="cameraPosition"/>. <paramref name="time"/> drives the wind.
    /// With <paramref name="occlusion"/>, batches the terrain hides are not drawn.
    /// </summary>
    public void Draw(IReadOnlyList<(TreeBatchMesh Mesh, Matrix4x4 Model)> batches, Vector3 cameraPosition, Matrix4x4 view, Matrix4x4 projection,
        float daylight, Vector3 fogColor, float fogStart, float fogEnd, float time, float wind, TreeHighlight? highlight,
        ObjectOcclusion? occlusion = null, Vector4 carriedLight = default)
    {
        if (batches.Count == 0) return;
        if (occlusion != null) CullOccluded(batches, cameraPosition, occlusion);
        var viewRotation = view;
        viewRotation.M41 = viewRotation.M42 = viewRotation.M43 = 0;
        _shader.Use();
        _shader.SetUniform("uViewRotation", viewRotation);
        _shader.SetUniform("uProjection", projection);
        _shader.SetUniform("uLightDirection", CharacterRenderer.LightDirection);
        _shader.SetUniform("uAmbient", 0.5f);
        _shader.SetUniform("uTexture", 0);
        _shader.SetUniform("uDaylight", daylight);
        _shader.SetUniform("uCarriedLight", carriedLight);
        _shader.SetUniform("uFogColor", fogColor);
        _shader.SetUniform("uFogStart", fogStart);
        _shader.SetUniform("uFogEnd", fogEnd);
        _shader.SetUniform("uTime", time);
        _shader.SetUniform("uWind", wind);
        _shader.SetUniform("uFadeEnd", FadeEnd);
        _shader.SetUniform("uFadeCenter", EdwinCraft.Core.Common.WorldWrap.NearestImage(FadeCenter, cameraPosition) - cameraPosition);
        _shader.SetUniform("uFadeVertical", FadeVertical);
        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2DArray, _texture);
        bool cull = _gl.IsEnabled(EnableCap.CullFace);
        _gl.Disable(EnableCap.CullFace); // Leaf cards are seen from both sides.
        // Only what changes between batches is set per draw (hundreds of region batches in a frame).
        bool? wasLit = null;
        Matrix4x4? lastModel = null;
        for (int i = 0; i < batches.Count; i++)
        {
            var (mesh, model) = batches[i];
            if (mesh.IndexCount == 0) continue;
            bool lit = highlight is { } h && ReferenceEquals(h.Batch, mesh);
            if (lit || wasLit != false)
            {
                _shader.SetUniform("uHighlightTree", lit ? highlight!.Value.Tree : -1);
                if (lit) _shader.SetUniform("uHighlightBranches", highlight!.Value.FirstBranch, highlight.Value.LastBranch);
                _shader.SetUniform("uHighlight", lit ? highlight!.Value.Strength : 0f);
                wasLit = lit;
            }
            if (lastModel != model)
            {
                _shader.SetUniform("uModel", model);
                lastModel = model;
            }
            _shader.SetUniform("uOrigin", EdwinCraft.Core.Common.WorldWrap.NearestImage(mesh.Origin, cameraPosition) - cameraPosition);
            _gl.BindVertexArray(mesh.Vao);
            unsafe
            {
                if (occlusion != null) _gl.DrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedInt, (void*)(i * sizeof(DrawElementsIndirectCommand)));
                else _gl.DrawElements(PrimitiveType.Triangles, (uint)mesh.IndexCount, DrawElementsType.UnsignedInt, (void*)0);
            }
        }
        _gl.BindVertexArray(0);
        _gl.BindBuffer(BufferTargetARB.DrawIndirectBuffer, 0);
        if (cull) _gl.Enable(EnableCap.CullFace);
    }

    // One command per batch, left bound for the draws; the GPU empties those of hidden batches.
    private unsafe void CullOccluded(IReadOnlyList<(TreeBatchMesh Mesh, Matrix4x4 Model)> batches, Vector3 cameraPosition, ObjectOcclusion occlusion)
    {
        _commands.Clear();
        _boxes.Clear();
        foreach (var (mesh, model) in batches)
        {
            _commands.Add(new() { Count = (uint)mesh.IndexCount, InstanceCount = 1 });
            _boxes.Add(mesh.OcclusionBox(cameraPosition, turned: !model.IsIdentity));
        }
        fixed (DrawElementsIndirectCommand* p = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_commands))
            _gl.NamedBufferData(_commandBuffer, (nuint)(_commands.Count * sizeof(DrawElementsIndirectCommand)), p, GLEnum.StreamDraw);
        occlusion.Cull(_commandBuffer, sizeof(DrawElementsIndirectCommand) / sizeof(uint), System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_boxes));
        _gl.BindBuffer(BufferTargetARB.DrawIndirectBuffer, _commandBuffer);
    }

    public void Dispose()
    {
        _gl.DeleteBuffer(_commandBuffer);
        _gl.DeleteTexture(_texture);
        _shader.Dispose();
    }
}
