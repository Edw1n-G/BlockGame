using System.Diagnostics;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Networking;
using EdwinCraft.Systems;

namespace EdwinCraft.Tests;

/// <summary>Joining a server whose world has far more changes than the network takes at once.</summary>
public class LargeWorldJoinTests
{
    private static readonly WorldDescription World = new(1, "graph", 100, true, true, true, true, true, 60, 10f);

    [Fact]
    public void NothingIsLostOrOvertaken_WhenThereIsMoreToSendThanTheTransportTakes()
    {
        const int packets = 150;
        var options = new NetworkOptions { Port = 0 };
        using var server = new NetworkServer(new LiteNetTransport(options), options, 5, World);
        Assert.True(server.Start());
        server.PlayerJoined += player =>
        {
            for (int p = 0; p < packets; p++)
                Assert.Equal(SendResult.Sent, server.Send(player, new BlockChangesPacket(player.ConnectionGeneration, 0,
                    [.. Enumerable.Range(0, Protocol.MaxBlockChangesPerPacket).Select(i => new BlockChange(i, p, 0, 1))])));
        };
        using var client = new NetworkClient(new LiteNetTransport(new NetworkOptions()), new NetworkOptions(), 5);
        var received = new List<int>();
        client.PacketReceived += packet => received.Add(((BlockChangesPacket)packet).Changes[0].Y);
        client.Connect("127.0.0.1", server.Port, "A");
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < 15 && received.Count < packets)
        {
            server.Update();
            client.Update();
            Thread.Sleep(1);
        }
        Assert.Equal(Enumerable.Range(0, packets), received);
    }

    [Fact]
    public void AConnectionThatNeverCatchesUpIsClosed()
    {
        var full = new FullTransport();
        using var server = new NetworkServer(full, new NetworkOptions(), 5, World, () => 0);
        ConnectedPlayer? player = null;
        server.PlayerJoined += p => player = p;
        ITransportEventSink sink = server;
        sink.OnConnected(new PeerHandle(1));
        using var client = new NetworkClient(new LoopTransport(sink, full), new NetworkOptions(), 5, () => 0);
        client.Connect("x", 1, "A");
        for (int i = 0; i < 4; i++) client.Update();
        Assert.NotNull(player);

        full.Full = true;
        var packet = new BlockChangesPacket(player.ConnectionGeneration, 0, new BlockChange[Protocol.MaxBlockChangesPerPacket]);
        int sent = 0;
        while (server.Send(player, packet) == SendResult.Sent) sent++;
        Assert.InRange(sent * (long)PacketCodec.Encode(packet).Length, NetworkServer.MaxWaitingBytes / 2, NetworkServer.MaxWaitingBytes);
        Assert.Empty(server.Players);
    }

    /// <summary>The server's side of one connection; has no room for reliable messages while <see cref="Full"/>.</summary>
    private sealed class FullTransport : INetworkTransport
    {
        public bool Full;
        public readonly Queue<byte[]> ToClient = new();
        public bool IsRunning => true;
        public int LocalPort => 1;
        public bool StartServer(int port) => true;
        public PeerHandle Connect(string host, int port) => new(1);
        public void PollEvents(ITransportEventSink sink) { }
        public SendResult TrySend(PeerHandle peer, byte channel, Delivery delivery, ReadOnlySpan<byte> payload)
        {
            if (Full) return SendResult.Backpressure;
            ToClient.Enqueue(payload.ToArray());
            return SendResult.Sent;
        }
        public void Disconnect(PeerHandle peer) { }
        public void Stop() { }
        public void Dispose() { }
    }

    private sealed class LoopTransport(ITransportEventSink server, FullTransport other) : INetworkTransport
    {
        private bool _connected;
        public bool IsRunning => true;
        public int LocalPort => 1;
        public bool StartServer(int port) => false;
        public PeerHandle Connect(string host, int port) => new(1);
        public void PollEvents(ITransportEventSink sink)
        {
            if (!_connected) { _connected = true; sink.OnConnected(new PeerHandle(1)); }
            while (other.ToClient.TryDequeue(out var message)) sink.OnReceived(new PeerHandle(1), 0, message);
        }
        public SendResult TrySend(PeerHandle peer, byte channel, Delivery delivery, ReadOnlySpan<byte> payload)
        {
            server.OnReceived(peer, channel, payload);
            return SendResult.Sent;
        }
        public void Disconnect(PeerHandle peer) { }
        public void Stop() { }
        public void Dispose() { }
    }

    [Fact]
    public void ChangesWaitForTheirChunk_AndTheNewestCounts()
    {
        var waiting = new WaitingBlocks();
        waiting.Add(new BlockChange(1, 2, 3, 7));
        waiting.Add(new BlockChange(1, 2, 3, 8));
        waiting.Add(new BlockChange(-1, 2, 3, 9));
        waiting.Add(new BlockChange(0, 0, 0, 0));
        Assert.Equal(3, waiting.Count);
        var applied = new List<(int, int, int, ushort)>();
        waiting.Take(_ => false, (x, y, z, b) => applied.Add((x, y, z, b)));
        Assert.Empty(applied);
        waiting.Take(chunk => chunk == ChunkData.WorldToChunkCoord(0, 0, 0), (x, y, z, b) => applied.Add((x, y, z, b)));
        Assert.Equal(new List<(int, int, int, ushort)> { (0, 0, 0, 0), (1, 2, 3, 8) }, applied.Order());
        Assert.Equal(1, waiting.Count);
        waiting.Take(_ => true, (x, y, z, b) => applied.Add((x, y, z, b)));
        Assert.Equal((0, 3), (waiting.Count, applied.Count));
    }
}
