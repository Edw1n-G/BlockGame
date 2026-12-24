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

    [Fact]
    public void EditStoreRoundTripsByBlockNameAndSkipsUnknownBlocks()
    {
        string path = Path.Combine(Path.GetTempPath(), $"edits-{Guid.NewGuid():N}.bin");
        try
        {
            var names = new Dictionary<ushort, string> { [1] = "core:stone", [2] = "core:gone" };
            EditStore.Save(path, [new(1, -2, 3, 1), new(4, 5, -6, 2), new(7, 8, 9, 0)], e => e.Block == 0 ? "core:air" : names[e.Block]);
            // After a content change "stone" has a new id and "gone" no longer exists.
            var loaded = EditStore.Load(path, name => name switch { "core:stone" => (ushort)5, "core:air" => (ushort)0, _ => null });
            Assert.Equal([new(1, -2, 3, 5), new(7, 8, 9, 0)], loaded);
            // With a placeholder it stands there and keeps its name.
            var lost = new Dictionary<(int, int, int), string>();
            Assert.Contains(new(4, 5, -6, 9), EditStore.Load(path, name => name == "core:gone" ? null : (ushort)0, 9, lost));
            Assert.Equal("core:gone", lost[(4, 5, -6)]);
            Assert.Empty(EditStore.Load(path + ".missing", _ => 0));
            File.WriteAllBytes(path, File.ReadAllBytes(path)[..20]);
            Assert.Throws<InvalidDataException>(() => EditStore.Load(path, _ => 0));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void TheServerKeepsBlockEditsAcrossARestart()
    {
        string path = Path.Combine(Path.GetTempPath(), $"edits-{Guid.NewGuid():N}.bin");
        try
        {
            var options = new ServerOptions { Port = 0, EditsFile = path };
            (int X, int Y, int Z) cell;
            ushort before;
            using (var server = new DedicatedServer(options, _ => { }))
            {
                Assert.True(server.Start());
                var feet = server.SpawnFeet;
                cell = ((int)MathF.Floor(feet.X), (int)MathF.Floor(feet.Y) - 1, (int)MathF.Floor(feet.Z));
                before = server.Terrain.GetBlock(cell.X, cell.Y, cell.Z);
                Assert.NotEqual((ushort)0, before);
                server.Replication.Blocks!.Restore([new(cell.X, cell.Y, cell.Z, 0)]);
                server.Shutdown();
            }
            Assert.True(File.Exists(path));
            using (var server = new DedicatedServer(options, _ => { }))
            {
                Assert.Equal(before, server.Terrain.GetBlock(cell.X, cell.Y, cell.Z));
                Assert.True(server.Start());
                Assert.Equal((ushort)0, server.Terrain.GetBlock(cell.X, cell.Y, cell.Z));
                Assert.Equal(1, server.Replication.Blocks!.EditCount);
                server.Shutdown();
            }
        }
        finally
        {
            File.Delete(path);
            File.Delete(ClockStore.PathFor(path));
        }
    }
}
