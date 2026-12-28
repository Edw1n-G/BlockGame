using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;
using EdwinCraft.Networking;

namespace EdwinCraft.Tests;

/// <summary>Water on a server: a stone floor at y 0, a sea behind a dam at x 4, the player beside the dam.</summary>
public class ServerFluidTests : EngineTestBase, IDisposable
{
    private readonly Dictionary<(int, int, int), ushort> _blocks = new();
    private readonly SimulatedNetworkTransport.Hub _hub = new();
    private readonly PlayerReplicationServer _server;
    private double _now;
    private ushort Water => Session.BlockRegistry.GetRoleBlock(BlockRoles.Water);

    private ushort At(int x, int y, int z) => _blocks.TryGetValue((x, y, z), out ushort b) ? b
        : y <= 0 || x == 4 && y <= 4 ? Stone : x < 4 && y <= 4 ? Water : (ushort)0;

    public ServerFluidTests()
    {
        var description = new WorldDescription(1, "graph", 100, true, true, true, true, true, 60, 10f);
        _server = new PlayerReplicationServer(new NetworkServer(new SimulatedNetworkTransport(_hub), new NetworkOptions { Port = 0 }, 1, description, () => _now),
            new PlayerSimulation((_, y, _) => y <= 0, null, 10f), _ => new PlayerSimState(new Vector3(7.5f, 1, 0.5f), 0, true, 0, 0, true));
        _server.EnableBlocks(At, (x, y, z, b) => _blocks[(x, y, z)] = b, Session.BlockRegistry.BlockCount);
        _server.EnableFluids(Session.BlockRegistry, At);
        Assert.True(_server.Network.Start());
    }

    public new void Dispose()
    {
        _server.Dispose();
        base.Dispose();
    }

    private PlayerReplicationClient Join(string name)
    {
        var client = new PlayerReplicationClient(new NetworkClient(new SimulatedNetworkTransport(_hub), new NetworkOptions(), 1, () => _now), (_, y, _) => y <= 0);
        client.Network.Connect("localhost", 1, name);
        return client;
    }

    private void Run(double seconds, params PlayerReplicationClient[] clients)
    {
        for (double t = 0; t < seconds; t += 1 / 60.0)
        {
            _now += 1 / 60.0;
            foreach (var c in clients) c.Update(1 / 60.0, () => new PlayerReplicationClient.TickInput(new PlayerCommand(default, 0), 0, true));
            _server.Update(1 / 60.0);
        }
    }

    [Fact]
    public void TheServerLetsTheWaterIn_EvenWhenThePlayerWhoDugLeaves()
    {
        var digger = Join("A");
        var other = Join("B");
        var seen = new Dictionary<(int, int, int), ushort>();
        other.Network.PacketReceived += p =>
        {
            if (p is BlockChangesPacket changes)
                foreach (var c in changes.Changes) seen[(c.X, c.Y, c.Z)] = c.Block;
        };
        Run(0.5, digger, other);
        digger.Network.Send(new BlockEditsPacket(digger.Network.Welcome!.ConnectionGeneration, [new BlockChange(4, 1, 0, 0)]));
        Run(0.1, digger, other);
        Assert.Equal(0, At(4, 1, 0));
        digger.Network.Disconnect();
        Run(6, digger, other);
        Assert.Equal(Water, At(11, 1, 0));
        Assert.Equal(0, At(12, 1, 0));
        Assert.Equal(Water, seen[(11, 1, 0)]);
        Assert.Equal(_blocks.Count, seen.Count);
        Assert.False(_server.Fluids!.Busy);
    }

    [Fact]
    public void WithNobodyNear_TheWaterStops()
    {
        var digger = Join("A");
        Run(0.5, digger);
        digger.Network.Send(new BlockEditsPacket(digger.Network.Welcome!.ConnectionGeneration, [new BlockChange(4, 1, 0, 0)]));
        Run(0.1, digger);
        digger.Network.Disconnect();
        Run(6, digger);
        Assert.Equal(0, At(4, 1, 0));
        Assert.False(_server.Fluids!.Busy);
    }

    [Fact]
    public void AGameOnAServerLeavesTheWaterToIt()
    {
        AddChunk(new Core.Common.ChunkCoord(0, 0, 0, 0));
        Session.World.SetBlock(4, 0, 4, Stone);
        Session.World.SetBlock(4, 1, 4, Stone);
        Session.World.SetBlock(5, 0, 4, Stone);
        Session.World.SetBlock(5, 1, 4, Water);
        Session.Rules.FluidsFlow = false;
        Session.Rules.Break(4, 1, 4);
        for (int i = 0; i < 120; i++) Session.Rules.Tick(1 / 60.0, Vector3.Zero);
        Assert.Equal(0, Session.World.GetBlockAt(4, 1, 4));
        Assert.Equal(Water, Session.World.GetBlockAt(5, 1, 4));
    }
}
