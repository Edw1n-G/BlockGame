using System.Text.Json;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Core.Terrain.Persistence;

/// <summary>
/// The fires of <see cref="Furnaces"/> on disk, beside the <see cref="ChestStore"/> file that holds what is in them.
/// Written to a temporary file and moved into place, so a crash never leaves half a file.
/// </summary>
public static class FurnaceStore
{
    /// <summary>Name in a world folder; a server appends it to the name of its edits file.</summary>
    public const string FileName = "furnaces.json";

    private sealed record Saved(int X, int Y, int Z, float BurnSeconds, string? Smelting, float Progress);

    /// <summary>Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> when the file cannot be written.</summary>
    public static void Save(string path, Furnaces furnaces, BlockRegistry registry)
    {
        var saved = furnaces.Working.Select(w => new Saved(w.Cell.X, w.Cell.Y, w.Cell.Z, w.Fire.BurnSeconds,
            w.Fire.Smelting == 0 ? null : registry.GetBlockName(w.Fire.Smelting), w.Fire.Progress)).ToList();
        if (saved.Count == 0 && !File.Exists(path)) return;
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(saved));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Reads a file into <paramref name="furnaces"/>; an absent file is none. Throws <see cref="InvalidDataException"/> for a broken one.</summary>
    public static void Load(string path, Furnaces furnaces, BlockRegistry registry)
    {
        if (!File.Exists(path)) return;
        List<Saved?>? saved;
        try { saved = JsonSerializer.Deserialize<List<Saved?>>(File.ReadAllText(path)); }
        catch (JsonException e) { throw new InvalidDataException($"{path} is not a furnace file: {e.Message}"); }
        foreach (var furnace in saved ?? [])
        {
            if (furnace == null) continue;
            ushort block = furnace.Smelting is { } name && registry.TryGetBlockId(name, out ushort id) ? id : (ushort)0;
            furnaces.Restore(furnace.X, furnace.Y, furnace.Z, new FurnaceFire(Math.Max(0, furnace.BurnSeconds), block, Math.Max(0, furnace.Progress)));
        }
    }
}
