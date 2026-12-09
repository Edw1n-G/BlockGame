using System.Numerics;
using EdwinCraft.Core.Characters;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>One character to draw this frame: its model, feet position, facing and animated part matrices.</summary>
public readonly record struct CharacterDraw(CharacterModel Model, Vector3 Feet, float Yaw, Matrix4x4[] Pose);

/// <summary>
/// Draws low-poly <see cref="CharacterModel"/>s. Each model's triangles are uploaded once into their own vertex buffer;
/// a draw sets the part matrices and issues one call. Positions go to the shader relative to the camera.
/// Main thread only.
/// </summary>
public sealed class CharacterRenderer : IDisposable
{
    private readonly GL _gl;
    private readonly Shader _shader;
    private readonly Dictionary<CharacterModel, (uint Vao, uint Vbo, uint Count)> _meshes = new(ReferenceEqualityComparer.Instance);
    private readonly Matrix4x4[] _parts = new Matrix4x4[CharacterModel.MaxParts];

    /// <summary>Direction towards the light: high and a little to the side, so the faceted shapes read.</summary>
    public static readonly Vector3 LightDirection = Vector3.Normalize(new Vector3(0.4f, 1f, 0.3f));

    public CharacterRenderer(GL gl)
    {
        _gl = gl;
        string dir = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader");
        _shader = new Shader(gl, Path.Combine(dir, "character.vert"), Path.Combine(dir, "character.frag"));
    }

    /// <summary>Draws <paramref name="characters"/> with the camera at <paramref name="cameraPosition"/>.</summary>
    public void Draw(IReadOnlyList<CharacterDraw> characters, Vector3 cameraPosition, Matrix4x4 view, Matrix4x4 projection,
        float daylight, Vector3 fogColor, float fogStart, float fogEnd)
    {
        if (characters.Count == 0) return;
        var viewRotation = view;
        viewRotation.M41 = viewRotation.M42 = viewRotation.M43 = 0;
        _shader.Use();
        _shader.SetUniform("uViewRotation", viewRotation);
        _shader.SetUniform("uProjection", projection);
        _shader.SetUniform("uLightDirection", LightDirection);
        _shader.SetUniform("uDaylight", daylight);
        _shader.SetUniform("uFogColor", fogColor);
        _shader.SetUniform("uFogStart", fogStart);
        _shader.SetUniform("uFogEnd", fogEnd);
        foreach (var c in characters)
        {
            var (vao, _, count) = MeshFor(c.Model);
            if (count == 0) continue;
            int n = Math.Min(c.Pose.Length, _parts.Length);
            Array.Copy(c.Pose, _parts, n);
            _shader.SetUniform("uParts[0]", _parts.AsSpan(0, n));
            _shader.SetUniform("uModel", CharacterAnimator.ModelMatrix(c.Model, c.Feet - cameraPosition, c.Yaw));
            _gl.BindVertexArray(vao);
            _gl.DrawArrays(PrimitiveType.Triangles, 0, count);
        }
        _gl.BindVertexArray(0);
    }

    private unsafe (uint Vao, uint Vbo, uint Count) MeshFor(CharacterModel model)
    {
        if (_meshes.TryGetValue(model, out var mesh)) return mesh;
        float[] data = CharacterMesh.Build(model);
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
        _gl.VertexAttribPointer(3, 1, VertexAttribPointerType.Float, false, stride, (void*)(9 * sizeof(float)));
        _gl.BindVertexArray(0);
        mesh = (vao, vbo, (uint)(data.Length / CharacterMesh.Stride));
        _meshes[model] = mesh;
        return mesh;
    }

    /// <summary>Frees every uploaded model mesh (after models were reloaded).</summary>
    public void ClearMeshes()
    {
        foreach (var (vao, vbo, _) in _meshes.Values)
        {
            _gl.DeleteBuffer(vbo);
            _gl.DeleteVertexArray(vao);
        }
        _meshes.Clear();
    }

    public void Dispose()
    {
        ClearMeshes();
        _shader.Dispose();
    }
}
