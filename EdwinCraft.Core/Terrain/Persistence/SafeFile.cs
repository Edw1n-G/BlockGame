using System.Text.Json;

namespace EdwinCraft.Core.Terrain.Persistence;

/// <summary>
/// Files a crash or a power failure must not cost the player. A file is written beside its place and then moved into it,
/// so there is never half a file. That alone does not help when the power fails before the system has put the contents
/// on the disk: the file is then there but empty or full of zeros. So either the version before it stays as
/// <c>.bak</c> and is read instead, or the contents are forced onto the disk before the move, which may take
/// milliseconds and belongs on a background thread.
/// </summary>
public static class SafeFile
{
    public const string BackupSuffix = ".bak";

    /// <summary>Replaces the file and keeps its last version. Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> when that fails; the old file is then untouched.</summary>
    public static void Write(string path, Action<Stream> write)
    {
        if (_queue is not { } queue)
        {
            Replace(path, write);
            return;
        }
        // What is saved may change as soon as this returns, so only the file waits. Not the stream: a writer may have closed it.
        var gathered = new MemoryStream();
        write(gathered);
        byte[] contents = gathered.ToArray();
        queue(() =>
        {
            try { Replace(path, stream => stream.Write(contents)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"[Saves] Could not save {path}: {e.Message}");
            }
        });
    }

    [ThreadStatic] private static Action<Action>? _queue;

    /// <summary>
    /// Runs <paramref name="save"/> so that every <see cref="Write"/> in it only gathers the contents and leaves the
    /// file to <paramref name="queue"/>, such as <see cref="ChunkStore.Enqueue"/>. For saving while the game goes on:
    /// a virus scanner or a busy disk can hold a file for many milliseconds. Failures are only reported, so save again
    /// later; and wait for the queue before writing or reading the same files directly.
    /// </summary>
    public static void WriteLater(Action<Action> queue, Action save)
    {
        _queue = queue;
        try { save(); }
        finally { _queue = null; }
    }

    private static void Replace(string path, Action<Stream> write)
    {
        string temp = path + ".tmp";
        using (var stream = File.Create(temp)) write(stream);
        if (File.Exists(path)) File.Replace(temp, path, path + BackupSuffix, ignoreMetadataErrors: true);
        else File.Move(temp, path);
    }

    /// <summary>Replaces the file once its contents are on the disk, without keeping the last version. Slow; throws like <see cref="Write"/>.</summary>
    public static void WriteThrough(string path, Action<Stream> write)
    {
        string temp = path + ".tmp";
        using (var stream = File.Create(temp))
        {
            write(stream);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>
    /// What <paramref name="read"/> makes of the file, or of its last version when the file is missing or cannot be read.
    /// Null when there is neither; throws <see cref="InvalidDataException"/> when there is one but none is readable.
    /// </summary>
    public static T? Read<T>(string path, Func<Stream, T?> read) where T : class
    {
        Exception? problem = null;
        foreach (string file in new[] { path, path + BackupSuffix })
        {
            if (!File.Exists(file)) continue;
            try
            {
                using var stream = File.OpenRead(file);
                if (read(stream) is { } value)
                {
                    if (file != path) Console.Error.WriteLine($"[Saves] {path} is {(problem == null ? "missing" : "broken")}, went back to the version before it.");
                    return value;
                }
                problem ??= new InvalidDataException("no usable contents");
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidDataException or FormatException
                or ArgumentException or IndexOutOfRangeException or OverflowException)
            {
                problem ??= e;
            }
        }
        return problem == null ? null : throw new InvalidDataException($"{path} cannot be read: {problem.Message}", problem);
    }
}
