using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Rules;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Persistence;

namespace EdwinCraft.Systems;

/// <summary>
/// Lets plants grow and food cook in a local world (<see cref="SlowChanges"/>) and keeps in the world's folder how far they
/// are. On a server the server does it, so this system is not created there. <paramref name="halted"/> stops it (live Node Editor terrain).
/// </summary>
public sealed class Growing : IGameFeature
{
    public static int Order => 260;

    public static IGameSystem? Create(GameWorld game)
    {
        // On a server the fields are the server's.
        if (game.Multiplayer != null) return null;
        if (game.Characters.Npcs is { } farmers) farmers.Fields = FieldWork.In(game.Registry, game.World.GetBlockAt, game.Rules.Place);
        return new Growing(game.World, game.Registry, game.Rules, game.SaveFolder, () => game.ShowsLiveTree);
    }

    private readonly BlockRules _rules;
    private readonly SlowChanges _changes;
    private readonly Func<bool> _halted;
    private readonly string? _file;

    /// <param name="saveDirectory">The world's folder; null keeps the progress in memory only.</param>
    public Growing(World world, BlockRegistry registry, BlockRules rules, string? saveDirectory, Func<bool> halted)
    {
        _rules = rules;
        _halted = halted;
        _changes = new SlowChanges(registry,
            (x, y, z) => world.Provider.IsChunkLoaded(ChunkData.WorldToChunkCoord(x, y, z)) ? world.GetBlockAt(x, y, z) : null,
            (x, y, z, block) => world.SetBlock(x, y, z, block));
        if (saveDirectory != null)
        {
            _file = Path.Combine(saveDirectory, SlowChangeStore.FileName);
            try { SlowChangeStore.Load(_file, _changes); }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                // Saving would replace a file that someone may still be able to repair.
                Console.Error.WriteLine($"[Growing] Could not load {_file}: {e.Message}. Growth is not saved in this session.");
                _file = null;
            }
        }
        rules.Changed += _changes.Notice;
    }

    public void Tick(double seconds)
    {
        if (!_halted()) _changes.Tick(seconds);
    }

    public void Save()
    {
        if (_file == null) return;
        try { SlowChangeStore.Save(_file, _changes); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"[Growing] Could not save: {e.Message}"); }
    }

    public void Exit() => _rules.Changed -= _changes.Notice;
}
