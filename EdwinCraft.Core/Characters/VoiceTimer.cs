using System.Numerics;

namespace EdwinCraft.Core.Characters;

/// <summary>Decides when an NPC calls out (cackle, giggle, moo, ...).</summary>
internal sealed class VoiceTimer(Random random)
{
    /// <summary>Gap between two calls and how close the listener must be to hear one.</summary>
    public const float MinSeconds = 8f, MaxSeconds = 25f, Distance = 20f;

    private float _left = Between(random, 2f, MaxSeconds);

    /// <summary>True about every <see cref="MinSeconds"/> to <see cref="MaxSeconds"/> seconds while the listener is near.</summary>
    public bool Take(float seconds, Vector3 feet, Vector3 listener)
    {
        _left -= seconds;
        if (_left > 0) return false;
        _left = Between(random, MinSeconds, MaxSeconds);
        return Vector3.Distance(listener, feet) < Distance;
    }

    private static float Between(Random random, float min, float max) => min + (float)random.NextDouble() * (max - min);
}
