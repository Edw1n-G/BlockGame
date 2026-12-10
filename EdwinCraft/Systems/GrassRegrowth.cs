using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Grass grows back over bare dirt near the player (see <see cref="GrassSpread"/>), on the simulation tick. The blocks
/// come from the "dirt" and "grass" roles; without them nothing grows. <paramref name="halted"/> stops it (live Node Editor terrain).
/// </summary>
public sealed class GrassRegrowth(World world, BlockRegistry registry, Camera player, Func<bool> halted) : IGameSystem
{
    private readonly GrassSpread _spread = new();
    private readonly ushort _dirt = registry.GetRoleBlock(BlockRoles.Dirt), _grass = registry.GetRoleBlock(BlockRoles.Grass);

    public void Tick(double seconds)
    {
        if (halted() || _dirt == 0 || _grass == 0) return;
        _spread.Update((float)seconds, player.Position, world.GetBlockAt, (x, y, z, id) => world.SetBlock(x, y, z, id), _dirt, _grass);
    }
}
