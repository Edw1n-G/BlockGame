namespace EdwinCraft.Audio;

/// <summary>
/// Decides when background music plays: like ambient game soundtracks, a track plays now and then with
/// long quiet stretches in between, so the world's own sounds carry most of the time. Pure, driven by elapsed
/// play time (paused time does not count) and a random source, so it is unit testable.
/// </summary>
public sealed class MusicSchedule
{
    /// <summary>Quiet seconds before the first track after entering a world.</summary>
    public const float FirstDelayMin = 20, FirstDelayMax = 60;
    /// <summary>Quiet seconds between the end of one track and the next.</summary>
    public const float GapMin = 180, GapMax = 420;

    private readonly Random _random;
    private float _untilNext;
    private float _remaining;

    public MusicSchedule(Random? random = null)
    {
        _random = random ?? new Random();
        _untilNext = Between(FirstDelayMin, FirstDelayMax);
    }

    /// <summary>Whether a track is playing.</summary>
    public bool Playing => _remaining > 0;

    /// <summary>
    /// Advances by <paramref name="seconds"/> of play time. Returns true exactly when a new track of
    /// <paramref name="trackSeconds"/> should start now.
    /// </summary>
    public bool Update(float seconds, float trackSeconds)
    {
        if (seconds <= 0) return false;
        if (_remaining > 0)
        {
            _remaining -= seconds;
            if (_remaining <= 0) _untilNext = Between(GapMin, GapMax);
            return false;
        }
        _untilNext -= seconds;
        if (_untilNext > 0) return false;
        _remaining = trackSeconds;
        return true;
    }

    /// <summary>Stops the current track's time (music turned off): the next one waits a full gap.</summary>
    public void Stop()
    {
        if (_remaining > 0) _untilNext = Between(GapMin, GapMax);
        _remaining = 0;
    }

    private float Between(float min, float max) => min + (float)_random.NextDouble() * (max - min);
}
