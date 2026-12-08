using System.Numerics;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>Draws a thin box outline: the block the player is aiming at, or a chunk border. Main thread only.</summary>
public sealed class BlockHighlight : IDisposable
{
    private readonly GL _gl;
    private readonly Shader _shader;
    private readonly uint _vao;

    public BlockHighlight(GL gl)
    {
        _gl = gl;
        string dir = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader");
        _shader = new Shader(gl, Path.Combine(dir, "highlight.vert"), Path.Combine(dir, "highlight.frag"));
        // Core profile requires a bound VAO even though vertices come from gl_VertexID.
        _vao = gl.GenVertexArray();
    }

    private static readonly Vector3 OutlineColor = new(0.05f);

    public void Draw(Matrix4x4 view, Matrix4x4 projection, Vector3 block) => Draw(view, projection, block, 1f, OutlineColor);

    /// <summary>Outlines the cube from <paramref name="corner"/> with edge length <paramref name="size"/>.</summary>
    public void Draw(Matrix4x4 view, Matrix4x4 projection, Vector3 corner, float size, Vector3 color)
    {
        _shader.Use();
        _shader.SetUniform("uView", view);
        _shader.SetUniform("uProjection", projection);
        _shader.SetUniform("uBlock", corner);
        _shader.SetUniform("uSize", size);
        _shader.SetUniform("uColor", color);
        _gl.BindVertexArray(_vao);
        _gl.DrawArrays(PrimitiveType.Lines, 0, 24);
    }

    public void Dispose()
    {
        _shader.Dispose();
        _gl.DeleteVertexArray(_vao);
    }
}
