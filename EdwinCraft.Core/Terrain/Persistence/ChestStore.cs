using System.Text.Json;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Core.Terrain.Persistence;

/// <summary>
/// The contents of <see cref="Chests"/> on disk, with blocks by name. Used for a world folder and beside a server's
/// edits file. Written with <see cref="SafeFile"/>, so a crash costs at most the last autosave.
/// </summary>
public static class ChestStore
{
    /// <summary>Name in a world folder; a server appends it to the name of its edits file.</summary>
    public const string FileName = "chests.json";

    private sealed record Saved(int X, int Y, int Z, List<SavedStack?>? Stacks);

    /// <summary>Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> when the file cannot be written.</summary>
    public static void Save(string path, Chests chests, BlockRegistry registry)
    {
        var saved = chests.Known.Select(c => new Saved(c.Cell.X, c.Cell.Y, c.Cell.Z, c.Contents.ToStacks(registry.GetBlockName)!)).ToList();
        if (saved.Count == 0 && !File.Exists(path)) return;
        SafeFile.Write(path, stream => JsonSerializer.Serialize(stream, saved));
    }

    /// <summary>
    /// Reads a file into <paramref name="chests"/>; an absent file is none. Throws <see cref="InvalidDataException"/> for
    /// one that is broken together with its last version: going on without it would overwrite what players stored.
    /// </summary>
    public static void Load(string path, Chests chests, BlockRegistry registry)
    {
        var saved = SafeFile.Read(path, stream => JsonSerializer.Deserialize<List<Saved?>>(stream));
        foreach (var chest in saved ?? [])
        {
            if (chest == null) continue;
            var contents = chests.NewContents();
            contents.LoadStacks(chest.Stacks ?? [], name => registry.TryGetBlockId(name, out ushort id) ? id : null);
            chests.Restore(chest.X, chest.Y, chest.Z, contents);
        }
    }
}
