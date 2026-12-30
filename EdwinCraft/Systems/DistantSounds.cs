using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Systems;

/// <summary>Plays the <see cref="DistantCalls"/> (owls, wolves, dripping caves, bats) around the camera.</summary>
/// <param name="biomeAt">Biome of a column; null without biomes.</param>
public sealed class DistantSounds(World world, WorldClock clock, LocalWeather weather, Func<Vector3> viewer, Func<int, int, Biome>? biomeAt,
    Action<Vector3, string> play) : IGameFeature
{
    public static int Order => 280;

    public static IGameSystem? Create(GameWorld game) => game.Find<Ambience>() is { } ambience ? new DistantSounds(game.World, game.Clock, game.Weather, () => game.ViewPosition, game.BiomeAt, ambience.PlayEffect) : null;

    // Looking for a roof reads up to 40 blocks, and nobody hears whether that happens every frame.
    private const float CheckSeconds = 0.5f;

    private readonly DistantCalls _calls = new();
    private float _sinceCheck;

    public void Update(float seconds)
    {
        _sinceCheck += seconds;
        if (_sinceCheck < CheckSeconds) return;
        var eye = viewer();
        int x = (int)MathF.Floor(eye.X), y = (int)MathF.Floor(eye.Y), z = (int)MathF.Floor(eye.Z);
        var place = new ListeningPlace(DayCycle.Nightness(clock.Daylight) > 0.5f, weather.RainAt(eye),
            DistantCalls.IsCave(x, y, z, IsLoadedSolid), world.IsFluid(x, y, z), biomeAt?.Invoke(x, z) ?? Biome.Meadow);
        _calls.Update(_sinceCheck, place, (sound, offset) => play(eye + offset, sound));
        _sinceCheck = 0;
    }

    // Unloaded chunks count as solid for movement; here they would turn every hill top into a cave while loading.
    private bool IsLoadedSolid(int x, int y, int z) => world.GetBlockAt(x, y, z) != 0 && world.IsSolidForMovement(x, y, z);
}
