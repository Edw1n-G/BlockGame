using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Networking;

namespace EdwinCraft.Systems;

/// <summary>
/// The planets this player got from servers. Each lies in the folder where the game keeps that world of the server, so
/// joining again needs no download, and a server with a new planet gets a new folder.
/// </summary>
/// <param name="root">The folder that the worlds of all servers are in.</param>
public sealed class ServerPlanets(string root)
{
    /// <summary>The folder for a server's world.</summary>
    public string FolderOf(string server, PlanetOffer? planet)
    {
        string folder = Path.Combine(root, string.Concat(server.Select(c => char.IsLetterOrDigit(c) ? c : '_')));
        return planet == null ? folder : Path.Combine(folder, "planet-" + planet.Hash[..16]);
    }

    /// <summary>The file from an earlier visit; null when it is missing or not the server's.</summary>
    public byte[]? Find(string server, PlanetOffer planet)
    {
        try
        {
            string path = Path.Combine(FolderOf(server, planet), PlanetFile.FileName);
            return File.Exists(path) && File.ReadAllBytes(path) is var file && planet.Fits(file) ? file : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Keeps a planet for the next visit. When that fails it is only fetched again.</summary>
    public void Keep(string server, PlanetOffer planet, byte[] file)
    {
        try
        {
            string folder = FolderOf(server, planet);
            Directory.CreateDirectory(folder);
            SafeFile.WriteThrough(Path.Combine(folder, PlanetFile.FileName), stream => stream.Write(file));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Multiplayer] Could not keep the planet: {e.Message}");
        }
    }
}
