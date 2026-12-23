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
