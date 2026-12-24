using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Jobs;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Persistence;

namespace EdwinCraft.Tests;

public sealed class ChunkStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "edwincraft-store-" + Guid.NewGuid().ToString("N"));
    private readonly BlockRegistry _registry = new();

    public ChunkStoreTests() => _registry.InitializeHeadless();

    public void Dispose()
    {
        _registry.Dispose();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private ushort Id(string name) => _registry.GetBlockId(name);

    private ushort[] MixedBlocks()
    {
        var blocks = new ushort[ChunkData.BlockCount];
        ushort stone = Id("core:stone"), dirt = Id("core:dirt"), grass = Id("core:grass");
        for (int i = 0; i < blocks.Length; i++)
            blocks[i] = i < 2000 ? stone : i % 7 == 0 ? dirt : i % 11 == 0 ? grass : (ushort)0;
        return blocks;
    }

    [Fact]
    public void OtherWorkRunsOnTheWriterInOrderAndBeforeTheStoreCloses()
    {
        var threads = new List<int>();
        bool chunkWasThere = false;
        var store = new ChunkStore(_root, _registry);
        var chunk = new ChunkData(new ChunkCoord(1, 2, 3, 0), MixedBlocks());
        store.Save(chunk);
        store.Enqueue(() =>
        {
            chunkWasThere = File.Exists(store.PathFor(chunk.Coord));
            threads.Add(Environment.CurrentManagedThreadId);
        });
        store.Flush();
        Assert.True(chunkWasThere);
        store.Enqueue(() => { Thread.Sleep(20); threads.Add(Environment.CurrentManagedThreadId); });
        store.Dispose();
        Assert.Equal(2, threads.Count);
        Assert.Equal(threads[0], threads[1]);
        Assert.NotEqual(Environment.CurrentManagedThreadId, threads[0]);
    }

    [Fact]
    public void AnErrorInOtherWorkDoesNotKeepLaterChunksFromTheDisk()
    {
        var store = new ChunkStore(_root, _registry);
        var chunk = new ChunkData(new ChunkCoord(1, 2, 3, 0), MixedBlocks());
        store.Enqueue(() => throw new ObjectDisposedException("a stream"));
        store.Save(chunk);
        store.Flush();
        Assert.True(File.Exists(store.PathFor(chunk.Coord)));
        store.Dispose();
    }

    [Fact]
    public void FileRoundTripsMixedSolidAndAirChunks()
    {
        var solid = new ushort[ChunkData.BlockCount];
        Array.Fill(solid, Id("core:stone"));
        foreach (var blocks in new[] { MixedBlocks(), solid })
        {
            using var stream = new MemoryStream();
            ChunkFile.Write(stream, blocks, _registry);
            stream.Position = 0;
            Assert.Equal(blocks, ChunkFile.Read(stream, _registry, out _));
        }
        foreach (var air in new[] { null, new ushort[ChunkData.BlockCount] })
        {
            using var stream = new MemoryStream();
            ChunkFile.Write(stream, air, _registry);
            stream.Position = 0;
            Assert.Null(ChunkFile.Read(stream, _registry, out _));
        }
    }

    [Fact]
    public void UnknownBlockNamesLoadAsThePlaceholderAndCorruptFilesRegenerate()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(0x48434345u); writer.Write((ushort)1); writer.Write((ushort)2);
            writer.Write("mod:removed"); writer.Write("core:stone");
            writer.Write((ushort)0); writer.Write((ushort)9);
            writer.Write((ushort)1); writer.Write((ushort)(4096 - 10 - 1));
        }
        stream.Position = 0;
        var blocks = ChunkFile.Read(stream, _registry, out var lost)!;
        Assert.All(blocks.Take(10), b => Assert.Equal(_registry.GetRoleBlock(BlockRoles.Placeholder), b));
        Assert.Equal(10, lost!.Count);
        Assert.All(blocks.Skip(10), b => Assert.Equal(Id("core:stone"), b));

        using var store = new ChunkStore(_root, _registry);
        var coord = new ChunkCoord(1, 2, 3, 0);
        File.WriteAllBytes(store.PathFor(coord), [1, 2, 3]);
        Assert.Null(store.TryLoad(coord));
    }

    [Fact]
    public void SavedChunksArePendingImmediatelyAndPersistAcrossStores()
    {
        var coord = new ChunkCoord(-3, 4, 5, 0);
        var data = new ChunkData(coord, MixedBlocks());
        using (var store = new ChunkStore(_root, _registry))
        {
            Assert.Null(store.TryLoad(coord));
            Assert.False(store.HasSaved(coord));
            store.Save(data);
            Assert.True(store.HasSaved(coord));
            Assert.Equal(MixedBlocks(), store.TryLoad(coord)!.Blocks);
            // Later edits to the live chunk do not leak into the queued snapshot.
            data.SetBlock(0, 0, 0, 0);
            store.Flush();
            Assert.True(File.Exists(store.PathFor(coord)));
            Assert.Null(store.LastWriteError);
        }
        using (var reopened = new ChunkStore(_root, _registry))
        {
            var loaded = reopened.TryLoad(coord)!;
            Assert.Equal(coord, loaded.Coord);
            Assert.Equal(MixedBlocks(), loaded.Blocks);
            Assert.False(loaded.HasEdits);
            Assert.Null(reopened.TryLoad(new ChunkCoord(-3, 4, 5, 1)));
            Assert.Null(reopened.TryLoad(new ChunkCoord(99, 4, 5, 0)));
            // The index of saved chunks comes back from the file names.
            Assert.True(reopened.HasSaved(coord));
            Assert.False(reopened.HasSaved(new ChunkCoord(-3, 4, 5, 1)));
            Assert.False(reopened.HasSaved(new ChunkCoord(99, 4, 5, 0)));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChunksTheDiskRefusedAreWrittenLater(bool anotherIsSaved)
    {
        var coord = new ChunkCoord(1, 2, 3, 0);
        string blocker;
        using (var store = new ChunkStore(_root, _registry))
        {
            // A folder in the way of the temporary file makes writing fail, as a scanner holding the file would.
            blocker = store.PathFor(coord) + ".tmp";
            Directory.CreateDirectory(blocker);
            store.Save(new ChunkData(coord, MixedBlocks()));
            store.Flush();
            Assert.NotNull(store.LastWriteError);
            Assert.False(File.Exists(store.PathFor(coord)));
            Directory.Delete(blocker);
            if (anotherIsSaved)
            {
                store.Save(new ChunkData(new ChunkCoord(4, 5, 6, 0), MixedBlocks()));
                store.Flush();
                Assert.True(File.Exists(store.PathFor(coord)));
            }
        }
        using var reopened = new ChunkStore(_root, _registry);
        Assert.Equal(MixedBlocks(), reopened.TryLoad(coord)!.Blocks);
    }

    [Fact]
    public void ChunksSavedOnceAreNotWrittenAgainWithoutNewEdits()
    {
        using var store = new ChunkStore(_root, _registry);
        var unloaded = new ChunkCoord(0, 0, 0, 0);
        var kept = new ChunkCoord(1, 0, 0, 0);
        using (var provider = new ChunkProvider(NullChunkGpuMeshFactory.Instance) { Store = store })
        {
            provider.Chunkdata[unloaded] = new ChunkData(unloaded);
            provider.Chunkdata[kept] = new ChunkData(kept);
            Assert.True(provider.ModifyBlock(1, 2, 3, Id("core:dirt")));
            Assert.True(provider.ModifyBlock(16, 0, 0, Id("core:stone")));
            Assert.Equal(2, provider.SaveEditedChunks());
            store.Flush();
            File.Delete(store.PathFor(unloaded));
            File.Delete(store.PathFor(kept));
            provider.UnloadChunk(unloaded);
        }
        store.Flush();
        Assert.False(File.Exists(store.PathFor(unloaded)));
        Assert.False(File.Exists(store.PathFor(kept)));
    }

    [Fact]
    public void ProviderSavesOnlyEditedChunksOnUnloadAndShutdown()
    {
        using var store = new ChunkStore(_root, _registry);
        var edited = new ChunkCoord(0, 0, 0, 0);
        var untouched = new ChunkCoord(1, 0, 0, 0);
        var editedAtShutdown = new ChunkCoord(2, 0, 0, 0);
        using (var provider = new ChunkProvider(NullChunkGpuMeshFactory.Instance) { Store = store })
        {
            foreach (var coord in new[] { edited, untouched, editedAtShutdown })
                provider.Chunkdata[coord] = new ChunkData(coord);
            Assert.True(provider.ModifyBlock(1, 2, 3, Id("core:dirt")));
            Assert.True(provider.ModifyBlock(32, 0, 0, Id("core:stone")));
            provider.UnloadChunk(edited);
            provider.UnloadChunk(untouched);
            Assert.Equal(Id("core:dirt"), store.TryLoad(edited)!.GetBlock(1, 2, 3));
            Assert.Null(store.TryLoad(untouched));
        }
        store.Flush();
        Assert.Equal(Id("core:stone"), store.TryLoad(editedAtShutdown)!.GetBlock(0, 0, 0));
        Assert.False(File.Exists(store.PathFor(untouched)));
    }

    [Fact]
    public void DetachStoreSavesPendingEditsAndThenWritesNothing()
    {
        using var store = new ChunkStore(_root, _registry);
        var coord = new ChunkCoord(0, 0, 0, 0);
        using (var provider = new ChunkProvider(NullChunkGpuMeshFactory.Instance) { Store = store })
        {
            provider.Chunkdata[coord] = new ChunkData(coord);
            Assert.True(provider.ModifyBlock(1, 2, 3, Id("core:dirt")));
            provider.DetachStore();
            Assert.Null(provider.Store);

            // Edits of the live terrain stay out of the saved world, also on unload and shutdown.
            Assert.True(provider.ModifyBlock(1, 2, 3, Id("core:stone")));
            Assert.Equal(0, provider.SaveEditedChunks());
            provider.UnloadChunk(coord);
            provider.Chunkdata[coord] = new ChunkData(coord);
            Assert.True(provider.ModifyBlock(4, 4, 4, Id("core:stone")));
        }
        store.Flush();
        var saved = store.TryLoad(coord)!;
        Assert.Equal(Id("core:dirt"), saved.GetBlock(1, 2, 3));
        Assert.NotEqual(Id("core:stone"), saved.GetBlock(4, 4, 4));
    }

    [Fact]
    public void AutosaveWritesOnlyChunksEditedSinceTheLastSave()
    {
        using var store = new ChunkStore(_root, _registry);
        var coord = new ChunkCoord(0, 0, 0, 0);
        var other = new ChunkCoord(1, 0, 0, 0);
        using var provider = new ChunkProvider(NullChunkGpuMeshFactory.Instance) { Store = store };
        provider.Chunkdata[coord] = new ChunkData(coord);
        provider.Chunkdata[other] = new ChunkData(other);
        Assert.Equal(0, provider.SaveEditedChunks());

        Assert.True(provider.ModifyBlock(1, 2, 3, Id("core:dirt")));
        Assert.Equal(1, provider.SaveEditedChunks());
        Assert.Equal(0, provider.SaveEditedChunks());
        store.Flush();
        Assert.Equal(Id("core:dirt"), store.TryLoad(coord)!.GetBlock(1, 2, 3));
        Assert.False(File.Exists(store.PathFor(other)));

        Assert.True(provider.ModifyBlock(1, 2, 3, Id("core:stone")));
        Assert.Equal(1, provider.SaveEditedChunks());
        store.Flush();
        Assert.Equal(Id("core:stone"), store.TryLoad(coord)!.GetBlock(1, 2, 3));
    }

    [Fact]
    public void AutosaveIsOnByDefaultAndCloned()
    {
        Assert.Equal(30f, new GameSettings().AutosaveSeconds);
        Assert.Equal(0f, new GameSettings { AutosaveSeconds = 0 }.Clone().AutosaveSeconds);
    }

    [Fact]
    public void LoadJobPrefersStoredChunkOverGeneration()
    {
        var settings = new GameSettings { SaveDirectory = _root };
        var coord = new ChunkCoord(0, 64, 0, 0); // Generated terrain is air this high up.
        using (var context = new EngineContext(NullChunkGpuMeshFactory.Instance, settings: settings))
        {
            Assert.NotNull(context.ChunkStore);
            Assert.StartsWith(_root, context.ChunkStore!.Directory);
            var data = new ChunkData(coord);
            data.SetBlock(4, 5, 6, context.BlockRegistry.GetBlockId("core:snow"));
            context.ChunkStore.Save(data);
        }
        using (var context = new EngineContext(NullChunkGpuMeshFactory.Instance, settings: settings))
        {
            long generation = context.ChunkProvider.BeginChunkRequest(coord)!.Value;
            new ChunkLoadOrGenerateJob(coord, generation).Execute(new JobContext(context.TerrainGenerator, context.ChunkProvider, context.BlockRegistry));
            Assert.Equal(context.BlockRegistry.GetBlockId("core:snow"), context.ChunkProvider.GetChunkData(coord)!.GetBlock(4, 5, 6));
        }
        Assert.Null(new EngineContext(NullChunkGpuMeshFactory.Instance, settings: new GameSettings()).ChunkStore);
    }

    [Fact]
    public void WorldsWithDifferentSeedsOrGraphsUseSeparateFolders()
    {
        string a = ChunkStore.WorldDirectory(_root, 1, "graph");
        Assert.Equal(a, ChunkStore.WorldDirectory(_root, 1, "graph"));
        Assert.NotEqual(a, ChunkStore.WorldDirectory(_root, 2, "graph"));
        Assert.NotEqual(a, ChunkStore.WorldDirectory(_root, 1, "other"));
    }

    [Fact]
    public void DeleteWorldRemovesOnlyThatWorldsEdits()
    {
        var coord = new ChunkCoord(0, 0, 0, 0);
        foreach (int seed in new[] { 1, 2 })
            using (var store = new ChunkStore(ChunkStore.WorldDirectory(_root, seed, "graph"), _registry))
                store.Save(new ChunkData(coord, MixedBlocks()));
        Assert.True(ChunkStore.HasSavedWorld(_root, 1, "graph"));
        Assert.True(ChunkStore.DeleteWorld(_root, 1, "graph"));
        Assert.False(ChunkStore.HasSavedWorld(_root, 1, "graph"));
        Assert.False(ChunkStore.DeleteWorld(_root, 1, "graph"));
        Assert.True(ChunkStore.HasSavedWorld(_root, 2, "graph"));
    }
}
