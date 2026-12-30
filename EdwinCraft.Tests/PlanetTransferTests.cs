using EdwinCraft.Networking;
using EdwinCraft.Systems;

namespace EdwinCraft.Tests;

/// <summary>A server's planet on its way to a joining player.</summary>
public class PlanetTransferTests
{
    private readonly SimulatedNetworkTransport.Hub _hub = new();
    private readonly byte[] _file = new byte[10 * Protocol.PlanetPartBytes + 77];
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

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void NobodyGetsPartsInAnyOtherOrder(int part)
    {
        var raw = new SimulatedNetworkTransport(_hub);
        NetworkClient client = null!;
        client = new NetworkClient(raw, new NetworkOptions(), 1, () => _now)
        {
            // Before the client says that it is ready.
            HasPlanet = _ =>
            {
                raw.TrySend(_peer, Protocol.ChunkChannel, Delivery.ReliableOrdered, PacketCodec.Encode(new PlanetRequestPacket(client.Welcome!.ConnectionGeneration, part)));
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
