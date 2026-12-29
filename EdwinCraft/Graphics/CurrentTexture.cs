using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>The <see cref="PlanetCurrent"/> of the world for water.glsl; a single still point where there is none.</summary>
public sealed class CurrentTexture : IDisposable
{
    // Every shader that includes water.glsl reads it.
    private const string ShaderName = "uCurrent";

    private readonly Gpu _gpu;
    private readonly GpuTexture _texture;

    public CurrentTexture(Gpu gpu, PlanetCurrent? current)
    {
        _gpu = gpu;
        uint size = (uint)(current?.Size ?? 1);
        _texture = new(gpu, Format.R8G8SNorm, size, size, Sampling.Linear with { Wrap = SamplerAddressMode.Repeat });
        _texture.Write(current is null ? [default] : current.Values);
        gpu.SharedTextures[ShaderName] = _texture;
    }

    public void Dispose()
    {
        _gpu.SharedTextures.Remove(ShaderName);
        _texture.Dispose();
    }
}
