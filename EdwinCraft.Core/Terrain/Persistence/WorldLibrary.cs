using EdwinCraft.Core.Settings;

namespace EdwinCraft.Core.Terrain.Persistence;

/// <summary>A saved world as the start menu lists it. <paramref name="Name"/> is null until the player gives it one.</summary>
public sealed record WorldEntry(string Directory, int Seed, string Worldtype, string? Name, DateTime LastPlayedUtc, bool CanFly = true);

/// <summary>
/// The saved worlds below one folder: lists, creates, renames and deletes them. A world's name is in its
/// <c>world.json</c>; the folder is named after seed and world graph, so each pair of them can exist once.
/// </summary>
public sealed class WorldLibrary(string root)
{
    public const int MaxNameLength = 40;
    public const int MaxSeed = 1000;

    /// <summary>
    /// Every saved world, the last played first. A world of another graph than <paramref name="worldtype"/> is found
    /// through its <c>world.json</c>; one from before that file existed is listed only for its own graph.
    /// </summary>
    public IReadOnlyList<WorldEntry> List(string worldtype)
    {
        var worlds = new List<WorldEntry>();
        if (!Directory.Exists(root)) return worlds;
        foreach (string directory in Directory.EnumerateDirectories(root, "world-*"))
        {
            var manifest = WorldManifest.TryLoad(directory);
            string graph = manifest?.Worldtype ?? worldtype;
            if ((manifest?.Seed ?? SeedOf(directory)) is not { } seed) continue;
            // The folder is what the game opens, so a copied or renamed one is not a world of its own.
            if (Path.GetFileName(ChunkStore.WorldDirectory(root, seed, graph)) != Path.GetFileName(directory)) continue;
            if (!ChunkStore.HasSavedWorld(root, seed, graph)) continue;
            var last = Directory.EnumerateFiles(directory).Select(File.GetLastWriteTimeUtc).Max();
            // Renaming touches world.json only, which is no playing.
            if (File.Exists(Path.Combine(directory, PlayerSave.FileName))) last = File.GetLastWriteTimeUtc(Path.Combine(directory, PlayerSave.FileName));
            worlds.Add(new WorldEntry(directory, seed, graph, manifest?.Name, last, manifest?.CanFly ?? true));
        }
        worlds.Sort((a, b) => b.LastPlayedUtc.CompareTo(a.LastPlayedUtc));
        return worlds;
    }

    private static int? SeedOf(string directory) =>
        Path.GetFileName(directory).Split('-') is [_, var seed, _] && int.TryParse(seed, out int number) ? number : null;

    /// <summary>A random seed without a saved world; null when all are taken.</summary>
    public int? FreeSeed(string worldtype) => ChunkStore.FreeSeed(root, worldtype, Random.Shared.Next(1, MaxSeed + 1), MaxSeed);

    /// <summary>
    /// Prepares a new world from the settings, which then generate it. False when the seed is out of range or already
    /// has a saved world, or when the folder cannot be written.
    /// </summary>
    public bool TryCreate(GameSettings settings, int seed, string? name)
    {
        if (seed is < 1 or > MaxSeed || ChunkStore.HasSavedWorld(root, seed, settings.Worldtype)) return false;
        var manifest = WorldManifest.From(settings) with { Seed = seed, Name = CleanName(name) };
        if (!manifest.TrySave(ChunkStore.WorldDirectory(root, seed, settings.Worldtype))) return false;
        settings.Seed = seed;
        return true;
    }

    /// <summary>Gives a world another name; an empty one takes it away. False when the file cannot be written.</summary>
    /// <param name="settings">Describe a world from before <c>world.json</c> existed, as they do when it is opened.</param>
    public bool TryRename(WorldEntry world, string? name, GameSettings settings)
    {
        var manifest = WorldManifest.TryLoad(world.Directory) ?? WorldManifest.From(settings) with { Seed = world.Seed, Worldtype = world.Worldtype };
        return (manifest with { Name = CleanName(name) }).TrySave(world.Directory);
    }

    /// <summary>Deletes a world for good; false when it is gone already.</summary>
    public bool Delete(WorldEntry world) => ChunkStore.DeleteWorld(root, world.Seed, world.Worldtype);

    /// <summary>A name as it is stored: without space around it and not too long; null for an empty one.</summary>
    public static string? CleanName(string? name)
    {
        string clean = (name ?? "").Trim();
        if (clean.Length > MaxNameLength) clean = clean[..MaxNameLength].TrimEnd();
        return clean.Length == 0 ? null : clean;
    }
}
