using System.Diagnostics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Server;

namespace EdwinCraft.Tests;

public class DedicatedServerTests
{
    [Fact]
    public void TerrainCollisionMatchesTheGeneratorAndFindsTheSurface()
    {
        using var session = new EngineSession(new GameSettings { Seed = 1 });
        var collision = new TerrainCollision(session.TerrainGenerator, session.BlockRegistry);
        var chunk = session.TerrainGenerator.GenerateChunk(new ChunkCoord(0, 0, 0, 0));
        for (int y = 0; y < 16; y++)
            Assert.Equal(chunk.GetBlock(3, y, 5), collision.GetBlock(3, y, 5));
        int surface = Assert.NotNull(collision.SurfaceY(0, 0));
        Assert.True(collision.IsSolid(0, surface - 1, 0));
        Assert.False(collision.IsSolid(0, surface, 0));
        Assert.False(collision.IsSolid(0, surface + 1, 0));
        long before = collision.ChunksGenerated;
        collision.GetBlock(3, 4, 5);
        Assert.Equal(before, collision.ChunksGenerated);
    }

    [Fact]
    public void TheDedicatedServerRunsBotsThatJoinAndWalk()
    {
        var log = new List<string>();
        using var server = new DedicatedServer(new ServerOptions { Port = 0, Bots = 2 }, line => { lock (log) log.Add(line); });
        Assert.True(server.Start());
        var watch = Stopwatch.StartNew();
        double last = 0;
        while (watch.Elapsed.TotalSeconds < 10 && !(server.Replication.Network.Players.Count() == 2 && server.Replication.Players.Tick > 120))
        {
            double now = watch.Elapsed.TotalSeconds;
            server.Update(now - last);
            last = now;
            Thread.Sleep(2);
        }
        var players = server.Replication.Network.Players.ToList();
        Assert.Equal(2, players.Count);
        // The bots walk away from the spawn on the server's simulation.
        Assert.All(players, p => Assert.True(System.Numerics.Vector3.Distance(server.Replication.Players.StateOf(p.PlayerId)!.Value.Feet, server.SpawnFeet) > 0.5f));
        server.Shutdown();
        Assert.Contains(log, l => l.Contains("joined"));
        Assert.Contains(log, l => l.Contains("Stopped"));
    }
}
