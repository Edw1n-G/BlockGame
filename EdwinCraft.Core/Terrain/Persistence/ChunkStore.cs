using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Lod;

namespace EdwinCraft.Core.Terrain.Persistence;

/// <summary>
/// Saves edited LOD0 chunks to disk and loads them back in place of generated terrain.
/// Writes run on one background thread; pending writes are visible to loads immediately,
/// so a chunk that is unloaded and requested again before its write finishes keeps its edits.
/// </summary>
public sealed class ChunkStore : IDisposable
{
    private readonly ConcurrentDictionary<ChunkCoord, Snapshot> _pending = new();
    // Every chunk with a file or a pending write, so far terrain can ask cheaply which chunks to mip in.
    private readonly ConcurrentDictionary<ChunkCoord, byte> _saved = new();
    // The far nodes holding a saved chunk, on the levels that mip edits in.
    private readonly ConcurrentDictionary<ChunkCoord, byte> _savedNodes = new();
    private const int MaxIndexedLevel = LodMipper.MaxEditLevel;
    // Chunks to write, and with an action other work for the writer.
    private readonly BlockingCollection<(ChunkCoord Chunk, Action? Work)> _queue = new();
    private readonly Thread _writer;
    private readonly BlockRegistry _registry;
    private int _disposed;
    private int _outstanding;

    public string Directory { get; }
    /// <summary>Last write failure, kept for diagnostics; failed chunks stay pending in memory and are tried again.</summary>
    public Exception? LastWriteError { get; private set; }

    // Name-based palette keeps saves valid when block IDs are reassigned by content changes.
    private sealed record Snapshot(ushort[]? Blocks);

    public ChunkStore(string directory, BlockRegistry registry)
    {
        Directory = directory;
        _registry = registry;
        System.IO.Directory.CreateDirectory(directory);
        foreach (string path in System.IO.Directory.EnumerateFiles(directory, "c.*.chunk"))
            if (ParseCoord(Path.GetFileName(path)) is { } coord) Index(coord);
        _writer = new Thread(WriteLoop) { IsBackground = true, Name = "ChunkStore writer" };
        _writer.Start();
    }

    /// <summary>Directory for one world: seed plus a hash of the node tree, below <paramref name="root"/>.</summary>
    public static string WorldDirectory(string root, int seed, string worldtype)
    {
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(worldtype)))[..12].ToLowerInvariant();
        return Path.Combine(root, $"world-{seed}-{hash}");
    }

    /// <summary>Deletes the saved edits of one world. Call only while no store for it is open.</summary>
    public static bool DeleteWorld(string root, int seed, string worldtype)
    {
        string directory = WorldDirectory(root, seed, worldtype);
        if (!System.IO.Directory.Exists(directory)) return false;
        System.IO.Directory.Delete(directory, recursive: true);
        return true;
    }

    /// <summary>A saved world of one world graph: its seed and when it was last saved.</summary>
    public readonly record struct SavedWorld(int Seed, DateTime LastSavedUtc);

    /// <summary>
    /// Saved worlds (with edits or a player state) of <paramref name="worldtype"/> below <paramref name="root"/>,
    /// most recently saved first. Worlds of other world graphs are left out, since their graph can't be recovered from the folder name.
    /// </summary>
    public static IReadOnlyList<SavedWorld> ListWorlds(string root, string worldtype)
    {
        var worlds = new List<SavedWorld>();
        if (!System.IO.Directory.Exists(root)) return worlds;
        string suffix = "-" + Path.GetFileName(WorldDirectory(root, 0, worldtype))["world-0-".Length..];
        foreach (string directory in System.IO.Directory.EnumerateDirectories(root, "world-*"))
        {
            string name = Path.GetFileName(directory);
            if (!name.EndsWith(suffix, StringComparison.Ordinal)) continue;
            if (!int.TryParse(name.AsSpan("world-".Length, name.Length - "world-".Length - suffix.Length), out int seed)) continue;
            if (!HasSavedWorld(root, seed, worldtype)) continue;
            var newest = System.IO.Directory.EnumerateFiles(directory).Select(File.GetLastWriteTimeUtc).DefaultIfEmpty().Max();
            worlds.Add(new SavedWorld(seed, newest));
        }
        worlds.Sort((a, b) => b.LastSavedUtc.CompareTo(a.LastSavedUtc));
        return worlds;
    }

    /// <summary>The smallest seed in [1, <paramref name="maxSeed"/>] without a saved world, starting the search at <paramref name="start"/>; null when all are taken.</summary>
    public static int? FreeSeed(string root, string worldtype, int start, int maxSeed)
    {
        for (int i = 0; i < maxSeed; i++)
        {
            int seed = (start - 1 + i) % maxSeed + 1;
            if (!HasSavedWorld(root, seed, worldtype)) return seed;
        }
        return null;
    }

    /// <summary>Whether a world has saved edits or a saved player state.</summary>
    public static bool HasSavedWorld(string root, int seed, string worldtype)
    {
        string directory = WorldDirectory(root, seed, worldtype);
        return System.IO.Directory.Exists(directory) &&
            (System.IO.Directory.EnumerateFiles(directory, "*.chunk").Any() || File.Exists(Path.Combine(directory, PlayerSave.FileName)));
    }

    /// <summary>Queues a copy-on-write snapshot of the chunk. Only LOD0 chunks are stored.</summary>
    public void Save(ChunkData chunk)
    {
        if (chunk.Coord.LodLevel != 0) return;
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        _pending[chunk.Coord] = new Snapshot(chunk.Blocks);
        Index(chunk.Coord);
        Interlocked.Increment(ref _outstanding);
        _queue.Add((chunk.Coord, null));
    }

    /// <summary>Runs <paramref name="work"/>, which handles its own errors, on the writer thread after everything queued before it.</summary>
    public void Enqueue(Action work)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        Interlocked.Increment(ref _outstanding);
        _queue.Add((default, work));
    }

    /// <summary>Returns stored chunk data, or null when the chunk was never saved.</summary>
    public ChunkData? TryLoad(ChunkCoord coord)
    {
        if (coord.LodLevel != 0) return null;
        if (_pending.TryGetValue(coord, out var pending))
            return pending.Blocks is null ? new ChunkData(coord) : new ChunkData(coord, (ushort[])pending.Blocks.Clone());
        if (!_saved.ContainsKey(coord)) return null;
        try
        {
            using var stream = File.OpenRead(PathFor(coord));
            ushort[]? blocks = ChunkFile.Read(stream, _registry);
            return blocks is null ? new ChunkData(coord) : new ChunkData(coord, blocks);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // Regenerate rather than stall streaming; the bad file is kept for inspection.
            Console.Error.WriteLine($"[ChunkStore] Could not load {coord}, regenerating: {ex.Message}");
            return null;
        }
    }

    /// <summary>Blocks until every queued write has been attempted.</summary>
    public void Flush()
    {
        while (Volatile.Read(ref _outstanding) > 0 && _writer.IsAlive) Thread.Sleep(1);
    }

    /// <summary>Whether the LOD0 chunk was saved (or is waiting to be written), without touching the disk.</summary>
    public bool HasSaved(ChunkCoord coord) => coord.LodLevel == 0 && _saved.ContainsKey(coord);

    /// <summary>Whether a saved chunk lies inside the far node (level 1 and up).</summary>
    public bool HasSavedWithin(ChunkCoord node) => node.LodLevel is > 0 and <= MaxIndexedLevel && _savedNodes.ContainsKey(node);

    private void Index(ChunkCoord coord)
    {
        if (!_saved.TryAdd(coord, 0)) return;
        for (int level = 1; level <= MaxIndexedLevel; level++)
            // Saved coordinates are already canonical, so their ancestors are too.
            _savedNodes[new ChunkCoord(coord.X >> level, coord.Y >> level, coord.Z >> level, (byte)level)] = 0;
    }

    private static ChunkCoord? ParseCoord(string name)
    {
        // c.X.Y.Z.chunk
        string[] parts = name.Split('.');
        if (parts.Length != 5 || !int.TryParse(parts[1], out int x) || !int.TryParse(parts[2], out int y) ||
            !int.TryParse(parts[3], out int z)) return null;
        return new ChunkCoord(x, y, z, 0);
    }

    internal string PathFor(ChunkCoord coord) => Path.Combine(Directory, $"c.{coord.X}.{coord.Y}.{coord.Z}.chunk");

    private void WriteLoop()
    {
        // Chunks the disk refused, for example because a virus scanner or a backup held the file.
        var failed = new HashSet<ChunkCoord>();
        foreach (var (coord, work) in _queue.GetConsumingEnumerable())
        {
            try
            {
                if (work != null) work();
                else if (!WritePending(coord, report: !failed.Contains(coord))) failed.Add(coord);
                // The disk takes files again, or took this one all along.
                else if (failed.Count > 0) failed.RemoveWhere(c => WritePending(c, report: false));
            }
            // An error here must not end the thread, and with it the game and every save that still waits.
            catch (Exception ex) { Console.Error.WriteLine($"[ChunkStore] Something could not be saved: {ex}"); }
            finally { Interlocked.Decrement(ref _outstanding); }
        }
        // Nothing comes after this: the last chance for what is still missing.
        for (int i = 0; i < LastAttempts && failed.Count > 0; i++)
        {
            Thread.Sleep(LastAttemptDelayMs);
            failed.RemoveWhere(c => WritePending(c, report: false));
        }
        if (failed.Count > 0) Console.Error.WriteLine($"[ChunkStore] {failed.Count} changed chunks could not be saved: {LastWriteError?.Message}");
    }

    private const int LastAttempts = 10, LastAttemptDelayMs = 100;

    /// <summary>Whether nothing of this chunk waits any more.</summary>
    private bool WritePending(ChunkCoord coord, bool report)
    {
        if (!_pending.TryGetValue(coord, out var snapshot)) return true;
        try
        {
            SafeFile.WriteThrough(PathFor(coord), stream => ChunkFile.Write(stream, snapshot.Blocks, _registry));
            // A newer save may have replaced the snapshot while this one was written.
            _pending.TryRemove(new KeyValuePair<ChunkCoord, Snapshot>(coord, snapshot));
            return true;
        }
        catch (Exception ex)
        {
            // The snapshot stays pending, so the session keeps the edits even if the disk refuses them.
            LastWriteError = ex;
            if (report) Console.Error.WriteLine($"[ChunkStore] Could not save {coord}, trying again later: {ex.Message}");
            return false;
        }
    }

    /// <summary>Finishes queued writes, then stops the writer.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _queue.CompleteAdding();
        _writer.Join();
        _queue.Dispose();
    }
}
