using System.Numerics;

namespace EdwinCraft.Graphics;

/// <summary>
/// The glowing blocks in players' hands as the shaders take them (carried_light.glsl): positions and brightness in [0, 1],
/// the burning ones first.
/// </summary>
public static class CarriedLights
{
    /// <summary>Lights a shader knows; must match carried_light.glsl.</summary>
    public const int Max = 4;

    /// <summary>Blocks until a full light has faded; must match carried_light.glsl.</summary>
    public const float Reach = 15;

    public static readonly Vector4[] None = new Vector4[Max];

    /// <summary>Brightness of <paramref name="lights"/> (relative to the viewer) at the viewer, as carriedLight() in the shader has it.</summary>
    public static float LevelAtViewer(ReadOnlySpan<Vector4> lights)
    {
        float level = 0;
        foreach (var light in lights) level = MathF.Max(level, light.W - light.AsVector3().Length() / Reach);
        return level;
    }

    /// <summary>Sets the lights of a shader that includes carried_light.glsl; null for none.</summary>
    /// <param name="lights"><see cref="Max"/> lights, relative to the viewing camera.</param>
    public static void SetOn(Shader shader, Vector4[]? lights) => shader.SetUniform("uCarriedLights[0]", (ReadOnlySpan<Vector4>)(lights ?? None));
}
