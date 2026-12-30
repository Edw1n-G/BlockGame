using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Rules;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Meshing;
using Silk.NET.Maths;

namespace EdwinCraft.Tests;

public sealed class SlabTests : IDisposable
{
    private static readonly ChunkCoord Origin = new(0, 0, 0, 0);
    private readonly EngineSession _session = new(new GameSettings());
    private readonly ushort _stone;
    private readonly Slab _slab, _wood;
    private readonly BlockRules _rules;

    public SlabTests()
    {
        var registry = _session.BlockRegistry;
        _stone = registry.GetRoleBlock(BlockRoles.Stone);
        _slab = registry.SlabOf(registry.GetBlockId("core:stone_slab"))!.Value;
        _wood = registry.SlabOf(registry.GetBlockId("core:wood_planks_slab"))!.Value;
        _rules = new BlockRules(_session.World, registry);
        // A stone floor below y = 1.
        var blocks = new ushort[ChunkData.BlockCount];
        for (int x = 0; x < 16; x++)
            for (int z = 0; z < 16; z++) blocks[ChunkData.ToIndex(x, 0, z)] = _stone;
        _session.ChunkProvider.Chunkdata[Origin] = new ChunkData(Origin, blocks);
    }

    private ushort At(int x, int y, int z) => _session.World.GetBlockAt(x, y, z);
    private void Set(int x, int y, int z, ushort block) => _session.World.SetBlock(x, y, z, block);

    private BlockResult Ray(Vector3 from, Vector3 to) =>
        _session.Raycaster.CastBlockRay(new(from.X, from.Y, from.Z), new Vector3D<float>(to.X - from.X, to.Y - from.Y, to.Z - from.Z), 10);

    private PlayerBody Body(float x, float y, float z) =>
        new(new Vector3(x, y, z), _session.World.IsSolidForMovement, _session.World.IsFluid, shapeAt: _session.World.ShapeAt);

    private static void Run(PlayerBody body, float seconds, Vector2 velocity = default, bool sneak = false)
    {
        for (float t = 0; t < seconds; t += 1 / 60f) body.Step(1 / 60f, velocity, false, sneak);
    }

    [Fact]
    public void ABlockFileWithASlabGetsBothHalves()
    {
        var registry = _session.BlockRegistry;
        Assert.Equal((_stone, BlockShape.LowerHalf), (_slab.Full, registry.ShapeOf(_slab.Bottom)));
        Assert.Equal((BlockShape.UpperHalf, "core:stone_slab_top"), (registry.ShapeOf(_slab.Top), registry.GetBlockName(_slab.Top)));
        Assert.Equal("Steinstufe", registry.GetDisplayName(_slab.Bottom));
        Assert.Equal(registry.GetHardness(_stone), registry.GetHardness(_slab.Top));
        Assert.Equal(registry.Get(_stone, BlockRegistry.Front), registry.Get(_slab.Bottom, BlockRegistry.Front));
        Assert.Null(registry.SlabOf(_stone));
        Assert.Equal(_slab.Bottom, _rules.ItemOf(_slab.Top));
    }

    [Fact]
    public void TheRayMeetsOnlyTheFilledHalf()
    {
        Set(8, 1, 8, _slab.Bottom);
        var above = Ray(new(8.5f, 4, 8.5f), new(8.5f, 0, 8.5f));
        Assert.Equal((new Vector3D<int>(8, 1, 8), new Vector3D<int>(0, 1, 0), 0.5f), (above.HitPosition, above.HitNormal, above.HitHeight));
        // Slanting in through the empty half and down onto the inner side.
        Assert.Equal((new Vector3D<int>(8, 1, 8), new Vector3D<int>(0, 1, 0)), Ray(new(6, 2.2f, 8.5f), new(8.5f, 1.5f, 8.5f)) is var slanted ? (slanted.HitPosition, slanted.HitNormal) : default);
        // Level through the empty half, and against the side of the other.
        Assert.False(Ray(new(4, 1.75f, 8.5f), new(12, 1.75f, 8.5f)).Hit);
        var side = Ray(new(4, 1.25f, 8.5f), new(12, 1.25f, 8.5f));
        Assert.Equal((new Vector3D<int>(8, 1, 8), new Vector3D<int>(-1, 0, 0)), (side.HitPosition, side.HitNormal));

        Set(8, 1, 8, _slab.Top);
        Assert.False(Ray(new(4, 1.25f, 8.5f), new(12, 1.25f, 8.5f)).Hit);
        Assert.Equal(new Vector3D<int>(0, -1, 0), Ray(new(8.5f, 1.1f, 8.5f), new(8.5f, 3, 8.5f)).HitNormal);
    }

    [Fact]
    public void AimingDecidesTheHalf_AndTwoHalvesMakeTheBlock()
    {
        // On the floor it lies; the second one fills the block up.
        Assert.Equal((8, 1, 8, _slab.Bottom), _rules.PlacementAt(Ray(new(8.5f, 4, 8.5f), new(8.5f, 0, 8.5f)), _slab.Bottom));
        Set(8, 1, 8, _slab.Bottom);
        var onTop = Ray(new(8.5f, 4, 8.5f), new(8.5f, 0, 8.5f));
        Assert.Equal((8, 1, 8, _stone), _rules.PlacementAt(onTop, _slab.Bottom));
        // Another kind goes into the cell above.
        Assert.Equal((8, 2, 8, _wood.Bottom), _rules.PlacementAt(onTop, _wood.Bottom));

        // Beside a wall the height decides.
        Set(8, 1, 8, _stone);
        var high = Ray(new(4, 1.75f, 8.5f), new(12, 1.75f, 8.5f));
        Assert.Equal((7, 1, 8, _slab.Top), _rules.PlacementAt(high, _slab.Bottom));
        Assert.Equal((7, 1, 8, _slab.Bottom), _rules.PlacementAt(Ray(new(4, 1.25f, 8.5f), new(12, 1.25f, 8.5f)), _slab.Bottom));
        // Past a lying slab to the wall behind it: its own kind fills the gap, nothing else goes there.
        Set(7, 1, 8, _slab.Bottom);
        Assert.Equal((7, 1, 8, _stone), _rules.PlacementAt(high, _slab.Bottom));
        Assert.Null(_rules.PlacementAt(high, _wood.Bottom));
        Assert.Null(_rules.PlacementAt(high, _stone));
    }

    [Fact]
    public void BodiesStandOnSlabsAndClimbThem()
    {
        for (int z = 0; z < 16; z++) { Set(6, 1, z, _slab.Bottom); Set(7, 1, z, _stone); Set(8, 1, z, _stone); Set(8, 2, z, _slab.Bottom); }
        var body = Body(6.5f, 3, 8.5f);
        Run(body, 1);
        Assert.True(body.OnGround);
        Assert.Equal(1.5f, body.Position.Y, 3);

        // From the floor up the slab, the block and the slab on the next one.
        body = Body(4.5f, 1, 8.5f);
        float highest = 0;
        for (int i = 0; i < 60; i++) { body.Step(1 / 60f, new Vector2(4, 0), false); highest = Math.Max(highest, body.Position.Y); }
        Assert.Equal(2.5f, highest, 3);

        // One and a half blocks are too high for a step.
        body = Body(12.5f, 1, 8.5f);
        Run(body, 1.5f, new Vector2(-4, 0));
        Assert.Equal(9 + PlayerBody.HalfWidth, body.Position.X, 3);
    }

    [Fact]
    public void AHangingSlabLeavesRoomBelow()
    {
        for (int z = 0; z < 16; z++) Set(8, 2, z, _slab.Top); // Open up to 2.5: 1.5 blocks over the floor, too low to walk under.
        var body = Body(6.5f, 1, 8.5f);
        Run(body, 1, new Vector2(4, 0));
        Assert.Equal(8 - PlayerBody.HalfWidth, body.Position.X, 3);
        for (int z = 0; z < 16; z++) { Set(8, 2, z, 0); Set(8, 3, z, _slab.Bottom); Set(9, 3, z, _slab.Top); }
        Run(body, 0.6f, new Vector2(4, 0));
        Assert.True(body.Position.X > 8.9f);
        // Jumping under the lying one stops at its lower side, under the hanging one half a block higher.
        body = Body(9.9f, 1, 8.5f);
        Run(body, 0.1f);
        float top = 0;
        for (int i = 0; i < 40; i++) { body.Step(1 / 60f, default, i == 0); top = Math.Max(top, body.Position.Y + PlayerBody.Height); }
        Assert.Equal(3.5f, top, 3);
    }

    [Fact]
    public void SneakingStopsAtTheEdgeOfASlab()
    {
        Set(8, 1, 8, _slab.Bottom);
        var body = Body(8.5f, 1.5f, 8.5f);
        Run(body, 0.1f);
        Run(body, 2, new Vector2(2, 0), sneak: true);
        Assert.Equal(1.5f, body.Position.Y, 3);
        Assert.InRange(body.Position.X, 9, 9 + PlayerBody.HalfWidth);
    }

    [Fact]
    public void AServerStandsPlayersOnSlabsLikeTheClient()
    {
        var terrain = new TerrainCollision(_session.TerrainGenerator, _session.BlockRegistry);
        int surface = terrain.SurfaceY(0, 0)!.Value;
        for (int x = -1; x <= 1; x++)
            for (int z = -1; z <= 1; z++) terrain.SetBlock(x, surface, z, _slab.Bottom);
        var simulation = new PlayerSimulation(terrain.IsSolid, terrain.IsFluid, 10, terrain.ShapeAt);
        var state = new PlayerSimState(new Vector3(0.5f, surface + 1, 0.5f), 0, false, 0, 0, true);
        for (int i = 0; i < 60; i++) state = simulation.Step(state, default, 0, walk: true);
        Assert.True(state.OnGround);
        Assert.Equal(surface + 0.5f, state.Feet.Y, 3);
    }

    // The faces of the cells above the floor: (x, y, z, face, half).
    private HashSet<(int X, int Y, int Z, int Face, int Half)> Faces()
    {
        using var mesher = new Lod0Mesher(Origin, _session.ChunkProvider.GetChunkData(Origin)!, _session.ChunkProvider, _session.BlockRegistry);
        var words = mesher.CpuFaces;
        var faces = new HashSet<(int, int, int, int, int)>();
        for (int i = 0; i < words.Length; i += 2)
            if (((words[i] >> 4) & 15) is var y and > 0 and < 8)
                faces.Add(((int)words[i] & 15, (int)y, (int)(words[i] >> 8) & 15, (int)(words[i] >> 12) & 7, (int)(words[i + 1] >> 12) & 3));
        return faces;
    }

    [Fact]
    public void TheMeshKeepsWhatASlabLeavesVisible()
    {
        Set(8, 1, 8, _slab.Bottom);
        // On the floor: a top and four sides, all of the lower half.
        Assert.Equal([0, 2, 3, 4, 5], Faces().Select(f => f.Face).Order());
        Assert.All(Faces(), f => Assert.Equal(1, f.Half));

        // Under a block there is still a gap: its lower side and the slab's upper one stay.
        Set(8, 2, 8, _stone);
        Assert.Contains((8, 1, 8, 0, 1), Faces());
        Assert.Contains((8, 2, 8, 1, 0), Faces());

        // Two of a kind above each other do not touch; side by side they do.
        Set(8, 2, 8, _slab.Bottom);
        Set(9, 1, 8, _slab.Bottom);
        var faces = Faces();
        Assert.Contains((8, 2, 8, 1, 1), faces);
        Assert.DoesNotContain((8, 1, 8, 5, 1), faces);
        Assert.DoesNotContain((9, 1, 8, 4, 1), faces);
    }

    [Fact]
    public void HalvesOfEarthGiveWayToWhatIsBuilt_AndGoWithTheGround()
    {
        var registry = _session.BlockRegistry;
        ushort grass = registry.GetRoleBlock(BlockRoles.Grass);
        var half = Enumerable.Range(1, registry.BlockCount - 1).Select(id => registry.SlabOf((ushort)id)).First(s => s is { } slab && slab.Full == grass)!.Value;
        Assert.True(registry.HasTag(half.Bottom, BlockRules.NaturalGroundTag));

        // A wall takes its place, aimed at from above or from the side, instead of standing half a block above the ground.
        Set(8, 0, 8, grass);
        Set(8, 1, 8, half.Bottom);
        Assert.Equal((8, 1, 8, _stone), _rules.PlacementAt(Ray(new(8.5f, 4, 8.5f), new(8.5f, 0, 8.5f)), _stone));
        Set(9, 1, 8, _stone);
        Assert.Equal((8, 1, 8, _stone), _rules.PlacementAt(Ray(new(7.5f, 1.8f, 8.5f), new(9.5f, 1.8f, 8.5f)), _stone));
        // Another half still makes the whole block.
        Assert.Equal((8, 1, 8, grass), _rules.PlacementAt(Ray(new(8.5f, 4, 8.5f), new(8.5f, 0, 8.5f)), half.Bottom));
        // Half a block of stone was laid by somebody and stays.
        Set(5, 1, 5, _slab.Bottom);
        Assert.Equal((5, 2, 5, _stone), _rules.PlacementAt(Ray(new(5.5f, 4, 5.5f), new(5.5f, 0, 5.5f)), _stone));

        Assert.Contains(_rules.Yield(8, 0, 8), item => item.Block == half.Bottom);
        _rules.Break(8, 0, 8);
        Assert.Equal(0, At(8, 1, 8));
        _rules.Break(5, 0, 5);
        Assert.Equal(_slab.Bottom, At(5, 1, 5));
    }

    public void Dispose() => _session.Dispose();
}
