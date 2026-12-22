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
    public void OnlyGrownTreesBearFruit_AboutAsMuchAsTheirFileSays()
    {
        var oak = TreeSpecies.LoadAll().Single(s => s.Name == "oak");
        var grown = Enumerable.Range(1, 30).Select(seed => TreeSkeleton.Grow(oak, (uint)seed, 1)).ToList();
        float share = 100f * grown.Sum(t => t.Fruits.Count) / grown.Sum(t => t.Leaves.Count);
        Assert.InRange(share, oak.FruitPerHundredLeaves * 0.7f, oak.FruitPerHundredLeaves * 1.3f);
        Assert.Equal(grown[0].Fruits, TreeSkeleton.Grow(oak, 1, 1).Fruits);
        Assert.Empty(TreeSkeleton.Grow(oak, 1, 0.4f).Fruits);
    }

    [Fact]
    public void ACutBranchTakesExactlyItsOwnFruit()
    {
        var oak = TreeSpecies.LoadAll().Single(s => s.Name == "oak");
        var tree = Enumerable.Range(1, 30).Select(seed => (Seed: (uint)seed, Tree: TreeSkeleton.Grow(oak, (uint)seed, 1))).First(t => t.Tree.Fruits.Count > 3);
        int branch = tree.Tree.Fruits[0].Branch;
        int taken = tree.Tree.Subtree(branch).Fruits;
        Assert.InRange(taken, 1, tree.Tree.Fruits.Count);
        Assert.Equal(tree.Tree.Fruits.Count, tree.Tree.Subtree(0).Fruits);
        var rest = TreeSkeleton.Grow(oak, tree.Seed, 1, new HashSet<uint> { tree.Tree.Branches[branch].Key });
        Assert.Equal(tree.Tree.Fruits.Count - taken, rest.Fruits.Count);
    }

    [Fact]
    public void FruitIsDrawnUpClose_AndCostsLittle()
    {
        foreach (var species in TreeSpecies.LoadAll().Where(s => s.Fruit != ""))
        {
            var tree = Enumerable.Range(1, 30).Select(seed => TreeSkeleton.Grow(species, (uint)seed, 1)).First(t => t.Fruits.Count > 1);
            int Triangles(int detail)
            {
                List<TreeVertex> vertices = [];
                List<uint> indices = [];
                TreeMesher.Build([new TreeMeshInput(tree, Vector3.Zero, 0)], detail, vertices, indices);
                return indices.Count(i => vertices[(int)i].Layer == TreeTextures.FruitLayer) / 3;
            }
            Assert.Equal(tree.Fruits.Count * species.FruitPieces * (species.FruitPieces == 1 ? 20 : 10), Triangles(0));
            Assert.Equal(0, Triangles(3));
            Assert.True(Triangles(0) < TreeMesher.TriangleCount(tree, 0) / 4, species.Name);
        }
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
