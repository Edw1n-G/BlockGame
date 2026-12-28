using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using System.Diagnostics;

namespace EdwinCraft.Tests;

public static class TestHelpers
{
    /// <summary>
    /// A world graph with low ground and a sea around the origin, for tests that need a certain place or a coast.
    /// <see cref="EdwinCraft.Core.Settings.GameSettings.DefaultWorldtype"/> may change at any time.
    /// </summary>
    public const string SeaWorld = EdwinCraft.Benchmarks.Workloads.WorkloadCatalog.NodeTree;

    /// <summary>
    /// Polls <paramref name="condition"/> until it is true or the timeout elapses. Use this instead of
    /// <c>Thread.Sleep</c> when waiting for worker threads: it returns as soon as the work is done and
    /// is cancelled by xUnit v3 when the test run is aborted.
    /// </summary>
    public static async Task<bool> WaitUntil(Func<bool> condition, int timeoutMs = 10_000)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            // Asked only once: something seen for a moment counts, too.
            if (condition()) return true;
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        return condition();
    }

    /// <summary>A chunk whose lower half (y = 0..7) is solid and whose upper half is air.</summary>
    public static ushort[] FloorBlocks(ushort blockId)
    {
        var blocks = new ushort[ChunkData.BlockCount];
        for (int x = 0; x < 16; x++)
        for (int y = 0; y < 8; y++)
        for (int z = 0; z < 16; z++)
        {
            blocks[ChunkData.ToIndex(x, y, z)] = blockId;
        }

        return blocks;
    }

    public static BaseMesher CreateMesher(EngineSession session, int lod, ChunkCoord coord, ChunkData data)
    {
        ChunkProvider provider = session.ChunkProvider;
        var registry = session.BlockRegistry;
        return lod switch
        {
            0 => new Lod0Mesher(coord, data, provider, registry),
            1 => new Lod1Mesher(coord, data, provider, registry),
            2 => new Lod2Mesher(coord, data, provider, registry),
            <= GameSettings.MaxLodLevels => new CoarseLodMesher(coord, data, provider, registry),
            _ => throw new ArgumentOutOfRangeException(nameof(lod), lod, "Only LOD 0-4 have meshers.")
        };
    }
}
