using System.Numerics;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>Draws a thin outline around the block the player is aiming at. Main thread only.</summary>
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

    public void Draw(Matrix4x4 view, Matrix4x4 projection, Vector3 block)
    {
        _shader.Use();
        _shader.SetUniform("uView", view);
        _shader.SetUniform("uProjection", projection);
        _shader.SetUniform("uBlock", block);
        _gl.BindVertexArray(_vao);
        _gl.DrawArrays(PrimitiveType.Lines, 0, 24);
    }

    public void Dispose()
    {
        _shader.Dispose();
        _gl.DeleteVertexArray(_vao);
    }
}
