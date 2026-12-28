using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Persistence;

namespace EdwinCraft.Tests;

public class WorldLibraryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "edwincraft-library-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime Day = new(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private void Play(int seed, string graph, int hour)
    {
        string directory = ChunkStore.WorldDirectory(_root, seed, graph);
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, PlayerSave.FileName);
        File.WriteAllText(file, "{}");
        File.SetLastWriteTimeUtc(file, Day.AddHours(hour));
    }

    [Fact]
    public void ACreatedWorldIsListedOnceItWasPlayed()
    {
        var library = new WorldLibrary(_root);
        Assert.Empty(library.List("A"));
        var settings = new GameSettings { Worldtype = "A", Seed = 3, Caves = false };
        Assert.True(library.TryCreate(settings, 70, "  Meine Burg "));
        Assert.Equal(70, settings.Seed);
        Assert.Empty(library.List("A"));
        Play(70, "A", 1);
        var world = Assert.Single(library.List("A"));
        Assert.Equal((70, "A", "Meine Burg", Day.AddHours(1)), (world.Seed, world.Worldtype, world.Name, world.LastPlayedUtc));
        Assert.False(WorldManifest.TryLoad(world.Directory)!.Caves);
        // The seed is taken now, and only for this graph.
        Assert.False(library.TryCreate(settings, 70, "Zweite"));
        Assert.False(library.TryCreate(settings, 0, null));
        Assert.False(library.TryCreate(settings, WorldLibrary.MaxSeed + 1, null));
        Assert.Equal("Meine Burg", library.List("A")[0].Name);
    }

    [Fact]
    public void ListsWorldsOfAllGraphsAndOldOnesOfTheCurrentGraph()
    {
        var library = new WorldLibrary(_root);
        library.TryCreate(new GameSettings { Worldtype = "B" }, 5, "Andere");
        Play(5, "B", 1);
        Play(6, "A", 3); // Without a world.json.
        Play(7, "C", 2); // The same, with a graph nobody knows.
        Directory.CreateDirectory(Path.Combine(_root, "world-x"));
        Assert.Equal([(6, "A"), (5, "B")], library.List("A").Select(w => (w.Seed, w.Worldtype)));
        Assert.Equal([(7, "C"), (5, "B")], library.List("C").Select(w => (w.Seed, w.Worldtype)));
        // A copied folder describes a world that opens elsewhere.
        string copy = Path.Combine(_root, "world-5-copy");
        Directory.CreateDirectory(copy);
        foreach (string file in Directory.EnumerateFiles(ChunkStore.WorldDirectory(_root, 5, "B"))) File.Copy(file, Path.Combine(copy, Path.GetFileName(file)));
        Assert.Equal(2, library.List("A").Count);
    }

    [Fact]
    public void RenamingKeepsTheRestAndTheOrder()
    {
        var library = new WorldLibrary(_root);
        var settings = new GameSettings { Worldtype = "A", MapSize = 40 };
        library.TryCreate(settings, 1, "Eins");
        Play(1, "A", 1);
        Play(2, "A", 2);
        var (newer, older) = (library.List("A")[0], library.List("A")[1]);
        settings.SetMapSize(80);
        Assert.True(library.TryRename(older, new string('x', 100), settings));
        Assert.True(library.TryRename(newer, "Alte Welt", settings));
        var worlds = library.List("A");
        Assert.Equal([2, 1], worlds.Select(w => w.Seed));
        Assert.Equal(("Alte Welt", WorldLibrary.MaxNameLength), (worlds[0].Name, worlds[1].Name!.Length));
        Assert.Equal(40, WorldManifest.TryLoad(older.Directory)!.MapSize);
        Assert.Equal(2, WorldManifest.TryLoad(newer.Directory)!.Seed);
        Assert.True(library.TryRename(older, "  ", settings));
        Assert.Null(library.List("A")[1].Name);
    }

    [Fact]
    public void DeletingRemovesOnlyThatWorld()
    {
        var library = new WorldLibrary(_root);
        Play(1, "A", 1);
        Play(2, "A", 2);
        var world = library.List("A")[1];
        Assert.True(library.Delete(world));
        Assert.False(library.Delete(world));
        Assert.Equal([2], library.List("A").Select(w => w.Seed));
    }
}
