using System.Text.Json;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Core.Terrain.Persistence;

/// <summary>
/// The contents of <see cref="Chests"/> on disk, with blocks by name. Used for a world folder and beside a server's
/// edits file. Written to a temporary file and moved into place, so a crash never leaves half a file.
/// </summary>
public static class ChestStore
{
    /// <summary>Name in a world folder; a server appends it to the name of its edits file.</summary>
    public const string FileName = "chests.json";

    private sealed record Saved(int X, int Y, int Z, Dictionary<string, int>? Items);

    /// <summary>Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> when the file cannot be written.</summary>
    public static void Save(string path, Chests chests, BlockRegistry registry)
    {
        var saved = chests.Known.Select(c => new Saved(c.Cell.X, c.Cell.Y, c.Cell.Z, c.Contents.ToNames(registry.GetBlockName))).ToList();
        if (saved.Count == 0 && !File.Exists(path)) return;
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(saved));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>
    /// Reads a file into <paramref name="chests"/>; an absent file is none. Throws <see cref="InvalidDataException"/> for
    /// a broken one: going on without it would overwrite what players stored.
    /// </summary>
    public static void Load(string path, Chests chests, BlockRegistry registry)
    {
        if (!File.Exists(path)) return;
        List<Saved?>? saved;
        try { saved = JsonSerializer.Deserialize<List<Saved?>>(File.ReadAllText(path)); }
        catch (JsonException e) { throw new InvalidDataException($"{path} is not a chest file: {e.Message}"); }
        foreach (var chest in saved ?? [])
        {
            if (chest == null) continue;
            var contents = new Inventory();
            contents.LoadNames(chest.Items, name => registry.TryGetBlockId(name, out ushort id) ? id : null);
            chests.Restore(chest.X, chest.Y, chest.Z, contents);
        }
    }
}
