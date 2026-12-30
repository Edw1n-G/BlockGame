using EdwinCraft.Networking;
using EdwinCraft.Systems;

namespace EdwinCraft.Tests;

/// <summary>A server's planet on its way to a joining player.</summary>
public class PlanetTransferTests
{
    private readonly SimulatedNetworkTransport.Hub _hub = new();
    private readonly byte[] _file = new byte[1500 * Protocol.PlanetPartBytes + 77];
    private readonly NetworkServer _server;
    private double _now;

    public PlanetTransferTests()
    {
        new Random(3).NextBytes(_file);
        _server = new NetworkServer(new SimulatedNetworkTransport(_hub), new NetworkOptions { Port = 0 }, 1,
            new WorldDescription(1, "graph", 512, true, true, true, true, true, 60, 10f), () => _now, planet: _file);
        Assert.True(_server.Start());
    }

    private NetworkClient Join(Func<PlanetOffer, bool>? has = null)
    {
        var client = new NetworkClient(new SimulatedNetworkTransport(_hub), new NetworkOptions(), 1, () => _now) { HasPlanet = has };
        client.Connect("localhost", 1, "Edwin");
        return client;
    }

    private void Round(NetworkClient client, double seconds = 0)
    {
        _now += seconds;
        client.Update();
        _server.Update();
    }

    [Fact]
    public void APlayerGetsThePlanetBeforeTheyJoin_HoweverLongItTakes()
    {
        var client = Join();
        var done = new List<float>();
        // Longer in all than any deadline.
        for (int i = 0; i < 40 && client.State != ClientState.Synchronizing; i++)
        {
            Assert.Empty(_server.Players);
            Round(client, 4);
            if (client.State == ClientState.Downloading) done.Add(client.PlanetDone);
        }
        Round(client);
        Assert.Single(_server.Players);
        Assert.Equal(_file, client.Planet);
        Assert.Equal(PlanetOffer.Of(_file), client.Welcome!.World.Planet);
        Assert.Equal(done.Order(), done);
        Assert.True(_now > 12);
    }

    [Fact]
    public void WhoHasThePlanetDoesNotFetchIt()
    {
        PlanetOffer? asked = null;
        var client = Join(offer => { asked = offer; return true; });
        for (int i = 0; i < 6; i++) Round(client);
        Assert.Single(_server.Players);
        Assert.Null(client.Planet);
        Assert.True(asked!.Fits(_file));
        _file[5]++;
        Assert.False(asked.Fits(_file));
    }

    [Fact]
    public void ADownloadThatStopsEnds()
    {
        var client = Join();
        while (client.PlanetDone == 0) Round(client);
        _hub.Blackhole = true;
        for (int i = 0; i < 4; i++) Round(client, 4);
        Assert.Equal(ClientState.Failed, client.State);
        Assert.StartsWith("HandshakeTimeout", _server.LastRejection);
    }

    [Fact]
    public void PartsMayArriveInAnyOrder()
    {
        _hub.Now = () => _now;
        (_hub.Latency, _hub.Jitter) = (0.05, 0.1);
        var client = Join();
        while (client.State is not (ClientState.Synchronizing or ClientState.Failed) && _now < 60) Round(client, 1 / 60.0);
        Assert.Null(client.FailureReason);
        Assert.Equal(_file, client.Planet);
        // One round after the other with as many parts as at first would take over five seconds.
        Assert.InRange(_now, 0, 4);
    }

    [Fact]
    public void MorePartsAreUnderWayAsLongAsTheyDoNotQueue()
    {
        var download = new PlanetDownload(PlanetOffer.Of(new byte[4000 * Protocol.PlanetPartBytes]));
        var part = new byte[Protocol.PlanetPartBytes];
        double now = 0;
        // Takes everything that was asked for; every seventh part got lost and came later.
        void Round(double seconds)
        {
            var (first, count) = download.Ask(now);
            for (int i = 0; i < count; i++) Assert.True(download.Take(first + i, part, now + seconds * (i % 7 == 3 ? 4 : 1)));
            now += seconds * 4;
        }
        for (int i = 0; i < 3; i++) Round(0.1);
        Assert.Equal(8 * PlanetDownload.FirstWindow, download.Window);
        for (int i = 0; i < 20; i++) Round(0.5); // All are slow: they queue.
        Assert.Equal(PlanetDownload.LeastWindow, download.Window);
        Round(0.1);
        Assert.InRange(download.Window, PlanetDownload.LeastWindow + 1, 2 * PlanetDownload.LeastWindow - 1);
        Assert.False(download.Take(0, part, now)); // There already.
        Assert.False(download.Take(3999, part, now)); // Not asked for.
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(0, 0)]
    [InlineData(0, int.MaxValue)]
    [InlineData(1500, 2)]
    [InlineData(int.MaxValue, 1)]
    [InlineData(3, 1, 3)]
    [InlineData(3, 4, 6)]
    public void NobodyGetsPartsThatDoNotExistOrTheSameTwice(int first, int count, int again = -1)
    {
        var raw = new SimulatedNetworkTransport(_hub);
        NetworkClient client = null!;
        client = new NetworkClient(raw, new NetworkOptions(), 1, () => _now)
        {
            // Before the client says that it is ready.
            HasPlanet = _ =>
            {
                void Ask(int from, int parts) => raw.TrySend(_peer, Protocol.ChunkChannel, Delivery.ReliableUnordered, PacketCodec.Encode(new PlanetRequestPacket(client.Welcome!.ConnectionGeneration, from, parts)));
                Ask(first, count);
                if (again >= 0) Ask(again, 1);
                return true;
            }
        };
        client.Connect("localhost", 1, "Edwin");
        for (int i = 0; i < 6; i++) Round(client);
        Assert.Contains("unexpected PlanetRequest during AwaitingReady", _server.LastRejection);
        Assert.Empty(_server.Players);
    }

    private static readonly PeerHandle _peer = new(1); // The first one the hub gives out.

    [Fact]
    public void AGameKeepsThePlanetsOfItsServersApart()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var planets = new ServerPlanets(folder.FullName);
            var offer = PlanetOffer.Of(_file);
            Assert.Null(planets.Find("example.org:25570", offer));
            planets.Keep("example.org:25570", offer, _file);
            Assert.Equal(_file, planets.Find("example.org:25570", offer));
            Assert.Null(planets.Find("example.org:25571", offer));
            Assert.Null(planets.Find("example.org:25570", PlanetOffer.Of([1])));
            Assert.NotEqual(planets.FolderOf("a", offer), planets.FolderOf("a", null));
            // A damaged file is fetched again.
            string path = Assert.Single(Directory.GetFiles(planets.FolderOf("example.org:25570", offer)));
            File.WriteAllBytes(path, _file[1..]);
            Assert.Null(planets.Find("example.org:25570", offer));
        }
        finally { folder.Delete(recursive: true); }
    }
}
