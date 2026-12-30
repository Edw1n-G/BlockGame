using EdwinCraft.Core.Settings;

namespace EdwinCraft.Core.Common;

/// <summary>
/// The world's clocks: time of day and the weather clock. They advance only on the simulation tick, so every client
/// of a world (and a server) sees the same time and rain; both are saved in world.json.
/// </summary>
public sealed class WorldClock(ISessionRules settings, float timeOfDay = DayCycle.StartTime, double weatherSeconds = 0)
{
    /// <summary>Time of day in [0, 1) (see <see cref="DayCycle"/>). Settable for the debug slider.</summary>
    public float TimeOfDay { get; set; } = timeOfDay;

    /// <summary>Seconds on the weather clock (<see cref="Rain.Intensity"/>).</summary>
    public double WeatherSeconds { get; private set; } = Math.Max(0, weatherSeconds);

    /// <summary>Whether it ever rains.</summary>
    public bool HasWeather => settings.Weather;

    /// <summary>Rain strength in [0, 1]; 0 while weather is off. A planet has its own at every place, see <see cref="LocalWeather"/>.</summary>
    public float RainIntensity => HasWeather ? Rain.Intensity(WeatherSeconds) : 0;

    /// <summary>Daylight in [0, 1]; full day while the day-night cycle is off.</summary>
    public float Daylight => settings.DayNight ? DayCycle.Light(TimeOfDay) : 1f;

    /// <summary>Real seconds of one day: the setting, or the server's while following one.</summary>
    public float DayLengthSeconds => _serverDayLength ?? settings.DayLengthSeconds;
    private float? _serverDayLength;

    /// <summary>Takes over a server's clocks; until the next call this clock runs on at the server's pace.</summary>
    public void Follow(float timeOfDay, double weatherSeconds, float dayLengthSeconds)
    {
        TimeOfDay = timeOfDay;
        WeatherSeconds = weatherSeconds;
        _serverDayLength = dayLengthSeconds;
    }

    public void Tick(double seconds)
    {
        if (seconds <= 0) return;
        if (settings.DayNight) TimeOfDay = DayCycle.Advance(TimeOfDay, seconds, DayLengthSeconds);
        WeatherSeconds += seconds;
    }
}
