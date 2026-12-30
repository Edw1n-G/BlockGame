using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Vegetation.Growth;
using EdwinCraft.Networking;

namespace EdwinCraft.Tests;

public class NetworkProtocolTests
{
    private static readonly WorldDescription World = new(42, "graph", 100, true, true, false, true, true, 60, 10f);

    public static TheoryData<Packet> Packets() => new()
    {
        new HelloPacket(Protocol.Version, "Edwin ü", 0x0123456789ABCDEFUL),
        new HelloPacket(Protocol.Version, "E", 1, "gems 1.0\ngems_plus 2.1 (veins=3)"),
        new ChallengePacket(new byte[ClientIdentity.ChallengeBytes]),
        new ProofPacket(new byte[ClientIdentity.PublicKeyBytes], new byte[ClientIdentity.SignatureBytes]),
        new WelcomePacket(7, ulong.MaxValue, 3, World),
        new WelcomePacket(7, ulong.MaxValue, 3, World with { Planet = PlanetOffer.Of([1, 2, 3]) }),
        new PlanetRequestPacket(7, 95, 40),
        new RejectPacket(RejectReason.ServerFull, "full"),
        new ReadyPacket(7),
        new GoodbyePacket(7, GoodbyeReason.TooSlow, "bye"),
        new InputBatchPacket(7, 99, [new WireCommand(1, new Vector3(1, 0, -1), 90, -10, true), new WireCommand(2, Vector3.Zero, 0, 0, false, Walk: true)], 300),
        new PlayerSnapshotPacket(7, 1234, 2, [new PlayerState(3, new Vector3(1.5f, 70, -2.25f), 45, 10, true, -3.5f, true, 4, 12)]),
        new PlayerSnapshotPacket(7, 1235, null, [new PlayerState(3, new Vector3(1.5f, 70, -2.25f), 45, 10, false)]),
        new BlockEditsPacket(7, [new BlockChange(-5, 64, 1_000_000, 3), new BlockChange(0, -300, 0, 0)]),
        new BlockChangesPacket(7, 12, [new BlockChange(1, 2, 3, 65535)]),
        new HitPacket(7, 3),
        new TreeEditsPacket(7, [new TreeEvent(TreeEventKind.Cut, -5, 64, 1_000_000, 0), new TreeEvent(TreeEventKind.Plant, 1, 2, 3, uint.MaxValue), new TreeEvent(TreeEventKind.Pick, 1, 2, 3, 4)]),
        new TreeChangesPacket(7, [new TreeEvent(TreeEventKind.Cut, 0, -300, 0, 123456789), new TreeEvent(TreeEventKind.Regrow, 1, 2, 3, 4), new TreeEvent(TreeEventKind.Age, 1, 2, 3, 4)]),
        new TreeHistoryEditsPacket(7, [new TreeChange(TreeChangeKind.Cut, -5, 64, 1_000_000, 0, 1.5f), new TreeChange(TreeChangeKind.Remove, 1, 2, 3)]),
        new TreeHistoryPacket(7, [new TreeChange(TreeChangeKind.Plant, 1, 2, 3, uint.MaxValue, 0, 123456.5), new TreeChange(TreeChangeKind.Roof, 1, 2, 3, 0, 9, 1e9)]),
        new PlayerHitPacket(7, 3, 4, 2.5f),
        new WorldClockPacket(7, 0.75f, 123456.5, 600),
        new SleepPacket(7),
        new RespawnPacket(7, (-5, 64, 1_000_000)),
        new RespawnPacket(7, null),
        new BelongingsPacket(7, null),
        new BelongingsPacket(7, new Belongings([new WireStack(0, 3, 999), new WireStack(40, 65535, 1)], 8, 13.5f, null)),
        new BelongingsPacket(7, new Belongings([], 0, 20, (-5, 64, 1_000_000))),
        new BelongingsPacket(7, new Belongings([], 0, 20, (1, 2, 3), [new WireWear(5, 499), new WireWear(65535, 1)], 7)),
        new ChatSayPacket(7, "Hallo Welt äöü"),
        new ChatLinePacket(7, "Edwin", "Hallo"),
        new PlayerListPacket(7, [(3, "Edwin"), (12, "Ü")]),
        new NpcHitPacket(7, 12),
        new NpcFeedPacket(7, 13),
        new NpcHurtPacket(7, 3, 12),
        new NpcKindsPacket(7, ["cow", "villager"]),
        new NpcHomesPacket(7, [(12, 0xFEDCBA9876543210), (-3, 1)]),
        new NpcSnapshotPacket(7, 1234, [new WireNpc(12, 1, new Vector3(1.5f, 70, -2.25f), -MathF.PI / 2, NpcAction.Run, 4, false), new WireNpc(13, 0, Vector3.One, 3, NpcAction.Idle, 0, true), new WireNpc(14, 0, Vector3.One, 3, NpcAction.Work, 5, false, true)]),
    };

    [Theory]
    [MemberData(nameof(Packets))]
    public void PacketsRoundTripAndEveryTruncationIsRejected(Packet packet)
    {
        byte[] bytes = PacketCodec.Encode(packet);
        Assert.True(PacketCodec.TryDecode(bytes, out var decoded, out string? error), error);
        Assert.Equal(PacketCodec.Encode(decoded!), bytes);
        for (int length = 0; length < bytes.Length; length++)
        {
            Assert.False(PacketCodec.TryDecode(bytes.AsSpan(0, length), out var cut, out string? why), $"{packet.Id} cut to {length} bytes decoded");
            Assert.Null(cut);
            Assert.NotNull(why);
        }
        Assert.False(PacketCodec.TryDecode([.. bytes, 0], out _, out string? trailing));
        Assert.Contains("trailing", trailing);
    }

    [Fact]
    public void TheWireFormatIsLittleEndianWithFixedFields()
    {
        // Golden bytes: id, version (LE), name length (LE) + UTF-8, fingerprint (LE), mods length (LE) + UTF-8.
        byte[] expected = [1, 1, 0, 2, 0, (byte)'E', (byte)'d', 8, 7, 6, 5, 4, 3, 2, 1, 0, 0];
        Assert.Equal(expected, PacketCodec.Encode(new HelloPacket(1, "Ed", 0x0102030405060708UL)));
        Assert.Equal((byte)PacketId.Hello, expected[0]);
        // A client from before mods is still understood, so that it can be told its version is too old.
        Assert.True(PacketCodec.TryDecode(expected.AsSpan(0, expected.Length - 2), out var old, out _));
        Assert.Equal(1, Assert.IsType<HelloPacket>(old).ProtocolVersion);
    }

    [Fact]
    public void BadValuesAreRejectedBeforeAllocating()
    {
        Assert.False(PacketCodec.TryDecode([200], out _, out string? unknown));
        Assert.Contains("unknown packet", unknown);
        // A command count above the limit.
        Assert.False(PacketCodec.TryDecode([(byte)PacketId.InputBatch, 0, 0, 0, 0, 0, 0, 0, 0, 255], out _, out string? count));
        Assert.Contains("commands", count);
        // A string length far beyond the name limit.
        Assert.False(PacketCodec.TryDecode([(byte)PacketId.Hello, 1, 0, 0xFF, 0xFF], out _, out string? longName));
        Assert.Contains("too long", longName);
        // A time of day outside the day.
        Assert.False(PacketCodec.TryDecode(PacketCodec.Encode(new WorldClockPacket(7, 1f, 0, 600)), out _, out string? clock));
        Assert.Contains("clock", clock);
        // Unknown reject reason.
        Assert.False(PacketCodec.TryDecode([(byte)PacketId.Reject, 99, 0, 0], out _, out _));
        // A NaN position in a snapshot.
        var snapshot = PacketCodec.Encode(new PlayerSnapshotPacket(1, 1, 1, [new PlayerState(1, Vector3.Zero, 0, 0, false)]));
        BitConverter.GetBytes(float.NaN).CopyTo(snapshot, 1 + 4 + 4 + 1 + 4 + 1 + 4);
        Assert.False(PacketCodec.TryDecode(snapshot, out _, out string? nan));
        Assert.Contains("non-finite", nan);
        // Invalid UTF-8.
        Assert.False(PacketCodec.TryDecode([(byte)PacketId.Hello, 1, 0, 1, 0, 0xC3, 0, 0, 0, 0, 0, 0, 0, 0], out _, out string? utf));
        Assert.Contains("UTF-8", utf);
        // Encoding refuses what decoding would reject.
        Assert.Throws<ArgumentException>(() => PacketCodec.Encode(new HelloPacket(1, new string('x', Protocol.MaxNameLength + 1), 0)));
        Assert.Throws<ArgumentException>(() => PacketCodec.Encode(new PlayerSnapshotPacket(1, 1, 1, [new PlayerState(1, new Vector3(float.PositiveInfinity), 0, 0, false)])));
    }

    [Fact]
    public void CommandAxesAreQuantizedToSignedBytes()
    {
        var batch = new InputBatchPacket(1, 0, [new WireCommand(5, new Vector3(0.5f, -1, 2), 0, 0, false)]);
        Assert.True(PacketCodec.TryDecode(PacketCodec.Encode(batch), out var decoded, out _));
        var axes = ((InputBatchPacket)decoded!).Commands[0].Axes;
        Assert.Equal(64 / 127f, axes.X, 4);
        Assert.Equal(-1f, axes.Y);
        Assert.Equal(1f, axes.Z); // clamped
    }

    [Fact]
    public void BlockManifestFingerprintFollowsIdsNamesAndProperties()
    {
        using var a = new EngineSession(new GameSettings());
        using var b = new EngineSession(new GameSettings());
        var manifest = BlockManifest.From(a.BlockRegistry);
        Assert.Equal(manifest.Fingerprint, BlockManifest.From(b.BlockRegistry).Fingerprint);
        Assert.Equal("core:air", manifest.Names[0]);
        Assert.Equal(a.BlockRegistry.BlockCount, manifest.Names.Count);
        Assert.Contains(" core:stone solid opaque ", manifest.CanonicalText);
        var other = new BlockRegistry();
        other.InitializeHeadless("no-such-content-folder"); // the hard-coded four-block fallback
        Assert.NotEqual(manifest.Fingerprint, BlockManifest.From(other).Fingerprint);
    }

    [Fact]
    public void OptionsAreCheckedOnce()
    {
        Assert.Same(new NetworkOptions() is var o ? o : null, o.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkOptions { MaxPlayers = 0 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkOptions { Port = 70000 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkOptions { MaxMessageBytes = Protocol.MaxMessageBytes + 1 }.Validate());
    }
}
