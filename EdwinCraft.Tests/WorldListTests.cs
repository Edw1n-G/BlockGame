using EdwinCraft.Core.Terrain.Persistence;

namespace EdwinCraft.Tests;

public class WorldListTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "edwincraft-worlds-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private void Save(int seed, string worldtype, DateTime when, bool withFile = true)
    {
        string dir = ChunkStore.WorldDirectory(_root, seed, worldtype);
        Directory.CreateDirectory(dir);
        if (!withFile) return;
        string file = Path.Combine(dir, PlayerSave.FileName);
        File.WriteAllText(file, "{}");
        File.SetLastWriteTimeUtc(file, when);
    }

    [Fact]
    public void ListsSavedWorldsOfTheWorldGraphNewestFirst()
    {
        var day = new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc);
        Save(7, "A", day.AddHours(1));
        Save(42, "A", day.AddHours(3));
        Save(5, "A", day.AddHours(2));
        Save(9, "B", day.AddHours(4));            // other world graph
        Save(11, "A", day, withFile: false);       // empty folder: nothing saved
        var worlds = ChunkStore.ListWorlds(_root, "A");
        Assert.Equal([42, 5, 7], worlds.Select(w => w.Seed));
        Assert.Equal(day.AddHours(3), worlds[0].LastSavedUtc);
        Assert.Equal([9], ChunkStore.ListWorlds(_root, "B").Select(w => w.Seed));
    }

    [Fact]
    public void NoSaveFolderMeansNoWorlds() => Assert.Empty(ChunkStore.ListWorlds(_root, "A"));

    [Fact]
    public void FreeSeedSkipsSavedWorldsAndWrapsAround()
    {
        Save(3, "A", DateTime.UtcNow);
        Save(4, "A", DateTime.UtcNow);
        Assert.Equal(5, ChunkStore.FreeSeed(_root, "A", start: 3, maxSeed: 10));
        Assert.Equal(3, ChunkStore.FreeSeed(_root, "B", start: 3, maxSeed: 10));
        Save(1, "A", DateTime.UtcNow);
        Save(2, "A", DateTime.UtcNow);
        Assert.Null(ChunkStore.FreeSeed(_root, "A", start: 3, maxSeed: 4));
        Assert.Equal(5, ChunkStore.FreeSeed(_root, "A", start: 1, maxSeed: 5));
    }
}
