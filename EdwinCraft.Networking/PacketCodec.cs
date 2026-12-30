using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Vegetation.Growth;

namespace EdwinCraft.Networking;

/// <summary>
/// Explicit field-by-field binary encoding of <see cref="Packet"/>s: little-endian, fixed widths, strings as a 16-bit
/// byte length plus UTF-8. Decoding checks every length, count, enum and float before allocating and returns an error
/// text instead of throwing, so malformed input from the network never escapes as an exception. No reflection.
/// </summary>
public static class PacketCodec
{
    /// <summary>Encodes a packet into a new array.</summary>
    public static byte[] Encode(Packet packet)
    {
        var writer = new PacketWriter();
        writer.Byte((byte)packet.Id);
        switch (packet)
        {
            case HelloPacket p:
                writer.UShort(p.ProtocolVersion);
                writer.String(p.PlayerName, Protocol.MaxNameLength);
                writer.ULong(p.ContentFingerprint);
                writer.String(p.Mods, Protocol.MaxModsLength);
                break;
            case ChallengePacket p:
                writer.Bytes(p.Challenge, ClientIdentity.ChallengeBytes);
                break;
            case ProofPacket p:
                writer.Bytes(p.PublicKey, ClientIdentity.PublicKeyBytes);
                writer.Bytes(p.Signature, ClientIdentity.SignatureBytes);
                break;
            case WelcomePacket p:
                writer.UInt(p.ConnectionGeneration);
                writer.ULong(p.WorldSessionId);
                writer.Int(p.PlayerId);
                var w = p.World;
                writer.Int(w.Seed);
                writer.String(w.WorldGraph, Protocol.MaxWorldGraphLength);
                writer.Int(w.MapSize);
                writer.Byte((byte)((w.WrapWorld ? 1 : 0) | (w.Trees ? 2 : 0) | (w.Caves ? 4 : 0) | (w.Biomes ? 8 : 0) | (w.Water ? 16 : 0)));
                writer.Int(w.TickRate);
                writer.Float(w.PlayerMoveSpeed);
                writer.Int(w.Planet?.Length ?? 0);
                if (w.Planet is { } planet) writer.Bytes(Convert.FromHexString(planet.Hash), HashBytes);
                break;
            case PlanetRequestPacket p:
                writer.UInt(p.ConnectionGeneration);
                writer.Int(p.First);
                writer.Int(p.Count);
                break;
            case PlanetPartPacket p:
                if (p.Data.Length > Protocol.PlanetPartBytes) throw new ArgumentException($"at most {Protocol.PlanetPartBytes} bytes per part");
                writer.UInt(p.ConnectionGeneration);
                writer.Int(p.Part);
                writer.UShort((ushort)p.Data.Length);
                writer.Bytes(p.Data, p.Data.Length);
                break;
            case RejectPacket p:
                writer.Byte((byte)p.Reason);
                writer.String(p.Detail, Protocol.MaxDetailLength);
                break;
            case ReadyPacket p:
                writer.UInt(p.ConnectionGeneration);
                break;
            case GoodbyePacket p:
                writer.UInt(p.ConnectionGeneration);
                writer.Byte((byte)p.Reason);
                writer.String(p.Detail, Protocol.MaxDetailLength);
                break;
            case InputBatchPacket p:
                if (p.Commands.Count > Protocol.MaxCommandsPerBatch) throw new ArgumentException($"at most {Protocol.MaxCommandsPerBatch} commands per batch");
                writer.UInt(p.ConnectionGeneration);
                writer.UInt(p.AckedSnapshotTick);
                writer.Byte((byte)p.Commands.Count);
                foreach (var c in p.Commands)
                {
                    writer.UInt(c.Sequence);
                    // Axes are -1..1 per axis: one signed byte each is exact for keys and plenty for analog sticks.
                    writer.SByte(QuantizeAxis(c.Axes.X));
                    writer.SByte(QuantizeAxis(c.Axes.Y));
                    writer.SByte(QuantizeAxis(c.Axes.Z));
                    writer.Float(c.YawDegrees);
                    writer.Float(c.PitchDegrees);
                    writer.Byte((byte)((c.Sprint ? 1 : 0) | (c.Walk ? 2 : 0)));
                }
                writer.UShort(p.Held);
                break;
            case PlayerSnapshotPacket p:
                if (p.Players.Count > Protocol.MaxPlayersPerSnapshot) throw new ArgumentException($"at most {Protocol.MaxPlayersPerSnapshot} players per snapshot");
                writer.UInt(p.ConnectionGeneration);
                writer.UInt(p.ServerTick);
                writer.Byte((byte)(p.AckedInputSequence.HasValue ? 1 : 0));
                writer.UInt(p.AckedInputSequence ?? 0);
                writer.Byte((byte)p.Players.Count);
                foreach (var s in p.Players)
                {
                    writer.Int(s.PlayerId);
                    writer.Float(s.Position.X);
                    writer.Float(s.Position.Y);
                    writer.Float(s.Position.Z);
                    writer.Float(s.YawDegrees);
                    writer.Float(s.PitchDegrees);
                    writer.Float(s.VerticalVelocity);
                    writer.Byte((byte)((s.Walking ? 1 : 0) | (s.OnGround ? 2 : 0)));
                    writer.Byte(s.Epoch);
                    writer.UShort(s.Held);
                }
                break;
            case BlockEditsPacket p:
                WriteChanges(writer, p.ConnectionGeneration, p.Changes);
                break;
            case BlockChangesPacket p:
                writer.UInt(p.Handled);
                WriteChanges(writer, p.ConnectionGeneration, p.Changes);
                break;
            case TreeEditsPacket p:
                WriteTreeEvents(writer, p.ConnectionGeneration, p.Events);
                break;
            case TreeChangesPacket p:
                WriteTreeEvents(writer, p.ConnectionGeneration, p.Events);
                break;
            case TreeHistoryEditsPacket p:
                WriteTreeChanges(writer, p.ConnectionGeneration, p.Changes);
                break;
            case TreeHistoryPacket p:
                WriteTreeChanges(writer, p.ConnectionGeneration, p.Changes);
                break;
            case ChestMovePacket p:
                writer.UInt(p.ConnectionGeneration);
                writer.Int(p.X);
                writer.Int(p.Y);
                writer.Int(p.Z);
                writer.UShort(p.Block);
                writer.UShort(unchecked((ushort)p.Amount));
                writer.UShort(p.Slot);
                break;
            case ChestContentsPacket p:
                writer.UInt(p.ConnectionGeneration);
                writer.Int(p.X);
                writer.Int(p.Y);
                writer.Int(p.Z);
                WriteStacks(writer, p.Contents);
                WriteItems(writer, p.Given);
                break;
            case HitPacket p:
                writer.UInt(p.ConnectionGeneration);
                writer.Int(p.TargetId);
                break;
            case PlayerHitPacket p:
                writer.UInt(p.ConnectionGeneration);
                writer.Int(p.AttackerId);
                writer.Int(p.TargetId);
                writer.Float(p.Damage);
                break;
            case NpcHitPacket p:
                writer.UInt(p.ConnectionGeneration);
                writer.Int(p.NpcId);
                break;
            case NpcFeedPacket p:
                writer.UInt(p.ConnectionGeneration);
                writer.Int(p.NpcId);
                break;
            case NpcHurtPacket p:
                writer.UInt(p.ConnectionGeneration);
                writer.Int(p.AttackerId);
                writer.Int(p.NpcId);
                break;
            case NpcKindsPacket p:
                if (p.Names.Count > Protocol.MaxNpcKinds) throw new ArgumentException($"at most {Protocol.MaxNpcKinds} NPC kinds");
                writer.UInt(p.ConnectionGeneration);
                writer.Byte((byte)p.Names.Count);
                foreach (string name in p.Names) writer.String(name, Protocol.MaxKindNameLength);
                break;
            case NpcHomesPacket p:
                if (p.Homes.Count > Protocol.MaxNpcHomes) throw new ArgumentException($"at most {Protocol.MaxNpcHomes} homes per packet");
                writer.UInt(p.ConnectionGeneration);
                writer.Byte((byte)p.Homes.Count);
                foreach (var (npc, house) in p.Homes)
                {
                    writer.Int(npc);
                    writer.UInt((uint)(house >> 32));
                    writer.UInt((uint)house);
                }
                break;
            case NpcSnapshotPacket p:
                if (p.Npcs.Count > Protocol.MaxNpcsPerSnapshot) throw new ArgumentException($"at most {Protocol.MaxNpcsPerSnapshot} NPCs per snapshot");
                writer.UInt(p.ConnectionGeneration);
                writer.UInt(p.ServerTick);
                writer.Byte((byte)p.Npcs.Count);
                foreach (var n in p.Npcs)
                {
                    writer.Int(n.Id);
                    writer.Byte(n.Kind);
                    writer.Float(n.Feet.X);
                    writer.Float(n.Feet.Y);
                    writer.Float(n.Feet.Z);
                    // A full turn in 65,536 steps.
                    writer.UShort(unchecked((ushort)(int)MathF.Round(n.Yaw / MathF.Tau * 65536f)));
                    writer.Byte((byte)((int)n.Action | (n.KnockedOut ? KnockedOutFlag : 0) | (n.HasProduct ? HasProductFlag : 0)));
                    writer.Byte(n.Health);
                }
                break;
            case WorldClockPacket p:
                writer.UInt(p.ConnectionGeneration);
                writer.Float(p.TimeOfDay);
                writer.Double(p.WeatherSeconds);
                writer.Float(p.DayLengthSeconds);
                break;
            case SleepPacket p:
                writer.UInt(p.ConnectionGeneration);
                break;
            case RespawnPacket p:
                writer.UInt(p.ConnectionGeneration);
                writer.Byte((byte)(p.Bed.HasValue ? 1 : 0));
                writer.Int(p.Bed?.X ?? 0);
                writer.Int(p.Bed?.Y ?? 0);
                writer.Int(p.Bed?.Z ?? 0);
                break;
            case ChatSayPacket p:
                writer.UInt(p.ConnectionGeneration);
                writer.String(p.Text, Protocol.MaxChatLength);
                break;
            case ChatLinePacket p:
                writer.UInt(p.ConnectionGeneration);
                writer.String(p.Name, Protocol.MaxNameLength);
                writer.String(p.Text, Protocol.MaxChatLength);
                break;
            case PlayerListPacket p:
                writer.UInt(p.ConnectionGeneration);
                writer.Byte(checked((byte)p.Players.Count));
                foreach (var (id, name) in p.Players)
                {
                    writer.Int(id);
                    writer.String(name, Protocol.MaxNameLength);
                }
                break;
            case BelongingsPacket p:
                writer.UInt(p.ConnectionGeneration);
                writer.Byte((byte)(p.Belongings == null ? 0 : p.Belongings.Bed.HasValue ? 2 : 1));
                if (p.Belongings is not { } b) break;
                if (b.Wear.Count > Protocol.MaxStacks) throw new ArgumentException($"at most {Protocol.MaxStacks} worn tools");
                WriteStacks(writer, b.Stacks);
                writer.Byte(b.Slot);
                writer.Float(b.Health);
                writer.Float(b.Food);
                writer.UShort((ushort)b.Wear.Count);
                foreach (var worn in b.Wear)
                {
                    writer.UShort(worn.Item);
                    writer.UShort(worn.Uses);
                }
                if (b.Bed is not { } bed) break;
                writer.Int(bed.X);
                writer.Int(bed.Y);
                writer.Int(bed.Z);
                break;
            default:
                throw new ArgumentException($"no encoding for {packet.GetType().Name}");
        }
        return writer.ToArray();
    }

    /// <summary>Decodes one message; on failure <paramref name="packet"/> is null and <paramref name="error"/> says why.</summary>
    public static bool TryDecode(ReadOnlySpan<byte> data, out Packet? packet, out string? error)
    {
        packet = null;
        var reader = new PacketReader(data);
        if (!reader.Byte(out byte id)) { error = "empty message"; return false; }
        packet = (PacketId)id switch
        {
            PacketId.Hello => ReadHello(ref reader),
            PacketId.Welcome => ReadWelcome(ref reader),
            PacketId.Challenge => reader.Bytes(ClientIdentity.ChallengeBytes, out byte[] challenge) ? new ChallengePacket(challenge) : null,
            PacketId.Proof => reader.Bytes(ClientIdentity.PublicKeyBytes, out byte[] key) && reader.Bytes(ClientIdentity.SignatureBytes, out byte[] signature)
                ? new ProofPacket(key, signature) : null,
            PacketId.PlanetRequest => reader.UInt(out uint og) && reader.Int(out int wanted) && reader.Int(out int wantedCount) ? new PlanetRequestPacket(og, wanted, wantedCount) : null,
            PacketId.PlanetPart => reader.UInt(out uint vg) && reader.Int(out int part) && reader.UShort(out ushort size)
                && (size <= Protocol.PlanetPartBytes || reader.Fail("part too large")) && reader.Bytes(size, out byte[] piece) ? new PlanetPartPacket(vg, part, piece) : null,
            PacketId.Reject => ReadReject(ref reader),
            PacketId.Ready => reader.UInt(out uint g) ? new ReadyPacket(g) : null,
            PacketId.Goodbye => ReadGoodbye(ref reader),
            PacketId.InputBatch => ReadInputBatch(ref reader),
            PacketId.PlayerSnapshot => ReadSnapshot(ref reader),
            PacketId.BlockEdits => ReadChanges(ref reader, out uint eg) is { } edits ? new BlockEditsPacket(eg, edits) : null,
            PacketId.BlockChanges => reader.UInt(out uint handled) && ReadChanges(ref reader, out uint cg) is { } changes ? new BlockChangesPacket(cg, handled, changes) : null,
            PacketId.TreeEdits => ReadTreeEvents(ref reader, out uint tg) is { } tree ? new TreeEditsPacket(tg, tree) : null,
            PacketId.TreeChanges => ReadTreeEvents(ref reader, out uint ug) is { } trees ? new TreeChangesPacket(ug, trees) : null,
            PacketId.TreeHistoryEdits => ReadTreeChanges(ref reader, out uint eg) is { } made ? new TreeHistoryEditsPacket(eg, made) : null,
            PacketId.TreeHistory => ReadTreeChanges(ref reader, out uint yg) is { } history ? new TreeHistoryPacket(yg, history) : null,
            PacketId.ChestMove => reader.UInt(out uint mg) && reader.Int(out int mx) && reader.Int(out int my) && reader.Int(out int mz)
                && reader.UShort(out ushort block) && reader.UShort(out ushort amount) && reader.UShort(out ushort chestSlot)
                ? new ChestMovePacket(mg, mx, my, mz, block, unchecked((short)amount), chestSlot) : null,
            PacketId.ChestContents => reader.UInt(out uint kg) && reader.Int(out int kx) && reader.Int(out int ky) && reader.Int(out int kz)
                && ReadStacks(ref reader) is { } contents && ReadItems(ref reader) is { } given ? new ChestContentsPacket(kg, kx, ky, kz, contents, given) : null,
            PacketId.Hit => reader.UInt(out uint hg) && reader.Int(out int target) ? new HitPacket(hg, target) : null,
            PacketId.PlayerHit => reader.UInt(out uint pg) && reader.Int(out int attacker) && reader.Int(out int hitTarget) && reader.Float(out float damage)
                ? new PlayerHitPacket(pg, attacker, hitTarget, damage) : null,
            PacketId.NpcFeed => reader.UInt(out uint fg) && reader.Int(out int fed) ? new NpcFeedPacket(fg, fed) : null,
            PacketId.NpcHit => reader.UInt(out uint ng) && reader.Int(out int npc) ? new NpcHitPacket(ng, npc) : null,
            PacketId.NpcHurt => reader.UInt(out uint qg) && reader.Int(out int puncher) && reader.Int(out int hurt) ? new NpcHurtPacket(qg, puncher, hurt) : null,
            PacketId.NpcKinds => ReadNpcKinds(ref reader),
            PacketId.NpcHomes => ReadNpcHomes(ref reader),
            PacketId.NpcSnapshot => ReadNpcs(ref reader),
            PacketId.WorldClock => ReadWorldClock(ref reader),
            PacketId.Sleep => reader.UInt(out uint sg) ? new SleepPacket(sg) : null,
            PacketId.Respawn => ReadRespawn(ref reader),
            PacketId.ChatSay => reader.UInt(out uint yg) && reader.String(Protocol.MaxChatLength, out string say) ? new ChatSayPacket(yg, say) : null,
            PacketId.ChatLine => reader.UInt(out uint lg) && reader.String(Protocol.MaxNameLength, out string speaker) && reader.String(Protocol.MaxChatLength, out string line)
                ? new ChatLinePacket(lg, speaker, line) : null,
            PacketId.PlayerList => ReadPlayerList(ref reader),
            PacketId.Belongings => ReadBelongings(ref reader),
            _ => null,
        };
        if (packet == null)
        {
            error = reader.Error ?? (Enum.IsDefined((PacketId)id) ? $"malformed {(PacketId)id}" : $"unknown packet id {id}");
            return false;
        }
        if (reader.Remaining != 0)
        {
            error = $"{reader.Remaining} trailing bytes after {(PacketId)id}";
            packet = null;
            return false;
        }
        error = null;
        return true;
    }

    private static HelloPacket? ReadHello(ref PacketReader r)
    {
        if (!(r.UShort(out ushort version) && r.String(Protocol.MaxNameLength, out string name) && r.ULong(out ulong fingerprint))) return null;
        // Clients from before mods end here. They must still learn that their version is the problem.
        if (version < Protocol.Version && r.Remaining == 0) return new HelloPacket(version, name, fingerprint);
        return r.String(Protocol.MaxModsLength, out string mods) ? new HelloPacket(version, name, fingerprint, mods) : null;
    }

    private const int HashBytes = System.Security.Cryptography.SHA256.HashSizeInBytes;

    private static WelcomePacket? ReadWelcome(ref PacketReader r)
    {
        if (!(r.UInt(out uint generation) && r.ULong(out ulong session) && r.Int(out int player) && r.Int(out int seed)
              && r.String(Protocol.MaxWorldGraphLength, out string graph) && r.Int(out int mapSize) && r.Byte(out byte flags)
              && r.Int(out int tickRate) && r.Float(out float speed) && r.Int(out int planetLength)))
            return null;
        if ((flags & ~31) != 0) { r.Fail("unknown world flags"); return null; }
        if (mapSize < 0 || tickRate is < 1 or > 1000) { r.Fail("world values out of range"); return null; }
        if (planetLength is < 0 or > Protocol.MaxPlanetBytes) { r.Fail("planet too large"); return null; }
        PlanetOffer? planet = null;
        if (planetLength > 0)
        {
            if (!r.Bytes(HashBytes, out byte[] hash)) return null;
            planet = new PlanetOffer(planetLength, Convert.ToHexStringLower(hash));
        }
        return new WelcomePacket(generation, session, player, new WorldDescription(seed, graph, mapSize,
            (flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0, (flags & 16) != 0, tickRate, speed, planet));
    }

    private static RejectPacket? ReadReject(ref PacketReader r)
    {
        if (!(r.Byte(out byte reason) && r.String(Protocol.MaxDetailLength, out string detail))) return null;
        if (!Enum.IsDefined((RejectReason)reason)) { r.Fail($"unknown reject reason {reason}"); return null; }
        return new RejectPacket((RejectReason)reason, detail);
    }

    private static GoodbyePacket? ReadGoodbye(ref PacketReader r)
    {
        if (!(r.UInt(out uint generation) && r.Byte(out byte reason) && r.String(Protocol.MaxDetailLength, out string detail))) return null;
        if (!Enum.IsDefined((GoodbyeReason)reason)) { r.Fail($"unknown goodbye reason {reason}"); return null; }
        return new GoodbyePacket(generation, (GoodbyeReason)reason, detail);
    }

    private static InputBatchPacket? ReadInputBatch(ref PacketReader r)
    {
        if (!(r.UInt(out uint generation) && r.UInt(out uint ack) && r.Byte(out byte count))) return null;
        if (count > Protocol.MaxCommandsPerBatch) { r.Fail($"{count} commands, at most {Protocol.MaxCommandsPerBatch}"); return null; }
        var commands = new WireCommand[count];
        for (int i = 0; i < count; i++)
        {
            if (!(r.UInt(out uint sequence) && r.SByte(out sbyte x) && r.SByte(out sbyte y) && r.SByte(out sbyte z)
                  && r.Float(out float yaw) && r.Float(out float pitch) && r.Byte(out byte flags)))
                return null;
            if (x == sbyte.MinValue || y == sbyte.MinValue || z == sbyte.MinValue) { r.Fail("axis out of range"); return null; }
            if ((flags & ~3) != 0) { r.Fail("unknown command flags"); return null; }
            commands[i] = new WireCommand(sequence, new Vector3(x, y, z) / 127f, yaw, pitch, (flags & 1) != 0, (flags & 2) != 0);
        }
        return r.UShort(out ushort held) ? new InputBatchPacket(generation, ack, commands, held) : null;
    }

    private static PlayerSnapshotPacket? ReadSnapshot(ref PacketReader r)
    {
        if (!(r.UInt(out uint generation) && r.UInt(out uint tick) && r.Byte(out byte hasAck) && r.UInt(out uint ack) && r.Byte(out byte count))) return null;
        if (hasAck > 1) { r.Fail("bad ack flag"); return null; }
        if (count > Protocol.MaxPlayersPerSnapshot) { r.Fail($"{count} players, at most {Protocol.MaxPlayersPerSnapshot}"); return null; }
        var players = new PlayerState[count];
        for (int i = 0; i < count; i++)
        {
            if (!(r.Int(out int id) && r.Float(out float x) && r.Float(out float y) && r.Float(out float z)
                  && r.Float(out float yaw) && r.Float(out float pitch) && r.Float(out float vy) && r.Byte(out byte flags) && r.Byte(out byte epoch) && r.UShort(out ushort held)))
                return null;
            if ((flags & ~3) != 0) { r.Fail("unknown player flags"); return null; }
            players[i] = new PlayerState(id, new Vector3(x, y, z), yaw, pitch, (flags & 1) != 0, vy, (flags & 2) != 0, epoch, held);
        }
        return new PlayerSnapshotPacket(generation, tick, hasAck == 1 ? ack : null, players);
    }

    private static void WriteChanges(PacketWriter writer, uint generation, IReadOnlyList<BlockChange> changes)
    {
        if (changes.Count > Protocol.MaxBlockChangesPerPacket) throw new ArgumentException($"at most {Protocol.MaxBlockChangesPerPacket} block changes per packet");
        writer.UInt(generation);
        writer.UShort((ushort)changes.Count);
        foreach (var c in changes)
        {
            writer.Int(c.X);
            writer.Int(c.Y);
            writer.Int(c.Z);
            writer.UShort(c.Block);
        }
    }

    private static BlockChange[]? ReadChanges(ref PacketReader r, out uint generation)
    {
        if (!(r.UInt(out generation) && r.UShort(out ushort count))) return null;
        if (count > Protocol.MaxBlockChangesPerPacket) { r.Fail($"{count} block changes, at most {Protocol.MaxBlockChangesPerPacket}"); return null; }
        var changes = new BlockChange[count];
        for (int i = 0; i < count; i++)
        {
            if (!(r.Int(out int x) && r.Int(out int y) && r.Int(out int z) && r.UShort(out ushort block))) return null;
            changes[i] = new BlockChange(x, y, z, block);
        }
        return changes;
    }

    private static void WriteTreeEvents(PacketWriter writer, uint generation, IReadOnlyList<TreeEvent> events)
    {
        if (events.Count > Protocol.MaxTreeEventsPerPacket) throw new ArgumentException($"at most {Protocol.MaxTreeEventsPerPacket} tree events per packet");
        writer.UInt(generation);
        writer.UShort((ushort)events.Count);
        foreach (var e in events)
        {
            writer.Byte((byte)e.Kind);
            writer.Int(e.X);
            writer.Int(e.Y);
            writer.Int(e.Z);
            writer.UInt(e.Value);
        }
    }

    private static TreeEvent[]? ReadTreeEvents(ref PacketReader r, out uint generation)
    {
        if (!(r.UInt(out generation) && r.UShort(out ushort count))) return null;
        if (count > Protocol.MaxTreeEventsPerPacket) { r.Fail($"{count} tree events, at most {Protocol.MaxTreeEventsPerPacket}"); return null; }
        var events = new TreeEvent[count];
        for (int i = 0; i < count; i++)
        {
            if (!(r.Byte(out byte kind) && r.Int(out int x) && r.Int(out int y) && r.Int(out int z) && r.UInt(out uint value))) return null;
            if (kind > (byte)TreeEventKind.Age) { r.Fail($"unknown tree event {kind}"); return null; }
            events[i] = new TreeEvent((TreeEventKind)kind, x, y, z, value);
        }
        return events;
    }

    private static void WriteTreeChanges(PacketWriter writer, uint generation, IReadOnlyList<TreeChange> changes)
    {
        if (changes.Count > Protocol.MaxTreeEventsPerPacket) throw new ArgumentException($"at most {Protocol.MaxTreeEventsPerPacket} tree changes per packet");
        writer.UInt(generation);
        writer.UShort((ushort)changes.Count);
        foreach (var change in changes)
        {
            writer.Byte((byte)change.Kind);
            writer.Int(change.X);
            writer.Int(change.Y);
            writer.Int(change.Z);
            writer.UInt(change.Value);
            writer.Float(change.Height);
            writer.Double(change.Time);
        }
    }

    private static TreeChange[]? ReadTreeChanges(ref PacketReader r, out uint generation)
    {
        if (!(r.UInt(out generation) && r.UShort(out ushort count))) return null;
        if (count > Protocol.MaxTreeEventsPerPacket) { r.Fail($"{count} tree changes, at most {Protocol.MaxTreeEventsPerPacket}"); return null; }
        var changes = new TreeChange[count];
        for (int i = 0; i < count; i++)
        {
            if (!(r.Byte(out byte kind) && r.Int(out int x) && r.Int(out int y) && r.Int(out int z) && r.UInt(out uint value)
                && r.Float(out float height) && r.Double(out double time))) return null;
            changes[i] = new TreeChange((TreeChangeKind)kind, x, y, z, value, height, time);
            if (!changes[i].IsValid) { r.Fail("bad tree change"); return null; }
        }
        return changes;
    }

    private static void WriteItems(PacketWriter writer, IReadOnlyList<(ushort Block, int Count)> items)
    {
        if (items.Count > Protocol.MaxChestItems) throw new ArgumentException($"at most {Protocol.MaxChestItems} kinds of blocks in a chest");
        writer.UShort((ushort)items.Count);
        foreach (var (block, count) in items)
        {
            writer.UShort(block);
            writer.UShort(checked((ushort)count));
        }
    }

    private static (ushort Block, int Count)[]? ReadItems(ref PacketReader r)
    {
        if (!r.UShort(out ushort count)) return null;
        if (count > Protocol.MaxChestItems) { r.Fail($"{count} kinds of blocks, at most {Protocol.MaxChestItems}"); return null; }
        var items = new (ushort, int)[count];
        for (int i = 0; i < count; i++)
        {
            if (!(r.UShort(out ushort block) && r.UShort(out ushort number))) return null;
            items[i] = (block, number);
        }
        return items;
    }

    private static void WriteStacks(PacketWriter writer, IReadOnlyList<WireStack> stacks)
    {
        if (stacks.Count > Protocol.MaxStacks) throw new ArgumentException($"at most {Protocol.MaxStacks} stacks");
        writer.UShort((ushort)stacks.Count);
        foreach (var stack in stacks)
        {
            writer.UShort(stack.Slot);
            writer.UShort(stack.Item);
            writer.UShort(stack.Count);
        }
    }

    private static WireStack[]? ReadStacks(ref PacketReader r)
    {
        if (!r.UShort(out ushort count)) return null;
        if (count > Protocol.MaxStacks) { r.Fail($"{count} stacks, at most {Protocol.MaxStacks}"); return null; }
        var stacks = new WireStack[count];
        for (int i = 0; i < count; i++)
        {
            if (!(r.UShort(out ushort slot) && r.UShort(out ushort item) && r.UShort(out ushort number))) return null;
            stacks[i] = new WireStack(slot, item, number);
        }
        return stacks;
    }

    private static BelongingsPacket? ReadBelongings(ref PacketReader r)
    {
        // 0: nothing, 1: without a bed, 2: with one.
        if (!(r.UInt(out uint generation) && r.Byte(out byte kind))) return null;
        if (kind > 2) { r.Fail("bad belongings"); return null; }
        if (kind == 0) return new BelongingsPacket(generation, null);
        if (ReadStacks(ref r) is not { } stacks) return null;
        if (!(r.Byte(out byte selected) && r.Float(out float health) && r.Float(out float food) && r.UShort(out ushort worn))) return null;
        if (worn > Protocol.MaxStacks) { r.Fail($"{worn} worn tools, at most {Protocol.MaxStacks}"); return null; }
        var wear = new WireWear[worn];
        for (int i = 0; i < worn; i++)
        {
            if (!(r.UShort(out ushort item) && r.UShort(out ushort uses))) return null;
            wear[i] = new WireWear(item, uses);
        }
        (int, int, int)? bed = null;
        if (kind == 2)
        {
            if (!(r.Int(out int x) && r.Int(out int y) && r.Int(out int z))) return null;
            bed = (x, y, z);
        }
        return new BelongingsPacket(generation, new Belongings(stacks, selected, health, bed, wear, food));
    }

    private static PlayerListPacket? ReadPlayerList(ref PacketReader r)
    {
        if (!(r.UInt(out uint generation) && r.Byte(out byte count))) return null;
        var players = new (int, string)[count];
        for (int i = 0; i < count; i++)
        {
            if (!(r.Int(out int id) && r.String(Protocol.MaxNameLength, out string name))) return null;
            players[i] = (id, name);
        }
        return new PlayerListPacket(generation, players);
    }

    private static NpcKindsPacket? ReadNpcKinds(ref PacketReader r)
    {
        if (!(r.UInt(out uint generation) && r.Byte(out byte count))) return null;
        var names = new string[count];
        for (int i = 0; i < count; i++)
            if (!r.String(Protocol.MaxKindNameLength, out names[i])) return null;
        return new NpcKindsPacket(generation, names);
    }

    private static NpcHomesPacket? ReadNpcHomes(ref PacketReader r)
    {
        if (!(r.UInt(out uint generation) && r.Byte(out byte count))) return null;
        if (count > Protocol.MaxNpcHomes) { r.Fail($"{count} homes, at most {Protocol.MaxNpcHomes}"); return null; }
        var homes = new (int, ulong)[count];
        for (int i = 0; i < count; i++)
        {
            if (!(r.Int(out int npc) && r.UInt(out uint high) && r.UInt(out uint low))) return null;
            homes[i] = (npc, (ulong)high << 32 | low);
        }
        return new NpcHomesPacket(generation, homes);
    }

    // One byte holds what an NPC does and these.
    private const int KnockedOutFlag = 128, HasProductFlag = 64, ActionMask = 63;

    private static NpcSnapshotPacket? ReadNpcs(ref PacketReader r)
    {
        if (!(r.UInt(out uint generation) && r.UInt(out uint tick) && r.Byte(out byte count))) return null;
        if (count > Protocol.MaxNpcsPerSnapshot) { r.Fail($"{count} NPCs, at most {Protocol.MaxNpcsPerSnapshot}"); return null; }
        var npcs = new WireNpc[count];
        for (int i = 0; i < count; i++)
        {
            if (!(r.Int(out int id) && r.Byte(out byte kind) && r.Float(out float x) && r.Float(out float y) && r.Float(out float z)
                  && r.UShort(out ushort yaw) && r.Byte(out byte flags) && r.Byte(out byte health)))
                return null;
            if ((flags & ActionMask) > (int)NpcAction.Work) { r.Fail($"unknown NPC action {flags & ActionMask}"); return null; }
            npcs[i] = new WireNpc(id, kind, new Vector3(x, y, z), yaw / 65536f * MathF.Tau, (NpcAction)(flags & ActionMask), health, (flags & KnockedOutFlag) != 0, (flags & HasProductFlag) != 0);
        }
        return new NpcSnapshotPacket(generation, tick, npcs);
    }

    private static WorldClockPacket? ReadWorldClock(ref PacketReader r)
    {
        if (!(r.UInt(out uint generation) && r.Float(out float time) && r.Double(out double weather) && r.Float(out float dayLength))) return null;
        if (time is < 0 or >= 1 || weather < 0 || dayLength <= 0) { r.Fail("clock out of range"); return null; }
        return new WorldClockPacket(generation, time, weather, dayLength);
    }

    private static RespawnPacket? ReadRespawn(ref PacketReader r)
    {
        if (!(r.UInt(out uint generation) && r.Byte(out byte hasBed) && r.Int(out int x) && r.Int(out int y) && r.Int(out int z))) return null;
        if (hasBed > 1) { r.Fail("bad bed flag"); return null; }
        return new RespawnPacket(generation, hasBed == 1 ? (x, y, z) : null);
    }

    private static sbyte QuantizeAxis(float value) =>
        float.IsFinite(value) ? (sbyte)Math.Round(Math.Clamp(value, -1f, 1f) * 127f) : (sbyte)0;
}

/// <summary>Growable little-endian writer for <see cref="PacketCodec"/>.</summary>
internal sealed class PacketWriter
{
    private byte[] _buffer = new byte[64];
    private int _length;

    private Span<byte> Take(int count)
    {
        if (_length + count > _buffer.Length) Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, _length + count));
        var span = _buffer.AsSpan(_length, count);
        _length += count;
        return span;
    }

    public void Byte(byte v) => Take(1)[0] = v;
    public void SByte(sbyte v) => Take(1)[0] = unchecked((byte)v);
    public void UShort(ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(Take(2), v);
    public void Int(int v) => BinaryPrimitives.WriteInt32LittleEndian(Take(4), v);
    public void UInt(uint v) => BinaryPrimitives.WriteUInt32LittleEndian(Take(4), v);
    public void ULong(ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(Take(8), v);

    public void Float(float v)
    {
        if (!float.IsFinite(v)) throw new ArgumentException("floats on the wire must be finite");
        BinaryPrimitives.WriteSingleLittleEndian(Take(4), v);
    }

    public void Double(double v)
    {
        if (!double.IsFinite(v)) throw new ArgumentException("floats on the wire must be finite");
        BinaryPrimitives.WriteDoubleLittleEndian(Take(8), v);
    }

    public void String(string value, int maxChars)
    {
        if (value.Length > maxChars) throw new ArgumentException($"string longer than {maxChars} characters");
        int bytes = Encoding.UTF8.GetByteCount(value);
        if (bytes > ushort.MaxValue) throw new ArgumentException("string too long");
        UShort((ushort)bytes);
        Encoding.UTF8.GetBytes(value, Take(bytes));
    }

    /// <summary>Bytes of a fixed number, which is not written.</summary>
    public void Bytes(byte[] value, int count)
    {
        if (value.Length != count) throw new ArgumentException($"{value.Length} bytes instead of {count}");
        value.CopyTo(Take(count));
    }

    public byte[] ToArray() => _buffer.AsSpan(0, _length).ToArray();
}

/// <summary>Bounds-checked little-endian reader; every read returns false once data runs out or a check failed.</summary>
internal ref struct PacketReader(ReadOnlySpan<byte> data)
{
    private readonly ReadOnlySpan<byte> _data = data;
    private int _position;

    public string? Error { get; private set; }
    public readonly int Remaining => _data.Length - _position;

    /// <summary>Records a failure and stops reading; returns false.</summary>
    public bool Fail(string error)
    {
        Error ??= error;
        _position = _data.Length;
        return false;
    }

    private bool Take(int count, out ReadOnlySpan<byte> span)
    {
        if (Error != null || Remaining < count)
        {
            span = default;
            Fail("truncated message");
            return false;
        }
        span = _data.Slice(_position, count);
        _position += count;
        return true;
    }

    public bool Byte(out byte v) { bool ok = Take(1, out var s); v = ok ? s[0] : (byte)0; return ok; }
    public bool SByte(out sbyte v) { bool ok = Take(1, out var s); v = ok ? unchecked((sbyte)s[0]) : (sbyte)0; return ok; }
    public bool UShort(out ushort v) { bool ok = Take(2, out var s); v = ok ? BinaryPrimitives.ReadUInt16LittleEndian(s) : (ushort)0; return ok; }
    public bool Int(out int v) { bool ok = Take(4, out var s); v = ok ? BinaryPrimitives.ReadInt32LittleEndian(s) : 0; return ok; }
    public bool UInt(out uint v) { bool ok = Take(4, out var s); v = ok ? BinaryPrimitives.ReadUInt32LittleEndian(s) : 0; return ok; }
    public bool ULong(out ulong v) { bool ok = Take(8, out var s); v = ok ? BinaryPrimitives.ReadUInt64LittleEndian(s) : 0; return ok; }

    public bool Float(out float v)
    {
        v = 0;
        if (!Take(4, out var s)) return false;
        v = BinaryPrimitives.ReadSingleLittleEndian(s);
        return float.IsFinite(v) || Fail("non-finite float");
    }

    public bool Double(out double v)
    {
        v = 0;
        if (!Take(8, out var s)) return false;
        v = BinaryPrimitives.ReadDoubleLittleEndian(s);
        return double.IsFinite(v) || Fail("non-finite float");
    }

    public bool Bytes(int count, out byte[] v) { bool ok = Take(count, out var s); v = ok ? s.ToArray() : []; return ok; }

    public bool String(int maxChars, out string v)
    {
        v = "";
        if (!UShort(out ushort bytes)) return false;
        // UTF-8 needs at most 4 bytes per character for the allowed length: check before decoding.
        if (bytes > maxChars * 4) return Fail("string too long");
        if (!Take(bytes, out var s)) return false;
        try { v = new UTF8Encoding(false, true).GetString(s); }
        catch (ArgumentException) { return Fail("invalid UTF-8"); }
        return v.Length <= maxChars || Fail("string too long");
    }
}
