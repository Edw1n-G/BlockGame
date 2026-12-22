using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using System.Numerics;

namespace EdwinCraft.Core.Rules;

/// <summary>
/// The world's block rules: what happens when a block is broken or placed, and how the world changes by itself over
/// time. Everything that changes blocks goes through here (the local player today, a server's action handler later),
/// so a client and a server apply the same rules. Main thread only, like <see cref="World"/>.
/// Blocks come from <see cref="BlockRegistry"/> properties and roles, never from names in code.
/// </summary>
public sealed class BlockRules
{
    private readonly World _world;
    private readonly BlockRegistry _registry;
    private readonly ushort _dirt, _grass;
    private readonly GrassSpread _grassSpread = new();

    public BlockRules(World world, BlockRegistry registry)
    {
        _world = world;
        _registry = registry;
        _dirt = registry.GetRoleBlock(BlockRoles.Dirt);
        _grass = registry.GetRoleBlock(BlockRoles.Grass);
    }

    /// <summary>
    /// Raised for every block a <see cref="Break"/> or <see cref="Place"/> changes (the block itself, grass turned to
    /// dirt, falling blocks), with the new block; a client sends these to its server. The world's own changes
    /// (<see cref="Tick"/>) do not raise it: every side runs those itself.
    /// </summary>
    public event Action<int, int, int, ushort>? Changed;

    private void Set(int x, int y, int z, ushort block)
    {
        _world.SetBlock(x, y, z, block);
        Changed?.Invoke(x, y, z, block);
    }

    /// <summary>
    /// Breaks the block at (x, y, z): it becomes air, and falling blocks above it (<c>"falls": true</c>) drop.
    /// Returns the broken block, 0 when there was only air.
    /// </summary>
    public ushort Break(int x, int y, int z)
    {
        ushort broken = _world.GetBlockAt(x, y, z);
        if (broken == 0) return 0;
        Set(x, y, z, 0);
        Settle(x, y + 1, z);
        return broken;
    }

    /// <summary>Whether a broken block goes into a walking player's inventory (everything but fluids).</summary>
    public bool IsCollectable(ushort block) => block != 0 && !_registry.IsFluid(block);

    /// <summary>
    /// Places <paramref name="block"/> at (x, y, z). Grass under an opaque block turns into dirt (transparent blocks such
    /// as water and leaves let it stay), and a falling block drops until something is under it.
    /// </summary>
    public void Place(int x, int y, int z, ushort block)
    {
        Set(x, y, z, block);
        if (!_registry.IsTransparent(block) && _grass != 0 && _dirt != 0 && _world.GetBlockAt(x, y - 1, z) == _grass)
            Set(x, y - 1, z, _dirt);
        Settle(x, y, z);
    }

    /// <summary>
    /// Advances the rules that change the world by themselves, on the simulation tick: grass grows back over bare dirt
    /// near <paramref name="near"/> (see <see cref="GrassSpread"/>). Returns how many blocks changed.
    /// </summary>
    public int Tick(double seconds, Vector3 near) =>
        _grassSpread.Update((float)seconds, near, _world.GetBlockAt, (x, y, z, id) => _world.SetBlock(x, y, z, id), _dirt, _grass);

    private void Settle(int x, int y, int z) =>
        FallingBlocks.Settle(x, y, z, (bx, by, bz) => _world.Provider.GetChunkData(ChunkData.WorldToChunkCoord(bx, by, bz)) == null ? null : _world.GetBlockAt(bx, by, bz),
            Set, _registry.Falls, _registry.IsFluid);
}
