using System.Text.Json;
using EdwinCraft.Core.Rules;

namespace EdwinCraft.Core.Terrain.Persistence;

/// <summary>
/// How far growing plants and cooking food are (<see cref="SlowChanges"/>), on disk. Used for a world folder and beside a
/// server's edits file. Written to a temporary file and moved into place, so a crash never leaves half a file.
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
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(saved));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Reads a file; an absent one is empty. Throws <see cref="InvalidDataException"/> for a broken one.</summary>
    public static void Load(string path, SlowChanges changes)
    {
        if (!File.Exists(path)) return;
        List<Saved?>? saved;
        try { saved = JsonSerializer.Deserialize<List<Saved?>>(File.ReadAllText(path)); }
        catch (JsonException e) { throw new InvalidDataException($"{path} does not say what grows: {e.Message}"); }
        foreach (var cell in saved ?? [])
            if (cell != null) changes.Restore(cell.X, cell.Y, cell.Z, cell.Progress, cell.Waited);
    }
}
