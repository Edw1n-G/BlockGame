using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>
/// The light of a frame as all shaders of things in the world take it. A shader has only the uniforms of the light it
/// includes (<c>sun_shadow.glsl</c>, <c>light_grid.glsl</c>, <c>carried_light.glsl</c>); the others are ignored.
/// </summary>
public sealed class SceneLight
{
    /// <summary>Full day without shadows and lanterns, for pictures outside of a world.</summary>
    public static readonly SceneLight Day = new();

    /// <summary>Multiplier from the day cycle, weather and lightning; 1 is full daylight.</summary>
    public float Daylight { get; set; } = 1;
    /// <summary>Lights in players' hands relative to the viewing camera; see <see cref="CarriedLights"/>.</summary>
    public Vector4[] Carried { get; init; } = CarriedLights.None;
    /// <summary>Share of the daylight that shade takes; 0 is no shadows.</summary>
    public float SunShadow { get; set; }
    /// <summary>Towards the sun.</summary>
    public Vector3 SunDirection { get; set; } = Vector3.UnitY;
    /// <summary>The player relative to the viewing camera: shadows reach <see cref="ShadowRadius"/> blocks around there.</summary>
    public Vector3 ShadowCenter { get; set; }
    public float ShadowRadius { get; set; }
    /// <summary>Lowest corner of the <see cref="EdwinCraft.Core.Terrain.LightGrid"/> relative to the viewing camera.</summary>
    public Vector3 GridCorner { get; set; }
    /// <summary>The player relative to the viewing camera: the grid counts up to <see cref="GridReach"/> blocks from there.</summary>
    public Vector3 GridCenter { get; set; }
    /// <summary>0 without a grid: everything is under the open sky and no lantern stands near.</summary>
    public float GridReach { get; set; }

    /// <summary>Share of the daylight that shade takes under a high sun and a clear sky.</summary>
    public const float DeepestShade = 0.4f;

    /// <summary>
    /// How dark shade is at a time of day. Shadows fade in after sunrise and out before sunset, where they would reach
    /// across the whole land, and rain clouds let none through.
    /// </summary>
    public static float ShadeAt(float time, float rain)
    {
        float high = Math.Clamp((DayCycle.SunDirection(time).Y - 0.05f) / 0.25f, 0, 1);
        return DeepestShade * high * high * (3 - 2 * high) * (1 - Math.Clamp(rain, 0, 1));
    }

    /// <summary>Takes everything but the lights in players' hands from <paramref name="other"/>.</summary>
    public void SetWorld(SceneLight other)
    {
        (Daylight, SunShadow, SunDirection, ShadowCenter, ShadowRadius) = (other.Daylight, other.SunShadow, other.SunDirection, other.ShadowCenter, other.ShadowRadius);
        (GridCorner, GridCenter, GridReach) = (other.GridCorner, other.GridCenter, other.GridReach);
    }

    /// <summary>Sets <see cref="Carried"/> from world positions.</summary>
    public void SetCarried(ReadOnlySpan<Vector4> lights, in CameraOrigin origin)
    {
        for (int i = 0; i < Carried.Length; i++) Carried[i] = new Vector4(origin.Relative(lights[i].AsVector3()), lights[i].W);
    }

    public void SetOn(Shader shader)
    {
        shader.SetUniform("uDaylight", Daylight);
        CarriedLights.SetOn(shader, Carried);
        shader.SetUniform("uSunShadow", SunShadow);
        shader.SetUniform("uSunDirection", SunDirection);
        shader.SetUniform("uShadowCenter", ShadowCenter);
        shader.SetUniform("uShadowRadius", ShadowRadius);
        shader.SetUniform("uLightGrid", new Vector4(GridCorner, GridReach));
        shader.SetUniform("uLightGridCenter", GridCenter);
    }
}
