using EdwinCraft.Graphics.Vulkan;
using System.Numerics;

namespace EdwinCraft.Graphics;

/// <summary>
/// The glowing blocks in players' hands as the shaders take them (carried_light.glsl): first <see cref="Max"/> positions with
/// their brightness in [0, 1], the burning ones first; then for each the lowest corner of its cube in
/// <see cref="LightWaysTexture"/> and the number of that cube counted from 1, or 0 for a light that nothing stops.
/// </summary>
public static class CarriedLights
{
    /// <summary>Lights a shader knows; must match carried_light.glsl.</summary>
    public const int Max = 4;

    /// <summary>Blocks until a full light has faded; must match carried_light.glsl.</summary>
    public const float Reach = 15;

    public static readonly Vector4[] None = Create();

    public static Vector4[] Create() => new Vector4[2 * Max];

    /// <summary>Brightness of a light at a place in the open, as carriedLight() in the shader has it.</summary>
    public static float LevelAt(Vector4 light, Vector3 place) => MathF.Max(light.W - Vector3.Distance(light.AsVector3(), place) / Reach, 0);

    /// <summary>Sets the lights of a shader that includes carried_light.glsl; null for none.</summary>
    /// <param name="lights">Positions relative to the viewing camera.</param>
    public static void SetOn(Shader shader, Vector4[]? lights) => shader.SetUniform("uCarriedLights", (ReadOnlySpan<Vector4>)(lights ?? None));
}
