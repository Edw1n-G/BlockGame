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
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Input;
using EdwinCraft.Networking;
using EdwinCraft.Player;
using EdwinCraft.Server;
using Silk.NET.Input;
using Silk.NET.Maths;

namespace EdwinCraft.Tests;

public sealed class FarmingTests : IDisposable
{
    private readonly EngineSession _session = new(new GameSettings());
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("farming-");
    private World World => _session.World;
    private BlockRegistry Registry => _session.BlockRegistry;
    private ushort Id(string name) => Registry.GetBlockId("core:" + name);

    public FarmingTests()
    {
        // A dirt floor below y = 1.
        var blocks = new ushort[ChunkData.BlockCount];
        for (int x = 0; x < 16; x++)
            for (int z = 0; z < 16; z++) blocks[ChunkData.ToIndex(x, 0, z)] = Id("dirt");
        var origin = new ChunkCoord(0, 0, 0, 0);
        _session.ChunkProvider.Chunkdata[origin] = new ChunkData(origin, blocks);
    }

    private bool _loaded = true;

    private SlowChanges Changes()
    {
        var changes = new SlowChanges(Registry, (x, y, z) => _loaded && y is >= 0 and < 16 && x is >= 0 and < 16 && z is >= 0 and < 16 ? World.GetBlockAt(x, y, z) : null,
            (x, y, z, block) => World.SetBlock(x, y, z, block));
        return changes;
    }

    private static void Run(SlowChanges changes, double seconds)
    {
        for (double t = 0; t < seconds; t += 0.5) changes.Tick(0.5);
    }

    private BlockResult Down(int x, int z) => _session.Raycaster.CastBlockRay(new(x + 0.5f, 4, z + 0.5f), new Vector3D<float>(0, -1, 0), 6);

    private void Sow(BlockRules rules, int x, int z, string seeds = "wheat_seeds")
    {
        var (px, py, pz, plant) = rules.PlacementAt(Down(x, z), Id(seeds))!.Value;
        rules.Place(px, py, pz, plant);
    }

    [Fact]
    public void SeedsTillTheSoilAndStandAsAPlant_ElsewhereTheyAreAHeap()
    {
        var rules = new BlockRules(World, Registry);
        Sow(rules, 3, 3);
        Assert.Equal((Id("field"), Id("wheat_sprouts")), (World.GetBlockAt(3, 0, 3), World.GetBlockAt(3, 1, 3)));
        World.SetBlock(5, 0, 5, Id("stone"));
        Assert.Equal(Id("wheat_seeds"), rules.PlacementAt(Down(5, 5), Id("wheat_seeds"))!.Value.Block);
        Assert.Equal(Id("wheat_seeds"), rules.ItemOf(Id("wheat_green")));
        // Aiming at a plant: holding the button on after sowing puts nothing beside it.
        Assert.Null(rules.PlacementAt(Down(3, 3), Id("wheat_seeds")));
    }

    [Fact]
    public void WheatGrowsInStages_TwiceAsFastNearWater()
    {
        var rules = new BlockRules(World, Registry);
        var changes = Changes();
        rules.Changed += changes.Notice;
        World.SetBlock(12, 0, 12, Id("water"));
        Sow(rules, 12, 8);
        Sow(rules, 2, 2);
        Run(changes, 2);
        Assert.Equal((Id("wet_field"), Id("field")), (World.GetBlockAt(12, 0, 8), World.GetBlockAt(2, 0, 2)));

        float whole = 0;
        for (ushort stage = Id("wheat_sprouts"); Registry.SlowChangeOf(stage) is { } next; stage = next.Into) whole += next.Seconds;
        Run(changes, whole * 1.25 / 2);
        Assert.Equal(Id("wheat_ripe"), World.GetBlockAt(12, 1, 8));
        Assert.NotEqual(Id("wheat_ripe"), World.GetBlockAt(2, 1, 2));
        Run(changes, whole * 1.25 / 2);
        Assert.Equal(Id("wheat_ripe"), World.GetBlockAt(2, 1, 2));
        Assert.Equal(0, changes.Count); // nothing left to look at
    }

    [Fact]
    public void AHeapOfLeavesRotsToCompost_OnWhichPlantsGrowFaster()
    {
        var rules = new BlockRules(World, Registry);
        var changes = Changes();
        rules.Changed += changes.Notice;
        World.SetBlock(12, 0, 12, Id("water"));
        rules.Place(2, 1, 2, Id("compost_heap"));
        rules.Place(12, 1, 9, Id("compost_heap"));
        Run(changes, 180 * 1.25 + 2);
        Assert.Equal((Id("compost"), Id("compost")), (World.GetBlockAt(2, 1, 2), World.GetBlockAt(12, 1, 9)));

        World.SetBlock(12, 0, 9, Id("compost"));
        World.SetBlock(12, 1, 9, 0);
        var above = _session.Raycaster.CastBlockRay(new(2.5f, 4, 2.5f), new Vector3D<float>(0, -1, 0), 6);
        Assert.Equal((2, 2, 2, Id("wheat_sprouts")), rules.PlacementAt(above, Id("wheat_seeds")));
        rules.Place(2, 2, 2, Id("wheat_sprouts"));
        Sow(rules, 12, 9);
        Run(changes, 2);
        Assert.Equal((Id("compost"), Id("wet_compost")), (World.GetBlockAt(2, 1, 2), World.GetBlockAt(12, 0, 9)));
        Assert.True(Registry.GetPace(Id("wet_compost")) > Registry.GetPace(Id("wet_field")));
        Assert.True(Registry.GetPace(Id("compost")) > Registry.GetPace(Id("field")));
        Assert.Equal(Id("compost"), Assert.Single(rules.Yield(12, 0, 9), f => f.Block == Id("compost")).Block);
    }

    [Fact]
    public void AFieldOutOfSightCatchesUp_AlsoAfterSaving()
    {
        var rules = new BlockRules(World, Registry);
        var changes = Changes();
        rules.Changed += changes.Notice;
        Sow(rules, 4, 4);
        Run(changes, 2);
        _loaded = false;
        Run(changes, 2000);
        Assert.Equal(Id("wheat_sprouts"), World.GetBlockAt(4, 1, 4));

        string file = Path.Combine(_folder.FullName, SlowChangeStore.FileName);
        SlowChangeStore.Save(file, changes);
        var reopened = Changes();
        SlowChangeStore.Load(file, reopened);
        _loaded = true;
        Run(reopened, 2);
        Assert.Equal(Id("wheat_ripe"), World.GetBlockAt(4, 1, 4));
        File.WriteAllText(file, "{ broken");
        Assert.Throws<InvalidDataException>(() => SlowChangeStore.Load(file, Changes()));
    }

    [Fact]
    public void WhatIsTakenAwayStopsGrowing()
    {
        var rules = new BlockRules(World, Registry);
        var changes = Changes();
        rules.Changed += changes.Notice;
        Sow(rules, 4, 4);
        rules.Break(4, 0, 4);
        Assert.Equal((0, 0, 0), (World.GetBlockAt(4, 0, 4), World.GetBlockAt(4, 1, 4), changes.Count));
        Run(changes, 5);
        Assert.Equal(0, World.GetBlockAt(4, 1, 4));
    }

    [Fact]
    public void ManyPlantsAllGetTheirTurn()
    {
        var changes = Changes();
        for (int x = 0; x < 16; x++)
            for (int z = 0; z < 16; z++)
            {
                World.SetBlock(x, 0, z, Id("field"));
                World.SetBlock(x, 1, z, Id("wheat_sprouts"));
                changes.Notice(x, 1, z, Id("wheat_sprouts"));
                changes.Notice(x, 1, z, Id("wheat_sprouts")); // twice is once
            }
        Assert.Equal(256, changes.Count);
        Run(changes, 1500);
        Assert.All(Enumerable.Range(0, 256), i => Assert.Equal(Id("wheat_ripe"), World.GetBlockAt(i / 16, 1, i % 16)));
    }

    [Fact]
    public void HarvestGivesWheatAndAtLeastTheSeedBack()
    {
        var input = new InputManager();
        var mouse = new FakeMouse();
        input.InitializeDevices(new FakeKeyboard(), mouse);
        using var player = new PlayerCharacter(new Vector3(8.5f, 2.7f, 8.5f), input, World, _session.Physics, _session.Rules);
        player.Camera.Rotate(0, 60);
        player.ToggleWalkMode();
        player.SelectBlock("core:wheat_seeds");
        player.Inventory.Add(Id("wheat_seeds"), 1);
        input.OnMouseDown(mouse, MouseButton.Right);
        Assert.Equal(0, player.Inventory.Count(Id("wheat_seeds")));
        var (x, z) = (from i in Enumerable.Range(0, 256) where World.GetBlockAt(i / 16, 1, i % 16) != 0 select (i / 16, i % 16)).Single();
        World.SetBlock(x, 1, z, Id("wheat_ripe"));
        for (int i = 0; i < 20; i++) player.UpdateMining(0.1, held: true);
        Assert.InRange(player.Inventory.Count(Id("wheat")), 1, 2);
        Assert.InRange(player.Inventory.Count(Id("wheat_seeds")), 1, 3);
        Assert.Equal(0, player.Inventory.Count(Id("wheat_ripe")));
    }

    [Theory]
    [InlineData("dough", "bread")]
    [InlineData("apple", "baked_apple")]
    [InlineData("potato", "baked_potato")]
    [InlineData("raw_apple_pie", "apple_pie")]
    [InlineData("raw_berry_pie", "berry_pie")]
    [InlineData("raw_stew", "stew")]
    [InlineData("batter", "pancakes")]
    [InlineData("egg", "fried_egg")]
    [InlineData("fish", "cooked_fish")]
    [InlineData("raw_honey_cake", "honey_cake")]
    public void FoodGetsDoneOnAStove_NotBesideIt(string raw, string done)
    {
        var rules = new BlockRules(World, Registry);
        var changes = Changes();
        rules.Changed += changes.Notice;
        World.SetBlock(4, 1, 4, Id("stove"));
        // From the side it goes on top, too.
        var side = _session.Raycaster.CastBlockRay(new(1.5f, 1.5f, 4.5f), new Vector3D<float>(1, 0, 0), 6);
        Assert.Equal((4, 2, 4, Id(raw)), rules.PlacementAt(side, Id(raw)));
        rules.Place(4, 2, 4, Id(raw));
        Assert.Null(rules.PlacementAt(side, Id(raw)));
        rules.Place(6, 1, 6, Id(raw));
        Run(changes, 50);
        Assert.Equal((Id(done), Id(raw)), (World.GetBlockAt(4, 2, 4), World.GetBlockAt(6, 1, 6)));
        Assert.True(Registry.GetFood(Id(done)) > Registry.GetFood(Id(raw)));
    }

    [Fact]
    public void AHurtPlayerCooksInsteadOfEating_WhenAimingAtAStove()
    {
        var input = new InputManager();
        var mouse = new FakeMouse();
        input.InitializeDevices(new FakeKeyboard(), mouse);
        using var player = new PlayerCharacter(new Vector3(8.5f, 2.7f, 8.5f), input, World, _session.Physics, _session.Rules);
        player.Camera.Rotate(0, 60);
        player.ToggleWalkMode();
        player.SelectBlock("core:apple");
        player.Inventory.Add(Id("apple"), 2);
        player.Health.TakeDamage(10);
        var aim = player.AimRay().HitPosition;
        World.SetBlock(aim.X, aim.Y, aim.Z, Id("stove"));
        input.OnMouseDown(mouse, MouseButton.Right);
        Assert.Equal((Id("apple"), 10f), (World.GetBlockAt(aim.X, aim.Y + 1, aim.Z), player.Health.Health));
        World.SetBlock(aim.X, aim.Y + 1, aim.Z, 0);
        World.SetBlock(aim.X, aim.Y, aim.Z, Id("dirt"));
        input.OnMouseDown(mouse, MouseButton.Right);
        Assert.Equal(14f, player.Health.Health);
    }

    [Theory]
    [InlineData("potato", 4)]
    [InlineData("carrot", 3)]
    public void SomeVegetablesAreTheirOwnSeed(string vegetable, int most)
    {
        var rules = new BlockRules(World, Registry);
        var changes = Changes();
        rules.Changed += changes.Notice;
        Sow(rules, 4, 4, vegetable);
        Assert.Equal(Id(vegetable + "_sprouts"), World.GetBlockAt(4, 1, 4));
        Run(changes, 650);
        Assert.Equal(Id(vegetable + "_ripe"), World.GetBlockAt(4, 1, 4));
        var found = Enumerable.Range(0, 100).Select(_ => Assert.Single(rules.Yield(4, 1, 4))).ToList();
        Assert.All(found, f => Assert.Equal(Id(vegetable), f.Block));
        Assert.Equal((1, most), (found.Min(f => f.Count), found.Max(f => f.Count)));
    }

    [Fact]
    public void ADishFillsMoreThanItsPartsAlone()
    {
        // Best a player can make of one thing: as it is or done on a stove.
        float Best(ushort block) => Math.Max(Registry.GetFood(block),
            Registry.SlowChangeOf(block) is { Over: "tag:heat" } done ? Registry.GetFood(done.Into) : 0);
        var dishes = Crafting.Resolve(name => Registry.TryGetBlockId(name, out ushort id) ? id : null).Where(r => r.Inputs.Count > 1 && Best(r.Output) > 0).ToList();
        Assert.Equal(5, dishes.Count);
        Assert.All(dishes, r => Assert.True(Best(r.Output) * r.Count > r.Inputs.Sum(i => Best(i.Block) * i.Count), Registry.GetBlockName(r.Output)));
    }

    [Fact]
    public void AHiveFillsOnlyBesideCrops_AndAJugTakesTheHoney()
    {
        var rules = new BlockRules(World, Registry);
        var changes = Changes();
        rules.Changed += changes.Notice;
        rules.Place(4, 1, 4, Id("bee_hive"));
        Run(changes, 500);
        Assert.Equal(Id("bee_hive"), World.GetBlockAt(4, 1, 4));
        World.SetBlock(8, 1, 4, Id("wheat_ripe"));
        Run(changes, 200);
        Assert.Equal((Id("bee_hive"), (ushort)0), (World.GetBlockAt(4, 1, 4), rules.Harvest(4, 1, 4, Id("jug"))));
        Run(changes, 200);
        Assert.Equal(Id("full_bee_hive"), World.GetBlockAt(4, 1, 4));
        Assert.Equal(0, rules.Harvest(4, 1, 4, Id("shears")));
        Assert.Equal((Id("honey"), Id("bee_hive")), (rules.Harvest(4, 1, 4, Id("jug")), World.GetBlockAt(4, 1, 4)));
        Run(changes, 400); // and again
        Assert.Equal(Id("full_bee_hive"), World.GetBlockAt(4, 1, 4));
    }

    [Fact]
    public void BeesMakePlantsGrowFaster()
    {
        double Ripe(bool bees)
        {
            var rules = new BlockRules(World, Registry);
            var changes = Changes();
            rules.Changed += changes.Notice;
            World.SetBlock(4, 1, 4, 0);
            World.SetBlock(6, 1, 4, bees ? Id("bee_hive") : (ushort)0);
            Sow(rules, 4, 4);
            for (double t = 0; t < 2000; t += 0.5)
            {
                changes.Tick(0.5);
                if (World.GetBlockAt(4, 1, 4) == Id("wheat_ripe")) return t;
            }
            return double.NaN;
        }
        Assert.Equal(1.5, Ripe(false) / Ripe(true), 0.05);
    }

    [Fact]
    public void DugUpGrassSometimesHoldsSeeds()
    {
        var rules = new BlockRules(World, Registry);
        World.SetBlock(1, 0, 1, Id("grass"));
        var found = Enumerable.Range(0, 2000).SelectMany(_ => rules.Yield(1, 0, 1)).ToList();
        Assert.Equal(2000, found.Count(f => f == (Id("grass"), 1)));
        Assert.InRange(found.Count(f => f.Block == Id("wheat_seeds")), 200, 400);
    }

    [Fact]
    public void EveryPlantOfAFieldIsDrawn_AndTheGroundBelowIt()
    {
        World.SetBlock(5, 1, 5, Id("wheat_ripe"));
        World.SetBlock(6, 1, 5, Id("wheat_ripe"));
        World.SetBlock(9, 1, 9, Id("wheat_young"));
        World.SetBlock(10, 1, 9, Id("wheat_young"));
        var origin = new ChunkCoord(0, 0, 0, 0);
        using var mesher = new Lod0Mesher(origin, _session.ChunkProvider.GetChunkData(origin)!, _session.ChunkProvider, Registry);
        var above = mesher.CpuFaces.ToArray().Chunk(2).Where(f => (f[0] >> 4 & 15) == 1).ToList();
        // All quads of each model, also where two of them touch.
        Assert.Equal(2 * Registry.Models.Of(Id("wheat_ripe"))!.Count + 2 * Registry.Models.Of(Id("wheat_young"))!.Count, above.Count);
        Assert.Equal(256, mesher.CpuFaces.ToArray().Chunk(2).Count(f => (f[0] >> 4 & 15) == 0 && (f[0] >> 12 & 7) == BlockRegistry.Top));
    }

    [Fact]
    public void AServerGrowsTheFieldsOfItsPlayers_AlsoAfterARestart()
    {
        string file = Path.Combine(_folder.FullName, "edits.bin");
        var options = new ServerOptions { Port = 0, EditsFile = file, Npcs = false };
        (int X, int Y, int Z) at;
        using (var server = new DedicatedServer(options, _ => { }))
        {
            at = ((int)server.SpawnFeet.X + 2, (int)server.SpawnFeet.Y + 20, (int)server.SpawnFeet.Z);
            server.Replication.Blocks!.Restore([new BlockChange(at.X, at.Y - 1, at.Z, Id("field")), new BlockChange(at.X, at.Y, at.Z, Id("wheat_sprouts"))]);
            Run(server.Replication.SlowChanges!, 60);
            server.SaveEdits();
        }
        using (var server = new DedicatedServer(options, _ => { }))
        {
            Assert.True(server.Start());
            Assert.InRange(server.Replication.SlowChanges!.Known.Single().Progress, 50, 70);
            server.Replication.Blocks!.Drain();
            Run(server.Replication.SlowChanges!, 1000);
            Assert.Equal(Id("wheat_ripe"), server.Terrain.GetBlock(at.X, at.Y, at.Z));
            Assert.Contains(server.Replication.Blocks!.Drain().Accepted, c => c == new BlockChange(at.X, at.Y, at.Z, Id("wheat_ripe")));
        }
    }

    [Fact]
    public void OnAServerWhatAResidentSowsGrowsForEveryone()
    {
        using var server = new DedicatedServer(new ServerOptions { Port = 0 }, _ => { });
        var (x, y, z) = ((int)server.SpawnFeet.X + 2, (int)server.SpawnFeet.Y + 20, (int)server.SpawnFeet.Z);
        var blocks = server.Replication.Blocks!;
        blocks.Restore([new BlockChange(x, y - 1, z, Id("field")), new BlockChange(x, y, z, Id("wheat_ripe"))]);
        blocks.Drain();
        Assert.True(server.Fields!.IsRipe(x, y, z));
        server.Fields.Reap(x, y, z);
        Assert.Contains(blocks.Drain().Accepted, c => c == new BlockChange(x, y, z, Id("wheat_sprouts")));
        Assert.True(server.Fields.IsPlant(x, y, z) && !server.Fields.IsRipe(x, y, z));
        // Too early: it stays as it is.
        server.Fields.Reap(x, y, z);
        Assert.Empty(blocks.Drain().Accepted);
        Run(server.Replication.SlowChanges!, 1000);
        Assert.True(server.Fields.IsRipe(x, y, z));
    }

    public void Dispose()
    {
        _session.Dispose();
        _folder.Delete(true);
    }
}
