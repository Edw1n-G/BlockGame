using EdwinCraft.Core.Rules;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Runs the world's own changes (<see cref="BlockRules.Tick"/>: grass regrowth) around the player on the simulation tick.
/// <paramref name="halted"/> stops it (live Node Editor terrain).
/// </summary>
public sealed class WorldRulesTick(BlockRules rules, Camera player, Func<bool> halted) : IGameFeature
{
    public static int Order => 250;
    public static bool Essential => true;

    public static IGameSystem? Create(GameWorld game) => new WorldRulesTick(game.Rules, game.Player.Camera, () => game.ShowsLiveTree);

    public void Tick(double seconds)
    {
        if (!halted()) rules.Tick(seconds, player.Position);
    }
}
