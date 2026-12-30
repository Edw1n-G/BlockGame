using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Networking;
using EdwinCraft.Server;
using EdwinCraft.Systems;

namespace EdwinCraft.Tests;

/// <summary>A whole planet on a server, and the border of the round world between players.</summary>
[Collection(nameof(WorldWrapTests))]
public sealed class PlanetServerTests : IDisposable
{
    private const int Size = 128;
    private const float Half = PlanetBuilder.DefaultPeriod / 2f;
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory();
    private ServerOptions Options => new() { Port = 0, Seed = 7, Planet = true, PlanetSize = Size, EditsFile = Path.Combine(_folder.FullName, "world.bin") };

    public PlanetServerTests() => WorldWrap.Configure(PlanetStore.MapSize);

    public void Dispose()
    {
        WorldWrap.Disable();
        _folder.Delete(recursive: true);
    }

    [Fact]
    public void APlayerSeesTheServersPlanet_ItsBlocksWaterAndWeather()
    {
        using var server = new DedicatedServer(Options, _ => { });
        Assert.True(server.Start());
        using var client = new NetworkClient(new LiteNetTransport(new NetworkOptions()), new NetworkOptions(), server.Fingerprint);
        WorldClockPacket? clock = null;
        client.PacketReceived += p => clock = p as WorldClockPacket ?? clock;
        client.Connect("127.0.0.1", server.Replication.Network.Port, "Edwin");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (clock == null && watch.Elapsed.TotalSeconds < 20)
        {
            client.Update();
            server.Update(0.002);
            Thread.Sleep(1);
        }
        Assert.NotNull(clock);

        // What the game does with it (JoinPage and Game).
        var settings = new GameSettings { Seed = 1 };
        PendingJoin.ApplyWorld(settings, client.Welcome!.World, "test");
        Assert.True(PlanetStore.Wanted(settings));
        settings.SaveDirectory = null;
        var atlas = PlanetFile.Read(new MemoryStream(client.Planet!), settings.Seed, Size, PlanetBuilder.DefaultPeriod)!;
        using var game = new EngineSession(new EngineContext(NullChunkGpuMeshFactory.Instance, settings: settings, planet: atlas));

        var feet = server.SpawnFeet;
        var (x, y, z) = ((int)MathF.Floor(feet.X), (int)MathF.Floor(feet.Y), (int)MathF.Floor(feet.Z));
        var village = game.TerrainGenerator.StartOn(atlas);
        Assert.InRange(Vector3.Distance(feet, new Vector3(village.X, village.Y, village.Z)), 0, 4);
        Assert.True(server.Terrain.IsSolid(x, y - 1, z));
        foreach (var at in Enumerable.Range(0, 60).Select(i => (X: x + i * 271, Z: z - i * 137)))
        {
            int ground = game.TerrainGenerator.GroundAt(at.X, at.Z);
            var coord = ChunkData.WorldToChunkCoord(at.X, ground, at.Z);
            var chunk = game.TerrainGenerator.GenerateChunk(coord);
            for (int i = 0; i < 4096; i += 7)
                Assert.Equal(chunk.GetBlock(i >> 8, i >> 4 & 15, i & 15), server.Terrain.GetBlock((at.X & -16) + (i >> 8), (ground & -16) + (i >> 4 & 15), (at.Z & -16) + (i & 15)));
        }

        // The weather of the same moment, everywhere, and not the same everywhere.
        var weather = new PlanetWeather(atlas);
        var rain = Enumerable.Range(0, 400).Select(i => new Vector3(i * 397 % 16384 - Half, 60, i * 911 % 16384 - Half))
            .Select(p => (Server: server.Weather.RainAt(p), Game: weather.RainAt(p, server.Replication.Clock!.Clock.WeatherSeconds))).ToList();
        Assert.All(rain, r => Assert.Equal(r.Server, r.Game));
        Assert.Contains(rain, r => r.Server > LocalWeather.Noticed);
        Assert.Contains(rain, r => r.Server == 0);
        server.Shutdown();
    }

    [Fact]
    public void AServerKeepsItsPlanet_AlsoWhenNobodyAsksForOne()
    {
        var log = new List<string>();
        using (var server = new DedicatedServer(Options, log.Add)) Assert.Contains(log, l => l.Contains("Calculating"));
        byte[] file = File.ReadAllBytes(ServerPlanet.PathFor(Options.EditsFile!));
        log.Clear();
        var again = Options with { Planet = false };
        Assert.True(again.HasPlanet);
        using (var server = new DedicatedServer(again, log.Add)) Assert.DoesNotContain(log, l => l.Contains("Calculating"));
        // Broken, or from an older version: made anew, and the same.
        File.WriteAllBytes(ServerPlanet.PathFor(Options.EditsFile!), file[..100]);
        using (var server = new DedicatedServer(again, log.Add)) Assert.Contains(log, l => l.Contains("Calculating"));
        Assert.Equal(file, File.ReadAllBytes(ServerPlanet.PathFor(Options.EditsFile!)));
        Assert.False((again with { EditsFile = null }).HasPlanet);
    }

    [Fact]
    public void ARiverCarriesASwimmer()
    {
        var pushed = new PlayerSimulation((_, _, _) => false, (_, _, _) => true, 10, current: _ => new Vector2(2, 0));
        var state = new PlayerSimState(new Vector3(0, 10, 0), 0, false, 0, 0, true);
        for (int i = 0; i < 60; i++) state = pushed.Step(state, new PlayerCommand(Vector3.Zero, 0), 0, true);
        Assert.Equal(2, state.Feet.X, 2);
    }

    private sealed class Net
    {
        private readonly SimulatedNetworkTransport.Hub _hub = new();
        public double Now;
        public readonly PlayerReplicationServer Server;
        public readonly Dictionary<(int, int, int), ushort> Blocks = [];

        public Net(Vector3 a, Vector3 b)
        {
            var world = new WorldDescription(1, "graph", PlanetStore.MapSize, true, true, true, true, true, 60, 10f);
            var network = new NetworkServer(new SimulatedNetworkTransport(_hub), new NetworkOptions { Port = 0 }, 1, world, () => Now);
            Server = new PlayerReplicationServer(network, new PlayerSimulation(Floor, null, 10), id => new PlayerSimState(id == 1 ? a : b, 0, true, 0, 0, true));
            Server.EnableBlocks((x, y, z) => Blocks.GetValueOrDefault((x, y, z)), (x, y, z, block) => Blocks[(x, y, z)] = block, 9);
            Assert.True(network.Start());
        }

        public static bool Floor(int x, int y, int z) => y < 0;

        public PlayerReplicationClient Client(string name)
        {
            var client = new PlayerReplicationClient(new NetworkClient(new SimulatedNetworkTransport(_hub), new NetworkOptions(), 1, () => Now), Floor);
            client.Network.Connect("localhost", 1, name);
            return client;
        }

        public void Frame(params (PlayerReplicationClient Client, Vector3 Axes)[] clients)
        {
            Now += PlayerSimulation.TickSeconds;
            foreach (var (client, axes) in clients) client.Update(PlayerSimulation.TickSeconds, () => new(new PlayerCommand(axes, 0), 0, true));
            Server.Update(PlayerSimulation.TickSeconds);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void WalkingAroundTheWorldGoesOnAtTheOtherSideForEveryone(int way)
    {
        // One walks over the border, the other stands behind it.
        var net = new Net(new Vector3(way * (Half - 3), 0, way * (Half - 3)), new Vector3(-way * (Half - 3), 0, -way * (Half - 3)));
        var (a, b) = (net.Client("A"), net.Client("B"));
        for (int i = 0; i < 30; i++) net.Frame((a, default), (b, default));
        Vector3? seen = null;
        bool crossed = false;
        for (int i = 0; i < 240; i++)
        {
            net.Frame((a, new Vector3(0, 0, way)), (b, default));
            var feet = a.Players!.Predicted.Feet;
            Assert.InRange(feet.X, -Half, Half);
            Assert.InRange(feet.Z, -Half, Half);
            Assert.InRange(a.Players.LastCorrection, 0, 0.01f);
            crossed |= MathF.Sign(feet.X) != way || MathF.Sign(feet.Z) != way;
            var shown = Assert.Single(b.Players!.RemotePlayers()).Position;
            if (seen is { } before) Assert.InRange(Vector3.Distance(WorldWrap.NearestImage(before, shown), shown), 0, 1);
            seen = shown;
        }
        Assert.True(crossed);
        Assert.Equal(0, net.Server.Players.LostCommands);
    }

    [Fact]
    public void PlayersReachAcrossTheBorder()
    {
        var net = new Net(new Vector3(Half - 0.5f, 0, 0.5f), new Vector3(-Half + 0.5f, 0, 0.5f));
        var (a, b) = (net.Client("A"), net.Client("B"));
        var changes = new List<BlockChange>();
        int hits = 0;
        b.Network.PacketReceived += p => { if (p is BlockChangesPacket c) changes.AddRange(c.Changes); if (p is PlayerHitPacket) hits++; };
        for (int i = 0; i < 30; i++) net.Frame((a, default), (b, default));
        uint generation = a.Network.Welcome!.ConnectionGeneration;
        a.Network.Send(new BlockEditsPacket(generation, [new BlockChange((int)Half + 1, 1, 0, 3)]));
        a.Network.Send(new HitPacket(generation, b.Players!.LocalPlayerId));
        for (int i = 0; i < 30; i++) net.Frame((a, default), (b, default));
        Assert.Equal(new BlockChange(-(int)Half + 1, 1, 0, 3), Assert.Single(changes));
        Assert.Equal(3, net.Blocks[(-(int)Half + 1, 1, 0)]);
        Assert.Equal(0, net.Server.Blocks!.Rejected);
        Assert.Equal(1, hits);
        // Away from the one who hit, not around the world.
        Assert.InRange(net.Server.Players.StateOf(b.Players.LocalPlayerId)!.Value.Feet.X, -Half + 0.6f, -Half + 3);
    }
}
