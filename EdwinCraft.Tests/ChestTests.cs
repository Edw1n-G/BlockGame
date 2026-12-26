using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Terrain.Structures;
using EdwinCraft.Networking;

namespace EdwinCraft.Tests;

public sealed class ChestTests : IDisposable
{
    private const ushort Apple = 3, Stone = 4, Chest = 9;
    private readonly string _folder = Directory.CreateTempSubdirectory("chests").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void BlocksMoveAsFarAsThereAreAnyAndRoomForThem()
    {
        var chests = new Chests();
        Assert.Equal(990, chests.Put(1, 2, 3, Apple, 990));
        Assert.Equal(20, chests.Put(1, 2, 3, Apple, 20));
        Assert.Equal(0, chests.Put(1, 2, 3, 0, 20));
        var chest = chests.At(1, 2, 3);
        Assert.Equal(default, Chests.Move(chest, Stone, -5, null));
        Assert.Equal(new ItemStack(Apple, 1010), Chests.Move(chest, Apple, -2000, null));
        Assert.Empty(chest.Items);

        // Into a certain slot, on top of the same, in exchange for something else, and out of it.
        Assert.Equal(default, Chests.Move(chest, Apple, 990, 7));
        Assert.Equal(new ItemStack(Apple, 1), Chests.Move(chest, Apple, 10, 7));
        Assert.Equal(new ItemStack(Apple, 999), Chests.Move(chest, Stone, 5, 7));
        Assert.Equal(default, Chests.Move(chest, Apple, -1, 7));
        Assert.Equal(new ItemStack(Stone, 5), Chests.Move(chest, Stone, -9, 7));
        Assert.Equal(new ItemStack(Stone, 5), Chests.Move(chest, Stone, 5, 60));
        // A full one gives back what has no room.
        for (ushort id = 100; id < 100 + Inventory.GridCells; id++) Assert.Equal(default, Chests.Move(chest, id, 1, null));
        Assert.Equal(new ItemStack(Stone, 5), Chests.Move(chest, Stone, 5, null));
    }

    [Fact]
    public void WhatWasFoundIsNotFoundAgainAfterLoading()
    {
        using var session = new EngineSession(new GameSettings());
        var registry = session.BlockRegistry;
        IReadOnlyList<(ushort, int)>? Found(int x, int y, int z) => (x, y, z) == (5, 6, 7) ? [(Apple, 3)] : null;
        string path = Path.Combine(_folder, ChestStore.FileName);
        var chests = new Chests(Found);
        ChestStore.Save(path, chests, registry);
        Assert.False(File.Exists(path)); // Nobody looked into one yet.
        Assert.Equal([(Apple, 3)], chests.Empty(5, 6, 7));
        chests.At(1, 1, 1); // A placed one that stays empty.
        chests.Put(-2, 1, 1, Stone, 12);
        Assert.Equal(2, chests.Known.Count());
        ChestStore.Save(path, chests, registry);

        var loaded = new Chests(Found);
        ChestStore.Load(path, loaded, registry);
        Assert.Empty(loaded.At(5, 6, 7).Items);
        Assert.Equal([(Stone, 12)], loaded.At(-2, 1, 1).Items);

        File.WriteAllText(path, "[{");
        Assert.Throws<InvalidDataException>(() => ChestStore.Load(path, loaded, registry));
    }

    [Fact]
    public void HousesHaveChestsWithTheSameThingsEveryTime()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1 });
        ushort chest = session.BlockRegistry.GetRoleBlock(BlockRoles.Chest);
        Assert.NotEqual(0, chest);
        var structures = Structure.Resolve(StructureDefinition.Shipped, session.BlockRegistry);
        foreach (var s in structures)
        {
            Assert.Equal(s.Cells.Contains(chest), s.Loot.Count > 0);
            Assert.Equal(s.Definition.Loot!.Count, s.Loot.Count); // Every block of the file exists.
            Assert.True(!s.Definition.Inhabited || s.Loot.Count > 0, s.Definition.Name);
        }

        var placement = session.TerrainGenerator.Structures!;
        var tools = session.BlockRegistry.Tools.Select(t => t.Id).ToHashSet();
        int filled = 0, found = 0, withTool = 0;
        for (int rx = -4; rx < 4; rx++)
        for (int rz = -4; rz < 4; rz++)
        foreach (var site in placement.InRegion(rx, rz).Sites)
            for (int x = 0; x < site.SizeX; x++)
            for (int z = 0; z < site.SizeZ; z++)
            {
                if (site.At(x, 1, z) != chest) continue;
                var (wx, wy, wz) = (site.X + x, site.FloorY + 1, site.Z + z);
                ushort[]? blocks = null;
                var coord = ChunkData.WorldToChunkCoord(wx, wy, wz);
                placement.Place(coord, ref blocks);
                Assert.Equal(chest, blocks![ChunkData.ToIndex(wx & 15, wy & 15, wz & 15)]);
                var loot = placement.LootAt(wx, wy, wz, chest);
                Assert.NotNull(loot);
                Assert.Equal(loot, placement.LootAt(wx, wy, wz, chest));
                Assert.Null(placement.LootAt(wx, wy + 1, wz, chest));
                foreach (var (block, count) in loot) Assert.InRange(count, 1, site.Structure.Loot.Single(l => l.Block == block).Count);
                found++;
                if (loot.Count > 0) filled++;
                if (loot.Any(l => tools.Contains(l.Block))) withTool++;
            }
        Assert.True(found > 5, $"{found} chests");
        Assert.True(filled > found / 2, $"{filled} of {found} hold something");
        // A find now and then, not in every house.
        Assert.InRange(withTool, 1, found * 3 / 4);
    }

    [Fact]
    public void AServerNeverGivesTheSameBlocksTwice()
    {
        var hub = new SimulatedNetworkTransport.Hub();
        double now = 0;
        var description = new WorldDescription(1, "graph", 100, true, true, true, true, true, 60, 10f);
        using var server = new PlayerReplicationServer(new NetworkServer(new SimulatedNetworkTransport(hub), new NetworkOptions { Port = 0 }, 1, description, () => now),
            new PlayerSimulation((_, y, _) => y < 0, null, 10f), _ => new PlayerSimState(new Vector3(0.5f, 0, 0.5f), 0, true, 0, 0, true));
        var world = new Dictionary<(int, int, int), ushort> { [(2, 0, 0)] = Chest, [(50, 0, 0)] = Chest };
        server.EnableBlocks((x, y, z) => world.GetValueOrDefault((x, y, z)), (x, y, z, id) => world[(x, y, z)] = id, 20);
        server.EnableChests(new Chests((x, _, _) => x == 2 ? [(Apple, 5)] : null), (x, y, z) => world.GetValueOrDefault((x, y, z)), Chest, 20);
        Assert.True(server.Network.Start());
        var clients = new List<(PlayerReplicationClient Client, List<ChestContentsPacket> Answers)>();
        for (int i = 0; i < 2; i++)
        {
            var client = new PlayerReplicationClient(new NetworkClient(new SimulatedNetworkTransport(hub), new NetworkOptions(), 1, () => now), (_, y, _) => y < 0);
            var answers = new List<ChestContentsPacket>();
            client.Network.PacketReceived += p => { if (p is ChestContentsPacket c) answers.Add(c); };
            client.Network.Connect("localhost", 1, $"P{i}");
            clients.Add((client, answers));
        }
        void Run()
        {
            foreach (var c in clients) c.Answers.Clear();
            for (int i = 0; i < 60; i++)
            {
                now += 1 / 60.0;
                foreach (var c in clients) c.Client.Update(1 / 60.0, () => new PlayerReplicationClient.TickInput(new PlayerCommand(default, 0), 0, true));
                server.Update(1 / 60.0);
            }
        }
        void Send(int who, int x, ushort block, short amount, ushort slot = ChestMovePacket.AnySlot) =>
            clients[who].Client.Network.Send(new ChestMovePacket(clients[who].Client.Network.Welcome!.ConnectionGeneration, x, 0, 0, block, amount, slot));
        Run();

        Send(0, 2, 0, 0);
        Send(1, 2, 0, 0);
        Run();
        foreach (var (_, answers) in clients) Assert.Equal([new WireStack(0, Apple, 5)], Assert.Single(answers).Contents);

        // Both take four of five at once.
        Send(0, 2, Apple, -4);
        Send(1, 2, Apple, -4);
        Run();
        var given = clients.Select(c => c.Answers.SelectMany(a => a.Given).Sum(g => g.Count)).ToList();
        Assert.Equal([1, 4], given.Order());
        foreach (var (_, answers) in clients) Assert.Empty(answers[^1].Contents);

        // Too far away, no chest there, and no such block: everything comes back.
        Send(0, 50, Stone, 7);
        Send(0, 3, Stone, 7);
        Send(0, 2, 500, 7);
        Run();
        Assert.Equal(3, clients[0].Answers.Count);
        Assert.All(clients[0].Answers, a => Assert.Equal(7, Assert.Single(a.Given).Count));
        Assert.Equal(3, server.Chests!.Rejected);

        // The one who breaks it gets what is in it; the other sees it empty.
        Send(1, 2, Stone, 9);
        Run();
        Assert.Equal([new WireStack(0, Stone, 9)], clients[0].Answers[^1].Contents);
        // Something else in its place comes back in exchange.
        Send(1, 2, Apple, 2, 0);
        Run();
        Assert.Equal([(Stone, 9)], clients[1].Answers[^1].Given);
        Send(1, 2, Stone, 9, 0);
        Run();
        Assert.Equal([(Apple, 2)], clients[1].Answers[^1].Given);
        clients[0].Client.Network.Send(new BlockEditsPacket(clients[0].Client.Network.Welcome!.ConnectionGeneration, [new BlockChange(2, 0, 0, 0)]));
        Run();
        Assert.Equal([(Stone, 9)], clients[0].Answers.SelectMany(a => a.Given));
        Assert.Empty(clients[1].Answers[^1].Contents);
        Assert.Empty(clients[1].Answers[^1].Given);
        foreach (var (client, _) in clients) client.Dispose();
    }

    [Fact]
    public void ChestPacketsSurviveTheWireAndBrokenOnesAreRefused()
    {
        var move = new ChestMovePacket(7, -1, 2, 3, Apple, -999, 17);
        Assert.True(PacketCodec.TryDecode(PacketCodec.Encode(move), out var packet, out _));
        Assert.Equal(move, packet);
        byte[] bytes = PacketCodec.Encode(new ChestContentsPacket(7, 1, 2, -3, [new(4, Apple, 999), new(59, Stone, 1)], [(Apple, 2)]));
        Assert.True(PacketCodec.TryDecode(bytes, out packet, out _));
        var contents = Assert.IsType<ChestContentsPacket>(packet);
        Assert.Equal([new WireStack(4, Apple, 999), new WireStack(59, Stone, 1)], contents.Contents);
        Assert.Equal([(Apple, 2)], contents.Given);
        for (int length = 1; length < bytes.Length; length++) Assert.False(PacketCodec.TryDecode(bytes.AsSpan(0, length), out _, out _));
    }
}
