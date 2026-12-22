using System.Numerics;
using EdwinCraft.Core.Characters;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>One character to draw this frame: its model, feet position, facing and animated part matrices.</summary>
public readonly record struct CharacterDraw(CharacterModel Model, Vector3 Feet, float Yaw, Matrix4x4[] Pose, float Flash = 0, float Lying = 0);

/// <summary>
/// Draws low-poly <see cref="CharacterModel"/>s. Each model's triangles are uploaded once into their own vertex buffer;
/// a draw sets the part matrices and issues one call. Positions go to the shader relative to the camera.
/// Main thread only.
/// </summary>
public sealed class CharacterRenderer : IDisposable
{
    private readonly GL _gl;
    private readonly Shader _shader;
    private readonly Dictionary<CharacterModel, (uint Vao, uint Vbo, uint Count, uint Texture, Vector3 Center, float Radius)> _meshes = new(ReferenceEqualityComparer.Instance);
    private uint _white;
    private readonly Matrix4x4[] _parts = new Matrix4x4[CharacterModel.MaxParts];

    /// <summary>Direction towards the light: high and a little to the side, so the faceted shapes read.</summary>
    public static readonly Vector3 LightDirection = Vector3.Normalize(new Vector3(0.4f, 1f, 0.3f));

    public CharacterRenderer(GL gl)
    {
        _gl = gl;
        string dir = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader");
        _shader = new Shader(gl, Path.Combine(dir, "character.vert"), Path.Combine(dir, "character.frag"));
        _white = CreateTexture([255, 255, 255, 255], 1, 1);
    }

    /// <summary>Light that reaches faces turned away from the sun: high, since textures carry their own shading.</summary>
    public const float Ambient = 0.62f;

    /// <summary>
    /// Draws <paramref name="characters"/> with the camera at <paramref name="cameraPosition"/>, leaving out those outside
    /// <paramref name="culling"/> (the player's frustum, whose camera is at <paramref name="cullingPosition"/>); null draws all.
    /// </summary>
    public void Draw(IReadOnlyList<CharacterDraw> characters, Vector3 cameraPosition, Matrix4x4 view, Matrix4x4 projection,
        float daylight, Vector3 fogColor, float fogStart, float fogEnd, Frustum? culling = null, Vector3 cullingPosition = default)
    {
        if (characters.Count == 0) return;
        var viewRotation = view;
        viewRotation.M41 = viewRotation.M42 = viewRotation.M43 = 0;
        _shader.Use();
        _shader.SetUniform("uViewRotation", viewRotation);
        _shader.SetUniform("uProjection", projection);
        _shader.SetUniform("uLightDirection", LightDirection);
        _shader.SetUniform("uAmbient", Ambient);
        _shader.SetUniform("uTexture", 0);
        _shader.SetUniform("uDaylight", daylight);
        _shader.SetUniform("uFogColor", fogColor);
        _shader.SetUniform("uFogStart", fogStart);
        _shader.SetUniform("uFogEnd", fogEnd);
        foreach (var c in characters)
        {
            var (vao, _, count, texture, center, radius) = MeshFor(c.Model);
            if (count == 0) continue;
            if (culling is { } frustum)
            {
                var place = Placement(c, EdwinCraft.Core.Common.WorldWrap.NearestImage(c.Feet, cullingPosition));
                if (!frustum.IntersectsSphere(Vector3.Transform(center, place), radius * c.Model.Scale)) continue;
            }
            int n = Math.Min(c.Pose.Length, _parts.Length);
            for (int i = 0; i < n; i++) _parts[i] = c.Model.InverseRest[i] * c.Pose[i];
            _gl.ActiveTexture(TextureUnit.Texture0);
            _gl.BindTexture(TextureTarget.Texture2D, texture);
            _shader.SetUniform("uParts[0]", _parts.AsSpan(0, n));
            var feet = EdwinCraft.Core.Common.WorldWrap.NearestImage(c.Feet, cameraPosition) - cameraPosition;
            _shader.SetUniform("uModel", Placement(c, feet));
            _shader.SetUniform("uFlash", c.Flash);
            _gl.BindVertexArray(vao);
            _gl.DrawArrays(PrimitiveType.Triangles, 0, count);
        }
        _gl.BindVertexArray(0);
    }

    private static Matrix4x4 Placement(in CharacterDraw c, Vector3 feet)
    {
        var model = CharacterAnimator.ModelMatrix(c.Model, feet + new Vector3(0, 0.15f * c.Lying, 0), c.Yaw);
        // Knocked out: tipped onto the back around the feet.
        return c.Lying > 0 ? Matrix4x4.CreateRotationX(-MathF.PI / 2 * c.Lying) * model : model;
    }

    private unsafe (uint Vao, uint Vbo, uint Count, uint Texture, Vector3 Center, float Radius) MeshFor(CharacterModel model)
    {
        if (_meshes.TryGetValue(model, out var mesh)) return mesh;
        float[] data = CharacterMesh.Build(model);
        var (center, radius) = CharacterMesh.BoundingSphere(model, data);
        uint vao = _gl.GenVertexArray(), vbo = _gl.GenBuffer();
        _gl.BindVertexArray(vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
        fixed (float* p = data)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(data.Length * sizeof(float)), p, BufferUsageARB.StaticDraw);
        uint stride = CharacterMesh.Stride * sizeof(float);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, (void*)(3 * sizeof(float)));
        _gl.EnableVertexAttribArray(2);
        _gl.VertexAttribPointer(2, 3, VertexAttribPointerType.Float, false, stride, (void*)(6 * sizeof(float)));
        _gl.EnableVertexAttribArray(3);
        _gl.VertexAttribPointer(3, 2, VertexAttribPointerType.Float, false, stride, (void*)(9 * sizeof(float)));
        _gl.EnableVertexAttribArray(4);
        _gl.VertexAttribPointer(4, 4, VertexAttribPointerType.Float, false, stride, (void*)(11 * sizeof(float)));
        _gl.EnableVertexAttribArray(5);
        _gl.VertexAttribPointer(5, 4, VertexAttribPointerType.Float, false, stride, (void*)(15 * sizeof(float)));
        _gl.BindVertexArray(0);
        uint texture = _white;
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
        mesh = (vao, vbo, (uint)(data.Length / CharacterMesh.Stride), texture, center, radius);
        _meshes[model] = mesh;
        return mesh;
    }

    /// <summary>Frees every uploaded model mesh (after models were reloaded).</summary>
    public void ClearMeshes()
    {
        foreach (var (vao, vbo, _, texture, _, _) in _meshes.Values)
        {
            _gl.DeleteBuffer(vbo);
            _gl.DeleteVertexArray(vao);
            if (texture != _white) _gl.DeleteTexture(texture);
        }
        _meshes.Clear();
    }

    /// <summary>An RGBA texture with nearest filtering and no mipmaps, so texels stay crisp like on the PlayStation.
    /// Rows are uploaded top first, matching glTF texture coordinates (v = 0 at the top).</summary>
    private unsafe uint CreateTexture(byte[] rgba, int width, int height)
    {
        uint texture = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, texture);
        _gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        fixed (byte* p = rgba)
            _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, (uint)width, (uint)height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, p);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMaxLevel, 0);
        return texture;
    }

    public void Dispose()
    {
        ClearMeshes();
        _gl.DeleteTexture(_white);
        _shader.Dispose();
    }
}
