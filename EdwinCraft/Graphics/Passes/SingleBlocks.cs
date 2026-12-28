using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Graphics.Passes;

/// <summary>Draws blocks that are not part of the terrain, one at a time: in hands and on the ground. Several passes share it, each with its own.</summary>
internal sealed class SingleBlocks(Gpu gpu, BlockRegistry blocks) : IDisposable
{
    private static readonly int[] Faces = [BlockRegistry.Top, BlockRegistry.Bottom, BlockRegistry.Front, BlockRegistry.Back, BlockRegistry.Left, BlockRegistry.Right];

    private readonly Shader _shader = new(gpu, Shader.PathOf("carried_block.vert"), Shader.PathOf("carried_block.frag"));
    private readonly float[] _layers = new float[6];

    /// <summary>Once per frame, before the first <see cref="Draw"/>.</summary>
    public void Begin(in FrameContext frame)
    {
        // Positions are relative to the viewer already.
        var viewRotation = frame.View;
        viewRotation.M41 = viewRotation.M42 = viewRotation.M43 = 0;
        _shader.SetUniform("uView", viewRotation);
        _shader.SetUniform("uProjection", frame.Projection);
        frame.Light.SetOn(_shader);
        _shader.SetUniform("uFogColor", frame.FogColor);
        _shader.SetUniform("uFogStart", frame.FogStart);
        _shader.SetUniform("uFogEnd", frame.FogEnd);
        _shader.SetTexture("uTexture", frame.TerrainTexture.Texture);
    }

    /// <param name="place">Brings the unit cube around the origin to its place relative to the viewer.</param>
    public void Draw(ushort block, Matrix4x4 place)
    {
        for (int i = 0; i < _layers.Length; i++) _layers[i] = blocks.Get(block, Faces[i]);
        _shader.SetUniform("uModel", place);
        _shader.SetUniform("uLayers", _layers);
        _shader.SetUniform("uGlow", blocks.GetLightEmission(block) > 0 ? 1f : 0f);
        foreach (byte box in BlockShapes.BoxCodes(blocks.ShapeOf(block)))
        {
            _shader.SetUniform("uBox", (int)box);
            gpu.Draw(_shader, DrawState.World, 36);
        }
    }

    public void Dispose() => _shader.Dispose();
}
