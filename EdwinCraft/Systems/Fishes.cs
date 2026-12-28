using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.Passes;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>Schools of fish in seas and lakes (<see cref="FishSchools"/>). Only a visual, so it runs per frame around the viewer.</summary>
public sealed class Fishes : IGameFeature
{
    public static int Order => 190;

    public static IGameSystem? Create(GameWorld game) => new Fishes(game.World, game.Registry, game.Renderer, game.Player, () => game.ViewPosition);

    private readonly World _world;
    private readonly Func<Vector3> _viewer;
    private readonly ushort _water;
    private readonly FishSchools _schools = new();

    public Fishes(World world, BlockRegistry registry, Renderer renderer, PlayerCharacter player, Func<Vector3> viewer)
    {
        _world = world;
        _viewer = viewer;
        _water = registry.GetRoleBlock(BlockRoles.Water);
        renderer.AddPass(new FishPass(renderer.Gpu, _schools));
        player.Wrapped += _schools.Shift;
    }

    /// <summary>Whether any fish is within <paramref name="distance"/> of a place.</summary>
    public bool Near(Vector3 place, float distance)
    {
        foreach (ref readonly var fish in _schools.Fishes)
            if (Vector3.DistanceSquared(fish.Position, place) < distance * distance) return true;
        return false;
    }

    public void Update(float seconds)
    {
        // Not World.IsFluid: lava is a fluid too.
        if (_water != 0) _schools.Update(seconds, _viewer(), IsWater);
    }

    private bool IsWater(int x, int y, int z) => _world.GetBlockAt(x, y, z) == _water;
}
