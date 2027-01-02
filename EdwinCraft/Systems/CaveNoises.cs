using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;

namespace EdwinCraft.Systems;

/// <summary>Plays the <see cref="CaveScares"/> around the camera, dull where a wall is in between.</summary>
/// <param name="play">Takes the place, the sound and whether it is behind a wall.</param>
public sealed class CaveNoises(World world, BlockRegistry blocks, Func<Vector3> viewer, Func<bool> inCave, Action<Vector3, string, bool> play) : IGameFeature, ICaveSpace
{
    public static int Order => 281;

    public static IGameSystem? Create(GameWorld game) => game.Find<Ambience>() is { } ambience && game.Find<DistantSounds>() is { } around
        ? new CaveNoises(game.World, game.Registry, () => game.ViewPosition, () => around.InCave, ambience.PlayInTheDark) : null;

    private const int LightReach = 5;

    private readonly CaveScares _scares = new();

    public void Update(float seconds)
    {
        var eye = viewer();
        _scares.Update(seconds, inCave(), eye, this, (sound, place) => play(place, sound, CaveScares.IsBehindWall(place, eye, this)));
    }

    // Unloaded chunks count as solid for movement, so nothing stands where the cave is not known.
    public bool CanStand(int x, int y, int z) => IsWall(x, y - 1, z) && !world.IsSolidForMovement(x, y, z) &&
        !world.IsSolidForMovement(x, y + 1, z) && !world.IsFluid(x, y, z);

    public bool IsWall(int x, int y, int z) => world.GetBlockAt(x, y, z) is var block && block != 0 && blocks.IsSolid(block);

    public bool IsLit(int x, int y, int z)
    {
        for (int dy = -LightReach; dy <= LightReach; dy++)
        for (int dz = -LightReach; dz <= LightReach; dz++)
        for (int dx = -LightReach; dx <= LightReach; dx++)
            if (world.GetBlockAt(x + dx, y + dy, z + dz) is var block && block != 0 && blocks.GetLightEmission(block) > 0) return true;
        return false;
    }
}
