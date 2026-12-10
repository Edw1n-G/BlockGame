using System.Net;
using System.Net.Sockets;
using LiteNetLib;

namespace EdwinCraft.Networking;

/// <summary>
/// <see cref="INetworkTransport"/> over LiteNetLib (UDP). The only file that uses LiteNetLib types. Events are queued
/// by LiteNetLib's I/O thread and delivered in <see cref="PollEvents"/> on the owner thread (no unsynced callbacks);
/// received bytes are handed to the sink and the reader is recycled right after it returns.
/// </summary>
public sealed class LiteNetTransport : INetworkTransport
{
    private readonly NetworkOptions _options;
    private readonly Listener _listener;
    private readonly NetManager _manager;
    private readonly Dictionary<int, NetPeer> _peers = new();
    private int _acceptLimit;

    public LiteNetTransport(NetworkOptions options)
    {
        _options = options.Validate();
        _listener = new Listener(this);
        _manager = new NetManager(_listener)
        {
            ChannelsCount = Protocol.ChannelCount,
            UnsyncedEvents = false,
            AutoRecycle = false,
            DisconnectTimeout = options.DisconnectTimeoutMilliseconds,
            IPv6Enabled = false,
        };
    }

    public bool IsRunning => _manager.IsRunning;

    public int LocalPort => _manager.IsRunning ? _manager.LocalPort : 0;

    public bool StartServer(int port)
    {
        if (_manager.IsRunning) throw new InvalidOperationException("already started");
        _acceptLimit = _options.MaxPlayers;
        return _manager.Start(IPAddress.Any, IPAddress.IPv6Any, port);
    }

    public PeerHandle Connect(string host, int port)
    {
        if (!_manager.IsRunning && !_manager.Start()) throw new InvalidOperationException("could not open a UDP socket");
        _acceptLimit = 0; // A client never accepts incoming connections.
        var peer = _manager.Connect(host, port, Protocol.ConnectionKey)
                   ?? throw new InvalidOperationException($"could not start connecting to {host}:{port}");
        _peers[peer.Id] = peer;
        return new PeerHandle(peer.Id);
    }

    private ITransportEventSink? _sink;

    public void PollEvents(ITransportEventSink sink)
    {
        if (!_manager.IsRunning) return;
        _sink = sink;
        try { _manager.PollEvents(); }
        finally { _sink = null; }
    }

    public SendResult TrySend(PeerHandle peer, byte channel, Delivery delivery, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > _options.MaxMessageBytes) return SendResult.TooLarge;
        if (!_peers.TryGetValue(peer.Id, out var netPeer) || netPeer.ConnectionState != ConnectionState.Connected)
            return SendResult.NotConnected;
        if (channel >= Protocol.ChannelCount) throw new ArgumentOutOfRangeException(nameof(channel));
        var method = delivery switch
        {
            Delivery.ReliableOrdered => DeliveryMethod.ReliableOrdered,
            Delivery.Sequenced => DeliveryMethod.Sequenced,
            _ => DeliveryMethod.ReliableUnordered,
        };
        if (delivery != Delivery.Sequenced
            && netPeer.GetPacketsCountInReliableQueue(channel, delivery == Delivery.ReliableOrdered) >= _options.MaxQueuedPacketsPerChannel)
            return SendResult.Backpressure;
        // LiteNetLib copies the span into its own packets before returning.
        netPeer.Send(payload, channel, method);
        return SendResult.Sent;
    }

    public void Disconnect(PeerHandle peer)
    {
        if (_peers.TryGetValue(peer.Id, out var netPeer)) netPeer.Disconnect();
    }

    public void Stop()
    {
        if (_manager.IsRunning) _manager.Stop(true);
        _peers.Clear();
    }

    public void Dispose() => Stop();

    private static DisconnectCause Cause(DisconnectReason reason) => reason switch
    {
        DisconnectReason.DisconnectPeerCalled => DisconnectCause.Local,
        DisconnectReason.Timeout => DisconnectCause.Timeout,
        DisconnectReason.ConnectionFailed or DisconnectReason.ConnectionRejected or DisconnectReason.HostUnreachable
            or DisconnectReason.NetworkUnreachable or DisconnectReason.InvalidProtocol or DisconnectReason.UnknownHost => DisconnectCause.ConnectionFailed,
        _ => DisconnectCause.Remote,
    };

    private sealed class Listener(LiteNetTransport owner) : INetEventListener
    {
        public void OnConnectionRequest(ConnectionRequest request)
        {
            // The real admission (version, content, capacity) is the application handshake; this only drops strangers
            // and keeps a few slots of headroom so a full server can still say why it is full.
            if (owner._peers.Count < owner._acceptLimit + 2) request.AcceptIfKey(Protocol.ConnectionKey);
            else request.Reject();
        }

        public void OnPeerConnected(NetPeer peer)
        {
            owner._peers[peer.Id] = peer;
            owner._sink?.OnConnected(new PeerHandle(peer.Id));
        }

        public void OnPeerDisconnected(NetPeer peer, DisconnectInfo info)
        {
            owner._peers.Remove(peer.Id);
            owner._sink?.OnDisconnected(new PeerHandle(peer.Id), Cause(info.Reason));
        }

        public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channel, DeliveryMethod method)
        {
            try { owner._sink?.OnReceived(new PeerHandle(peer.Id), channel, reader.GetRemainingBytesSpan()); }
            finally { reader.Recycle(); }
        }

        public void OnNetworkError(IPEndPoint endPoint, SocketError socketError) { }
        public void OnNetworkReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader, UnconnectedMessageType messageType) => reader.Recycle();
        public void OnNetworkLatencyUpdate(NetPeer peer, int latency) { }
        public void OnMessageDelivered(NetPeer peer, object userData) { }
        public void OnNtpResponse(LiteNetLib.Utils.NtpPacket packet) { }
        public void OnPeerAddressChanged(NetPeer peer, IPEndPoint previousAddress) { }
    }
}
