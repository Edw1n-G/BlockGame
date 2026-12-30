using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Persistence;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>The planet of one saved world: reads it from the world's folder, or makes it and puts it there.</summary>
public sealed class PlanetStore(string worldDirectory, GameSettings settings, int size = PlanetBuilder.DefaultSize)
{
    /// <summary>The one map size, in chunks to each side of the middle, that a planet has.</summary>
    public const int MapSize = PlanetBuilder.DefaultPeriod / 32;

    private string FilePath => Path.Combine(worldDirectory, PlanetFile.FileName);

    /// <summary>Whether a new world with these settings has a planet.</summary>
    public static bool Wanted(IWorldSettings settings) => settings is { PlanetMap: true, WrapWorld: true, MapSize: MapSize };

    /// <summary>The planet of the world these settings open; null when it has none.</summary>
    public static PlanetStore? For(GameSettings settings)
    {
        string directory = ChunkStore.WorldDirectory(settings.SaveDirectory ?? GameSettings.DefaultSaveDirectory, settings.Seed, settings.Worldtype);
        bool wanted = WorldManifest.TryLoad(directory) is { } saved
            ? saved is { PlanetMap: true, WrapWorld: true, MapSize: MapSize }
            : Wanted(settings) && !ChunkStore.HasSavedWorld(Path.GetDirectoryName(directory)!, settings.Seed, settings.Worldtype);
        return wanted ? new PlanetStore(directory, settings) : null;
    }

    /// <summary>Whether <see cref="TryLoad"/> would find a planet; reads only the start of the file.</summary>
    public bool Exists
    {
        get
        {
            try
            {
                using var stream = File.OpenRead(FilePath);
                return PlanetFile.Fits(stream, settings.Seed, size, PlanetBuilder.DefaultPeriod);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>The saved planet; null when there is none, or none that can be used.</summary>
    public PlanetAtlas? TryLoad()
    {
        try
        {
            using var stream = File.OpenRead(FilePath);
            return PlanetFile.Read(stream, settings.Seed, size, PlanetBuilder.DefaultPeriod);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>
    /// Makes the planet and saves it; takes some seconds, so run it on another thread. Throws <see cref="IOException"/> or
    /// <see cref="UnauthorizedAccessException"/> when it cannot be saved.
    /// </summary>
    public PlanetAtlas Make(Action<PlanetProgress>? report, CancellationToken cancel)
    {
        byte[] contents = [];
        var atlas = new PlanetBuilder(settings.Seed, size).Build(report, file => contents = file, cancel);
        Directory.CreateDirectory(worldDirectory);
        SafeFile.WriteThrough(FilePath, stream => stream.Write(contents));
        // The game takes a folder without this file for a world from an old version.
        if (WorldManifest.TryLoad(worldDirectory) == null)
            if (!(WorldManifest.From(settings) with { Hunger = true, GiantsBreakBlocks = true }).TrySave(worldDirectory))
                throw new IOException($"{WorldManifest.FileName} cannot be written.");
        return atlas;
    }
}
