using System.Numerics;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>Draws a vertical sky gradient with a sun, a moon, stars and clouds behind the terrain. Main thread only.</summary>
public sealed class Sky : IDisposable
{
    private readonly Gpu _gpu;
    private readonly Shader _shader;

    public Sky(Gpu gpu)
    {
        _gpu = gpu;
        _shader = new Shader(gpu, Shader.PathOf("sky.vert"), Shader.PathOf("sky.frag"));
    }

    /// <summary>How far the stars have turned, in radians (<see cref="DayCycle.SkyAngle"/>).</summary>
    public float Angle { get; set; }
    /// <summary>0 is new, 0.5 full (<see cref="DayCycle.MoonPhase"/>).</summary>
    public float MoonPhase { get; set; } = 0.5f;

    /// <summary>Rotation-only inverse of view * projection, mapping clip space to view directions.</summary>
    public static Matrix4x4 InverseViewProjection(Matrix4x4 view, Matrix4x4 projection)
    {
        view.Translation = Vector3.Zero;
        return Matrix4x4.Invert(view * projection, out var inverse) ? inverse : Matrix4x4.Identity;
    }

    /// <summary>Draws the sky without touching depth; call after clearing and before the terrain.</summary>
    public void Draw(Matrix4x4 view, Matrix4x4 projection, Vector3 horizon, Vector3 zenith, Vector3 sunDirection, float night = 0,
        float cloudCover = 0, Vector2 cloudOffset = default, Vector3 cloudColor = default)
    {
        _shader.SetUniform("uInverseViewProjection", InverseViewProjection(view, projection));
        _shader.SetUniform("uHorizon", horizon);
        _shader.SetUniform("uZenith", zenith);
        _shader.SetUniform("uSunDirection", sunDirection);
        _shader.SetUniform("uNight", night);
        _shader.SetUniform("uSkyAngle", Angle);
        _shader.SetUniform("uMoonPhase", MoonPhase);
        _shader.SetUniform("uCloudCover", cloudCover);
        _shader.SetUniform("uCloudOffset", cloudOffset);
        _shader.SetUniform("uCloudColor", cloudColor);
        _gpu.Draw(_shader, DrawState.Overlay, 3);
    }

    public void Dispose()
    {
        _shader.Dispose();
    }
}
