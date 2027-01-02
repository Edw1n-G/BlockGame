using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Planet.Deep;

namespace EdwinCraft.Systems;

/// <summary>Plays the <see cref="DistantCalls"/> (owls, wolves, dripping caves, bats) around the camera.</summary>
/// <param name="biomeAt">Biome of a column; null without biomes.</param>
/// <param name="groundAt">Height of the natural ground in a column.</param>
public sealed class DistantSounds(World world, WorldClock clock, LocalWeather weather, Func<Vector3> viewer, Func<int, int, Biome>? biomeAt,
    Func<int, int, int> groundAt, Action<Vector3, string> play) : IGameFeature
{
    public static int Order => 280;

    public static IGameSystem? Create(GameWorld game) => game.Find<Ambience>() is { } ambience ? new DistantSounds(game.World, game.Clock, game.Weather, () => game.ViewPosition, game.BiomeAt, game.Engine.TerrainGenerator.GroundAt, ambience.PlayEffect) : null;

    // Looking for a roof reads up to 40 blocks, and nobody hears whether that happens every frame.
    private const float CheckSeconds = 0.5f;

    private readonly DistantCalls _calls = new();
    private float _sinceCheck;
    private (int X, int Z, int Height)? _ground;

    /// <summary>Whether the listener is in a cave, above the water.</summary>
    public bool InCave { get; private set; }

    public void Update(float seconds)
    {
        _sinceCheck += seconds;
        if (_sinceCheck < CheckSeconds) return;
        var eye = viewer();
        int x = (int)MathF.Floor(eye.X), y = (int)MathF.Floor(eye.Y), z = (int)MathF.Floor(eye.Z);
        var place = new ListeningPlace(DayCycle.Nightness(clock.Daylight) > 0.5f, weather.RainAt(eye),
            IsCave(x, y, z), world.IsFluid(x, y, z), biomeAt?.Invoke(x, z) ?? Biome.Meadow);
        InCave = place is { Cave: true, Muffled: false };
        _calls.Update(_sinceCheck, place, (sound, offset) => play(eye + offset, sound));
        _sinceCheck = 0;
    }

    // The ceiling of the deep world is higher than anyone looks.
    private bool IsCave(int x, int y, int z) => y < DeepMap.Plate || DistantCalls.IsCave(x, y, z, IsSolid, GroundAt);

    private bool? IsSolid(int x, int y, int z) =>
        world.Provider.GetChunkData(ChunkData.WorldToChunkCoord(x, y, z)) is null ? null : world.IsSolidForMovement(x, y, z);

    // Working out a whole column takes a moment, and a listener who stands still asks for the same one again.
    private int GroundAt(int x, int z)
    {
        if (_ground is not { } known || known.X != x || known.Z != z) _ground = known = (x, z, groundAt(x, z));
        return known.Height;
    }
}
