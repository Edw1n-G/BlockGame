using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Rules;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Networking;

namespace EdwinCraft.Tests;

public sealed class FurnaceTests : IDisposable
{
    private const ushort Ore = 1, Ingot = 2, Coal = 3, Twig = 4, Sand = 5, Glass = 6, Chest = 9, Cold = 10, Lit = 11;
    private readonly string _folder = Directory.CreateTempSubdirectory("furnaces").FullName;
    private readonly Dictionary<(int, int, int), ushort> _world = new() { [(0, 0, 0)] = Cold };
    private readonly Chests _chests = new();
    private readonly Furnaces _furnaces;
    private bool _loaded = true;

    private static Smelting Rules() => new([new(Ore, Ingot, 1, 8), new(Sand, Glass, 1, 4)], block => block switch { Coal => 20, Twig => 2, _ => 0 });

    public FurnaceTests() => _furnaces = new Furnaces(_chests, Rules(), Cold, Lit,
        (x, y, z) => _loaded ? _world.GetValueOrDefault((x, y, z)) : null, (x, y, z, block) => _world[(x, y, z)] = block);

    public void Dispose() => Directory.Delete(_folder, true);

    private Inventory Contents => _chests.At(0, 0, 0);
    private ushort Block => _world[(0, 0, 0)];

    private void Put(ushort block, int count)
    {
        _chests.Put(0, 0, 0, block, count);
        _furnaces.Wake(0, 0, 0);
    }

    private void Run(double seconds)
    {
        for (int i = 0; i < seconds * 60; i++) _furnaces.Step(1 / 60f);
    }

    [Fact]
    public void OreBecomesIngotsWhileThereIsFuel()
    {
        Put(Ore, 5);
        Run(1);
        Assert.Equal((5, Cold), (Contents.Count(Ore), Block));
        Put(Coal, 1);
        Run(7.9);
        Assert.Equal((5, 0, Lit), (Contents.Count(Ore), Contents.Count(Ingot), Block));
        Assert.InRange(_furnaces.At(0, 0, 0).BurnSeconds, 12, 12.2f);
        Run(0.2);
        Assert.Equal((4, 1), (Contents.Count(Ore), Contents.Count(Ingot)));
        // One coal lasts for two and a half; then the fire goes out, and the half one is lost.
        Run(30);
        Assert.Equal((3, 2, 0, Cold), (Contents.Count(Ore), Contents.Count(Ingot), Contents.Count(Coal), Block));
        Assert.Equal(default, _furnaces.At(0, 0, 0));
        Assert.Empty(_furnaces.Working);
    }

    [Fact]
    public void WeakFuelIsAddedInTime()
    {
        Put(Ore, 1);
        Put(Twig, 6);
        int flips = 0;
        ushort last = Block;
        for (int i = 0; i < 60 * 12; i++)
        {
            _furnaces.Step(1 / 60f);
            if (Block != last) (flips, last) = (flips + 1, Block);
        }
        Assert.Equal((1, 2), (Contents.Count(Ingot), flips));
        // Nothing burns for nothing: the last twigs stay.
        Assert.InRange(Contents.Count(Twig), 1, 2);
    }

    [Fact]
    public void NothingBurnsWithoutWorkOrRoom()
    {
        Put(Coal, 3);
        // Everything but the cells of the coal and the ore is full.
        Put(Ingot, (Inventory.GridCells - 2) * Inventory.MaxCount);
        Put(Ore, 1);
        Run(5);
        Assert.Equal((3, 1, Cold), (Contents.Count(Coal), Contents.Count(Ore), Block));
        // What has room goes first, whatever its place in the list.
        for (int i = 0; i < 2; i++) Contents.TakeAt(Contents.SlotOf(Ingot), Inventory.MaxCount);
        Put(Glass, 1);
        Put(Sand, 1);
        Run(5);
        Assert.Equal((2, 2), (Contents.Count(Coal), Contents.Count(Glass)));
    }

    [Fact]
    public void ItGoesOnInUnloadedChunksAndShowsItLater()
    {
        _loaded = false;
        Put(Ore, 1);
        Put(Coal, 1);
        Run(10);
        Assert.Equal((1, Cold), (Contents.Count(Ingot), Block));
        _loaded = true;
        Run(1);
        Assert.Equal(Lit, Block);
        _loaded = false;
        Run(30);
        Assert.Equal(Lit, Block);
        _loaded = true;
        Run(1);
        Assert.Equal(Cold, Block);
        Assert.Empty(_furnaces.Working);
    }

    [Fact]
    public void SomethingElseInItsPlaceIsLeftAlone()
    {
        Put(Ore, 1);
        Put(Coal, 1);
        _world[(0, 0, 0)] = Chest;
        Run(1);
        Assert.Equal(Chest, Block);
    }

    [Fact]
    public void TheFireIsSaved()
    {
        using var session = new EngineSession(new GameSettings());
        var registry = session.BlockRegistry;
        ushort ore = registry.GetBlockId("core:iron_ore");
        string path = Path.Combine(_folder, FurnaceStore.FileName);
        FurnaceStore.Save(path, _furnaces, registry);
        Assert.False(File.Exists(path));
        _furnaces.Restore(-3, 4, 5, new FurnaceFire(12.5f, ore, 3));
        FurnaceStore.Save(path, _furnaces, registry);
        var loaded = new Furnaces(new Chests(), Rules(), Cold, Lit, (_, _, _) => null, (_, _, _, _) => { });
        FurnaceStore.Load(path, loaded, registry);
        Assert.Equal(new FurnaceFire(12.5f, ore, 3), loaded.At(-3, 4, 5));
        File.WriteAllText(path, "[{");
        Assert.Throws<InvalidDataException>(() => FurnaceStore.Load(path, loaded, registry));
    }

    [Fact]
    public void TheShippedFurnaceMeltsIron()
    {
        using var session = new EngineSession(new GameSettings());
        var registry = session.BlockRegistry;
        ushort cold = registry.GetRoleBlock(BlockRoles.Furnace), lit = registry.GetRoleBlock(BlockRoles.FurnaceLit);
        ushort ingot = registry.GetBlockId("core:iron_ingot");
        Assert.NotEqual(0, cold);
        Assert.True(registry.GetLightEmission(lit) > 0);
        Assert.Equal(cold, new BlockRules(session.World, registry).ItemOf(lit));
        Assert.False(registry.CanStand(ingot));
        var smelting = Smelting.Load(registry);
        Assert.Equal(ingot, smelting.RecipeFor(registry.GetBlockId("core:iron_ore"))?.Output);
        Assert.True(smelting.FuelSeconds(registry.GetBlockId("core:coal_ore")) > smelting.FuelSeconds(registry.GetBlockId("core:tree_log")));
        Assert.True(smelting.FuelSeconds(registry.GetBlockId("core:wood_planks")) > 0);
        Assert.Equal(0, smelting.FuelSeconds(registry.GetBlockId("core:wood_planks_slab")));
        Assert.False(smelting.Accepts(registry.GetBlockId("core:stone")));
    }

    [Fact]
    public void AServerRunsItForEveryone()
    {
        var hub = new SimulatedNetworkTransport.Hub();
        double now = 0;
        var description = new WorldDescription(1, "graph", 100, true, true, true, true, true, 60, 10f);
        using var server = new PlayerReplicationServer(new NetworkServer(new SimulatedNetworkTransport(hub), new NetworkOptions { Port = 0 }, 1, description, () => now),
            new PlayerSimulation((_, y, _) => y < 0, null, 10f), _ => new PlayerSimState(new Vector3(0.5f, 0, 0.5f), 0, true, 0, 0, true));
        server.EnableBlocks((x, y, z) => _world.GetValueOrDefault((x, y, z)), (x, y, z, id) => _world[(x, y, z)] = id, 20);
        server.EnableChests(_chests, (x, y, z) => _world.GetValueOrDefault((x, y, z)), Chest, 20, (Cold, Lit), Rules());
        Assert.True(server.Network.Start());
        using var client = new PlayerReplicationClient(new NetworkClient(new SimulatedNetworkTransport(hub), new NetworkOptions(), 1, () => now), (_, y, _) => y < 0);
        var answers = new List<ChestContentsPacket>();
        var changes = new List<BlockChange>();
        client.Network.PacketReceived += p =>
        {
            if (p is ChestContentsPacket c) answers.Add(c);
            if (p is BlockChangesPacket b) changes.AddRange(b.Changes);
        };
        client.Network.Connect("localhost", 1, "P");
        void Go(double seconds)
        {
            for (int i = 0; i < seconds * 60; i++)
            {
                now += 1 / 60.0;
                client.Update(1 / 60.0, () => new PlayerReplicationClient.TickInput(new PlayerCommand(default, 0), 0, true));
                server.Update(1 / 60.0);
            }
        }
        void Send(ushort block, short amount) => client.Network.Send(new ChestMovePacket(client.Network.Welcome!.ConnectionGeneration, 0, 0, 0, block, amount));
        Go(1);

        // It takes only what it can use.
        Send(Glass, 3);
        Go(0.5);
        Assert.Equal([(Glass, 3)], answers.Single().Given);
        Assert.Empty(answers[0].Contents);
        Send(Ore, 2);
        Send(Coal, 2);
        Go(9);
        Assert.Contains(new BlockChange(0, 0, 0, Lit), changes);
        Assert.Equal([(Ore, 1), (Ingot, 1), (Coal, 1)], answers[^1].Contents.Select(s => (s.Item, (int)s.Count)).OrderBy(s => s.Item));
        Assert.Empty(answers[^1].Given);

        // The one who breaks it gets what is in it, and the fire is gone.
        client.Network.Send(new BlockEditsPacket(client.Network.Welcome!.ConnectionGeneration, [new BlockChange(0, 0, 0, 0)]));
        Go(20);
        Assert.Equal([(Ore, 1), (Ingot, 1), (Coal, 1)], answers[^1].Given);
        Assert.Equal((ushort)0, Block);
        Assert.Empty(server.Chests!.Furnaces!.Working);
    }
}
