using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Vegetation;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>An uploaded tree batch: one vertex and index buffer holding the trees of one region at one detail level.</summary>
public sealed class TreeBatchMesh
{
    // Set by TreeRenderer.Upload; null only in tests of the culling.
    internal GpuBuffer? Vertices { get; init; }
    internal GpuBuffer? Indices { get; init; }
    public int IndexCount { get; internal set; }
    /// <summary>What casts its shadow; null on a card that cannot trace rays.</summary>
    internal RayShape? Shape { get; init; }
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
/// Draws tree batches built by <see cref="TreeMesher"/>: leaf cards from one small texture array
/// (<see cref="TreeTextures"/>), alpha-tested, bark from the block textures with their material maps, both sides of every card, camera-relative positions, wind in the vertex
/// shader. Main thread only.
/// <para>
/// A pixel in a forest lies on many leaf cards, and shading one is dear: it sends a ray towards the sun. So the trees near the
/// viewer (<see cref="DepthFirst"/>) first fill the depth buffer alone and are then shaded only where they are seen. Those
/// further away follow from near to far.
/// </para>
/// </summary>
public sealed class TreeRenderer : IDisposable
{
    // Leaf cards are seen from both sides.
    private static readonly DrawState State = DrawState.TwoSided with
    {
        Vertices = new(TreeVertex.SizeInBytes, new(0, Format.R32G32B32Sfloat, 0), new(1, Format.R8G8B8A8SNorm, 12), new(2, Format.R8G8B8A8Unorm, 16),
            new(3, Format.R32G32Sfloat, 20), new(4, Format.R16G16B16A16Uint, 28))
    };

    private static readonly DrawState OnlyDepth = State with { DepthOnly = true };
    private static readonly DrawState OnFilledDepth = State with { DepthEqual = true, DepthWrite = false };

    /// <summary>
    /// Batches up to this many blocks from the camera fill the depth buffer first. That draws their triangles twice; further
    /// away they are small and many, and hardly any pixel is saved.
    /// </summary>
    public const float DepthFirst = 64;

    private readonly Gpu _gpu;
    private readonly Shader _shader, _depth;
    private readonly GpuTexture _texture;
    private readonly Vector3 _barks;
    private readonly List<DrawIndexedIndirectCommand> _commands = [];
    private readonly List<OcclusionBox> _boxes = [];
    private readonly List<Drawn> _order = [];

    /// <summary>A batch to draw, with its box and the distance to it from the camera.</summary>
    internal readonly record struct Drawn(TreeBatchMesh Mesh, Matrix4x4 Model, OcclusionBox Box, float Distance);

    /// <param name="registry">Where the barks are among the block textures, which have to be loaded (<see cref="Textures.TextureArray"/>).</param>
    public TreeRenderer(Gpu gpu, BlockRegistry registry)
    {
        _gpu = gpu;
        _barks = BarksIn(registry);
        _shader = new Shader(gpu, Shader.PathOf("tree.vert"), Shader.PathOf("tree.frag"));
        _depth = new Shader(gpu, Shader.PathOf("tree_depth.vert"), Shader.PathOf("tree_depth.frag"));
        _texture = CreateTextures();
    }

    /// <summary>The block texture layer of each <see cref="BarkKind"/>.</summary>
    internal static Vector3 BarksIn(BlockRegistry registry)
    {
        ushort log = registry.Get(registry.GetRoleBlock(BlockRoles.Log), BlockRegistry.Front);
        float Layer(BarkKind bark) => TreeTextures.BarkTexture(bark) is { } id ? registry.TextureLayer(id) : log;
        return new(Layer(BarkKind.Oak), Layer(BarkKind.Birch), Layer(BarkKind.Spruce));
    }

    private GpuTexture CreateTextures()
    {
        // Crisp texels up close; mipmaps keep distant crowns from shimmering.
        var sampling = new Sampling(Filter.Nearest, Filter.Nearest, SamplerMipmapMode.Linear, SamplerAddressMode.Repeat);
        const int Layers = TreeTextures.LayerCount - TreeTextures.BarkLayers;
        var texture = new GpuTexture(_gpu, Format.R8G8B8A8Unorm, TreeTextures.Size, TreeTextures.Size, sampling, mips: 4, layers: Layers);
        ReadOnlySpan<byte> data = TreeTextures.Generate();
        const int layerBytes = TreeTextures.Size * TreeTextures.Size * 4;
        for (int layer = 0; layer < Layers; layer++) texture.Write(data.Slice(layer * layerBytes, layerBytes), (uint)layer);
        texture.GenerateMips();
        return texture;
    }

    /// <summary>Uploads a built batch; null when it has no triangles.</summary>
    public TreeBatchMesh? Upload(Vector3 origin, List<TreeVertex> vertices, List<uint> indices)
    {
        if (indices.Count == 0) return null;
        var (min, max) = TreeBatchMesh.BoundsOf(CollectionsMarshal.AsSpan(vertices));
        int wood = _gpu.Rays != null ? WoodFirst(CollectionsMarshal.AsSpan(vertices), CollectionsMarshal.AsSpan(indices)) : 0;
        var vertexBuffer = GpuBuffer.From<TreeVertex>(_gpu, CollectionsMarshal.AsSpan(vertices));
        var indexBuffer = GpuBuffer.From<uint>(_gpu, CollectionsMarshal.AsSpan(indices));
        return new TreeBatchMesh
        {
            Origin = origin, IndexCount = indices.Count, BoundsMin = min, BoundsMax = max,
            Vertices = vertexBuffer, Indices = indexBuffer,
            Shape = _gpu.Rays != null ? BuildShape(vertexBuffer, vertices.Count, indexBuffer, indices.Count, wood) : null
        };
    }

    /// <summary>
    /// Moves the triangles of leaves behind all others, each group in its old order, and returns how many indices the others
    /// have.
    /// </summary>
    internal static int WoodFirst(ReadOnlySpan<TreeVertex> vertices, Span<uint> indices)
    {
        uint[] leaves = ArrayPool<uint>.Shared.Rent(indices.Length);
        int wood = 0, leaf = 0;
        for (int i = 0; i < indices.Length; i += 3)
        {
            var triangle = indices.Slice(i, 3);
            if (TreeTextures.IsLeafLayer(vertices[(int)triangle[0]].Layer))
            {
                triangle.CopyTo(leaves.AsSpan(leaf));
                leaf += 3;
            }
            else
            {
                triangle.CopyTo(indices[wood..]);
                wood += 3;
            }
        }
        leaves.AsSpan(0, leaf).CopyTo(indices[wood..]);
        ArrayPool<uint>.Shared.Return(leaves);
        return wood;
    }

    // Leaves are cards with holes, so they are a part of their own where the shader looks at each hit.
    private RayShape BuildShape(BufferSlice vertices, int vertexCount, BufferSlice indices, int indexCount, int wood)
    {
        var solid = new RayTriangles(vertices, TreeVertex.SizeInBytes, (uint)vertexCount, indices, (uint)wood);
        var leaves = new RayTriangles(vertices, TreeVertex.SizeInBytes, (uint)vertexCount, indices.From((ulong)wood * sizeof(uint)), (uint)(indexCount - wood), Solid: false);
        return wood == 0 ? RayShape.Build(_gpu, leaves) : wood == indexCount ? RayShape.Build(_gpu, solid) : RayShape.Build(_gpu, solid, leaves);
    }

    /// <summary>Adds a batch to the frame's shadows, with the extra model transform it is drawn with.</summary>
    public static void CastShadow(SunShadows shadows, TreeBatchMesh mesh, in Matrix4x4 model)
    {
        if (mesh.Shape != null) shadows.Add(mesh.Shape, model, mesh.Origin, ShadowKind.World);
    }

    public void Delete(TreeBatchMesh mesh)
    {
        mesh.Vertices?.Dispose();
        mesh.Indices?.Dispose();
        mesh.Shape?.Dispose();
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
        SceneLight light, Vector3 fogColor, float fogStart, float fogEnd, float time, float wind, TreeHighlight? highlight,
        ObjectOcclusion? occlusion = null)
    {
        NearestFirst(batches, cameraPosition, _order);
        if (_order.Count == 0) return;
        BufferSlice? commands = occlusion != null ? CullOccluded(occlusion) : null;
        var viewRotation = view;
        viewRotation.M41 = viewRotation.M42 = viewRotation.M43 = 0;
        // Everything tree_shape.glsl and tree_cutout.glsl read has to be the same in both.
        foreach (var shader in new[] { _depth, _shader })
        {
            shader.SetUniform("uViewRotation", viewRotation);
            shader.SetUniform("uProjection", projection);
            shader.SetUniform("uTime", time);
            shader.SetUniform("uWind", wind);
            shader.SetUniform("uFadeEnd", FadeEnd);
            shader.SetUniform("uFadeCenter", EdwinCraft.Core.Common.WorldWrap.NearestImage(FadeCenter, cameraPosition) - cameraPosition);
            shader.SetUniform("uFadeVertical", FadeVertical);
            shader.SetTexture("uTexture", _texture);
        }
        _shader.SetUniform("uBarks", _barks);
        _shader.SetUniform("uLightDirection", CharacterRenderer.LightDirection);
        light.SetOn(_shader);
        _shader.SetUniform("uFogColor", fogColor);
        _shader.SetUniform("uFogStart", fogStart);
        _shader.SetUniform("uFogEnd", fogEnd);
        int near = 0;
        while (near < _order.Count && _order[near].Distance <= DepthFirst) near++;
        DrawBatches(_depth, OnlyDepth, 0, near, cameraPosition, commands, null);
        DrawBatches(_shader, OnFilledDepth, 0, near, cameraPosition, commands, highlight);
        DrawBatches(_shader, State, near, _order.Count, cameraPosition, commands, highlight);
    }

    /// <summary>Fills <paramref name="order"/> with the batches that have triangles, those nearest to the camera first.</summary>
    internal static void NearestFirst(IReadOnlyList<(TreeBatchMesh Mesh, Matrix4x4 Model)> batches, Vector3 cameraPosition, List<Drawn> order)
    {
        order.Clear();
        foreach (var (mesh, model) in batches)
        {
            if (mesh.IndexCount == 0) continue;
            var box = mesh.OcclusionBox(cameraPosition, turned: !model.IsIdentity);
            order.Add(new(mesh, model, box, Vector3.Clamp(Vector3.Zero, box.Low, box.High).Length()));
        }
        order.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
    }

    // Draws a range of _order. Only what changes between batches is set per draw (hundreds of region batches in a frame).
    private unsafe void DrawBatches(Shader shader, in DrawState state, int from, int to, Vector3 cameraPosition, BufferSlice? commands, TreeHighlight? highlight)
    {
        bool? wasLit = null;
        Matrix4x4? lastModel = null;
        for (int i = from; i < to; i++)
        {
            var (mesh, model, _, _) = _order[i];
            bool lit = highlight is { } h && ReferenceEquals(h.Batch, mesh);
            if (lit || wasLit != false)
            {
                shader.SetUniform("uHighlightTree", lit ? highlight!.Value.Tree : -1);
                if (lit) shader.SetUniform("uHighlightBranches", highlight!.Value.FirstBranch, highlight.Value.LastBranch);
                shader.SetUniform("uHighlight", lit ? highlight!.Value.Strength : 0f);
                wasLit = lit;
            }
            if (lastModel != model)
            {
                shader.SetUniform("uModel", model);
                lastModel = model;
            }
            shader.SetUniform("uOrigin", EdwinCraft.Core.Common.WorldWrap.NearestImage(mesh.Origin, cameraPosition) - cameraPosition);
            if (commands is { } hidden) _gpu.DrawIndexedIndirect(shader, state, mesh.Vertices!, mesh.Indices!, hidden.From((ulong)(i * sizeof(DrawIndexedIndirectCommand))));
            else _gpu.DrawIndexed(shader, state, mesh.Vertices!, mesh.Indices!, mesh.IndexCount);
        }
    }

    // One command per batch of _order; the GPU empties those of hidden batches.
    private unsafe BufferSlice CullOccluded(ObjectOcclusion occlusion)
    {
        _commands.Clear();
        _boxes.Clear();
        foreach (var drawn in _order)
        {
            _commands.Add(new((uint)drawn.Mesh.IndexCount, 1, 0, 0, 0));
            _boxes.Add(drawn.Box);
        }
        var commands = _gpu.Upload<DrawIndexedIndirectCommand>(CollectionsMarshal.AsSpan(_commands));
        occlusion.Cull(commands, sizeof(DrawIndexedIndirectCommand) / sizeof(uint), CollectionsMarshal.AsSpan(_boxes));
        return commands;
    }

    public void Dispose()
    {
        _texture.Dispose();
        _shader.Dispose();
        _depth.Dispose();
    }
}
