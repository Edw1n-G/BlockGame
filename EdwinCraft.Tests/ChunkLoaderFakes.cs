using System.Collections.Concurrent;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Diagnostics;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Selection;

namespace EdwinCraft.Tests;

/// <summary>A focus a test moves by hand, in place of a player.</summary>
internal sealed class TestChunkFocus : IChunkFocus
{
    public event Action<ChunkCoord>? OnChunkChanged;
    public ChunkCoord Current { get; private set; }
    public bool HasListeners => OnChunkChanged is not null;

    public void MoveTo(ChunkCoord coord) { Current = coord; Notify(); }
    public void Notify() => OnChunkChanged?.Invoke(Current);
}

/// <summary>Remembers which chunks are requested; can hold the first request or fail one, after the chunk is there.</summary>
internal sealed class TestChunkLoader : IChunkLoader, IDisposable
{
    private readonly ConcurrentDictionary<ChunkCoord, byte> _chunks = new();
    private int _requests;
    private bool _hold;

    public ChunkPipelineMetrics Metrics { get; } = new();
    public ManualResetEventSlim Entered { get; } = new();
    public ManualResetEventSlim Release { get; } = new();
    public ICollection<ChunkCoord> Chunks => _chunks.Keys;
    public int Requests => Volatile.Read(ref _requests);
    /// <summary>Which request throws, counted from 1; 0 for none.</summary>
    public int FailingRequest { get; init; }
    /// <summary>Runs inside each request, with its number.</summary>
    public Action<int>? Requested { get; set; }

    /// <summary>Makes the first request wait for <see cref="Release"/>; <see cref="Entered"/> tells when it does.</summary>
    public void HoldFirstRequest() => _hold = true;

    public void RequestChunk(ChunkCoord coord)
    {
        int number = Interlocked.Increment(ref _requests);
        Entered.Set();
        if (_hold && number == 1) Release.Wait(TimeSpan.FromSeconds(5));
        _chunks.TryAdd(coord, 0);
        Requested?.Invoke(number);
        if (number == FailingRequest) throw new InvalidOperationException("request failed");
    }

    public void UnloadChunk(ChunkCoord coord) => _chunks.TryRemove(coord, out _);
    public void UnloadLoadedChunks() => _chunks.Clear();

    public void Dispose() { Entered.Dispose(); Release.Dispose(); }
}
