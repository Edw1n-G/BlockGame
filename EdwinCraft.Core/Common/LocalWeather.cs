using System.Numerics;
using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Core.Common;

/// <summary>
/// The weather at single places of a world, following its <see cref="WorldClock"/>: on a planet every place has its own
/// (<see cref="PlanetWeather"/>), elsewhere the showers of <see cref="Rain"/> fall everywhere at once.
/// </summary>
/// <param name="planet">Null in a world without a planet.</param>
public sealed class LocalWeather(WorldClock clock, PlanetWeather? planet)
{
    /// <summary>From this strength on people and animals mind the rain.</summary>
    public const float Noticed = 0.1f;

    /// <summary>The moving weather of the planet; null when it is the same everywhere or switched off.</summary>
    public PlanetWeather? Planet => clock.HasWeather ? planet : null;

    /// <summary>How hard it rains or snows at a place, 0..1.</summary>
    public float RainAt(Vector3 place) => Planet is { } weather ? weather.RainAt(place, clock.WeatherSeconds) : clock.RainIntensity;

    /// <summary>The rain that comes next to a place within some seconds; null when none does or nobody could see it coming.</summary>
    public Forecast? Next(Vector3 place, double within) => Planet?.Next(place.X, place.Z, clock.WeatherSeconds, within);
}
