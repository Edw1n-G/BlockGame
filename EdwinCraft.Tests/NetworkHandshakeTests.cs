using EdwinCraft.Networking;

namespace EdwinCraft.Tests;

public class NetworkHandshakeTests
{
    private static readonly WorldDescription World = new(1, "graph", 100, true, true, true, true, true, 60, 10f);
    private const ulong Content = 0xC0FFEE;

    private sealed class Setup
    {
        public readonly SimulatedNetworkTransport.Hub Hub = new();
        public double Now;
        public readonly NetworkServer Server;
        public readonly List<ConnectedPlayer> Joined = new();
        public readonly List<ConnectedPlayer> Left = new();

        public Setup(int maxPlayers = 8)
        {
            Server = new NetworkServer(new SimulatedNetworkTransport(Hub), new NetworkOptions { MaxPlayers = maxPlayers, Port = 0 }, Content, World, () => Now, 77);
            Server.PlayerJoined += Joined.Add;
            Server.PlayerLeft += (p, _) => Left.Add(p);
            Assert.True(Server.Start());
        }

        public NetworkClient Client(ulong content = Content) =>
            new(new SimulatedNetworkTransport(Hub), new NetworkOptions(), content, () => Now);

        public void Pump(params NetworkClient[] clients)
        {
            for (int i = 0; i < 6; i++)
            {
                foreach (var c in clients) c.Update();
                Server.Update();
            }
        }
    }

    [Fact]
    public void AClientIsWelcomedJoinsAndLeavesCleanly()
    {
        var s = new Setup();
        var client = s.Client();
        client.Connect("localhost", 1, "Edwin");
        Assert.Equal(ClientState.Connecting, client.State);
        s.Pump(client);

        Assert.Equal(ClientState.Synchronizing, client.State);
        Assert.Equal(World, client.Welcome!.World);
        Assert.Equal(77UL, client.Welcome.WorldSessionId);
        var player = Assert.Single(s.Joined);
        Assert.Equal("Edwin", player.Name);
        Assert.Equal(client.Welcome.PlayerId, player.PlayerId);
        Assert.Equal(client.Welcome.ConnectionGeneration, player.ConnectionGeneration);

        client.Disconnect();
        s.Pump(client);
        Assert.Equal(ClientState.Disconnected, client.State);
        Assert.Equal(player, Assert.Single(s.Left));
        Assert.Empty(s.Server.Players);
    }

    [Fact]
    public void GameplayPacketsFlowOnlyWithTheCurrentGeneration()
    {
        var s = new Setup();
        var client = s.Client();
        var inputs = new List<Packet>();
        var snapshots = new List<Packet>();
        s.Server.PacketReceived += (_, p) => inputs.Add(p);
        client.PacketReceived += snapshots.Add;
        client.Connect("localhost", 1, "A");
        s.Pump(client);
        uint generation = client.Welcome!.ConnectionGeneration;

        Assert.Equal(SendResult.Sent, client.Send(new InputBatchPacket(generation, 0, [new WireCommand(1, default, 0, 0, false)])));
        Assert.Equal(SendResult.Sent, client.Send(new InputBatchPacket(generation + 5, 0, [])));
        var player = Assert.Single(s.Joined);
        Assert.Equal(SendResult.Sent, s.Server.Send(player, new PlayerSnapshotPacket(generation, 10, 1, [])));
        Assert.Equal(SendResult.Sent, s.Server.Send(player, new PlayerSnapshotPacket(generation + 1, 11, 1, [])));
        s.Pump(client);

        Assert.Single(inputs);
        Assert.Equal(10u, ((PlayerSnapshotPacket)Assert.Single(snapshots)).ServerTick);
        // The first snapshot of this connection means the client is in the game.
        Assert.Equal(ClientState.Playing, client.State);
    }

    [Fact]
    public void WrongProtocolContentOrNameIsRejectedWithAReason()
    {
        var s = new Setup();
        var wrongContent = s.Client(content: 1);
        wrongContent.Connect("localhost", 1, "A");
        var badName = s.Client();
        badName.Connect("localhost", 1, "   ");
        s.Pump(wrongContent, badName);
        Assert.Equal(ClientState.Failed, wrongContent.State);
        Assert.Equal(RejectReason.ContentMismatch, wrongContent.Rejection);
        Assert.Equal(RejectReason.InvalidName, badName.Rejection);
        Assert.Empty(s.Joined);

        // An old client speaking another protocol version: hand-made hello.
        var hub = s.Hub;
        var raw = new SimulatedNetworkTransport(hub);
        var peer = raw.Connect("localhost", 1);
        s.Server.Update();
        raw.Inject(peer, PacketCodec.Encode(new HelloPacket(Protocol.Version + 1, "Old", Content)));
        s.Server.Update();
        Assert.StartsWith("ProtocolMismatch", s.Server.LastRejection);
        Assert.Empty(s.Joined);
    }

    [Fact]
    public void AFullServerSaysSo()
    {
        var s = new Setup(maxPlayers: 1);
        var first = s.Client();
        first.Connect("localhost", 1, "First");
        s.Pump(first);
        var second = s.Client();
        second.Connect("localhost", 1, "Second");
        s.Pump(first, second);
        Assert.Equal(ClientState.Synchronizing, first.State);
        Assert.Equal(RejectReason.ServerFull, second.Rejection);
        Assert.Single(s.Joined);
    }

    [Fact]
    public void MalformedOrOutOfOrderMessagesDropThePeer()
    {
        var s = new Setup();
        var raw = new SimulatedNetworkTransport(s.Hub);
        var peer = raw.Connect("localhost", 1);
        s.Server.Update();
        raw.Inject(peer, [99, 1, 2, 3]);
        s.Server.Update();
        Assert.StartsWith("ProtocolViolation", s.Server.LastRejection);

        var early = new SimulatedNetworkTransport(s.Hub);
        var earlyPeer = early.Connect("localhost", 1);
        s.Server.Update();
        early.Inject(earlyPeer, PacketCodec.Encode(new ReadyPacket(1)));
        s.Server.Update();
        Assert.Contains("unexpected Ready", s.Server.LastRejection);
        Assert.Empty(s.Joined);
    }

    [Fact]
    public void DeadlinesEndStuckConnectionsAndHandshakes()
    {
        var s = new Setup();
        // A client that never gets an answer gives up after the connect timeout.
        s.Hub.Blackhole = true;
        var lost = s.Client();
        lost.Connect("localhost", 1, "Lost");
        s.Pump(lost);
        Assert.Equal(ClientState.Connecting, lost.State);
        s.Now += new NetworkOptions().ConnectTimeoutSeconds + 1;
        s.Pump(lost);
        Assert.Equal(ClientState.Failed, lost.State);
        Assert.Contains("did not answer", lost.FailureReason);
        s.Hub.Blackhole = false;

        // A peer that connects but never says hello is dropped by the server.
        var silent = new SimulatedNetworkTransport(s.Hub);
        silent.Connect("localhost", 1);
        s.Server.Update();
        s.Now += new NetworkOptions().HandshakeTimeoutSeconds + 1;
        s.Server.Update();
        Assert.StartsWith("HandshakeTimeout", s.Server.LastRejection);
    }

    [Fact]
    public void AKickedPlayerHearsWhy()
    {
        var s = new Setup();
        var client = s.Client();
        client.Connect("localhost", 1, "A");
        s.Pump(client);
        s.Server.Kick(Assert.Single(s.Joined), GoodbyeReason.Stopping, "server stopping");
        s.Pump(client);
        Assert.Contains("server stopping", client.FailureReason);
        Assert.Equal(GoodbyeReason.Stopping, client.Goodbye);
        Assert.Equal(ClientState.Disconnected, client.State);
        Assert.Single(s.Left);
    }
}
