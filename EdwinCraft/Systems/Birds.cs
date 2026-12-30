using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.Passes;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>Flocks of birds in the daytime sky (<see cref="BirdFlocks"/>). Only a visual, so it runs per frame around the viewer.</summary>
public sealed class Birds : IGameFeature
{
    public static int Order => 290;

    public static IGameSystem? Create(GameWorld game) => new Birds(game.World, game.Renderer, game.Player, () => game.ViewPosition, game.Clock, game.Weather);

    private readonly World _world;
    private readonly Func<Vector3> _viewer;
    private readonly WorldClock _clock;
    private readonly LocalWeather _weather;
    private readonly BirdFlocks _flocks = new();

    public Birds(World world, Renderer renderer, PlayerCharacter player, Func<Vector3> viewer, WorldClock clock, LocalWeather weather)
    {
        _world = world;
        _viewer = viewer;
        _clock = clock;
        _weather = weather;
        renderer.AddPass(new BirdPass(renderer.Gpu, _flocks));
        player.Wrapped += _flocks.Shift;
    }

    public void Update(float seconds) =>
        _flocks.Update(seconds, _viewer(), BirdFlocks.FlyingWeather(_clock.Daylight, _weather.RainAt(_viewer())),
            (x, y, z) => BirdFlocks.FindGround(x, y, z, IsSurface), _world.IsFluid);

    // Not World.IsSolidForMovement: that takes chunks that are not loaded for solid, and birds would climb forever.
    private bool IsSurface(int x, int y, int z) => _world.GetBlockAt(x, y, z) != 0;
}
