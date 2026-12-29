using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.Passes;

namespace EdwinCraft.Systems;

/// <summary>
/// Lightning and thunder of the <see cref="Storm"/> on the world clock, or of the nearest one that moves over a planet (<see cref="PlanetWeather.LastStrike"/>): the bolt, the light it throws on sky and land,
/// and the thunder that follows after the sound's way to the viewer. Only for the eyes and ears; nothing is hit.
/// </summary>
/// <param name="viewer">Where the picture is taken from.</param>
/// <param name="playSound">Plays a named sound at a position.</param>
public sealed class Thunderstorm : IGameFeature
{
    public static int Order => 230;

    public static IGameSystem? Create(GameWorld game) => new Thunderstorm(game.Renderer, game.Clock, game.Weather, game.World, () => game.ViewPosition, game.PlaySound);

    public const string Sound = "thunder";
    /// <summary>Bolts start at this height above the viewer and end at sea level, behind the terrain.</summary>
    private const float CloudHeight = 300;
    /// <summary>On a planet, storms are seen from this far away, and heard from this far.</summary>
    private const float SeenFrom = 2500, HeardFrom = 1000;
    /// <summary>Blocks above the viewer that are searched for a roof.</summary>
    private const int RoofHeight = 40;

    private readonly Renderer _renderer;
    private readonly WorldClock _clock;
    private readonly LocalWeather _weather;
    private readonly World _world;
    private readonly Func<Vector3> _viewer;
    private readonly Action<Vector3, string> _playSound;
    private readonly LightningPass _pass;
    private long _shown = -1, _heard = -1;

    public Thunderstorm(Renderer renderer, WorldClock clock, LocalWeather weather, World world, Func<Vector3> viewer, Action<Vector3, string> playSound)
    {
        (_renderer, _clock, _weather, _world, _viewer, _playSound) = (renderer, clock, weather, world, viewer, playSound);
        _pass = new LightningPass(renderer.Gpu);
        renderer.AddPass(_pass);
    }

    public void Update(float seconds)
    {
        _pass.Brightness = _renderer.Lightning = 0;
        double now = _clock.WeatherSeconds;
        var eye = _viewer();
        var planet = _weather.Planet;
        var last = planet != null ? planet.LastStrike(eye.X, eye.Z, now, SeenFrom) : _clock.RainIntensity > 0 ? Storm.Latest(now) : null;
        if (last is not { } strike) return;
        if (strike.Slot != _shown)
        {
            _shown = strike.Slot;
            // It stays where it came down while the viewer moves on.
            var place = eye + strike.Direction * strike.Distance;
            _pass.Top = place with { Y = planet != null ? PlanetWeather.CloudBase + 10 : eye.Y + CloudHeight };
            _pass.Bottom = place with { Y = Core.Terrain.Generation.TerrainGenerator.SeaLevel };
            _pass.Seed = strike.Slot;
        }
        double age = now - strike.Time;
        // The land's light has no shadows, so under a roof the flash would light up the cave.
        _renderer.Lightning = HasRoof(eye) ? 0 : Storm.Flash(age) * Math.Clamp(Storm.MaxDistance / strike.Distance, 0, 1);
        _pass.Brightness = age < Storm.BoltSeconds ? Storm.Flash(age) : 0;
        if (strike.Slot == _heard || strike.Distance > HeardFrom || now < strike.ThunderTime) return;
        _heard = strike.Slot;
        // A world loaded long after the strike stays quiet. The sound fades fast with distance, so it plays near the
        // viewer in the bolt's direction.
        if (now - strike.ThunderTime < 1)
            _playSound(eye + strike.Direction * (3 + 13 * strike.Distance / Storm.MaxDistance), Sound);
    }

    private bool HasRoof(Vector3 eye)
    {
        int x = (int)MathF.Floor(eye.X), y = (int)MathF.Floor(eye.Y), z = (int)MathF.Floor(eye.Z);
        for (int i = 1; i <= RoofHeight; i++)
            if (_world.GetBlockAt(x, y + i, z) != 0) return true;
        return false;
    }

    public void Exit() => _renderer.Lightning = 0;
}
