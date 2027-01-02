using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>
/// The light of a frame as all shaders of things in the world take it. A shader has only the uniforms of the light it
/// includes (<c>sun_shadow.glsl</c>, <c>block_material.glsl</c>, <c>light_grid.glsl</c>, <c>carried_light.glsl</c>); the others are ignored.
/// </summary>
public sealed class SceneLight
{
    /// <summary>Full day without shadows and lanterns, for pictures outside of a world.</summary>
    public static readonly SceneLight Day = new();

    /// <summary>Multiplier from the day cycle, weather and lightning; 1 is full daylight.</summary>
    public float Daylight { get; set; } = 1;
    /// <summary>The faint light everywhere in the deep world of a planet; 0 elsewhere.</summary>
    public float Glow { get; set; }
    /// <summary>How much light of the sky there can be at all: none in the deep world.</summary>
    public float Sky { get; set; } = 1;
    /// <summary>Lights in players' hands relative to the viewing camera; see <see cref="CarriedLights"/>.</summary>
    public Vector4[] Carried { get; init; } = CarriedLights.None;
    /// <summary>Share of the daylight that shade takes; 0 is no shadows.</summary>
    public float SunShadow { get; set; }
    /// <summary>Towards the sun.</summary>
    public Vector3 SunDirection { get; set; } = Vector3.UnitY;
    /// <summary>Whether blocks have bumps and mirror the sky and the sun (<c>block_material.glsl</c>).</summary>
    public bool Shine { get; set; }
    /// <summary>How strongly the sun is mirrored; see <see cref="SunShineAt"/>.</summary>
    public float SunShine { get; set; }
    /// <summary>The sky straight up, in shown colors.</summary>
    public Vector3 SkyZenith { get; set; }
    /// <summary>The player relative to the viewing camera: shadows reach <see cref="ShadowRadius"/> blocks around there.</summary>
    public Vector3 ShadowCenter { get; set; }
    public float ShadowRadius { get; set; }
    /// <summary>The viewing camera in the space of the <see cref="Vulkan.RayScene"/>.</summary>
    public Vector3 ShadowOrigin { get; set; }
    /// <summary>From this distance on the ground takes the shadows of far plants, where those of tree meshes end.</summary>
    public float FarPlantShadows { get; set; }
    /// <summary>
    /// The cubes of <see cref="LightGridTexture"/>, from near to far: the lowest corner relative to the viewing camera, and
    /// how many blocks around the player it counts. 0 without a cube: everything is under the open sky and no lantern stands near.
    /// </summary>
    public Vector4[] Grids { get; } = new Vector4[1 + LightGridTexture.FarCubes];
    /// <summary>The player relative to the viewing camera.</summary>
    public Vector3 GridCenter { get; set; }

    /// <summary>Share of the daylight that shade takes under a high sun and a clear sky.</summary>
    public const float DeepestShade = 0.4f;

    /// <summary>
    /// How dark shade is at a time of day. Shadows fade in after sunrise and out before sunset, where they would reach
    /// across the whole land, and rain clouds let none through.
    /// </summary>
    public static float ShadeAt(float time, float rain) => DeepestShade * Sunny(time, 0.05f, 0.25f, rain);

    /// <summary>How strongly the sun is mirrored at a time of day, 0 to 1: also when it stands low, but not in the rain.</summary>
    public static float SunShineAt(float time, float rain) => Sunny(time, 0, 0.1f, rain);

    // From 0 with the sun at one height to 1 when it is higher by rise.
    private static float Sunny(float time, float from, float rise, float rain)
    {
        float high = Math.Clamp((DayCycle.SunDirection(time).Y - from) / rise, 0, 1);
        return high * high * (3 - 2 * high) * (1 - Math.Clamp(rain, 0, 1));
    }

    /// <summary>Takes everything but the lights in players' hands from <paramref name="other"/>.</summary>
    public void SetWorld(SceneLight other)
    {
        (Daylight, SunShadow, SunDirection) = (other.Daylight, other.SunShadow, other.SunDirection);
        (ShadowCenter, ShadowRadius, ShadowOrigin, FarPlantShadows) = (other.ShadowCenter, other.ShadowRadius, other.ShadowOrigin, other.FarPlantShadows);
        (Glow, Sky) = (other.Glow, other.Sky);
        (Shine, SunShine, SkyZenith) = (other.Shine, other.SunShine, other.SkyZenith);
        GridCenter = other.GridCenter;
        other.Grids.CopyTo(Grids, 0);
    }

    /// <summary>Sets <see cref="Carried"/> from world positions.</summary>
    public void SetCarried(ReadOnlySpan<Vector4> lights, in CameraOrigin origin)
    {
        for (int i = 0; i < Carried.Length; i++) Carried[i] = new Vector4(origin.Relative(lights[i].AsVector3()), lights[i].W);
    }

    public void SetOn(Shader shader)
    {
        shader.SetUniform("uDaylight", Daylight);
        shader.SetUniform("uGlow", Glow);
        shader.SetUniform("uSky", Sky);
        CarriedLights.SetOn(shader, Carried);
        shader.SetUniform("uSunShadow", SunShadow);
        shader.SetUniform("uSunDirection", SunDirection);
        shader.SetUniform("uShine", Shine ? 1f : 0f);
        shader.SetUniform("uSunShine", SunShine);
        shader.SetUniform("uSkyZenith", SkyZenith);
        shader.SetUniform("uShadowCenter", ShadowCenter);
        shader.SetUniform("uShadowRadius", ShadowRadius);
        shader.SetUniform("uShadowOrigin", ShadowOrigin);
        shader.SetUniform("uFarPlantShadows", FarPlantShadows);
        shader.SetUniform("uLightGrid", (ReadOnlySpan<Vector4>)Grids);
        shader.SetUniform("uLightGridCenter", GridCenter);
    }
}
