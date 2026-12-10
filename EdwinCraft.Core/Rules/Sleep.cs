using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Rules;

/// <summary>
/// Sleeping in a bed (the block with the <c>bed</c> role): it sets the player's respawn point, and at night it skips
/// to the next morning. Pure rules, so a server can apply them to the world clock the same way.
/// </summary>
public static class Sleep
{
    /// <summary>Time of day a sleeper wakes up at: the same morning time a new world starts with.</summary>
    public const float WakeTime = DayCycle.StartTime;

    /// <summary>Whether it is dark enough to sleep through: the same "night" as night-only NPCs and fireflies use.</summary>
    public static bool CanSleep(float timeOfDay) => DayCycle.Nightness(DayCycle.Light(timeOfDay)) > 0.5f;

    /// <summary>The time of day after trying to sleep: the next morning at night, unchanged by day.</summary>
    public static float TimeAfterSleeping(float timeOfDay) => CanSleep(timeOfDay) ? WakeTime : timeOfDay;
}
