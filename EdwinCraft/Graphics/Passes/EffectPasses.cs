using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Graphics.Passes;

/// <summary>Rain, its splashes and snow; not drawn under water.</summary>
public sealed class RainPass(Gpu gpu, Rain rain) : IRenderPass
{
    private readonly RainRenderer _renderer = new(gpu);
    public int Order => PassOrder.Rain;

    public void Draw(in FrameContext frame)
    {
        if (rain.Count + rain.SplashCount == 0 || frame.CameraInWater) return;
        _renderer.Draw(rain, frame.Origin, frame.View, frame.Projection,
            (frame.FogColor * 0.5f + new Vector3(0.4f)) * frame.Daylight, new Vector3(0.95f) * frame.Daylight);
    }

    public void Dispose() => _renderer.Dispose();
}

/// <summary>Block break particles, textured like the broken block.</summary>
public sealed class ParticlePass(Gpu gpu, BlockParticles particles) : IRenderPass
{
    private readonly ParticleRenderer _renderer = new(gpu);
    public int Order => PassOrder.Particles;

    public void Draw(in FrameContext frame)
    {
        if (particles.Count == 0) return;
        _renderer.Draw(particles, frame.Origin, frame.View, frame.Projection, frame.TerrainTexture, frame.ViewportHeight, frame.Daylight);
    }

    public void Dispose() => _renderer.Dispose();
}

/// <summary>Glowing fireflies at night; not drawn under water.</summary>
public sealed class FireflyPass(Gpu gpu, Fireflies fireflies) : IRenderPass
{
    private readonly FireflyRenderer _renderer = new(gpu);
    public int Order => PassOrder.Fireflies;

    public void Draw(in FrameContext frame)
    {
        if (fireflies.Count == 0 || frame.CameraInWater) return;
        _renderer.Draw(fireflies, frame.Origin, frame.View, frame.Projection, frame.FramebufferHeight);
    }

    public void Dispose() => _renderer.Dispose();
}

/// <summary>Skinned low-poly characters: NPCs and the player's figure. The owner refills <see cref="Draws"/> every frame.</summary>
public sealed class CharacterPass(Gpu gpu) : IRenderPass, IShadowCaster
{
    private readonly CharacterRenderer _renderer = new(gpu);
    public int Order => PassOrder.Characters;
    public List<CharacterDraw> Draws { get; } = [];

    public void Draw(in FrameContext frame)
    {
        if (Draws.Count == 0) return;
        _renderer.Draw(Draws, frame.ViewerPosition, frame.View, frame.Projection, frame.Light, frame.FogColor, frame.FogStart, frame.FogEnd,
            frame.CullingFrustum, frame.CullingPosition, frame.Occlusion);
    }

    public void CastShadows(SunShadows shadows) => _renderer.CastShadows(shadows, Draws);

    public void Dispose() => _renderer.Dispose();
}
