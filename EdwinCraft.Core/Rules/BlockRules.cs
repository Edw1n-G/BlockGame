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
    private readonly ushort _dirt, _grass, _field;
    private readonly Random _random = new();
    private readonly GrassSpread _grassSpread = new();
    private readonly FluidFlow _flow;

    public BlockRules(World world, BlockRegistry registry)
    {
        _world = world;
        _registry = registry;
        _dirt = registry.GetRoleBlock(BlockRoles.Dirt);
        _grass = registry.GetRoleBlock(BlockRoles.Grass);
        _field = registry.GetRoleBlock(BlockRoles.Field);
        _flow = new FluidFlow(registry, LoadedBlock, Set, registry.GetRoleBlock(BlockRoles.Stone));
    }

    /// <summary>The blocks these rules are about.</summary>
    public BlockRegistry Registry => _registry;

    /// <summary>
    /// Raised for every block a <see cref="Break"/> or <see cref="Place"/> changes (the block itself, grass turned to
    /// dirt, falling blocks, fluid that runs into the gap over the next ticks), with the new block; a client sends these to
    /// its server. Grass that grows back does not raise it: every side runs that itself.
    /// </summary>
    public event Action<int, int, int, ushort>? Changed;

    /// <summary>
    /// Whether fluids run into gaps made here. Off while a server runs them: it goes on when the player who dug walks away
    /// or leaves, and two players at one gap do not both let the water in.
    /// </summary>
    public bool FluidsFlow { get; set; } = true;

    /// <summary>Between these heights blocks can be broken and placed; everywhere in a world without limits.</summary>
    public int LowestY { get; set; } = int.MinValue;
    public int HighestY { get; set; } = int.MaxValue;

    /// <summary>Whether a block at this height can be broken at all, by whomever.</summary>
    public bool CanBreak(int y) => y >= LowestY && y <= HighestY;

    private void Set(int x, int y, int z, ushort block)
    {
        _world.SetBlock(x, y, z, block);
        Changed?.Invoke(x, y, z, block);
        if (block == 0 && FluidsFlow) _flow.Open(x, y, z);
        // What was fixed to the block falls off with it.
        if (block == 0)
            foreach (var (fx, fy, fz) in FixedTo(x, y, z)) Set(fx, fy, fz, 0);
    }

    /// <summary>The torches and the like (<see cref="Mount"/>) around a cell that hold on to the block in it.</summary>
    private List<(int X, int Y, int Z)> FixedTo(int x, int y, int z)
    {
        var found = new List<(int, int, int)>();
        foreach (var (dx, dy, dz) in Around)
            if (_world.GetBlockAt(x + dx, y + dy, z + dz) is var beside && _registry.MountOf(beside) is { } mount && mount.HolderOf(beside) == (-dx, -dy, -dz))
                found.Add((x + dx, y + dy, z + dz));
        return found;
    }

    private static readonly (int X, int Y, int Z)[] Around = [(0, 1, 0), (0, -1, 0), (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1)];

    /// <summary>
    /// Breaks the block at (x, y, z): it becomes air, falling blocks above it (<c>"falls": true</c>) drop, and
    /// fluid next to it starts to run in (<see cref="FluidFlow"/>).
    /// Returns the broken block, 0 when there was only air.
    /// </summary>
    public ushort Break(int x, int y, int z)
    {
        ushort broken = _world.GetBlockAt(x, y, z);
        if (broken == 0 || !CanBreak(y)) return 0;
        if (DoorAt(x, y, z) is { } door)
        {
            // Both halves go.
            for (int h = door.Height - 1; h >= 0; h--) Set(x, door.Y + h, z, 0);
            Settle(x, door.Y + door.Height, z);
            return broken;
        }
        Set(x, y, z, 0);
        // A plant goes with its field, and half a block of earth with the ground it lies on.
        if (_world.GetBlockAt(x, y + 1, z) is var above && (_registry.SeedOf(above) != 0 || IsGroundHalf(above))) Set(x, y + 1, z, 0);
        Settle(x, y + 1, z);
        return broken;
    }

    /// <summary>Whether a broken block goes into a walking player's inventory (everything but fluids).</summary>
    public bool IsCollectable(ushort block) => block != 0 && !_registry.IsFluid(block);

    /// <summary>
    /// What a walking player gets for breaking the block at (x, y, z), to be asked before <see cref="Break"/>: what its file's
    /// <c>drops</c> say or one of the block itself (<see cref="YieldOf"/>), and the same for a plant or half a block of earth on it and what is fixed to it.
    /// </summary>
    public IReadOnlyList<(ushort Block, int Count)> Yield(int x, int y, int z)
    {
        var gained = new List<(ushort, int)>();
        Collect(_world.GetBlockAt(x, y, z));
        if (_world.GetBlockAt(x, y + 1, z) is var above && (_registry.SeedOf(above) != 0 || IsGroundHalf(above))) Collect(above);
        foreach (var (fx, fy, fz) in FixedTo(x, y, z)) Collect(_world.GetBlockAt(fx, fy, fz));
        return gained;

        void Collect(ushort block)
        {
            if (!IsCollectable(block)) return;
            if (_registry.DropsOf(block) is not { } drops) { gained.Add((YieldOf(block), 1)); return; }
            foreach (var drop in drops)
                if (_random.NextSingle() < drop.Chance) gained.Add((drop.Block, _random.Next(drop.Count) + 1));
        }
    }

    /// <summary>
    /// Whether <paramref name="item"/> used on the aimed block starts something there: a plant on top of a field, or cooking on
    /// a stove. Then it is not eaten.
    /// </summary>
    public bool StartsOn(in BlockResult hit, ushort item) =>
        hit.Hit && (Cooks(hit, item) || hit.HitNormal.Y > 0 && ChangesOn(hit, _registry.PlantOf(item)));

    // Whichever side of a stove one aims at, food goes on top of it.
    private bool Cooks(in BlockResult hit, ushort item) =>
        CooksOn(hit, item) && _world.GetBlockAt(hit.HitPosition.X, hit.HitPosition.Y + 1, hit.HitPosition.Z) == 0;

    /// <summary>
    /// Uses the block at (x, y, z) with <paramref name="held"/> in the hand (<see cref="BlockGift"/>), like a full hive with a
    /// jug. Returns what the player gets for it, or 0.
    /// </summary>
    public ushort Harvest(int x, int y, int z, ushort held)
    {
        if (held == 0 || _registry.GiftOf(_world.GetBlockAt(x, y, z)) is not { } gift || gift.Into != held) return 0;
        Set(x, y, z, gift.Leaves);
        return gift.Block;
    }

    /// <summary>Tag of what food gets done on.</summary>
    public const string HeatTag = "tag:heat";

    private bool ChangesOn(in BlockResult hit, ushort item) => _registry.SlowChangeOf(item) is { } change
        && _registry.HasTag(_world.GetBlockAt(hit.HitPosition.X, hit.HitPosition.Y, hit.HitPosition.Z), change.Over);

    private bool CooksOn(in BlockResult hit, ushort item) => _registry.SlowChangeOf(item) is { Over: HeatTag } && ChangesOn(hit, item);

    // Seeds grow on tilled soil and on what becomes that when they are sown.
    private bool IsSoil(ushort block) => _field != 0 && block != 0 && (block == _dirt || block == _grass || _registry.HasTag(block, FieldTag));

    /// <summary>Tag of the blocks one can sow on without tilling them.</summary>
    public const string FieldTag = "tag:field";

    /// <summary>
    /// The form in which a player holds a block: for an open door the closed one, for a hanging slab the lying one, for stairs those
    /// with the plain name, for a torch on a wall the standing one, for a plant its seeds, for a burning furnace the cold one. An ore stays an ore, also when breaking it gives something else.
    /// </summary>
    public ushort ItemOf(ushort block) => _registry.SeedOf(block) is var seed and not 0 ? seed : _registry.SlabOf(block) is { } slab ? slab.Bottom : _registry.StairsOf(block) is { } stairs ? stairs.Item : _registry.MountOf(block) is { } mount ? mount.Standing : _registry.IsDoor(block) && !_registry.IsSolid(block) ? _registry.OtherDoor(block) : _registry.GetGiven(block) is var given && _registry.CanStand(given) ? given : block;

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

    /// <summary>Tag of the blocks whose lower half, as it lies on the slopes of a planet, gives way to what is built there and goes with the ground below.</summary>
    public const string NaturalGroundTag = "tag:natural_ground";

    private bool IsGroundHalf(ushort block) => _registry.SlabOf(block) is { } slab && slab.Bottom == block && _registry.HasTag(block, NaturalGroundTag);

    /// <summary>
    /// Where a player who aims at <paramref name="hit"/> puts <paramref name="block"/>, and what stands there then: outside
    /// the aimed face. A slab lies in the lower half or hangs in the upper one, whichever is aimed at, and makes a whole
    /// block with a half that is already there. Stairs lead up in the direction of <paramref name="facing"/>. A torch holds on to the aimed face,
    /// or to what else is around when that is too small for it (<see cref="Mount"/>), and stands nowhere without. Null when something else fills that cell: the ray to the aimed face can
    /// come past a slab or a door leaf, and for a tool, which stands nowhere. The lower half of natural ground
    /// (<see cref="NaturalGroundTag"/>) counts as free, or walls on a slope would stand half a block above the ground.
    /// </summary>
    public (int X, int Y, int Z, ushort Block)? PlacementAt(in BlockResult hit, ushort block, Vector3 facing = default)
    {
        if (!_registry.CanStand(block) || hit.HitPosition.Y + Math.Max(0, hit.HitNormal.Y) > HighestY) return null;
        int x = hit.HitPosition.X, y = hit.HitPosition.Y, z = hit.HitPosition.Z;
        // With something on the stove already, holding on must not put the next piece on the floor before it.
        if (CooksOn(hit, block)) return Cooks(hit, block) ? (x, y + 1, z, block) : null;
        // Nor a heap of seeds beside the plant that was just sown.
        if (_registry.PlantOf(block) != 0 && _registry.SeedOf(_world.GetBlockAt(x, y, z)) != 0) return null;
        var slab = _registry.SlabOf(block);
        // On the inner side of a slab the gap is in the same cell.
        if (slab is { } on && hit.HitNormal.Y != 0 && _world.GetBlockAt(x, y, z) == (hit.HitNormal.Y > 0 ? on.Bottom : on.Top))
            return (x, y, z, on.Full);
        if (hit.HitNormal.Y <= 0 || !IsGroundHalf(_world.GetBlockAt(x, y, z)))
        {
            x += hit.HitNormal.X; y += hit.HitNormal.Y; z += hit.HitNormal.Z;
        }
        ushort there = _world.GetBlockAt(x, y, z);
        bool top = hit.HitNormal.Y < 0 || hit.HitNormal.Y == 0 && hit.HitHeight >= 0.5f;
        // Another half of the same kind still fills it up.
        if (IsGroundHalf(there) && slab?.Bottom != there) there = 0;
        bool free = there == 0 || _registry.IsFluid(there);
        // Seeds become a plant on soil; anywhere else they are a small heap.
        if (_registry.PlantOf(block) is var plant and not 0 && hit.HitNormal.Y > 0 && there == 0 && IsSoil(_world.GetBlockAt(x, y - 1, z))) return (x, y, z, plant);
        if (_registry.MountOf(block) is { } mount)
        {
            if (!free) return null;
            bool Holds(int dx, int dy, int dz) => _registry.Holds(_world.GetBlockAt(x + dx, y + dy, z + dz), -dx, -dy, -dz);
            var (hx, hy, hz) = (-hit.HitNormal.X, -hit.HitNormal.Y, -hit.HitNormal.Z);
            ushort aimed = Holds(hx, hy, hz) ? mount.HeldFrom(hx, hy, hz) : (ushort)0;
            return (aimed != 0 ? aimed : mount.Best(Holds)) is var held and not 0 ? (x, y, z, held) : null;
        }
        if (slab is not { } own) return free ? (x, y, z, _registry.StairsOf(block)?.LeadingTo(facing) ?? block) : null;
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
        if (_registry.SeedOf(block) != 0 && _world.GetBlockAt(x, y - 1, z) is var soil && (soil == _dirt || soil == _grass) && _field != 0)
            Set(x, y - 1, z, _field);
        if (!_registry.IsTransparent(block) && _grass != 0 && _dirt != 0 && _world.GetBlockAt(x, y - 1, z) == _grass)
            Set(x, y - 1, z, _dirt);
        Settle(x, y, z);
        if (_registry.IsFluid(block) && FluidsFlow) _flow.Placed(x, y, z);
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
