using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>
/// A map of the whole planet that every shader may read under one name, like the current of the rivers (water.glsl) or the
/// growth of the grass (meadow.glsl). A world without a planet has a map of a single point.
/// </summary>
internal sealed class MapTexture : IDisposable
{
    private readonly Gpu _gpu;
    private readonly GpuTexture _texture;
    private readonly string _name;

    private MapTexture(Gpu gpu, string name, Format format, int size)
    {
        (_gpu, _name) = (gpu, name);
        _texture = new(gpu, format, (uint)size, (uint)size, Sampling.Linear with { Wrap = SamplerAddressMode.Repeat });
        gpu.SharedTextures[name] = _texture;
    }

    /// <param name="values">Row by row, a square.</param>
    internal static MapTexture Of<T>(Gpu gpu, string name, Format format, ReadOnlySpan<T> values) where T : unmanaged
    {
        var map = new MapTexture(gpu, name, format, (int)Math.Sqrt(values.Length));
        map._texture.Write(values);
        return map;
    }

    public void Dispose()
    {
        _gpu.SharedTextures.Remove(_name);
        _texture.Dispose();
    }
}
