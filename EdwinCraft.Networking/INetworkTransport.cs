namespace EdwinCraft.Networking;

/// <summary>A connection as the transport knows it. Not a player identity: ids can be reused after a disconnect.</summary>
public readonly record struct PeerHandle(int Id);

/// <summary>How a message is delivered (see <see cref="Protocol"/> for which channel uses which).</summary>
public enum Delivery : byte
{
    /// <summary>Arrives once, in order with the other reliable ordered messages of its channel.</summary>
    ReliableOrdered,
    /// <summary>May be lost; an older message never arrives after a newer one.</summary>
    Sequenced,
    /// <summary>Arrives once, in any order.</summary>
    ReliableUnordered,
}

/// <summary>Result of <see cref="INetworkTransport.TrySend"/>.</summary>
public enum SendResult : byte
{
    /// <summary>The bytes were copied and queued.</summary>
    Sent,
    /// <summary>The peer's queue is full; try again later or drop the message.</summary>
    Backpressure,
    /// <summary>The payload is larger than the configured message limit.</summary>
    TooLarge,
    /// <summary>No such connected peer, or the transport is not running.</summary>
    NotConnected,
}

/// <summary>Why a connection ended.</summary>
public enum DisconnectCause : byte
{
    /// <summary>This side called <see cref="INetworkTransport.Disconnect"/> or stopped.</summary>
    Local,
    /// <summary>The other side closed the connection.</summary>
    Remote,
    /// <summary>Nothing arrived for the disconnect timeout.</summary>
    Timeout,
    /// <summary>The server could not be reached (no answer, unknown host, unreachable network).</summary>
    ConnectionFailed,
    /// <summary>The server answered but refused the connection (wrong key or protocol, or no free slot).</summary>
    Rejected,
}

/// <summary>
/// Receives transport events during <see cref="INetworkTransport.PollEvents"/>, synchronously on the polling thread.
/// A received payload is only valid during the call: copy what must be kept.
/// </summary>
public interface ITransportEventSink
{
    void OnConnected(PeerHandle peer);
    void OnDisconnected(PeerHandle peer, DisconnectCause cause);
    void OnReceived(PeerHandle peer, byte channel, ReadOnlySpan<byte> payload);
}

/// <summary>
/// Datagram transport between a server and its clients: start, connect, poll events, send with an admission result,
/// disconnect and stop. Implementations hide their library's types (only <see cref="LiteNetTransport"/> uses
/// LiteNetLib). All methods run on the owner thread; events are only delivered inside <see cref="PollEvents"/>.
/// </summary>
public interface INetworkTransport : IDisposable
{
    /// <summary>Whether the transport is started.</summary>
    bool IsRunning { get; }

    /// <summary>The bound local port once started.</summary>
    int LocalPort { get; }

    /// <summary>Starts listening for clients on <paramref name="port"/> (0 = any free port). Returns false when binding failed.</summary>
    bool StartServer(int port);

    /// <summary>Starts as a client and begins connecting; the result arrives as a connected or disconnected event.</summary>
    PeerHandle Connect(string host, int port);

    /// <summary>Delivers queued events to <paramref name="sink"/> on the calling thread.</summary>
    void PollEvents(ITransportEventSink sink);

    /// <summary>Copies and queues <paramref name="payload"/> before returning.</summary>
    SendResult TrySend(PeerHandle peer, byte channel, Delivery delivery, ReadOnlySpan<byte> payload);

    /// <summary>Closes one connection; a disconnected event follows.</summary>
    void Disconnect(PeerHandle peer);

    /// <summary>Closes all connections and the socket. Harmless to call twice.</summary>
    void Stop();
}
