using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>Water splashes up where the walking player falls in, and a hard landing raises pieces of the ground.</summary>
public sealed class ImpactEffects(PlayerCharacter player, World world, BlockRegistry registry, BlockParticles particles) : IGameFeature
{
    public static int Order => 100;

    public static IGameSystem? Create(GameWorld game) => new ImpactEffects(game.Player, game.World, game.Registry, game.Particles);

    private readonly ImpactDetector _impacts = new();

    public void Update(float seconds)
    {
        var impact = _impacts.Update(player.Body, out float strength);
        if (impact == Impact.None) return;
        var feet = player.Body!.Position;
        int x = (int)MathF.Floor(feet.X), z = (int)MathF.Floor(feet.Z);
        if (impact == Impact.Landing)
        {
            ushort ground = world.GetBlockAt(x, (int)MathF.Floor(feet.Y - 0.05f), z);
            // Standing on the edge of a block, the cell below the feet can be air.
            // The bottom texture, because pieces of the top would not show on it; grass throws up soil.
            if (ground != 0)
                particles.Burst(feet, registry.Get(ground, BlockDefinitionLoader.Bottom), 8 + (int)(20 * strength), 2f + 1.5f * strength, 2f + 2f * strength, wet: false);
            return;
        }
        // The feet are below the surface by now; look for it, but not up a whole waterfall.
        int y = (int)MathF.Floor(feet.Y + 0.4f), top = y + 4;
        while (y < top && world.IsFluid(x, y + 1, z)) y++;
        ushort fluid = world.GetBlockAt(x, y, z);
        if (fluid != 0)
            particles.Burst(new Vector3(feet.X, y + 1, feet.Z), registry.Get(fluid, BlockDefinitionLoader.Top), 14 + (int)(40 * strength), 1.5f + 2f * strength, 4f + 4f * strength, wet: true);
    }
}
