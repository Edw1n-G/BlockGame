using EdwinCraft.Core.Terrain;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>The <see cref="LightWays"/> of other players' lanterns for carried_light.glsl: cubes behind each other in one 3D texture.</summary>
public sealed class LightWaysTexture : IDisposable
{
    /// <summary>All lights but the own one; must match carried_light.glsl.</summary>
    public const int Cubes = CarriedLights.Max - 1;
    // Every shader that includes carried_light.glsl reads it.
    private const string ShaderName = "uLightWays";

    private readonly Gpu _gpu;
    private readonly GpuTexture _texture;

    public LightWaysTexture(Gpu gpu)
    {
        _gpu = gpu;
        _texture = new(gpu, Format.R8G8Unorm, LightWays.Size, LightWays.Size, Sampling.Linear, depth: LightWays.Size * Cubes);
        // Read before the first light comes near.
        for (int cube = 0; cube < Cubes; cube++) Upload(cube, new byte[LightWays.Size * LightWays.Size * LightWays.Size * 2]);
        gpu.SharedTextures[ShaderName] = _texture;
    }

    public void Upload(int cube, LightWays ways) => Upload(cube, ways.Cells);

    private void Upload(int cube, ReadOnlySpan<byte> cells) => _texture.WriteSlices(cells, cube * LightWays.Size, LightWays.Size);

    public void Dispose()
    {
        _gpu.SharedTextures.Remove(ShaderName);
        _texture.Dispose();
    }
}
