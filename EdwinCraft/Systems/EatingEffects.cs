using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>Crumbs fall down before the player's mouth with every bite.</summary>
public sealed class EatingEffects : IGameFeature
{
    public static int Order => 110;

    public static IGameSystem? Create(GameWorld game) => new EatingEffects(game.Player, game.Registry, game.Particles);

    /// <summary>Crumbs start this far ahead of the eyes: nearer ones would fill the picture.</summary>
    private const float Ahead = 0.75f, Below = 0.15f;

    public EatingEffects(PlayerCharacter player, BlockRegistry registry, BlockParticles particles) =>
        player.Ate += food => particles.Burst(player.Camera.Position + player.Camera.Front * Ahead - Vector3.UnitY * Below,
            registry.Get(food, BlockDefinitionLoader.Front), count: 14, outward: 0.6f, up: 1.6f, wet: false, smaller: 0.6f);
}
