using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Core.Vegetation;
using EdwinCraft.Input;
using EdwinCraft.Player;
using EdwinCraft.Systems;
using Silk.NET.Input;
using Silk.NET.Maths;

namespace EdwinCraft.Tests;

public sealed class FoodTests : IDisposable
{
    private readonly EngineSession _session = new(new GameSettings());
    private readonly IDisposable _scope;
    private readonly ushort _apple, _stone;

    public FoodTests()
    {
        _scope = _session.Activate();
        _apple = _session.BlockRegistry.GetBlockId("core:apple");
        _stone = _session.BlockRegistry.GetBlockId("core:stone");
        // A stone floor below y = 1.
        var blocks = new ushort[ChunkData.BlockCount];
        for (int x = 0; x < 16; x++)
            for (int z = 0; z < 16; z++) blocks[ChunkData.ToIndex(x, 0, z)] = _stone;
        var origin = new ChunkCoord(0, 0, 0, 0);
        _session.ChunkProvider.Chunkdata[origin] = new ChunkData(origin, blocks);
    }

    private (PlayerCharacter Player, Action Click) Walker(float pitch)
    {
        var input = new InputManager();
        var mouse = new FakeMouse();
        input.InitializeDevices(new FakeKeyboard(), mouse);
        var player = new PlayerCharacter(new Vector3(8.5f, 2.7f, 8.5f), input, _session.World, _session.Physics);
        player.Camera.Rotate(0, pitch);
        player.ToggleWalkMode();
        player.SelectBlock("core:apple");
        player.Inventory.Add(_apple, 3);
        return (player, () => input.OnMouseClick(mouse, MouseButton.Right, Vector2.Zero));
    }

    [Theory]
    [InlineData(50)] // at the floor
    [InlineData(-89)] // into the sky
    public void AHurtPlayerEatsWhatTheyHold(float pitch)
    {
        var (player, click) = Walker(pitch);
        using var _ = player;
        int eaten = 0;
        player.Ate += block => { Assert.Equal(_apple, block); eaten++; };
        player.Health.TakeDamage(5);
        click();
        Assert.Equal((1, 2, PlayerHealth.Max - 1), (eaten, player.Inventory.Count(_apple), player.Health.Health));
        click(); // never above full health
        Assert.Equal((2, 1, PlayerHealth.Max), (eaten, player.Inventory.Count(_apple), player.Health.Health));
    }

    [Fact]
    public void AHealthyPlayerPutsFoodDownInstead()
    {
        var (player, click) = Walker(50);
        using var _ = player;
        Vector3? placed = null;
        player.Ate += _ => Assert.Fail("not hungry");
        player.BlockPlaced += (at, _) => placed = at;
        click();
        Assert.NotNull(placed);
        Assert.Equal(_apple, _session.World.GetBlockAt((int)placed.Value.X, (int)placed.Value.Y, (int)placed.Value.Z));
        Assert.Equal(2, player.Inventory.Count(_apple));
    }

    [Fact]
    public void AFruitIsASmallBoxOneWalksThrough()
    {
        var registry = _session.BlockRegistry;
        Assert.Equal(BlockShape.Small, registry.ShapeOf(_apple));
        _session.World.SetBlock(5, 1, 5, _apple);
        Assert.False(_session.World.IsSolidForMovement(5, 1, 5));

        BlockResult Look(float y) => _session.Raycaster.CastBlockRay(new(2, y, 5.5f), new Vector3D<float>(1, 0, 0), 5);
        Assert.True(Look(1.2f).Hit);
        Assert.False(Look(1.7f).Hit);

        var origin = new ChunkCoord(0, 0, 0, 0);
        using var mesher = new Lod0Mesher(origin, _session.ChunkProvider.GetChunkData(origin)!, _session.ChunkProvider, registry);
        var faces = mesher.CpuFaces.ToArray().Chunk(2).ToList();
        // The four sides and the top; the floor below it keeps its face.
        Assert.Equal(5, faces.Count(f => (f[1] >> 12 & 7) == 7));
        Assert.Equal(256, faces.Count(f => (f[0] >> 12 & 7) == BlockRegistry.Top && (f[1] >> 12 & 7) == 0));
    }

    [Fact]
    public void OnlyGrownTreesWithFruitGiveSome_AboutAsMuchAsTheirFileSays()
    {
        var bush = new TreeSpecies { Fruit = "core:berries", FruitPerHundredLeaves = 5 };
        int Pieces(TreeSpecies species, float maturity) =>
            Enumerable.Range(0, 1000).Sum(i => Trees.Fruits(species, new TreeCut(0.1f, 10, false, maturity), (uint)i * 7919));
        Assert.InRange(Pieces(bush, 1), 400, 600);
        Assert.Equal(0, Pieces(bush, 0.3f));
        Assert.Equal(0, Pieces(new TreeSpecies(), 1));
    }

    [Fact]
    public void EveryFruitOfAShippedTreeIsFood()
    {
        var fruits = TreeSpecies.LoadAll().Where(s => s.Fruit != "").ToList();
        Assert.NotEmpty(fruits);
        Assert.All(fruits, s => Assert.True(_session.BlockRegistry.TryGetBlockId(s.Fruit, out ushort id) && _session.BlockRegistry.GetFood(id) > 0, s.Name));
    }

    public void Dispose()
    {
        _scope.Dispose();
        _session.Dispose();
    }
}
