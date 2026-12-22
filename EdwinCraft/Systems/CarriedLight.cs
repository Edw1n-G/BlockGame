using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Graphics;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>A glowing block in the player's hand (a lantern) lights the surroundings (see carried_light.glsl).</summary>
public sealed class CarriedLight(PlayerCharacter player, BlockRegistry blocks, Renderer renderer) : IGameSystem
{
    /// <summary>Highest <c>lightEmission</c> of a block.</summary>
    private const float MaxEmission = 15;
    /// <summary>How fast the light comes and goes, in full brightness per second: a change of block takes a moment.</summary>
    private const float FadeSpeed = 4;
    // Hands are below the eyes.
    private static readonly Vector3 FromEyes = new(0, -0.4f, 0);

    private float _strength;

    public void Update(float seconds) => _strength = Fade(_strength, blocks.GetLightEmission(player.HeldBlockId) / MaxEmission, seconds);

    public void BeforeRender(Camera viewer, bool paused) =>
        renderer.CarriedLight = new Vector4(player.Camera.Position + FromEyes, _strength);

    internal static float Fade(float strength, float target, float seconds)
    {
        float step = FadeSpeed * seconds;
        return Math.Clamp(target, strength - step, strength + step);
    }
}
