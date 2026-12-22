using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Core.Characters;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>One character to draw this frame: its model, feet position, facing, animated part matrices and the block in its hand (0 for none).</summary>
/// <param name="Hidden">Only its shadow shows: the player's own figure in first person.</param>
public readonly record struct CharacterDraw(CharacterModel Model, Vector3 Feet, float Yaw, Matrix4x4[] Pose, float Flash = 0, float Lying = 0, ushort Held = 0, bool Hidden = false);

/// <summary>
/// Draws low-poly <see cref="CharacterModel"/>s. Each model's triangles are uploaded once into their own vertex buffer;
/// a draw sets the part matrices and issues one call. Positions go to the shader relative to the camera.
/// Main thread only.
/// </summary>
public sealed class CharacterRenderer : IDisposable
{
    private static readonly DrawState State = DrawState.World with
    {
        Vertices = new(CharacterMesh.Stride * sizeof(float), new(0, Format.R32G32B32Sfloat, 0), new(1, Format.R32G32B32Sfloat, 12), new(2, Format.R32G32B32Sfloat, 24),
            new(3, Format.R32G32Sfloat, 36), new(4, Format.R32G32B32A32Sfloat, 44), new(5, Format.R32G32B32A32Sfloat, 60))
    };

    private readonly Gpu _gpu;
    private readonly Shader _shader;
    private readonly Dictionary<CharacterModel, (GpuBuffer? Vertices, uint Count, GpuTexture Texture, Vector3 Center, float Radius)> _meshes = new(ReferenceEqualityComparer.Instance);
    // The shape of each part that has triangles, made when the first shadow needs it.
    private readonly Dictionary<CharacterModel, (int Part, RayShape Shape)[]> _shapes = new(ReferenceEqualityComparer.Instance);
    private readonly GpuTexture _white;
    private readonly List<CharacterDraw> _visible = [];
    private readonly List<DrawIndirectCommand> _commands = [];
    private readonly List<OcclusionBox> _boxes = [];
    private readonly Matrix4x4[] _parts = new Matrix4x4[CharacterModel.MaxParts];

    /// <summary>Direction towards the light: high and a little to the side, so the faceted shapes read.</summary>
    public static readonly Vector3 LightDirection = Vector3.Normalize(new Vector3(0.4f, 1f, 0.3f));

    public CharacterRenderer(Gpu gpu)
    {
        _gpu = gpu;
        _shader = new Shader(gpu, Shader.PathOf("character.vert"), Shader.PathOf("character.frag"));
        _white = CreateTexture([255, 255, 255, 255], 1, 1);
    }

    /// <summary>Light that reaches faces turned away from the sun: high, since textures carry their own shading.</summary>
    public const float Ambient = 0.62f;

    /// <summary>
    /// Draws <paramref name="characters"/> with the camera at <paramref name="cameraPosition"/>, leaving out those outside
    /// <paramref name="culling"/> (the player's frustum, whose camera is at <paramref name="cullingPosition"/>); null draws all.
    /// With <paramref name="occlusion"/>, those the terrain hides are left out, too. <paramref name="held"/> is for the own
    /// arm in first person: whatever its position, it is in the sun when the eyes are.
    /// </summary>
    public unsafe void Draw(IReadOnlyList<CharacterDraw> characters, Vector3 cameraPosition, Matrix4x4 view, Matrix4x4 projection,
        SceneLight light, Vector3 fogColor, float fogStart, float fogEnd, Frustum? culling = null, Vector3 cullingPosition = default,
        ObjectOcclusion? occlusion = null, bool held = false)
    {
        SelectVisible(characters, culling, cullingPosition);
        if (_visible.Count == 0) return;
        // One command per character; the GPU empties those of hidden ones.
        var commands = _gpu.Upload<DrawIndirectCommand>(CollectionsMarshal.AsSpan(_commands));
        occlusion?.Cull(commands, sizeof(DrawIndirectCommand) / sizeof(uint), CollectionsMarshal.AsSpan(_boxes));
        var viewRotation = view;
        viewRotation.M41 = viewRotation.M42 = viewRotation.M43 = 0;
        _shader.SetUniform("uViewRotation", viewRotation);
        _shader.SetUniform("uProjection", projection);
        _shader.SetUniform("uLightDirection", LightDirection);
        _shader.SetUniform("uAmbient", Ambient);
        light.SetOn(_shader);
        _shader.SetUniform("uHeld", held);
        _shader.SetUniform("uFogColor", fogColor);
        _shader.SetUniform("uFogStart", fogStart);
        _shader.SetUniform("uFogEnd", fogEnd);
        for (int d = 0; d < _visible.Count; d++)
        {
            var c = _visible[d];
            var (vertices, _, texture, _, _) = MeshFor(c.Model);
            int n = Math.Min(c.Pose.Length, _parts.Length);
            for (int i = 0; i < n; i++) _parts[i] = c.Model.InverseRest[i] * c.Pose[i];
            _shader.SetTexture("uTexture", texture);
            _shader.SetUniform("uParts", _parts.AsSpan(0, n));
            var feet = EdwinCraft.Core.Common.WorldWrap.NearestImage(c.Feet, cameraPosition) - cameraPosition;
            _shader.SetUniform("uModel", Placement(c, feet));
            _shader.SetUniform("uFlash", c.Flash);
            _gpu.DrawIndirect(_shader, State, vertices!, commands.From((ulong)(d * sizeof(DrawIndirectCommand))));
        }
    }

    // The characters in view, with a draw command and a box relative to the culling camera for each.
    private void SelectVisible(IReadOnlyList<CharacterDraw> characters, Frustum? culling, Vector3 cullingPosition)
    {
        _visible.Clear();
        _commands.Clear();
        _boxes.Clear();
        foreach (var c in characters)
        {
            if (c.Hidden) continue;
            var (_, count, _, center, radius) = MeshFor(c.Model);
            if (count == 0) continue;
            var middle = Vector3.Transform(center, Placement(c, EdwinCraft.Core.Common.WorldWrap.NearestImage(c.Feet, cullingPosition)));
            float reach = radius * c.Model.Scale;
            if (culling is { } frustum && !frustum.IntersectsSphere(middle, reach)) continue;
            _visible.Add(c);
            _commands.Add(new(count, 1, 0, 0));
            _boxes.Add(OcclusionBox.Around(middle - cullingPosition, new Vector3(reach)));
        }
    }

    /// <summary>Model to world space, or to the space <paramref name="feet"/> are given in.</summary>
    internal static Matrix4x4 Placement(in CharacterDraw c, Vector3 feet)
    {
        var model = CharacterAnimator.ModelMatrix(c.Model, feet + new Vector3(0, 0.15f * c.Lying, 0), c.Yaw);
        // Knocked out: tipped onto the back around the feet.
        return c.Lying > 0 ? Matrix4x4.CreateRotationX(-MathF.PI / 2 * c.Lying) * model : model;
    }

    private (GpuBuffer? Vertices, uint Count, GpuTexture Texture, Vector3 Center, float Radius) MeshFor(CharacterModel model)
    {
        if (_meshes.TryGetValue(model, out var mesh)) return mesh;
        float[] data = CharacterMesh.Build(model);
        var (center, radius) = CharacterMesh.BoundingSphere(model, data);
        var texture = _white;
        if (model.Skin?.Texture is { } encoded)
        {
            try
            {
                var image = StbImageSharp.ImageResult.FromMemory(encoded, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
                texture = CreateTexture(image.Data, image.Width, image.Height);
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException)
            {
                Console.Error.WriteLine($"[Characters] {model.Name}: texture could not be decoded ({e.Message})");
            }
        }
        mesh = (data.Length > 0 ? GpuBuffer.From<float>(_gpu, data) : null, (uint)(data.Length / CharacterMesh.Stride), texture, center, radius);
        _meshes[model] = mesh;
        return mesh;
    }

    /// <summary>
    /// Adds the characters near the player to the frame's shadows. Each part is a rigid shape that moves with its bone, so
    /// no triangle has to be posed anew; the skin between two bones bends a little differently, which a shadow does not show.
    /// </summary>
    public void CastShadows(SunShadows shadows, IReadOnlyList<CharacterDraw> characters)
    {
        foreach (var c in characters)
        {
            var (_, _, _, _, radius) = MeshFor(c.Model);
            if (!shadows.Reaches(c.Feet, radius * c.Model.Scale * 2)) continue;
            if (!_shapes.TryGetValue(c.Model, out var shapes)) _shapes[c.Model] = shapes = BuildShapes(c.Model);
            var placement = Placement(c, Vector3.Zero);
            foreach (var (part, shape) in shapes)
                shadows.Add(shape, c.Model.InverseRest[part] * c.Pose[part] * placement, c.Feet, ShadowKind.Characters);
        }
    }

    private (int, RayShape)[] BuildShapes(CharacterModel model)
    {
        var (vertices, count, _, _, _) = MeshFor(model);
        if (vertices == null) return [];
        var parts = CharacterMesh.TrianglesByPart(CharacterMesh.Build(model));
        var shapes = RayShape.BuildAll(_gpu, [.. parts.Select(p => new[]
        {
            new RayTriangles(vertices, CharacterMesh.Stride * sizeof(float), count, _gpu.Upload<uint>(p.Value.ToArray()), (uint)p.Value.Count)
        })]);
        return [.. parts.Keys.Zip(shapes)];
    }

    /// <summary>Frees every uploaded model mesh (after models were reloaded).</summary>
    public void ClearMeshes()
    {
        foreach (var (vertices, _, texture, _, _) in _meshes.Values)
        {
            vertices?.Dispose();
            if (texture != _white) texture.Dispose();
        }
        _meshes.Clear();
        foreach (var (_, shape) in _shapes.Values.SelectMany(s => s)) shape.Dispose();
        _shapes.Clear();
    }

    /// <summary>An RGBA texture with nearest filtering and no mipmaps, so texels stay crisp like on the PlayStation.
    /// Rows are uploaded top first, matching glTF texture coordinates (v = 0 at the top).</summary>
    private GpuTexture CreateTexture(byte[] rgba, int width, int height)
    {
        var texture = new GpuTexture(_gpu, Format.R8G8B8A8Unorm, (uint)width, (uint)height, Sampling.Nearest);
        texture.Write<byte>(rgba);
        return texture;
    }

    public void Dispose()
    {
        ClearMeshes();
        _white.Dispose();
        _shader.Dispose();
    }
}
