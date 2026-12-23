using System.Text;
using EdwinCraft.Core.Terrain.Persistence;

namespace EdwinCraft.Tests;

public sealed class SafeFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("edwincraft-safe-").FullName;
    private string PathInFolder => Path.Combine(_folder, "a.txt");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Write(string text) => SafeFile.Write(PathInFolder, s => s.Write(Encoding.UTF8.GetBytes(text)));

    // Files that do not start with "ok" count as broken.
    private string? Read() => SafeFile.Read(PathInFolder, s =>
    {
        string text = new StreamReader(s).ReadToEnd();
        return text.StartsWith("ok") ? text : null;
    });

    [Fact]
    public void BrokenOrMissingFilesFallBackToTheVersionBefore()
    {
        Assert.Null(Read());
        Write("ok 1");
        Assert.Equal("ok 1", Read());
        Assert.Single(Directory.GetFiles(_folder));
        Write("ok 2");
        Write("ok 3");
        Assert.Equal("ok 3", Read());

        File.WriteAllBytes(PathInFolder, new byte[4]);
        Assert.Equal("ok 2", Read());
        File.Delete(PathInFolder);
        Assert.Equal("ok 2", Read());

        // The next save starts a new file; only when both are broken there is an error.
        Write("ok 4");
        Assert.Equal("ok 4", Read());
        File.WriteAllText(PathInFolder, "?");
        File.WriteAllText(PathInFolder + SafeFile.BackupSuffix, "?");
        Assert.Throws<InvalidDataException>(() => Read());
    }

    [Fact]
    public void AFailedWriteLeavesTheOldFile()
    {
        Write("ok 1");
        Assert.Throws<IOException>(() => SafeFile.Write(PathInFolder, _ => throw new IOException("disk full")));
        Assert.Throws<IOException>(() => SafeFile.WriteThrough(PathInFolder, _ => throw new IOException("disk full")));
        Assert.Equal("ok 1", Read());
        SafeFile.WriteThrough(PathInFolder, s => s.Write("ok 2"u8));
        Assert.Equal("ok 2", Read());
    }

    [Fact]
    public void LaterWritesKeepWhatWasSavedAndLeaveTheFileToTheQueue()
    {
        var queue = new Queue<Action>();
        string state = "ok 1";
        SafeFile.WriteLater(queue.Enqueue, () => Write(state));
        state = "ok 2";
        Assert.Null(Read());
        queue.Dequeue()();
        Assert.Equal("ok 1", Read());

        // A writer may close the stream, as a BinaryWriter does.
        SafeFile.WriteLater(queue.Enqueue, () => SafeFile.Write(PathInFolder, s => { using var writer = new BinaryWriter(s); writer.Write("ok 1b"u8); }));
        queue.Dequeue()();
        Assert.Equal("ok 1b", Read());

        // Direct again, also after a save that failed.
        Assert.Throws<InvalidOperationException>(() => SafeFile.WriteLater(queue.Enqueue, () => throw new InvalidOperationException()));
        Write(state);
        Assert.Empty(queue);
        Assert.Equal("ok 2", Read());

        // A file the disk refuses is only reported.
        SafeFile.WriteLater(queue.Enqueue, () => SafeFile.Write(Path.Combine(_folder, "missing", "b.txt"), s => s.Write("ok"u8)));
        queue.Dequeue()();
    }
}
