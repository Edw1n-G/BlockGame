using System.Numerics;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>Draws a vertical sky gradient with a sun, a moon, stars and clouds behind the terrain. Main thread only.</summary>
public sealed class Sky : IDisposable
{
    private readonly GL _gl;
    private readonly Shader _shader;
    private readonly uint _vao;

    public Sky(GL gl)
    {
        _gl = gl;
        string dir = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader");
        _shader = new Shader(gl, Path.Combine(dir, "sky.vert"), Path.Combine(dir, "sky.frag"));
        // Core profile requires a bound VAO even though vertices come from gl_VertexID.
        _vao = gl.GenVertexArray();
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
        _gl.Disable(EnableCap.DepthTest);
        _gl.Disable(EnableCap.CullFace);
        _gl.DepthMask(false);
        _shader.Use();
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
        _gl.BindVertexArray(_vao);
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        _gl.DepthMask(true);
        _gl.Enable(EnableCap.CullFace);
        _gl.Enable(EnableCap.DepthTest);
    }

    public void Dispose()
    {
        _shader.Dispose();
        _gl.DeleteVertexArray(_vao);
    }
}
