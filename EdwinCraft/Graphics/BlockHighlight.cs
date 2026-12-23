using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>Draws a thin box outline: the block the player is aiming at, or a chunk border. Main thread only.</summary>
public sealed class BlockHighlight : IDisposable
{
    private static readonly DrawState Lines = DrawState.World with { Topology = PrimitiveTopology.LineList };
    private static readonly DrawState Cracks = DrawState.World with { DepthWrite = false, Blend = Blend.Alpha };

    private readonly Gpu _gpu;
    private readonly Shader _shader;
    private readonly Shader _crackShader;
    private readonly Shader _frustumShader;

    public BlockHighlight(Gpu gpu)
    {
        _gpu = gpu;
        _shader = new Shader(gpu, Shader.PathOf("highlight.vert"), Shader.PathOf("highlight.frag"));
        _crackShader = new Shader(gpu, Shader.PathOf("crack.vert"), Shader.PathOf("crack.frag"));
        _frustumShader = new Shader(gpu, Shader.PathOf("frustum.vert"), Shader.PathOf("highlight.frag"));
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
        _shader.SetUniform("uView", view);
        _shader.SetUniform("uProjection", projection);
        _shader.SetUniform("uBlock", corner);
        _shader.SetUniform("uSize", size);
        _shader.SetUniform("uColor", color);
        _gpu.Draw(_shader, Lines, 24);
    }

    /// <summary>
    /// Outlines a view frustum given by its eight corners relative to the viewing camera (near plane 0-3, far plane
    /// 4-7, see <see cref="FrustumOutline.Corners"/>). Drawn on top of the terrain so it stays visible inside hills.
    /// </summary>
    public void DrawFrustum(Matrix4x4 view, Matrix4x4 projection, ReadOnlySpan<Vector3> corners, Vector3 color)
    {
        _frustumShader.SetUniform("uView", view);
        _frustumShader.SetUniform("uProjection", projection);
        _frustumShader.SetUniform("uCorners", corners);
        _frustumShader.SetUniform("uColor", color);
        _gpu.Draw(_frustumShader, Lines with { DepthTest = false, DepthWrite = false }, 24);
    }

    /// <summary>Darkens the block with cracks that spread as <paramref name="progress"/> (0..1) grows, while it is being mined.</summary>
    public void DrawCracks(Matrix4x4 view, Matrix4x4 projection, Vector3 block, float progress, BlockShape shape = BlockShape.Whole)
    {
        _crackShader.SetUniform("uView", view);
        _crackShader.SetUniform("uProjection", projection);
        _crackShader.SetUniform("uBlock", block);
        _crackShader.SetUniform("uProgress", Math.Clamp(progress, 0f, 1f));
        foreach (byte box in BlockShapes.BoxCodes(shape))
        {
            _crackShader.SetUniform("uBox", (int)box);
            _gpu.Draw(_crackShader, Cracks, 36);
        }
    }

    public void Dispose()
    {
        _crackShader.Dispose();
        _frustumShader.Dispose();
        _shader.Dispose();
    }
}
