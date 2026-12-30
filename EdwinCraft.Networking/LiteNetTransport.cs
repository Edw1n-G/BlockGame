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
    private readonly Action<string>? _log;
    private int _acceptLimit;

    /// <param name="log">Optional diagnostics (incoming connection requests, rejections, socket errors), e.g. for a server console.</param>
    public LiteNetTransport(NetworkOptions options, Action<string>? log = null)
    {
        _options = options.Validate();
        _log = log;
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
        // Unlike reliable ones, these are never split, and LiteNetLib throws. One player's packet must not end the server.
        if (delivery == Delivery.Sequenced && payload.Length > netPeer.GetMaxSinglePacketSize(method)) return SendResult.TooLarge;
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
        DisconnectReason.ConnectionFailed or DisconnectReason.HostUnreachable
            or DisconnectReason.NetworkUnreachable or DisconnectReason.UnknownHost => DisconnectCause.ConnectionFailed,
        DisconnectReason.ConnectionRejected or DisconnectReason.InvalidProtocol => DisconnectCause.Rejected,
        _ => DisconnectCause.Remote,
    };

    private sealed class Listener(LiteNetTransport owner) : INetEventListener
    {
        public void OnConnectionRequest(ConnectionRequest request)
        {
            // The real admission (version, content, capacity) is the application handshake; this only drops strangers
            // and keeps a few slots of headroom so a full server can still say why it is full.
            var from = request.RemoteEndPoint;
            if (owner._peers.Count >= owner._acceptLimit + 2)
            {
                owner._log?.Invoke($"[Net] Connection request from {from} rejected: no free slot.");
                request.Reject();
                return;
            }
            if (request.AcceptIfKey(Protocol.ConnectionKey) == null)
                owner._log?.Invoke($"[Net] Connection request from {from} rejected: wrong connection key (not an EdwinCraft client?).");
            else
                owner._log?.Invoke($"[Net] Connection request from {from} accepted.");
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

        public void OnNetworkError(IPEndPoint endPoint, SocketError socketError) =>
            owner._log?.Invoke($"[Net] Socket error {socketError} with {endPoint}.");
        public void OnNetworkReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader, UnconnectedMessageType messageType) => reader.Recycle();
        public void OnNetworkLatencyUpdate(NetPeer peer, int latency) { }
        public void OnMessageDelivered(NetPeer peer, object userData) { }
        public void OnNtpResponse(LiteNetLib.Utils.NtpPacket packet) { }
        public void OnPeerAddressChanged(NetPeer peer, IPEndPoint previousAddress) { }
    }
}
