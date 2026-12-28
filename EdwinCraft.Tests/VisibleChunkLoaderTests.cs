using System.Collections.Concurrent;
using System.Diagnostics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Diagnostics;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Selection;

namespace EdwinCraft.Tests;

public class VisibleChunkLoaderTests
{
    /// <summary>Delivers chunks at once: air from y 0 up, rock below.</summary>
    private sealed class FlatWorld : IChunkLoader, IChunkBlocks
    {
        public readonly ConcurrentDictionary<ChunkCoord, ChunkData> Chunks = new();
        public ChunkPipelineMetrics Metrics { get; } = new();
        public event Action<ChunkData>? ChunkArrived;
        public event Action<ChunkCoord, int, ushort>? BlockChanged;
        public bool HasListeners => ChunkArrived != null || BlockChanged != null;

        /// <summary>Every request, in order.</summary>
        public readonly ConcurrentQueue<ChunkCoord> Asked = new();
        /// <summary>When each of them came.</summary>
        public readonly ConcurrentQueue<long> AskedAt = new();
        /// <summary>Whether requests are only written down.</summary>
        public volatile bool Silent;

        public void RequestChunk(ChunkCoord coord)
        {
            AskedAt.Enqueue(Stopwatch.GetTimestamp());
            Asked.Enqueue(coord);
            if (!Silent) Deliver(coord);
        }

        public void Deliver(ChunkCoord coord)
        {
            var rock = new ushort[ChunkData.BlockCount];
            Array.Fill(rock, (ushort)1);
            var data = Chunks[coord] = coord.Y >= 0 ? new ChunkData(coord) : new ChunkData(coord, rock);
            ChunkArrived?.Invoke(data);
        }
        public void UnloadChunk(ChunkCoord coord) => Chunks.TryRemove(coord, out _);
        public void UnloadLoadedChunks() => Chunks.Clear();
        public void Set(ChunkCoord coord, int cell, ushort block) => BlockChanged?.Invoke(coord, cell, block);
    }

    private static readonly GameSettings Settings = new() { RenderDistance = 5, VerticalRenderDistance = 5 };

    [Fact]
    public async Task ThePlayerGetsWhatIsInViewAndTheRestStaysAway()
    {
        var world = new FlatWorld();
        var loader = new VisibleChunkLoader(world, world, [true, false]);
        var player = new TestChunkFocus();
        var requestor = new ChunkRequestor(player, loader, Settings.Clone());
        HashSet<ChunkCoord> InView(int x) => ChunkSelection.Calculate(new(x, 0, 0, 0), 5, 5).Where(c => c.Y >= -2).ToHashSet();
        async Task Reaches(HashSet<ChunkCoord> expected) =>
            Assert.True(await TestHelpers.WaitUntil(() => !requestor.IsUpdating && world.Chunks.Keys.ToHashSet().SetEquals(expected)));

        loader.LookFrom(8, 2, 8);
        player.MoveTo(new(0, 0, 0, 0));
        await Reaches(InView(0));
        // The two notices may come in either order.
        player.MoveTo(new(3, 0, 0, 0));
        loader.LookFrom(3 * 16 + 8, 2, 8);
        await Reaches(InView(3));

        requestor.UnloadAllChunks();
        Assert.Empty(world.Chunks);
        requestor.Reload();
        await Reaches(InView(3));

        // A shaft down through the ground.
        for (int y = -1; y >= -48; y--)
            world.Set(ChunkData.WorldToChunkCoord(3 * 16 + 8, y, 8), ChunkData.ToIndex(8, y & 15, 8), 0);
        Assert.True(await TestHelpers.WaitUntil(() => world.Chunks.ContainsKey(new(3, -4, 0, 0))));

        Assert.True(requestor.Stop());
        Assert.True(loader.Stop());
        Assert.False(world.HasListeners);
        Assert.Null(loader.LastFailure);
    }

    [Fact]
    public async Task NearChunksGoFirstAndALostOneHoldsNothingUp()
    {
        var world = new FlatWorld { Silent = true };
        var loader = new VisibleChunkLoader(world, world, [true, false]);
        loader.LookFrom(8, 2, 8);
        var all = ChunkSelection.Calculate(new(0, 0, 0, 0), 12, 12);
        foreach (var coord in all.OrderByDescending(c => c.X)) loader.RequestChunk(coord);
        // Only the ring is known to be wanted, and nothing arrives.
        Assert.True(await TestHelpers.WaitUntil(() => world.Asked.Count == 27));
        world.Silent = false;
        foreach (var coord in world.Asked.Where(c => c != new ChunkCoord(1, 1, 1, 0)).ToArray()) world.Deliver(coord);
        Assert.True(await TestHelpers.WaitUntil(() => !loader.IsBusy && world.Asked.Count == all.Count(c => c.Y >= -2)));
        Assert.True(loader.Stop());
        Assert.Null(loader.LastFailure);
    }

    [Fact]
    public async Task NoMoreThanTheLimitLoadAtOnceUnlessNothingArrives()
    {
        var world = new FlatWorld();
        var loader = new VisibleChunkLoader(world, world, [true, false]);
        loader.LookFrom(8, 2, 8);
        var all = ChunkSelection.Calculate(new(0, 0, 0, 0), 12, 12);
        // The air is there, then loading stops working: chunks are given up after a while, so the others get their turn.
        foreach (var coord in all.Where(c => c.Y >= 0)) loader.RequestChunk(coord);
        Assert.True(await TestHelpers.WaitUntil(() => !loader.IsBusy && world.Asked.Count > VisibleChunkLoader.MaxLoading));
        world.Silent = true;
        int before = world.Asked.Count;
        foreach (var coord in all.Where(c => c.Y < 0)) loader.RequestChunk(coord);
        Assert.True(await TestHelpers.WaitUntil(() => !loader.IsBusy && world.Asked.Count == all.Count(c => c.Y >= -2)));
        // Measured between the requests, as a busy computer may not let this test look in time.
        var times = world.AskedAt.Skip(before).ToArray();
        Assert.True(Stopwatch.GetElapsedTime(times[VisibleChunkLoader.MaxLoading - 1], times[VisibleChunkLoader.MaxLoading]).TotalMilliseconds > 400);
        // The nearest of those that waited were asked for first.
        var order = world.Asked.Skip(before).Select(c => c.X * c.X + c.Y * c.Y + c.Z * c.Z).ToArray();
        Assert.True(order.Take(VisibleChunkLoader.MaxLoading).Max() <= order.Skip(VisibleChunkLoader.MaxLoading).Max());
        Assert.True(loader.Stop());
    }

    [Fact]
    public async Task ABlockDugBeforeTheNewsOfItsChunkCounts()
    {
        var world = new FlatWorld { Silent = true };
        var loader = new VisibleChunkLoader(world, world, [true, false]);
        var all = ChunkSelection.Calculate(new(0, 0, 0, 0), 5, 5);
        loader.LookFrom(8, 2, 8);
        foreach (var coord in all) loader.RequestChunk(coord);
        Assert.True(await TestHelpers.WaitUntil(() => !loader.IsBusy && world.Asked.Count == 27));
        // A shaft through the chunk below, which is loaded but not told of yet.
        for (int y = 0; y < 16; y++) world.Set(new(0, -1, 0, 0), ChunkData.ToIndex(8, y, 8), 0);
        Assert.True(await TestHelpers.WaitUntil(() => !loader.IsBusy));
        world.Silent = false;
        foreach (var coord in world.Asked.ToArray()) world.Deliver(coord);
        Assert.True(await TestHelpers.WaitUntil(() => world.Chunks.ContainsKey(new(0, -3, 0, 0))));
        Assert.True(loader.Stop());
        Assert.Null(loader.LastFailure);
    }

    [Fact]
    public async Task InACavernTheSurfaceLoadsOnceThePlayerDigsUp()
    {
        using var session = new EngineSession(new GameSettings { Worldtype = TestHelpers.SeaWorld, RenderDistance = 6, VerticalRenderDistance = 6 }, startScheduler: true);
        var provider = session.ChunkProvider;
        var loader = new VisibleChunkLoader(provider, provider, session.BlockRegistry.ViewTable());
        var player = new TestChunkFocus();
        var requestor = new ChunkRequestor(player, loader, session.Settings);
        // In a cavern of seed 1 in this world, 40 blocks below the ground.
        loader.LookFrom(659, -37, -297);
        player.MoveTo(ChunkData.WorldToChunkCoord(659, -37, -297));
        try
        {
            // Generates real terrain, which takes long on a busy computer.
            Assert.True(await TestHelpers.WaitUntil(() =>
                !requestor.IsUpdating && loader.HasAllInView && provider.Chunkdata.Count >= 27, timeoutMs: 60_000));
            int region = requestor.SnapshotActiveChunks().Length;
            Assert.InRange(provider.Chunkdata.Count, 27, region / 2);
            var outside = ChunkData.WorldToChunkCoord(659, 40, -297);
            Assert.Null(provider.GetChunkData(outside));

            // Every block above the player is in reach, as the ring is always a chunk ahead.
            for (int y = -36; y < 30; y++)
            {
                Assert.True(await TestHelpers.WaitUntil(() => provider.GetChunkData(ChunkData.WorldToChunkCoord(659, y, -297)) != null, timeoutMs: 60_000));
                Assert.True(session.World.SetBlock(659, y, -297, 0));
            }
            Assert.True(await TestHelpers.WaitUntil(() => provider.GetChunkData(outside) != null, timeoutMs: 60_000));
            Assert.Null(loader.LastFailure);
        }
        finally { Assert.True(requestor.Stop()); Assert.True(loader.Stop()); }
    }
}
