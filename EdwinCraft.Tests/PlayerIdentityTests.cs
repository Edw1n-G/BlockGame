using System.Diagnostics;
using System.Numerics;
using EdwinCraft.Core.Player;
using EdwinCraft.Networking;
using EdwinCraft.Server;

namespace EdwinCraft.Tests;

/// <summary>Names on a server belong to whoever proved a key for them first.</summary>
public class PlayerIdentityTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("identity-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static readonly WorldDescription World = new(1, "graph", 100, true, true, true, true, true, 60, 10f);

    private sealed class Setup
    {
        public readonly SimulatedNetworkTransport.Hub Hub = new();
        public readonly NetworkServer Server;
        public readonly List<string> Events = new();

        public Setup(int maxPlayers = 8)
        {
            Server = new NetworkServer(new SimulatedNetworkTransport(Hub), new NetworkOptions { Port = 0, MaxPlayers = maxPlayers }, 1, World, () => 0);
            Server.PlayerJoined += p => Events.Add($"+{p.PlayerId} {p.Name}");
            Server.PlayerLeft += (p, _) => Events.Add($"-{p.PlayerId} {p.Name}");
            Server.Start();
        }

        public NetworkClient Join(string name, ClientIdentity? identity = null)
        {
            var client = new NetworkClient(new SimulatedNetworkTransport(Hub), new NetworkOptions(), 1, () => 0, identity);
            client.Connect("localhost", 1, name);
            for (int i = 0; i < 6; i++) { client.Update(); Server.Update(); }
            return client;
        }
    }

    [Fact]
    public void ASignatureCountsOnlyForItsKeyChallengeAndName()
    {
        using var a = ClientIdentity.Create();
        using var b = ClientIdentity.Create();
        byte[] challenge = Enumerable.Range(0, ClientIdentity.ChallengeBytes).Select(i => (byte)i).ToArray(), other = new byte[ClientIdentity.ChallengeBytes];
        byte[] signature = a.Sign(challenge, "Edwin");
        Assert.True(ClientIdentity.Verify(a.PublicKey, challenge, "Edwin", signature));
        Assert.False(ClientIdentity.Verify(b.PublicKey, challenge, "Edwin", signature));
        Assert.False(ClientIdentity.Verify(a.PublicKey, other, "Edwin", signature));
        Assert.False(ClientIdentity.Verify(a.PublicKey, challenge, "Edwim", signature));
        Assert.False(ClientIdentity.Verify(new byte[ClientIdentity.PublicKeyBytes], challenge, "Edwin", signature)); // No point of the curve.
        Assert.False(ClientIdentity.Verify(a.PublicKey, challenge, "Edwin", []));
    }

    [Fact]
    public void TheKeyFileKeepsTheIdentity_AndABrokenOneIsNotReplaced()
    {
        string path = Path.Combine(_dir, "new", ClientIdentity.FileName);
        using var first = ClientIdentity.LoadOrCreate(path);
        using var again = ClientIdentity.LoadOrCreate(path);
        Assert.Equal(first.Id, again.Id);
        Assert.True(ClientIdentity.Verify(first.PublicKey, new byte[32], "A", again.Sign(new byte[32], "A")));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
        if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));

        foreach (string broken in new[] { "", "-----BEGIN PRIVATE KEY-----\nAAAA\n-----END PRIVATE KEY-----" })
        {
            File.WriteAllText(path, broken);
            Assert.Throws<InvalidDataException>(() => ClientIdentity.LoadOrCreate(path));
            Assert.Equal(broken, File.ReadAllText(path));
        }
    }

    [Fact]
    public void ANameInUseIsRefused_HoweverItIsWritten()
    {
        var s = new Setup();
        Assert.Equal(ClientState.Synchronizing, s.Join("Jürgen").State);
        foreach (string name in new[] { "Jürgen", " JÜRGEN ", "Ju\u0308rgen", "Ｊürgen" })
            Assert.Equal(RejectReason.NameTaken, s.Join(name).Rejection);
        foreach (string name in new[] { "", "Jür\u200bgen", "a\nb", "\u202eA" })
            Assert.Equal(RejectReason.InvalidName, s.Join(name).Rejection);
        Assert.Equal(ClientState.Synchronizing, s.Join("Jurgen").State);
    }

    [Fact]
    public void TheSamePlayerJoiningAgainReplacesTheirOldConnection_AlsoOnAFullServer()
    {
        var s = new Setup(maxPlayers: 1);
        using var identity = ClientIdentity.Create();
        var old = s.Join("A", identity);
        var next = s.Join("a", identity);
        old.Update();
        Assert.Equal(ClientState.Synchronizing, next.State);
        Assert.Contains("joined again", old.FailureReason);
        s.Server.Update();
        old.Update();
        Assert.Equal(["+1 A", "-1 A", "+2 a"], s.Events); // The old one leaves once, before the new one joins.
        Assert.Equal(2, Assert.Single(s.Server.Players).PlayerId);
    }

    [Fact]
    public void AForgedProofIsRefused_AndNothingIsAcceptedBeforeIt()
    {
        var s = new Setup();
        using var owner = ClientIdentity.Create();
        using var thief = ClientIdentity.Create();
        var raw = new SimulatedNetworkTransport(s.Hub);
        PeerHandle Hello()
        {
            var peer = raw.Connect("localhost", 1);
            s.Server.Update();
            raw.Inject(peer, PacketCodec.Encode(new HelloPacket(Protocol.Version, "A", 1)));
            s.Server.Update();
            return peer;
        }
        raw.Inject(Hello(), PacketCodec.Encode(new ProofPacket(owner.PublicKey, thief.Sign(new byte[32], "A"))));
        s.Server.Update();
        Assert.StartsWith("BadProof", s.Server.LastRejection);
        raw.Inject(Hello(), PacketCodec.Encode(new ReadyPacket(1)));
        s.Server.Update();
        Assert.Contains("unexpected Ready during AwaitingProof", s.Server.LastRejection);
        Assert.Empty(s.Events);
    }

    [Fact]
    public void ANameKeepsItsOwnerOverARestart_AndAnOldEntryGoesToTheFirstWhoComes()
    {
        string edits = Path.Combine(_dir, "edits.bin");
        // A file from before names were proven.
        File.WriteAllText(PlayerStore.PathFor(edits), """[{"Name":"Edwin","X":40.5,"Y":90,"Z":40.5,"Yaw":0,"Pitch":0,"Walking":false}]""");
        using var owner = ClientIdentity.Create();
        using var other = ClientIdentity.Create();
        for (int run = 0; run < 2; run++)
        {
            using var server = new DedicatedServer(new ServerOptions { Port = 0, EditsFile = edits, Npcs = false }, _ => { });
            Assert.True(server.Start());
            if (run == 1) Assert.Equal(RejectReason.NameTaken, Join(server, "edwin", other).Rejection);
            using var client = Join(server, "Edwin", owner);
            Assert.Equal(ClientState.Playing, client.State);
            var player = Assert.Single(server.Replication.Network.Players);
            Assert.Equal(new Vector3(40.5f, 90, 40.5f), server.Replication.Players.StateOf(player.PlayerId)!.Value.Feet);
            // Reconnecting before the server noticed anything: still at the same place, one player.
            using var again = Join(server, "Edwin", owner);
            Assert.Equal(ClientState.Playing, again.State);
            Assert.Equal(new Vector3(40.5f, 90, 40.5f), server.Replication.Players.StateOf(Assert.Single(server.Replication.Network.Players).PlayerId)!.Value.Feet);
            server.Shutdown();
        }
    }

    // Until the client plays or was turned away.
    private static NetworkClient Join(DedicatedServer server, string name, ClientIdentity identity)
    {
        var client = new NetworkClient(new LiteNetTransport(new NetworkOptions()), new NetworkOptions(), server.Fingerprint, identity: identity);
        client.Connect("127.0.0.1", server.Replication.Network.Port, name);
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < 10 && client.State is not (ClientState.Playing or ClientState.Failed))
        {
            client.Update();
            server.Update(0.002);
            Thread.Sleep(2);
        }
        return client;
    }

    [Fact]
    public void TheStoreKnowsWhoOwnsAName()
    {
        var at = new PlayerSimState(Vector3.One, 0, false, 0, 0, true);
        var store = new PlayerStore();
        store.Remember("A", at);
        Assert.True(store.MayUse("A", "k1"));
        store.Remember("A", at, "k1");
        store.Remember("a", at); // A bot of that name takes nothing away.
        Assert.True(store.MayUse("A", "k1"));
        Assert.False(store.MayUse("a", "k2"));
        Assert.True(store.MayUse("B", "k2"));
    }
}
