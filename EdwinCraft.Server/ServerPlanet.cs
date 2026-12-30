using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Server;

/// <summary>
/// The planet of a server's world and its file. Players get the file (<see cref="Networking.PlanetOffer"/>) instead of calculating
/// the planet themselves: another machine may round differently, and then a river runs elsewhere.
/// </summary>
public sealed record ServerPlanet(PlanetAtlas Atlas, byte[] File)
{
    /// <summary>The planet file that belongs to an edits file.</summary>
    public static string PathFor(string editsFile) => editsFile + "." + PlanetFile.FileName;

    /// <summary>
    /// Reads the planet, or makes it (some seconds) and saves it. One from an older version of the game is made anew. Throws
    /// <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> when it cannot be saved.
    /// </summary>
    /// <param name="path">Null keeps it in memory only.</param>
    public static ServerPlanet LoadOrMake(string? path, int seed, int size, Action<string> log)
    {
        if (path != null && Load(path, seed, size) is { } saved) return saved;
        log($"[Server] Calculating the planet of seed {seed}, this takes some seconds ...");
        byte[] file = [];
        var atlas = new PlanetBuilder(seed, size).Build(file: contents => file = contents);
        if (path != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            SafeFile.WriteThrough(path, stream => stream.Write(file));
        }
        return new ServerPlanet(atlas, file);
    }

    private static ServerPlanet? Load(string path, int seed, int size)
    {
        try
        {
            byte[] file = System.IO.File.ReadAllBytes(path);
            return PlanetFile.Read(new MemoryStream(file), seed, size, PlanetBuilder.DefaultPeriod) is { } atlas ? new ServerPlanet(atlas, file) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }
}
