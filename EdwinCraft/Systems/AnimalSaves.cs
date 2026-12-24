using EdwinCraft.Core.Characters;

namespace EdwinCraft.Systems;

/// <summary>Keeps the animals the player fed in the folder of a local world; a server keeps its own.</summary>
public sealed class AnimalSaves : IGameFeature
{
    public static int Order => 60;

    public static IGameSystem? Create(GameWorld game) => game.Multiplayer == null && game.Characters.Npcs is { } population && game.SaveFolder is { } folder ? new AnimalSaves(population, folder) : null;

    private readonly NpcPopulation _population;
    private readonly string _file;
    private readonly bool _readable = true;

    public AnimalSaves(NpcPopulation population, string worldDirectory)
    {
        _population = population;
        _file = Path.Combine(worldDirectory, AnimalStore.FileName);
        try { population.RestoreTame(AnimalStore.Load(_file)); }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // Saving would replace a file that someone may still be able to repair.
            _readable = false;
            Console.Error.WriteLine($"[Animals] Could not load {_file}: {e.Message}. Fed animals are not saved in this session.");
        }
    }

    public void Save()
    {
        if (!_readable) return;
        try { AnimalStore.Save(_file, _population.Tame); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"[Animals] Could not save: {e.Message}"); }
    }
}
