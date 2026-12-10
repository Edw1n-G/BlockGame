using EdwinCraft.Networking;

namespace EdwinCraft.Tests;

/// <summary>
/// Test-only in-memory transport. A server and its clients share one <see cref="Hub"/>; messages arrive on the next
/// <see cref="PollEvents"/> of the receiving side, in send order. Tests can drop all traffic to simulate a dead link.
/// </summary>
internal sealed class SimulatedNetworkTransport : INetworkTransport
{
    internal sealed class Hub
    {
        public SimulatedNetworkTransport? Server;
        public int NextPeerId = 1;
        /// <summary>When true, nothing is delivered (connects and messages are lost).</summary>
        public bool Blackhole;
        /// <summary>Share of sequenced (unreliable) messages that are lost.</summary>
        public double LossRate;
        /// <summary>Share of sequenced messages that arrive twice.</summary>
        public double DuplicateRate;
        public Random Random = new(1);
    }

    private readonly Hub _hub;
    private readonly Queue<Action<ITransportEventSink>> _inbox = new();
    // Peer id on this side -> (other transport, our id there).
    private readonly Dictionary<int, (SimulatedNetworkTransport Other, int RemoteId)> _links = new();

    public SimulatedNetworkTransport(Hub hub) => _hub = hub;

    public bool IsRunning { get; private set; }
    public int LocalPort => IsRunning ? 1 : 0;
    public List<byte[]> Sent { get; } = new();

    public bool StartServer(int port)
    {
        IsRunning = true;
        _hub.Server = this;
        return true;
    }

    public PeerHandle Connect(string host, int port)
    {
        IsRunning = true;
        int mine = _hub.NextPeerId++, theirs = _hub.NextPeerId++;
        var server = _hub.Server;
        if (server == null || _hub.Blackhole) return new PeerHandle(mine); // Never connects: the client's deadline handles it.
        _links[mine] = (server, theirs);
        server._links[theirs] = (this, mine);
        server._inbox.Enqueue(s => s.OnConnected(new PeerHandle(theirs)));
        _inbox.Enqueue(s => s.OnConnected(new PeerHandle(mine)));
        return new PeerHandle(mine);
    }

    public void PollEvents(ITransportEventSink sink)
    {
        int count = _inbox.Count; // Messages queued while polling wait for the next poll.
        for (int i = 0; i < count; i++) _inbox.Dequeue()(sink);
    }

    public SendResult TrySend(PeerHandle peer, byte channel, Delivery delivery, ReadOnlySpan<byte> payload)
    {
        if (!_links.TryGetValue(peer.Id, out var link)) return SendResult.NotConnected;
        byte[] copy = payload.ToArray();
        Sent.Add(copy);
        if (_hub.Blackhole) return SendResult.Sent;
        if (delivery == Delivery.Sequenced && _hub.LossRate > 0 && _hub.Random.NextDouble() < _hub.LossRate) return SendResult.Sent;
        link.Other._inbox.Enqueue(s => s.OnReceived(new PeerHandle(link.RemoteId), channel, copy));
        if (delivery == Delivery.Sequenced && _hub.DuplicateRate > 0 && _hub.Random.NextDouble() < _hub.DuplicateRate)
            link.Other._inbox.Enqueue(s => s.OnReceived(new PeerHandle(link.RemoteId), channel, copy));
        return SendResult.Sent;
    }

    /// <summary>Delivers raw bytes as if the peer had sent them (malformed input tests).</summary>
    public void Inject(PeerHandle peer, byte[] payload)
    {
        var link = _links[peer.Id];
        link.Other._inbox.Enqueue(s => s.OnReceived(new PeerHandle(link.RemoteId), Protocol.ControlChannel, payload));
    }

    public void Disconnect(PeerHandle peer)
    {
        if (!_links.Remove(peer.Id, out var link)) return;
        link.Other._links.Remove(link.RemoteId);
        _inbox.Enqueue(s => s.OnDisconnected(peer, DisconnectCause.Local));
        link.Other._inbox.Enqueue(s => s.OnDisconnected(new PeerHandle(link.RemoteId), DisconnectCause.Remote));
    }

    public void Stop()
    {
        foreach (int id in _links.Keys.ToList()) Disconnect(new PeerHandle(id));
        IsRunning = false;
    }

    public void Dispose() => Stop();
}
