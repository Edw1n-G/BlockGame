using System.Diagnostics;
using EdwinCraft.Networking;

namespace EdwinCraft.Tests;

/// <summary>The handshake over real UDP (LiteNetLib) on 127.0.0.1 with ephemeral ports and bounded waits.</summary>
public class UdpLoopbackTests
{
    private static readonly WorldDescription World = new(1, "graph", 100, true, true, true, true, true, 60, 10f);

    private static bool PumpUntil(Func<bool> done, NetworkServer server, params NetworkClient[] clients)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(10))
        {
            server.Update();
            foreach (var c in clients) c.Update();
            if (done()) return true;
            Thread.Sleep(5);
        }
        return false;
    }

    [Fact]
    public void ClientsHandshakeExchangePacketsAndDisconnectOverUdp()
    {
        var options = new NetworkOptions { Port = 0 };
        using var server = new NetworkServer(new LiteNetTransport(options), options, 5, World);
        Assert.True(server.Start());
        Assert.NotEqual(0, server.Port);
        var joined = new List<ConnectedPlayer>();
        var left = new List<ConnectedPlayer>();
        var inputs = new List<Packet>();
        server.PlayerJoined += joined.Add;
        server.PlayerLeft += (p, _) => left.Add(p);
        server.PacketReceived += (_, p) => inputs.Add(p);

        using var client = new NetworkClient(new LiteNetTransport(new NetworkOptions()), new NetworkOptions(), 5);
        using var rejected = new NetworkClient(new LiteNetTransport(new NetworkOptions()), new NetworkOptions(), 6);
        var snapshots = new List<Packet>();
        client.PacketReceived += snapshots.Add;
        client.Connect("127.0.0.1", server.Port, "Udp");
        rejected.Connect("127.0.0.1", server.Port, "Other");

        Assert.True(PumpUntil(() => joined.Count == 1 && rejected.State == ClientState.Failed, server, client, rejected),
            $"client {client.State} ({client.FailureReason}), rejected {rejected.State}");
        Assert.Equal(ClientState.Synchronizing, client.State);
        Assert.Equal(World, client.Welcome!.World);
        Assert.Equal(RejectReason.ContentMismatch, rejected.Rejection);

        uint generation = client.Welcome.ConnectionGeneration;
        client.Send(new InputBatchPacket(generation, 0, [new WireCommand(1, System.Numerics.Vector3.UnitZ, 90, 0, false)]));
        server.Send(joined[0], new PlayerSnapshotPacket(generation, 5, 1, [new PlayerState(joined[0].PlayerId, new(1, 2, 3), 0, 0, true)]));
        Assert.True(PumpUntil(() => inputs.Count == 1 && snapshots.Count == 1, server, client));

        client.Disconnect();
        Assert.True(PumpUntil(() => left.Count == 1 && client.State == ClientState.Disconnected, server, client),
            $"client {client.State}, left {left.Count}");
    }

    [Fact]
    public void ConnectingToNobodyFailsWithinTheDeadline()
    {
        var options = new NetworkOptions { ConnectTimeoutSeconds = 1.5 };
        using var client = new NetworkClient(new LiteNetTransport(options), options, 5);
        // A port nothing listens on (bind and release one to get a free number).
        int port;
        using (var probe = new System.Net.Sockets.UdpClient(0)) port = ((System.Net.IPEndPoint)probe.Client.LocalEndPoint!).Port;
        client.Connect("127.0.0.1", port, "Nobody");
        var watch = Stopwatch.StartNew();
        while (client.State == ClientState.Connecting && watch.Elapsed < TimeSpan.FromSeconds(10))
        {
            client.Update();
            Thread.Sleep(10);
        }
        Assert.Equal(ClientState.Failed, client.State);
        Assert.NotNull(client.FailureReason);
    }

    [Fact]
    public void TwoClientsWalkAndSeeEachOtherOverUdp()
    {
        static bool Floor(int x, int y, int z) => y < 0;
        var options = new NetworkOptions { Port = 0 };
        using var server = new PlayerReplicationServer(new NetworkServer(new LiteNetTransport(options), options, 5, World),
            new EdwinCraft.Core.Player.PlayerSimulation(Floor, null, 10f),
            id => new EdwinCraft.Core.Player.PlayerSimState(new(id * 4 + 0.5f, 0, 0.5f), 0, true, 0, 0, true));
        Assert.True(server.Network.Start());
        using var a = new PlayerReplicationClient(new NetworkClient(new LiteNetTransport(new NetworkOptions()), new NetworkOptions(), 5), Floor);
        using var b = new PlayerReplicationClient(new NetworkClient(new LiteNetTransport(new NetworkOptions()), new NetworkOptions(), 5), Floor);
        a.Network.Connect("127.0.0.1", server.Network.Port, "A");
        b.Network.Connect("127.0.0.1", server.Network.Port, "B");
        var walk = () => new PlayerReplicationClient.TickInput(new EdwinCraft.Core.Player.PlayerCommand(System.Numerics.Vector3.UnitZ, 90), 0, true);
        var idle = () => new PlayerReplicationClient.TickInput(new EdwinCraft.Core.Player.PlayerCommand(default, 90), 0, true);

        // Real time on both sides: each loop measures the time since the last one.
        var watch = Stopwatch.StartNew();
        double last = 0;
        bool Loop(Func<bool> done, double walkSeconds)
        {
            var started = watch.Elapsed.TotalSeconds;
            while (watch.Elapsed < TimeSpan.FromSeconds(started + 10))
            {
                double now = watch.Elapsed.TotalSeconds, dt = now - last;
                last = now;
                var input = now - started < walkSeconds ? walk : idle;
                a.Update(dt, input);
                b.Update(dt, idle);
                server.Update(dt);
                if (done()) return true;
                Thread.Sleep(2);
            }
            return false;
        }

        Assert.True(Loop(() => a.Players?.HasState == true && b.Players?.HasState == true && b.Players.RemotePlayers().Count == 1, 0),
            $"A {a.Network.State} B {b.Network.State}");
        int idA = a.Players!.LocalPlayerId;
        // A walks (+Z at yaw 90) for one second, then stands; wait until B sees A where the server has A.
        Assert.True(Loop(() => watch.Elapsed.TotalSeconds > 0 && server.Players.StateOf(idA) is { } s && s.Feet.Z > 3
            && System.Numerics.Vector3.Distance(b.Players!.RemotePlayers()[0].Position, s.Feet) < 0.01f
            && System.Numerics.Vector3.Distance(a.Players.Predicted.Feet, s.Feet) < 0.01f, 1),
            $"server {server.Players.StateOf(idA)}, predicted {a.Players.Predicted.Feet}");
    }
}
