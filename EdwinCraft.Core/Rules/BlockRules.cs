using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.PhysicsSystem;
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
    private readonly FluidFlow _flow;

    public BlockRules(World world, BlockRegistry registry)
    {
        _world = world;
        _registry = registry;
        _dirt = registry.GetRoleBlock(BlockRoles.Dirt);
        _grass = registry.GetRoleBlock(BlockRoles.Grass);
        _flow = new FluidFlow(registry, LoadedBlock, Set, registry.GetRoleBlock(BlockRoles.Stone));
    }

    /// <summary>
    /// Raised for every block a <see cref="Break"/> or <see cref="Place"/> changes (the block itself, grass turned to
    /// dirt, falling blocks, fluid that runs into the gap over the next ticks), with the new block; a client sends these to
    /// its server. Grass that grows back does not raise it: every side runs that itself.
    /// </summary>
    public event Action<int, int, int, ushort>? Changed;

    private void Set(int x, int y, int z, ushort block)
    {
        _world.SetBlock(x, y, z, block);
        Changed?.Invoke(x, y, z, block);
        if (block == 0) _flow.Open(x, y, z);
    }

    /// <summary>
    /// Breaks the block at (x, y, z): it becomes air, falling blocks above it (<c>"falls": true</c>) drop, and
    /// fluid next to it starts to run in (<see cref="FluidFlow"/>).
    /// Returns the broken block, 0 when there was only air.
    /// </summary>
    public ushort Break(int x, int y, int z)
    {
        ushort broken = _world.GetBlockAt(x, y, z);
        if (broken == 0) return 0;
        if (DoorAt(x, y, z) is { } door)
        {
            // Both halves go.
            for (int h = door.Height - 1; h >= 0; h--) Set(x, door.Y + h, z, 0);
            Settle(x, door.Y + door.Height, z);
            return broken;
        }
        Set(x, y, z, 0);
        Settle(x, y + 1, z);
        return broken;
    }

    /// <summary>Whether a broken block goes into a walking player's inventory (everything but fluids).</summary>
    public bool IsCollectable(ushort block) => block != 0 && !_registry.IsFluid(block);

    /// <summary>
    /// The form in which a player holds a block: for an open door the closed one, for a hanging slab the lying one, for stairs those
    /// with the plain name, for a burning furnace the cold one. An ore stays an ore, also when breaking it gives something else.
    /// </summary>
    public ushort ItemOf(ushort block) => _registry.SlabOf(block) is { } slab ? slab.Bottom : _registry.StairsOf(block) is { } stairs ? stairs.Item : _registry.IsDoor(block) && !_registry.IsSolid(block) ? _registry.OtherDoor(block) : _registry.GetGiven(block) is var given && _registry.CanStand(given) ? given : block;

    /// <summary>What a player gets for breaking a block: its <see cref="ItemOf"/>, or the material its file names (<see cref="BlockRegistry.GetGiven"/>), like the diamond in an ore.</summary>
    public ushort YieldOf(ushort block) => _registry.GetGiven(ItemOf(block));

    /// <summary>The door a block is part of, or null.</summary>
    public Door? DoorAt(int x, int y, int z) => Door.At(x, y, z, _world.GetBlockAt, _registry);

    /// <summary>Opens or closes the door a block is part of. Returns whether there was one.</summary>
    public bool UseDoor(int x, int y, int z)
    {
        if (DoorAt(x, y, z) is not { } door) return false;
        ushort other = _registry.OtherDoor(_world.GetBlockAt(x, door.Y, z));
        for (int h = 0; h < door.Height; h++) Set(x, door.Y + h, z, other);
        return true;
    }

    /// <summary>
    /// Where a player who aims at <paramref name="hit"/> puts <paramref name="block"/>, and what stands there then: outside
    /// the aimed face. A slab lies in the lower half or hangs in the upper one, whichever is aimed at, and makes a whole
    /// block with a half that is already there. Stairs lead up in the direction of <paramref name="facing"/>. Null when something else fills that cell: the ray to the aimed face can
    /// come past a slab or a door leaf, and for a tool, which stands nowhere.
    /// </summary>
    public (int X, int Y, int Z, ushort Block)? PlacementAt(in BlockResult hit, ushort block, Vector3 facing = default)
    {
        if (!_registry.CanStand(block)) return null;
        int x = hit.HitPosition.X, y = hit.HitPosition.Y, z = hit.HitPosition.Z;
        var slab = _registry.SlabOf(block);
        // On the inner side of a slab the gap is in the same cell.
        if (slab is { } on && hit.HitNormal.Y != 0 && _world.GetBlockAt(x, y, z) == (hit.HitNormal.Y > 0 ? on.Bottom : on.Top))
            return (x, y, z, on.Full);
        x += hit.HitNormal.X; y += hit.HitNormal.Y; z += hit.HitNormal.Z;
        ushort there = _world.GetBlockAt(x, y, z);
        bool free = there == 0 || _registry.IsFluid(there);
        if (slab is not { } own) return free ? (x, y, z, _registry.StairsOf(block)?.LeadingTo(facing) ?? block) : null;
        bool top = hit.HitNormal.Y < 0 || hit.HitNormal.Y == 0 && hit.HitHeight >= 0.5f;
        if (there == (top ? own.Bottom : own.Top)) return (x, y, z, own.Full);
        return free ? (x, y, z, top ? own.Top : own.Bottom) : null;
    }

    /// <summary>Whether <paramref name="block"/> fits at (x, y, z), which is free: a door needs the block above, too.</summary>
    public bool Fits(int x, int y, int z, ushort block) =>
        !_registry.IsDoor(block) || LoadedBlock(x, y + 1, z) is { } above && (above == 0 || _registry.IsFluid(above));

    /// <summary>
    /// Places <paramref name="block"/> at (x, y, z). Grass under an opaque block turns into dirt (transparent blocks such
    /// as water and leaves let it stay), and a falling block drops until something is under it. A fluid falls too, over the next ticks.
    /// </summary>
    public void Place(int x, int y, int z, ushort block)
    {
        Set(x, y, z, block);
        if (_registry.IsDoor(block)) Set(x, y + 1, z, block);
        if (!_registry.IsTransparent(block) && _grass != 0 && _dirt != 0 && _world.GetBlockAt(x, y - 1, z) == _grass)
            Set(x, y - 1, z, _dirt);
        Settle(x, y, z);
        if (_registry.IsFluid(block)) _flow.Placed(x, y, z);
    }

    /// <summary>
    /// Advances the rules that change the world by themselves, on the simulation tick: grass grows back over bare dirt
    /// near <paramref name="near"/> (see <see cref="GrassSpread"/>), and fluids flow on wherever a block changed. Returns how many blocks changed.
    /// </summary>
    public int Tick(double seconds, Vector3 near) =>
        _flow.Tick(seconds) + _grassSpread.Update((float)seconds, near, _world.GetBlockAt, (x, y, z, id) => _world.SetBlock(x, y, z, id), _dirt, _grass);

    private ushort? LoadedBlock(int x, int y, int z) =>
        _world.Provider.GetChunkData(ChunkData.WorldToChunkCoord(x, y, z)) == null ? null : _world.GetBlockAt(x, y, z);

    private void Settle(int x, int y, int z) =>
        FallingBlocks.Settle(x, y, z, (bx, by, bz) => _world.Provider.GetChunkData(ChunkData.WorldToChunkCoord(bx, by, bz)) == null ? null : _world.GetBlockAt(bx, by, bz),
            Set, _registry.Falls, _registry.IsFluid);
}
