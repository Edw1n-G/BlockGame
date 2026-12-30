namespace EdwinCraft.Networking;

/// <summary>A player admitted by the server: identity comes from the connection, never from packet contents.</summary>
/// <param name="KeyId">The key the player proved to have (<see cref="ClientIdentity.KeyId"/>).</param>
public sealed record ConnectedPlayer(int PlayerId, PeerHandle Peer, string Name, uint ConnectionGeneration, string KeyId = "");

/// <summary>
/// Server side of the connection protocol (step 2 of docs/networking-plan.md): peer lifecycle, the handshake with its
/// deadline, version and content checks, player assignment and clean disconnects. Gameplay messages from joined players
/// are handed to <see cref="PacketReceived"/>; everything else a peer sends before it joined is a protocol violation.
/// Owner-thread only: call <see cref="Update"/> from the server loop.
/// </summary>
public sealed class NetworkServer : ITransportEventSink, IDisposable
{
    private enum Stage { Handshaking, AwaitingProof, AwaitingReady, Joined }

    private sealed class PeerState(PeerHandle peer, double deadline)
    {
        public PeerHandle Peer { get; } = peer;
        public Stage Stage { get; set; } = Stage.Handshaking;
        public double Deadline { get; set; } = deadline;
        public string Name { get; set; } = "";
        public string SentName { get; set; } = "";
        public byte[] Challenge { get; set; } = [];
        public ConnectedPlayer? Player { get; set; }
        public bool Closing { get; set; }
        /// <summary>The player already counts as gone although the connection still closes.</summary>
        public bool Left { get; set; }
        /// <summary>The parts of the planet it was sent.</summary>
        public System.Collections.BitArray? Parts { get; set; }
        /// <summary>When a closing peer is disconnected even if it did not hang up itself.</summary>
        public double CloseAt { get; set; }

        /// <summary>Reliable messages the transport had no room for yet, per channel in their order.</summary>
        public Dictionary<byte, Queue<(Delivery Delivery, byte[] Payload)>> Waiting { get; } = new();
        public long WaitingBytes { get; set; }
    }

    /// <summary>
    /// Seconds a rejected or kicked peer keeps its connection so the reason arrives: closing at once would drop the
    /// queued reliable message. The client hangs up itself when it reads the reason, usually much sooner.
    /// </summary>
    public const double LingerSeconds = 2;

    /// <summary>
    /// Most bytes that may wait for one player. A player who joins gets every change of the world at once (13 bytes for a
    /// block), far more than the transport takes; a connection that falls behind by more than this will not catch up.
    /// </summary>
    public const long MaxWaitingBytes = 64 * 1024 * 1024;

    private readonly INetworkTransport _transport;
    private readonly NetworkOptions _options;
    private readonly ulong _contentFingerprint;
    private readonly string _mods;
    private readonly WorldDescription _world;
    private readonly byte[] _planet;
    private readonly Func<double> _clock;
    private readonly Dictionary<PeerHandle, PeerState> _peers = new();
    private uint _nextGeneration = 1;
    private int _nextPlayerId = 1;

    /// <summary>Identifies this server world's lifetime; clients drop work tagged with another one.</summary>
    public ulong WorldSessionId { get; }

    /// <summary>A player finished the handshake.</summary>
    public event Action<ConnectedPlayer>? PlayerJoined;
    /// <summary>A joined player's connection ended.</summary>
    public event Action<ConnectedPlayer, DisconnectCause>? PlayerLeft;
    /// <summary>A joining client was turned away during the handshake (reason and detail, as sent to the client).</summary>
    public event Action<string>? JoinRejected;
    /// <summary>A joined player sent a gameplay packet (input, later block actions) with its current generation.</summary>
    public event Action<ConnectedPlayer, Packet>? PacketReceived;
    /// <summary>
    /// Why a player with this name and key (<see cref="ClientIdentity.KeyId"/>) may not join, or null when they may. Asked
    /// before a player is welcomed; names of players who are here now are checked already.
    /// </summary>
    public Func<string, string, RejectReason?>? Refuses { get; set; }

    /// <summary>Why the last peer was rejected or dropped, for logs and tests.</summary>
    public string? LastRejection { get; private set; }

    /// <summary>Joined players.</summary>
    public IEnumerable<ConnectedPlayer> Players => _peers.Values.Where(p => p.Stage == Stage.Joined && !p.Closing).Select(p => p.Player!);

    /// <param name="clock">Monotonic seconds for deadlines; tests pass their own.</param>
    /// <param name="planet">The <c>planet.bin</c> of the world, for clients that do not have it; null for a world without a planet.</param>
    /// <param name="mods">The mods every player must have, too (<c>ModSet.SharedMods</c>).</param>
    public NetworkServer(INetworkTransport transport, NetworkOptions options, ulong contentFingerprint, WorldDescription world,
        Func<double>? clock = null, ulong? worldSessionId = null, string mods = "", byte[]? planet = null)
    {
        _transport = transport;
        _options = options.Validate();
        _contentFingerprint = contentFingerprint;
        _mods = mods;
        if (planet?.Length > Protocol.MaxPlanetBytes) throw new ArgumentException("the planet is too large", nameof(planet));
        _planet = planet ?? [];
        _world = world with { Planet = planet == null ? null : PlanetOffer.Of(planet) };
        _clock = clock ?? (() => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency);
        WorldSessionId = worldSessionId ?? (ulong)Random.Shared.NextInt64();
    }

    /// <summary>Binds the port; false when that failed (port in use).</summary>
    public bool Start() => _transport.StartServer(_options.Port);

    /// <summary>The bound port (useful with port 0).</summary>
    public int Port => _transport.LocalPort;

    /// <summary>Polls the transport and drops peers whose handshake ran out of time.</summary>
    public void Update()
    {
        _transport.PollEvents(this);
        double now = _clock();
        foreach (var state in _peers.Values.ToList())
        {
            SendWaiting(state);
            if (state.Closing)
            {
                if (now > state.CloseAt) _transport.Disconnect(state.Peer);
            }
            else if (state.Stage != Stage.Joined && now > state.Deadline)
                Reject(state, RejectReason.HandshakeTimeout, "handshake took too long");
        }
    }

    /// <summary>
    /// Sends a packet to a joined player on its protocol channel. Reliable packets the transport has no room for wait here
    /// and count as sent: nothing after them on the same channel overtakes them, and nothing is lost.
    /// </summary>
    public SendResult Send(ConnectedPlayer player, Packet packet)
    {
        var (channel, delivery) = Protocol.Route(packet.Id);
        if (packet is PlanetPartPacket { Part: var part }) channel = Protocol.PlanetChannel(part);
        byte[] payload = PacketCodec.Encode(packet);
        if (delivery != Delivery.Sequenced && _peers.TryGetValue(player.Peer, out var state) && !state.Closing)
        {
            bool behind = state.Waiting.TryGetValue(channel, out var queue) && queue.Count > 0;
            var result = behind ? SendResult.Backpressure : _transport.TrySend(player.Peer, channel, delivery, payload);
            if (result != SendResult.Backpressure) return result;
            if (state.WaitingBytes + payload.Length > MaxWaitingBytes)
            {
                Kick(player, GoodbyeReason.TooSlow, "the connection is too slow");
                return SendResult.Backpressure;
            }
            if (queue == null) state.Waiting[channel] = queue = new();
            queue.Enqueue((delivery, payload));
            state.WaitingBytes += payload.Length;
            return SendResult.Sent;
        }
        return _transport.TrySend(player.Peer, channel, delivery, payload);
    }

    private void SendWaiting(PeerState state)
    {
        if (state.WaitingBytes == 0) return;
        foreach (var (channel, queue) in state.Waiting)
            while (queue.TryPeek(out var next) && _transport.TrySend(state.Peer, channel, next.Delivery, next.Payload) != SendResult.Backpressure)
            {
                queue.Dequeue();
                state.WaitingBytes -= next.Payload.Length;
            }
    }

    /// <summary>Says goodbye to a joined player and closes the connection.</summary>
    public void Kick(ConnectedPlayer player, GoodbyeReason reason, string detail)
    {
        if (!_peers.TryGetValue(player.Peer, out var state)) return;
        SendRaw(state, new GoodbyePacket(player.ConnectionGeneration, reason, detail));
        Linger(state);
    }

    void ITransportEventSink.OnConnected(PeerHandle peer) =>
        _peers[peer] = new PeerState(peer, _clock() + _options.HandshakeTimeoutSeconds);

    void ITransportEventSink.OnDisconnected(PeerHandle peer, DisconnectCause cause)
    {
        if (!_peers.Remove(peer, out var state)) return;
        if (state.Stage == Stage.Joined && !state.Left) PlayerLeft?.Invoke(state.Player!, cause);
    }

    void ITransportEventSink.OnReceived(PeerHandle peer, byte channel, ReadOnlySpan<byte> payload)
    {
        if (!_peers.TryGetValue(peer, out var state) || state.Closing) return;
        if (!PacketCodec.TryDecode(payload, out var packet, out string? error))
        {
            Reject(state, RejectReason.ProtocolViolation, error!);
            return;
        }
        switch (state.Stage, packet)
        {
            case (Stage.Handshaking, HelloPacket hello):
                OnHello(state, hello);
                break;
            case (Stage.AwaitingProof, ProofPacket proof):
                OnProof(state, proof);
                break;
            case (Stage.AwaitingReady, ReadyPacket ready) when ready.ConnectionGeneration == state.Player!.ConnectionGeneration:
                state.Stage = Stage.Joined;
                PlayerJoined?.Invoke(state.Player);
                break;
            // Once each, so nobody can ask for more than the planet.
            case (Stage.AwaitingReady, PlanetRequestPacket wanted) when wanted.ConnectionGeneration == state.Player!.ConnectionGeneration
                && MaySend(state, wanted):
                state.Deadline = _clock() + _options.HandshakeTimeoutSeconds;
                for (int part = wanted.First; part < wanted.First + wanted.Count; part++)
                {
                    int from = part * Protocol.PlanetPartBytes;
                    Send(state.Player, new PlanetPartPacket(wanted.ConnectionGeneration, part, _planet[from..Math.Min(from + Protocol.PlanetPartBytes, _planet.Length)]));
                }
                break;
            case (Stage.AwaitingReady or Stage.Joined, GoodbyePacket):
                Close(state);
                break;
            case (Stage.Joined, InputBatchPacket input) when input.ConnectionGeneration == state.Player!.ConnectionGeneration:
                PacketReceived?.Invoke(state.Player, input);
                break;
            case (Stage.Joined, BlockEditsPacket edits) when edits.ConnectionGeneration == state.Player!.ConnectionGeneration:
                PacketReceived?.Invoke(state.Player, edits);
                break;
            case (Stage.Joined, HitPacket hit) when hit.ConnectionGeneration == state.Player!.ConnectionGeneration:
                PacketReceived?.Invoke(state.Player, hit);
                break;
            case (Stage.Joined, NpcHitPacket npcHit) when npcHit.ConnectionGeneration == state.Player!.ConnectionGeneration:
                PacketReceived?.Invoke(state.Player, npcHit);
                break;
            case (Stage.Joined, NpcFeedPacket feed) when feed.ConnectionGeneration == state.Player!.ConnectionGeneration:
                PacketReceived?.Invoke(state.Player, feed);
                break;
            case (Stage.Joined, TreeEditsPacket trees) when trees.ConnectionGeneration == state.Player!.ConnectionGeneration:
                PacketReceived?.Invoke(state.Player, trees);
                break;
            case (Stage.Joined, TreeHistoryEditsPacket history) when history.ConnectionGeneration == state.Player!.ConnectionGeneration:
                PacketReceived?.Invoke(state.Player, history);
                break;
            case (Stage.Joined, ChestMovePacket chest) when chest.ConnectionGeneration == state.Player!.ConnectionGeneration:
                PacketReceived?.Invoke(state.Player, chest);
                break;
            case (Stage.Joined, SleepPacket sleep) when sleep.ConnectionGeneration == state.Player!.ConnectionGeneration:
                PacketReceived?.Invoke(state.Player, sleep);
                break;
            case (Stage.Joined, RespawnPacket respawn) when respawn.ConnectionGeneration == state.Player!.ConnectionGeneration:
                PacketReceived?.Invoke(state.Player, respawn);
                break;
            case (Stage.Joined, ChatSayPacket say) when say.ConnectionGeneration == state.Player!.ConnectionGeneration:
                PacketReceived?.Invoke(state.Player, say);
                break;
            case (Stage.Joined, BelongingsPacket belongings) when belongings.ConnectionGeneration == state.Player!.ConnectionGeneration:
                PacketReceived?.Invoke(state.Player, belongings);
                break;
            case (Stage.Joined, InputBatchPacket or BlockEditsPacket or HitPacket or NpcHitPacket or NpcFeedPacket or TreeEditsPacket or TreeHistoryEditsPacket or ChestMovePacket or SleepPacket or RespawnPacket or ChatSayPacket or BelongingsPacket):
                break; // Left over from an earlier connection generation: ignore.
            default:
                Reject(state, RejectReason.ProtocolViolation, $"unexpected {packet!.Id} during {state.Stage}");
                break;
        }
    }

    // Whether all these parts exist and were not sent yet; notes them as sent.
    private bool MaySend(PeerState state, PlanetRequestPacket wanted)
    {
        int parts = _world.Planet?.Parts ?? 0;
        if (wanted.First < 0 || wanted.Count < 1 || wanted.First >= parts || wanted.Count > parts - wanted.First) return false;
        state.Parts ??= new System.Collections.BitArray(parts);
        for (int part = wanted.First; part < wanted.First + wanted.Count; part++)
        {
            if (state.Parts[part]) return false;
            state.Parts[part] = true;
        }
        return true;
    }

    private void OnHello(PeerState state, HelloPacket hello)
    {
        if (hello.ProtocolVersion != Protocol.Version)
        {
            Reject(state, RejectReason.ProtocolMismatch, $"server speaks protocol {Protocol.Version}, client {hello.ProtocolVersion}");
            return;
        }
        // Before the blocks, which differ because of the mods.
        if (hello.Mods != _mods)
        {
            Reject(state, RejectReason.ModMismatch, ModDifference.Between(_mods, hello.Mods).ToDetail());
            return;
        }
        if (hello.ContentFingerprint != _contentFingerprint)
        {
            Reject(state, RejectReason.ContentMismatch,
                $"the blocks differ between server ({_contentFingerprint:x16}) and client ({hello.ContentFingerprint:x16}); both need the same game version");
            return;
        }
        if (PlayerNames.Clean(hello.PlayerName) is not { } name)
        {
            Reject(state, RejectReason.InvalidName, "the player name is empty or has invisible characters");
            return;
        }
        state.Name = name;
        // The signature covers the name exactly as the client sent it.
        state.SentName = hello.PlayerName;
        state.Challenge = System.Security.Cryptography.RandomNumberGenerator.GetBytes(ClientIdentity.ChallengeBytes);
        state.Stage = Stage.AwaitingProof;
        SendRaw(state, new ChallengePacket(state.Challenge));
    }

    private void OnProof(PeerState state, ProofPacket proof)
    {
        if (!ClientIdentity.Verify(proof.PublicKey, state.Challenge, state.SentName, proof.Signature))
        {
            Reject(state, RejectReason.BadProof, "the signature does not fit the player key");
            return;
        }
        string key = ClientIdentity.KeyId(proof.PublicKey), name = state.Name;
        var same = _peers.Values.FirstOrDefault(p => p.Player != null && !p.Closing && PlayerNames.Same(p.Name, name));
        if ((same != null && same.Player!.KeyId != key ? RejectReason.NameTaken : Refuses?.Invoke(name, key)) is { } reason)
        {
            Reject(state, reason, reason == RejectReason.NameTaken ? $"the name {name} belongs to another player on this server"
                : $"this server only lets in players it knows, not {name}");
            return;
        }
        // The same player again, usually after a lost connection the server has not noticed yet.
        if (same != null) Replace(same);
        if (_peers.Values.Count(p => p.Player != null && !p.Closing) >= _options.MaxPlayers)
        {
            Reject(state, RejectReason.ServerFull, $"the server is full ({_options.MaxPlayers} players)");
            return;
        }
        var player = new ConnectedPlayer(_nextPlayerId++, state.Peer, name, _nextGeneration++, key);
        state.Player = player;
        state.Stage = Stage.AwaitingReady;
        SendRaw(state, new WelcomePacket(player.ConnectionGeneration, WorldSessionId, player.PlayerId, _world));
    }

    // Ends a connection whose player joins again on another one. The player counts as gone at once, so that what the
    // server remembers of them is there for the new connection.
    private void Replace(PeerState state)
    {
        SendRaw(state, new GoodbyePacket(state.Player!.ConnectionGeneration, GoodbyeReason.JoinedElsewhere, "you joined again from another game"));
        Linger(state);
        state.Left = true;
        if (state.Stage == Stage.Joined) PlayerLeft?.Invoke(state.Player, DisconnectCause.Local);
    }

    private void Reject(PeerState state, RejectReason reason, string detail)
    {
        LastRejection = $"{reason}: {detail}";
        JoinRejected?.Invoke(LastRejection);
        SendRaw(state, new RejectPacket(reason, detail.Length > Protocol.MaxDetailLength ? detail[..Protocol.MaxDetailLength] : detail));
        Linger(state);
    }

    private void SendRaw(PeerState state, Packet packet)
    {
        var (channel, delivery) = Protocol.Route(packet.Id);
        _transport.TrySend(state.Peer, channel, delivery, PacketCodec.Encode(packet));
    }

    // Stops listening to the peer and closes the connection after LingerSeconds unless it hangs up first.
    private void Linger(PeerState state)
    {
        state.Closing = true;
        state.CloseAt = _clock() + LingerSeconds;
    }

    private void Close(PeerState state)
    {
        state.Closing = true;
        _transport.Disconnect(state.Peer);
    }

    public void Dispose() => _transport.Stop();
}
