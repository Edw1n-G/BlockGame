using System.Numerics;
using EdwinCraft.Core.Blocks;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>Draws a thin box outline: the block the player is aiming at, or a chunk border. Main thread only.</summary>
public sealed class BlockHighlight : IDisposable
{
    private readonly GL _gl;
    private readonly Shader _shader;
    private readonly Shader _crackShader;
    private readonly Shader _frustumShader;
    private readonly uint _vao;

    public BlockHighlight(GL gl)
    {
        _gl = gl;
        string dir = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader");
        _shader = new Shader(gl, Path.Combine(dir, "highlight.vert"), Path.Combine(dir, "highlight.frag"));
        _crackShader = new Shader(gl, Path.Combine(dir, "crack.vert"), Path.Combine(dir, "crack.frag"));
        _frustumShader = new Shader(gl, Path.Combine(dir, "frustum.vert"), Path.Combine(dir, "highlight.frag"));
        // Core profile requires a bound VAO even though vertices come from gl_VertexID.
        _vao = gl.GenVertexArray();
    }

    private static readonly Vector3 OutlineColor = new(0.05f);

    /// <summary>Outlines the block at <paramref name="block"/>, box by box when it is a slab or stairs.</summary>
    public void Draw(Matrix4x4 view, Matrix4x4 projection, Vector3 block, BlockShape shape = BlockShape.Whole)
    {
        foreach (var box in BlockShapes.Boxes(shape))
            Draw(view, projection, block + new Vector3(box.MinX, box.MinY, box.MinZ), new Vector3(box.MaxX - box.MinX, box.MaxY - box.MinY, box.MaxZ - box.MinZ), OutlineColor);
    }

    /// <summary>Outlines the box from <paramref name="corner"/> with edges of <paramref name="size"/>.</summary>
    public void Draw(Matrix4x4 view, Matrix4x4 projection, Vector3 corner, Vector3 size, Vector3 color)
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

    /// <summary>
    /// Outlines a view frustum given by its eight corners relative to the viewing camera (near plane 0-3, far plane
    /// 4-7, see <see cref="FrustumOutline.Corners"/>). Drawn on top of the terrain so it stays visible inside hills.
    /// </summary>
    public void DrawFrustum(Matrix4x4 view, Matrix4x4 projection, ReadOnlySpan<Vector3> corners, Vector3 color)
    {
        _frustumShader.Use();
        _frustumShader.SetUniform("uView", view);
        _frustumShader.SetUniform("uProjection", projection);
        for (int i = 0; i < 8; i++) _frustumShader.SetUniform($"uCorners[{i}]", corners[i]);
        _frustumShader.SetUniform("uColor", color);
        _gl.Disable(EnableCap.DepthTest);
        _gl.BindVertexArray(_vao);
        _gl.DrawArrays(PrimitiveType.Lines, 0, 24);
        _gl.Enable(EnableCap.DepthTest);
    }

    /// <summary>Darkens the block with cracks that spread as <paramref name="progress"/> (0..1) grows, while it is being mined.</summary>
    public void DrawCracks(Matrix4x4 view, Matrix4x4 projection, Vector3 block, float progress, BlockShape shape = BlockShape.Whole)
    {
        _crackShader.Use();
        _crackShader.SetUniform("uView", view);
        _crackShader.SetUniform("uProjection", projection);
        _crackShader.SetUniform("uBlock", block);
        _crackShader.SetUniform("uProgress", Math.Clamp(progress, 0f, 1f));
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        _gl.DepthMask(false);
        _gl.BindVertexArray(_vao);
        foreach (byte box in BlockShapes.BoxCodes(shape))
        {
            _crackShader.SetUniform("uBox", (int)box);
            _gl.DrawArrays(PrimitiveType.Triangles, 0, 36);
        }
        _gl.DepthMask(true);
        _gl.Disable(EnableCap.Blend);
    }

    public void Dispose()
    {
        _crackShader.Dispose();
        _frustumShader.Dispose();
        _shader.Dispose();
        _gl.DeleteVertexArray(_vao);
    }
}
