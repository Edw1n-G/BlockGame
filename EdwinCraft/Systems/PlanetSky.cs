using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.Passes;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Shows the <see cref="PlanetWeather"/>: clouds at their real height with rain below them, as far as one can see, and the
/// haze around the viewer (<see cref="PlanetHaze"/>). Only a visual; there is none in a world without a planet.
/// </summary>
public sealed class PlanetSky : IGameFeature
{
    public static int Order => 216;

    public static IGameSystem? Create(GameWorld game) => game.Engine.TerrainGenerator.Planet is { } planet
        ? new PlanetSky(game.Renderer, game.Weather, new PlanetHaze(planet), game.Clock, game.Settings) : null;

    private readonly Renderer _renderer;
    private readonly LocalWeather _weather;
    private readonly PlanetHaze _haze;
    private readonly WorldClock _clock;
    private readonly GameSettings _settings;
    private CloudPass? _clouds;

    public PlanetSky(Renderer renderer, LocalWeather weather, PlanetHaze haze, WorldClock clock, GameSettings settings) =>
        (_renderer, _weather, _haze, _clock, _settings) = (renderer, weather, haze, clock, settings);

    public void BeforeRender(Camera viewer, bool paused)
    {
        var place = viewer.Position;
        var weather = _weather.Planet;
        bool shown = weather != null && _settings.Clouds;
        _renderer.FlatClouds = weather == null;
        if (shown && _clouds == null)
        {
            _clouds = new CloudPass(_renderer.Gpu, weather!, () => _clock.WeatherSeconds, () => _renderer.ViewEnd);
            _renderer.AddPass(_clouds);
        }
        if (_clouds != null) _clouds.Shown = shown;
        var sky = weather?.At(place.X, place.Z, _clock.WeatherSeconds) ?? default;
        // Without clouds in the picture nobody would understand the white around a mountain top.
        if (!shown) sky = sky with { Cover = 0 };
        // The end of the terrain is known from the last picture on.
        if (_renderer.ViewEnd > 0) _renderer.Haze = new(_haze.ViewFrom(place, sky, _renderer.ViewEnd), PlanetHaze.CloudAt(place.Y, sky), 0.65f * (weather?.RainAt(place, _clock.WeatherSeconds) ?? 0), _haze.GloomAt(place), _haze.DeepAt(place), _haze.SkyAt(place));
    }
}
