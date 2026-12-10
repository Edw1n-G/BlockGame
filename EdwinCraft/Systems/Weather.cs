using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Graphics;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Rain and snow from the weather clock (<see cref="Rain.Intensity"/>), and fireflies over grass at night. Both follow
/// the viewer; the renderer draws them. The clock is saved with the world (world.json), so rain continues after a load.
/// </summary>
public sealed class Weather : IGameSystem
{
    private readonly GameSettings _settings;
    private readonly World _world;
    private readonly Renderer _renderer;
    private readonly Func<Vector3> _viewer;
    private readonly Func<float> _timeOfDay;
    private readonly Rain _rain = new();
    private readonly Fireflies _fireflies = new();
    private readonly ushort _grass;

    /// <summary>Seconds on the weather clock.</summary>
    public double Seconds { get; private set; }
    /// <summary>Current rain strength in [0, 1].</summary>
    public float Intensity { get; private set; }

    /// <param name="viewer">Where the effects are centred: the debug camera while it is on, else the player's eyes.</param>
    /// <param name="debugCameraOn">While true, a wrap of the player leaves the effects where they are (they follow the debug camera).</param>
    public Weather(GameSettings settings, World world, BlockRegistry registry, Renderer renderer, PlayerCharacter player,
        Func<Vector3> viewer, Func<float> timeOfDay, Func<bool> debugCameraOn, double savedSeconds)
    {
        _settings = settings;
        _world = world;
        _renderer = renderer;
        _viewer = viewer;
        _timeOfDay = timeOfDay;
        _grass = registry.GetRoleBlock(BlockRoles.Grass);
        Seconds = savedSeconds;
        renderer.Rain = _rain;
        renderer.Fireflies = _fireflies;
        // Effects near the player move along when it wraps to the other side of the world.
        player.Wrapped += offset =>
        {
            if (debugCameraOn()) return;
            _rain.Shift(offset);
            _fireflies.Shift(offset);
        };
    }

    public void Update(float seconds)
    {
        Seconds += seconds;
        Intensity = _settings.Weather ? Rain.Intensity(Seconds) : 0;
        _renderer.RainIntensity = Intensity;
        var viewer = _viewer();
        if (Intensity == 0) _rain.Clear();
        else _rain.Update(seconds, viewer, Intensity, _world.IsSolidForMovement);

        // Fireflies come out with the same night curve as the crickets (no day-night cycle means day).
        float daylight = _settings.DayNight ? DayCycle.Light(_timeOfDay()) : 1f;
        ushort grass = _grass;
        var world = _world;
        _fireflies.Update(seconds, viewer, DayCycle.Nightness(daylight), Intensity,
            (x, y, z) => grass != 0 && world.GetBlockAt(x, y, z) == grass, (x, y, z) => world.GetBlockAt(x, y, z) == 0);
    }
}
