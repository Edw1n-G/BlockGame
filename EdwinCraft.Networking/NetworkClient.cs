namespace EdwinCraft.Networking;

/// <summary>Where a client is in the connection protocol.</summary>
public enum ClientState
{
    Disconnected,
    Connecting,
    Handshaking,
    /// <summary>Welcomed, and the planet of the world is on its way (<see cref="NetworkClient.PlanetDone"/>).</summary>
    Downloading,
    /// <summary>Welcomed: world and rules are known; waiting for the first player snapshot (world data comes in a later step).</summary>
    Synchronizing,
    /// <summary>Player snapshots arrive: the client knows where it is and sends input.</summary>
    Playing,
    Disconnecting,
    Failed,
}

/// <summary>
/// Client side of the connection protocol: connect with a deadline, send the hello, accept the welcome (or a
/// rejection), answer ready, and disconnect cleanly. Gameplay packets are only accepted after the welcome and only
/// with the current connection generation. Owner-thread only: call <see cref="Update"/> every frame.
/// </summary>
public sealed class NetworkClient : ITransportEventSink, IDisposable
{
    private readonly INetworkTransport _transport;
    private readonly NetworkOptions _options;
    private readonly ulong _contentFingerprint;
    private readonly string _mods;
    private readonly Func<double> _clock;
    private PeerHandle _server;
    private double _deadline;
    private readonly ClientIdentity _identity;
    private bool _proved;

    public ClientState State { get; private set; } = ClientState.Disconnected;
    /// <summary>The server's welcome once the handshake succeeded.</summary>
    public WelcomePacket? Welcome { get; private set; }
    /// <summary>Why the connection failed or ended, readable for the UI.</summary>
    public string? FailureReason { get; private set; }
    /// <summary>The server's reject reason when it turned this client away.</summary>
    public RejectReason? Rejection { get; private set; }
    /// <summary>What the server added to it.</summary>
    public string? RejectionDetail { get; private set; }
    /// <summary>What the server said when it ended the connection; null when it did not (cut off, or still connected).</summary>
    public GoodbyeReason? Goodbye { get; private set; }

    /// <summary>Whether this client has a server's planet from before; without it every planet is fetched.</summary>
    public Func<PlanetOffer, bool>? HasPlanet { get; set; }
    /// <summary>The contents of the planet's file once fetched; null when the world has none or <see cref="HasPlanet"/> knew it.</summary>
    public byte[]? Planet { get; private set; }
    /// <summary>How much of the planet arrived, 0..1.</summary>
    public float PlanetDone => _download?.Done ?? 0;
    private PlanetDownload? _download;

    /// <summary>A gameplay packet of the current connection arrived (player snapshots, later world data).</summary>
    public event Action<Packet>? PacketReceived;

    /// <param name="mods">The mods this game has that a server must have, too (<c>ModSet.SharedMods</c>).</param>
    /// <param name="identity">Proves the player's name; null is a new one for this client only.</param>
    public NetworkClient(INetworkTransport transport, NetworkOptions options, ulong contentFingerprint, Func<double>? clock = null, ClientIdentity? identity = null, string mods = "")
    {
        _identity = identity ?? ClientIdentity.Create();
        _transport = transport;
        _options = options.Validate();
        _contentFingerprint = contentFingerprint;
        _mods = mods;
        _clock = clock ?? (() => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency);
    }

    private string _name = "";

    /// <summary>Starts connecting; watch <see cref="State"/>.</summary>
    public void Connect(string host, int port, string playerName)
    {
        if (State is not (ClientState.Disconnected or ClientState.Failed)) throw new InvalidOperationException($"cannot connect while {State}");
        _name = playerName;
        Welcome = null;
        FailureReason = null;
        Rejection = null;
        Goodbye = null;
        _proved = false;
        (Planet, _download) = (null, null);
        State = ClientState.Connecting;
        _deadline = _clock() + _options.ConnectTimeoutSeconds;
        _server = _transport.Connect(host, port);
    }

    /// <summary>Polls the transport and enforces the connect and handshake deadlines.</summary>
    public void Update()
    {
        _transport.PollEvents(this);
        if (State == ClientState.Downloading) AskForPlanet();
        if (State is ClientState.Connecting or ClientState.Handshaking or ClientState.Downloading && _clock() > _deadline)
            Fail(State switch
            {
                ClientState.Connecting => "the server did not answer",
                ClientState.Downloading => "the planet stopped arriving",
                _ => "the handshake took too long",
            });
    }

    /// <summary>Sends a gameplay packet to the server on its protocol channel.</summary>
    public SendResult Send(Packet packet)
    {
        if (State is not (ClientState.Synchronizing or ClientState.Playing)) return SendResult.NotConnected;
        var (channel, delivery) = Protocol.Route(packet.Id);
        return _transport.TrySend(_server, channel, delivery, PacketCodec.Encode(packet));
    }

    /// <summary>Says goodbye and closes the connection; <see cref="State"/> becomes Disconnected once it closed.</summary>
    public void Disconnect()
    {
        if (State is ClientState.Disconnected or ClientState.Failed or ClientState.Disconnecting) return;
        if (Welcome != null) SendRaw(new GoodbyePacket(Welcome.ConnectionGeneration, GoodbyeReason.Leaving, "leaving"));
        State = ClientState.Disconnecting;
        _transport.Disconnect(_server);
    }

    void ITransportEventSink.OnConnected(PeerHandle peer)
    {
        if (peer != _server || State != ClientState.Connecting) return;
        State = ClientState.Handshaking;
        _deadline = _clock() + _options.HandshakeTimeoutSeconds;
        SendRaw(new HelloPacket(Protocol.Version, _name, _contentFingerprint, _mods.Length > Protocol.MaxModsLength ? _mods[..Protocol.MaxModsLength] : _mods));
    }

    void ITransportEventSink.OnDisconnected(PeerHandle peer, DisconnectCause cause)
    {
        if (peer != _server) return;
        if (State == ClientState.Disconnecting) { State = ClientState.Disconnected; return; }
        if (State is ClientState.Failed or ClientState.Disconnected) return;
        FailureReason ??= cause switch
        {
            DisconnectCause.ConnectionFailed => "the server did not answer (check address, UDP port forwarding and firewall)",
            DisconnectCause.Rejected => "the server refused the connection (different game version, or full)",
            DisconnectCause.Timeout => "the connection timed out",
            _ => "the server closed the connection",
        };
        State = ClientState.Failed;
    }

    void ITransportEventSink.OnReceived(PeerHandle peer, byte channel, ReadOnlySpan<byte> payload)
    {
        if (peer != _server || State is ClientState.Failed or ClientState.Disconnected) return;
        if (!PacketCodec.TryDecode(payload, out var packet, out string? error))
        {
            Fail($"bad message from the server: {error}");
            return;
        }
        switch (State, packet)
        {
            case (ClientState.Handshaking, ChallengePacket challenge) when !_proved:
                _proved = true;
                SendRaw(new ProofPacket(_identity.PublicKey, _identity.Sign(challenge.Challenge, _name)));
                break;
            case (ClientState.Handshaking, WelcomePacket welcome) when _proved:
                Welcome = welcome;
                if (welcome.World.Planet is { } offer && HasPlanet?.Invoke(offer) != true)
                {
                    _download = new PlanetDownload(offer);
                    State = ClientState.Downloading;
                    _deadline = _clock() + _options.HandshakeTimeoutSeconds;
                }
                else GetReady();
                break;
            case (ClientState.Downloading, PlanetPartPacket part) when part.ConnectionGeneration == Welcome!.ConnectionGeneration:
                if (!_download!.Take(part.Part, part.Data, _clock())) Fail("the server sent a part of the planet that was not asked for");
                else if (!_download.Complete) _deadline = _clock() + _options.HandshakeTimeoutSeconds; // Every part gives the others their time.
                else if ((Planet = _download.File) == null) Fail("the planet arrived damaged");
                else GetReady();
                break;
            case (_, RejectPacket reject):
                Rejection = reject.Reason;
                RejectionDetail = reject.Detail;
                Fail($"{reject.Reason}: {reject.Detail}");
                break;
            case (ClientState.Downloading or ClientState.Synchronizing or ClientState.Playing, GoodbyePacket bye) when bye.ConnectionGeneration == Welcome!.ConnectionGeneration:
                FailureReason = $"the server said goodbye: {bye.Detail}";
                Goodbye = bye.Reason;
                State = ClientState.Disconnecting;
                _transport.Disconnect(_server);
                break;
            case (ClientState.Synchronizing or ClientState.Playing, PlayerSnapshotPacket snapshot):
                if (snapshot.ConnectionGeneration != Welcome!.ConnectionGeneration) break;
                State = ClientState.Playing;
                PacketReceived?.Invoke(snapshot);
                break;
            case (ClientState.Synchronizing or ClientState.Playing, BlockChangesPacket changes):
                if (changes.ConnectionGeneration == Welcome!.ConnectionGeneration) PacketReceived?.Invoke(changes);
                break;
            case (ClientState.Synchronizing or ClientState.Playing, TreeChangesPacket trees):
                if (trees.ConnectionGeneration == Welcome!.ConnectionGeneration) PacketReceived?.Invoke(trees);
                break;
            case (ClientState.Synchronizing or ClientState.Playing, TreeHistoryPacket history):
                if (history.ConnectionGeneration == Welcome!.ConnectionGeneration) PacketReceived?.Invoke(history);
                break;
            case (ClientState.Synchronizing or ClientState.Playing, ChestContentsPacket chest):
                if (chest.ConnectionGeneration == Welcome!.ConnectionGeneration) PacketReceived?.Invoke(chest);
                break;
            case (ClientState.Synchronizing or ClientState.Playing, PlayerHitPacket hit):
                if (hit.ConnectionGeneration == Welcome!.ConnectionGeneration) PacketReceived?.Invoke(hit);
                break;
            case (ClientState.Synchronizing or ClientState.Playing, WorldClockPacket clock):
                if (clock.ConnectionGeneration == Welcome!.ConnectionGeneration) PacketReceived?.Invoke(clock);
                break;
            case (ClientState.Synchronizing or ClientState.Playing, ChatLinePacket line):
                if (line.ConnectionGeneration == Welcome!.ConnectionGeneration) PacketReceived?.Invoke(line);
                break;
            case (ClientState.Synchronizing or ClientState.Playing, PlayerListPacket list):
                if (list.ConnectionGeneration == Welcome!.ConnectionGeneration) PacketReceived?.Invoke(list);
                break;
            case (ClientState.Synchronizing or ClientState.Playing, BelongingsPacket belongings):
                if (belongings.ConnectionGeneration == Welcome!.ConnectionGeneration) PacketReceived?.Invoke(belongings);
                break;
            case (ClientState.Synchronizing or ClientState.Playing, NpcKindsPacket or NpcHomesPacket or NpcSnapshotPacket or NpcHurtPacket):
                uint generation = packet switch
                {
                    NpcKindsPacket kinds => kinds.ConnectionGeneration,
                    NpcHomesPacket homes => homes.ConnectionGeneration,
                    NpcSnapshotPacket npcs => npcs.ConnectionGeneration,
                    _ => ((NpcHurtPacket)packet).ConnectionGeneration,
                };
                if (generation == Welcome!.ConnectionGeneration) PacketReceived?.Invoke(packet);
                break;
            case (ClientState.Disconnecting, _):
                break;
            default:
                Fail($"unexpected {packet!.Id} while {State}");
                break;
        }
    }

    private void GetReady()
    {
        State = ClientState.Synchronizing;
        SendRaw(new ReadyPacket(Welcome!.ConnectionGeneration));
    }

    // Once per update, so that many parts fit into one request.
    private void AskForPlanet()
    {
        if (_download!.Ask(_clock()) is (var first, > 0 and var count)) SendRaw(new PlanetRequestPacket(Welcome!.ConnectionGeneration, first, count));
    }

    private void SendRaw(Packet packet)
    {
        var (channel, delivery) = Protocol.Route(packet.Id);
        _transport.TrySend(_server, channel, delivery, PacketCodec.Encode(packet));
    }

    private void Fail(string reason)
    {
        FailureReason ??= reason;
        State = ClientState.Failed;
        _transport.Disconnect(_server);
    }

    public void Dispose() => _transport.Stop();
}
