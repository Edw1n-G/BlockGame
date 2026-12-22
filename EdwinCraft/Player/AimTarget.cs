using System.Numerics;

namespace EdwinCraft.Player;

/// <summary>
/// Something besides blocks that the break button can act on: a tree branch (mined over time like a block) or a
/// character (hit at once). Features register one with <see cref="PlayerCharacter.AimTargets"/>; the nearest hit along
/// the view ray wins over the aimed block.
/// </summary>
public interface IAimTarget
{
    /// <summary>The nearest hit on this target closer than <paramref name="maxDistance"/>, or null.</summary>
    AimHit? Aim(Vector3 eye, Vector3 direction, float maxDistance);
}

/// <summary>
/// One aimed thing. <paramref name="Key"/> identifies it while aiming (mining starts over when it changes).
/// <paramref name="BreakSeconds"/> is how long a walking player holds the button (0 acts at once, like a punch);
/// <paramref name="Act"/> does it, with whether the player walks (survival) or flies (creative). <paramref name="Label"/>
/// describes it in the overlay's "Aimed block" line. <paramref name="Strike"/> runs once per swing while a walking player
/// mines it (every <see cref="PlayerCharacter.StrikeSeconds"/>, first at once), for chop sounds and chips.
/// <paramref name="Use"/> is what a click of the place button does with it (picking a fruit), when it does something.
/// </summary>
public sealed record AimHit(float Distance, long Key, float BreakSeconds, Action<bool> Act, float Cooldown = 0, string? Label = null, Action? Strike = null, Action<bool>? Use = null, Core.Blocks.Tool? Tool = null);
