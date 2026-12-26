using System.Text.Json;
using EdwinCraft.Core.Rules;

namespace EdwinCraft.Core.Terrain.Persistence;

/// <summary>
/// How far growing plants and cooking food are (<see cref="SlowChanges"/>), on disk. Used for a world folder and beside a
/// server's edits file. Written with <see cref="SafeFile"/>, so a crash costs at most the last autosave.
/// </summary>
public static class SlowChangeStore
{
    /// <summary>Name in a world folder; a server appends it to the name of its edits file.</summary>
    public const string FileName = "growing.json";

    private sealed record Saved(int X, int Y, int Z, double Progress, double Waited);

    /// <summary>Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> when the file cannot be written.</summary>
    public static void Save(string path, SlowChanges changes)
    {
        var saved = changes.Known.Select(c => new Saved(c.X, c.Y, c.Z, Math.Round(c.Progress, 1), Math.Round(c.Waited, 1))).ToList();
        if (saved.Count == 0 && !File.Exists(path)) return;
        SafeFile.Write(path, stream => JsonSerializer.Serialize(stream, saved));
    }

    /// <summary>Reads a file; an absent one is empty. Throws <see cref="InvalidDataException"/> for a broken one.</summary>
    public static void Load(string path, SlowChanges changes)
    {
        var saved = SafeFile.Read(path, stream => JsonSerializer.Deserialize<List<Saved?>>(stream));
        foreach (var cell in saved ?? [])
            if (cell != null) changes.Restore(cell.X, cell.Y, cell.Z, cell.Progress, cell.Waited);
    }
}
