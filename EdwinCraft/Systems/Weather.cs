using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.Passes;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Rain and snow particles for the rain around the viewer (<see cref="LocalWeather"/>), and fireflies over grass
/// at night. Both are only visuals, advanced every frame around the viewer; the renderer draws them.
/// </summary>
public sealed class Weather : IGameFeature
{
    public static int Order => 220;

    public static IGameSystem? Create(GameWorld game) => new Weather(game.World, game.Registry, game.Renderer, game.Player,
        () => game.ViewPosition, game.Clock, game.Weather, () => game.Find<CameraRig>()?.Debug != null, game.Biomes.PrecipitationAt);

    private readonly World _world;
    private readonly Renderer _renderer;
    private readonly Func<Vector3> _viewer;
    private readonly WorldClock _clock;
    private readonly LocalWeather _weather;
    private readonly Rain _rain;
    private readonly Fireflies _fireflies = new();
    private readonly ushort _grass;


    /// <param name="viewer">Where the effects are centred: the debug camera while it is on, else the player's eyes.</param>
    /// <param name="kindAt">What a shower brings to a place: rain, snow or neither.</param>
    /// <param name="debugCameraOn">While true, a wrap of the player leaves the effects where they are (they follow the debug camera).</param>
    public Weather(World world, BlockRegistry registry, Renderer renderer, PlayerCharacter player,
        Func<Vector3> viewer, WorldClock clock, LocalWeather weather, Func<bool> debugCameraOn, Func<Vector3, PrecipitationKind> kindAt)
    {
        _rain = new Rain(kindAt: kindAt);
        _world = world;
        _renderer = renderer;
        _viewer = viewer;
        _clock = clock;
        _weather = weather;
        _grass = registry.GetRoleBlock(BlockRoles.Grass);
        renderer.AddPass(new RainPass(renderer.Gpu, _rain));
        renderer.AddPass(new FireflyPass(renderer.Gpu, _fireflies));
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
        var viewer = _viewer();
        float intensity = _weather.RainAt(viewer);
        _renderer.RainIntensity = intensity;
        if (intensity == 0) _rain.Clear();
        else _rain.Update(seconds, viewer, intensity, _world.IsSolidForMovement, _world.IsFluid);

        // Fireflies come out with the same night curve as the crickets (no day-night cycle means day).
        float daylight = _clock.Daylight;
        ushort grass = _grass;
        var world = _world;
        _fireflies.Update(seconds, viewer, DayCycle.Nightness(daylight), intensity,
            (x, y, z) => grass != 0 && world.GetBlockAt(x, y, z) == grass, (x, y, z) => world.GetBlockAt(x, y, z) == 0);
    }
}
