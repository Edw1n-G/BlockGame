using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Networking;

namespace EdwinCraft.Tests;

/// <summary>Server-authoritative block edits: checks, corrections, rate limit, late joiners and delivery.</summary>
public class BlockReplicationTests
{
    private static readonly PlayerSimState At = new(new Vector3(0.5f, 0, 0.5f), 0, true, 0, 0, true);

    private sealed class World
    {
        public readonly Dictionary<(int, int, int), ushort> Blocks = new();
        public ushort Get(int x, int y, int z) => Blocks.GetValueOrDefault((x, y, z), (ushort)1);
        public void Set(int x, int y, int z, ushort b) => Blocks[(x, y, z)] = b;
    }

    private static ConnectedPlayer Player(int id) => new(id, new PeerHandle(id), "p" + id, 1);

    [Fact]
    public void EditsInReachAreAcceptedOthersAreCorrected()
    {
        var world = new World();
        var blocks = new ServerBlocks(world.Get, world.Set, blockCount: 10, id => id == 1 ? At : null);
        blocks.Admit(Player(1), new BlockEditsPacket(1, [new BlockChange(2, 1, 0, 0), new BlockChange(50, 1, 0, 0), new BlockChange(1, 1, 1, 99)]));
        var (accepted, corrections) = blocks.Drain();
        Assert.Equal([new BlockChange(2, 1, 0, 0)], accepted);
        Assert.Equal(0, world.Get(2, 1, 0));
        // Too far and an unknown block id: the sender gets the server's blocks back.
        Assert.Equal([new BlockChange(50, 1, 0, 1), new BlockChange(1, 1, 1, 1)], corrections[1]);
        Assert.Equal(2, blocks.Rejected);
        Assert.Equal(3u, blocks.HandledOf(1));
        // A player the server does not simulate (not joined) changes nothing.
        blocks.Admit(Player(2), new BlockEditsPacket(1, [new BlockChange(0, 0, 0, 0)]));
        Assert.Empty(blocks.Drain().Accepted);
        // Late joiners get every edit so far.
        var backlog = Assert.Single(blocks.Backlog(Player(3)));
        Assert.Equal([new BlockChange(2, 1, 0, 0)], backlog.Changes);
    }

    [Fact]
    public void ABlockMayLandFarBelowThePlayer_ButOnlyThere()
    {
        var world = new World();
        var blocks = new ServerBlocks(world.Get, world.Set, 10, _ => At);
        BlockChange deep = new(2, -40, 0, 3), tooDeep = new(2, -(int)ServerBlocks.MaxDrop - 10, 0, 3), above = new(2, 40, 0, 3), aside = new(20, -40, 0, 3), dug = new(3, -40, 0, 0);
        blocks.Admit(Player(1), new BlockEditsPacket(1, [deep, tooDeep, above, aside, dug]));
        Assert.Equal([deep], blocks.Drain().Accepted);
    }

    [Fact]
    public void TheRateLimitAllowsABurstAndRefillsOverTime()
    {
        var world = new World();
        var blocks = new ServerBlocks(world.Get, world.Set, 10, _ => At);
        var many = Enumerable.Range(0, 200).Select(i => new BlockChange(i % 5, 1, i / 5 % 5, 2)).ToArray();
        blocks.Admit(Player(1), new BlockEditsPacket(1, many));
        Assert.Equal(200 - (int)ServerBlocks.EditBurst, blocks.Rejected);
        blocks.Advance(0.5);
        blocks.Admit(Player(1), new BlockEditsPacket(1, many));
        Assert.Equal(400 - (int)ServerBlocks.EditBurst - (int)(ServerBlocks.EditsPerSecond * 0.5f), blocks.Rejected);
    }

    [Fact]
    public void ACorrectionNeverCarriesABlockThatWasReplacedSince()
    {
        // Both in one round of the server: an impossible block is refused, then the cell is dug.
        var world = new World();
        var blocks = new ServerBlocks(world.Get, world.Set, 10, _ => At);
        blocks.Admit(Player(1), new BlockEditsPacket(1, [new BlockChange(1, 1, 1, 99)]));
        blocks.Admit(Player(1), new BlockEditsPacket(1, [new BlockChange(1, 1, 1, 0)]));
        var (accepted, corrections) = blocks.Drain();
        Assert.Equal([new BlockChange(1, 1, 1, 0)], accepted);
        Assert.Equal([new BlockChange(1, 1, 1, 0)], corrections[1]);
    }

    [Fact]
    public void OlderBlocksFromTheServerDoNotUndoOwnChanges()
    {
        var own = new OwnEdits();
        BlockChange gap = new(1, 1, 1, 0), stone = new(1, 1, 1, 3), other = new(2, 1, 1, 4);
        own.Made(1, 1, 1);
        own.Made(1, 1, 1);
        Assert.False(own.Accepts(gap, 0)); // someone else's, from before
        Assert.False(own.Accepts(gap, 1)); // the echo of the first change, while the second is on its way
        Assert.True(own.Accepts(other, 1));
        Assert.True(own.Accepts(stone, 2));
        Assert.Equal(0, own.Count);
        Assert.True(own.Accepts(gap, 2)); // someone else's, afterwards
    }

    [Fact]
    public void WithDelay_ABlockPlacedRightAfterDiggingStays()
    {
        var world = new World();
        var mine = new World();
        var blocks = new ServerBlocks(world.Get, world.Set, 10, _ => At);
        var own = new OwnEdits();
        var toServer = new Queue<(int At, BlockEditsPacket Packet)>();
        var toClient = new Queue<(int At, BlockChangesPacket Packet)>();
        var seen = new List<ushort>();
        void Change(int tick, ushort block)
        {
            mine.Set(1, 1, 1, block);
            own.Made(1, 1, 1);
            toServer.Enqueue((tick + 6, new BlockEditsPacket(1, [new BlockChange(1, 1, 1, block)])));
        }
        for (int tick = 0; tick < 60; tick++)
        {
            if (tick == 0) Change(tick, 0);
            if (tick == 5) Change(tick, 3);
            if (tick == 8) blocks.Admit(Player(2), new BlockEditsPacket(1, [new BlockChange(1, 1, 1, 7)])); // between the two on the server
            while (toServer.TryPeek(out var up) && up.At <= tick) blocks.Admit(Player(1), toServer.Dequeue().Packet);
            foreach (var packet in ServerBlocks.Packets(1, blocks.HandledOf(1), blocks.Drain().Accepted)) toClient.Enqueue((tick + 6, packet));
            while (toClient.TryPeek(out var down) && down.At <= tick)
            {
                var packet = toClient.Dequeue().Packet;
                foreach (var change in packet.Changes)
                    if (own.Accepts(change, packet.Handled)) mine.Set(change.X, change.Y, change.Z, change.Block);
            }
            if (seen.Count == 0 || seen[^1] != mine.Get(1, 1, 1)) seen.Add(mine.Get(1, 1, 1));
        }
        Assert.Equal([0, 3], seen);
        Assert.Equal(3, world.Get(1, 1, 1));
    }

    [Fact]
    public void ServerEditsSurviveTheCollisionCache()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1 });
        var collision = new TerrainCollision(session.TerrainGenerator, session.BlockRegistry);
        int surface = collision.SurfaceY(0, 0)!.Value;
        collision.SetBlock(0, surface - 1, 0, 0);
        Assert.False(collision.IsSolid(0, surface - 1, 0));
        // Fill the cache past its limit so the chunk is generated again.
        for (int i = 0; i <= TerrainCollision.MaxCachedChunks; i++) collision.GetBlock(i * 16, 2000, 0);
        Assert.Equal(0, collision.GetBlock(0, surface - 1, 0));
    }

    [Fact]
    public void ChunksInUseAreNotGeneratedAgainWhenTheCollisionCacheIsFull()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1 });
        var collision = new TerrainCollision(session.TerrainGenerator, session.BlockRegistry);
        int others = 2 * TerrainCollision.MaxCachedChunks;
        for (int i = 1; i <= others; i++)
        {
            collision.GetBlock(i * 16, 2000, 0);
            if (i % 100 == 0) collision.GetBlock(0, 2000, 0);
        }
        Assert.Equal(others + 1, collision.ChunksGenerated);
    }

    [Fact]
    public void AnEditReachesTheOtherClientAndALateJoiner()
    {
        var hub = new SimulatedNetworkTransport.Hub();
        double now = 0;
        var world = new World();
        var description = new WorldDescription(1, "graph", 100, true, true, true, true, true, 60, 10f);
        using var server = new PlayerReplicationServer(new NetworkServer(new SimulatedNetworkTransport(hub), new NetworkOptions { Port = 0 }, 1, description, () => now),
            new PlayerSimulation((_, y, _) => y < 0, null, 10f), _ => At);
        server.EnableBlocks(world.Get, world.Set, 10);
        Assert.True(server.Network.Start());
        PlayerReplicationClient Join(string name, List<BlockChange> received)
        {
            var c = new PlayerReplicationClient(new NetworkClient(new SimulatedNetworkTransport(hub), new NetworkOptions(), 1, () => now), (_, y, _) => y < 0);
            c.Network.PacketReceived += p => { if (p is BlockChangesPacket b) received.AddRange(b.Changes); };
            c.Network.Connect("localhost", 1, name);
            return c;
        }
        var idle = () => new PlayerReplicationClient.TickInput(new PlayerCommand(default, 0), 0, true);
        void Run(double seconds, params PlayerReplicationClient[] clients)
        {
            for (double t = 0; t < seconds; t += 1 / 60.0)
            {
                now += 1 / 60.0;
                foreach (var c in clients) c.Update(1 / 60.0, idle);
                server.Update(1 / 60.0);
            }
        }
        List<BlockChange> gotA = new(), gotB = new(), gotC = new();
        var a = Join("A", gotA);
        var b = Join("B", gotB);
        Run(0.5, a, b);
        a.Network.Send(new BlockEditsPacket(a.Network.Welcome!.ConnectionGeneration, [new BlockChange(1, 0, 1, 5)]));
        Run(0.2, a, b);
        Assert.Equal(5, world.Get(1, 0, 1));
        Assert.Contains(new BlockChange(1, 0, 1, 5), gotB);
        Assert.Contains(new BlockChange(1, 0, 1, 5), gotA); // the sender's confirmation
        var c = Join("C", gotC);
        Run(0.5, a, b, c);
        Assert.Contains(new BlockChange(1, 0, 1, 5), gotC);
    }
}
