using System.Numerics;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics.Chunks;

/// <summary>Depth pyramid (Hi-Z) of the frame being drawn, for occlusion culling in <c>cull.comp</c>. Graphics thread only.</summary>
internal sealed class DepthPyramid(Gpu gpu) : IDisposable
{
    private readonly Shader _program = new(gpu, Shader.PathOf("hiz.comp"));
    private GpuTexture? _pyramid;
    private (uint Width, uint Height) _size;

    /// <summary>Builds the pyramid from the depth drawn so far into the current target.</summary>
    internal void Build()
    {
        var depth = gpu.Target.Depth ?? throw new InvalidOperationException("The target has no depth.");
        if (_size != (depth.Width, depth.Height))
        {
            _pyramid?.Dispose();
            _size = (depth.Width, depth.Height);
            uint size = Math.Max(1, BitOperations.RoundUpToPowerOf2(Math.Max(depth.Width, depth.Height)) / 2);
            _pyramid = new GpuTexture(gpu, Format.R32Sfloat, size, size, Sampling.Nearest, GpuTexture.MipsFor(size, size), usage: ImageUsageFlags.StorageBit);
        }

        var (width, height) = _size;
        for (uint level = 0; level < _pyramid!.Mips; level++)
        {
            _program.SetTexture("uSource", level == 0 ? depth : _pyramid);
            _program.SetUniform("uSourceLevel", (int)Math.Max(1, level) - 1);
            _program.SetUniform("uSourceSize", (int)width, (int)height);
            _program.SetImage("uTarget", _pyramid, level);
            (width, height) = ((width + 1) / 2, (height + 1) / 2);
            gpu.Dispatch(_program, (width + 7) / 8, (height + 7) / 8);
        }
    }

    /// <summary>Gives a program that includes <c>occlusion.glsl</c> the pyramid built last.</summary>
    internal void SetOn(Shader program) => program.SetTexture("uDepthPyramid", _pyramid!);

    public void Dispose()
    {
        _pyramid?.Dispose();
        _program.Dispose();
    }
}
