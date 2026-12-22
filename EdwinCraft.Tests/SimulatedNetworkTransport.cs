using EdwinCraft.Networking;

namespace EdwinCraft.Tests;

/// <summary>
/// Test-only in-memory transport. A server and its clients share one <see cref="Hub"/>; messages arrive on the next
/// <see cref="PollEvents"/> of the receiving side, in send order. Tests can drop all traffic to simulate a dead link, or
/// make messages late: then a sequenced one that a newer one overtook is lost, and reliable ones wait for each other.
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
        /// <summary>Clock for <see cref="Latency"/>; without one, messages arrive on the next poll.</summary>
        public Func<double>? Now;
        /// <summary>Shortest way of a message in seconds, and up to how much longer it can take.</summary>
        public double Latency, Jitter;
        internal double Arrival() => Now == null ? 0 : Now() + Latency + Jitter * Random.NextDouble();
    }

    private readonly Hub _hub;
    private readonly Queue<Action<ITransportEventSink>> _inbox = new();
    // Late messages by arrival; a message's number says which one was sent first.
    private readonly PriorityQueue<(PeerHandle From, byte Channel, bool Sequenced, long Number, byte[] Payload), (double At, long Number)> _late = new();
    private readonly Dictionary<(int Peer, byte Channel), (long Newest, double LastReliable)> _channels = new();
    private long _sent;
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
        while (_late.TryPeek(out var message, out var when) && when.At <= _hub.Now!())
        {
            _late.Dequeue();
            var channel = _channels.GetValueOrDefault((message.From.Id, message.Channel));
            if (message.Sequenced)
            {
                if (message.Number < channel.Newest) continue;
                _channels[(message.From.Id, message.Channel)] = channel with { Newest = message.Number };
            }
            sink.OnReceived(message.From, message.Channel, message.Payload);
        }
    }

    public SendResult TrySend(PeerHandle peer, byte channel, Delivery delivery, ReadOnlySpan<byte> payload)
    {
        if (!_links.TryGetValue(peer.Id, out var link)) return SendResult.NotConnected;
        byte[] copy = payload.ToArray();
        Sent.Add(copy);
        if (_hub.Blackhole) return SendResult.Sent;
        if (delivery == Delivery.Sequenced && _hub.LossRate > 0 && _hub.Random.NextDouble() < _hub.LossRate) return SendResult.Sent;
        if (_hub.Now != null)
        {
            link.Other.ArriveLater(new PeerHandle(link.RemoteId), channel, delivery == Delivery.Sequenced, ++_sent, copy);
            return SendResult.Sent;
        }
        link.Other._inbox.Enqueue(s => s.OnReceived(new PeerHandle(link.RemoteId), channel, copy));
        if (delivery == Delivery.Sequenced && _hub.DuplicateRate > 0 && _hub.Random.NextDouble() < _hub.DuplicateRate)
            link.Other._inbox.Enqueue(s => s.OnReceived(new PeerHandle(link.RemoteId), channel, copy));
        return SendResult.Sent;
    }

    private void ArriveLater(PeerHandle from, byte channel, bool sequenced, long number, byte[] payload)
    {
        double at = _hub.Arrival();
        if (!sequenced)
        {
            var state = _channels.GetValueOrDefault((from.Id, channel));
            at = Math.Max(at, state.LastReliable);
            _channels[(from.Id, channel)] = state with { LastReliable = at };
        }
        _late.Enqueue((from, channel, sequenced, number, payload), (at, number));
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
