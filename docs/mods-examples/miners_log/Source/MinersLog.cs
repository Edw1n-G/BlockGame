using System.Numerics;
using System.Text.Json;
using EdwinCraft.Systems;
using static EdwinCraft.Core.Content.UiText;

namespace MinersLog;

/// <summary>
/// Counts the blocks the player breaks. The game finds this class by its interface and creates it for every world.
/// </summary>
public sealed class MinersLog : IGameFeature
{
    private readonly GameWorld _game;
    private readonly string? _file;
    private readonly Dictionary<string, int> _broken;

    public static IGameSystem? Create(GameWorld game) => new MinersLog(game);

    private MinersLog(GameWorld game)
    {
        _game = game;
        // Beside the world's own files. Null when the world is not saved.
        _file = game.SaveFolder is { } folder ? Path.Combine(folder, "miners_log.json") : null;
        _broken = File.Exists(_file) ? JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(_file)) ?? [] : [];
        game.Player.BlockBroken += Count;
        game.OnKey("miners_log:open", Open);
        game.AddToPauseMenu(() => T("miners_log.title"), Open);
        if (game.Mod("miners_log")!.Settings.Bool("show_total")) game.AddToDisplay(new TotalView(this));
    }

    public int Total => _broken.Values.Sum();

    /// <summary>Block names as the player reads them, the most frequent first.</summary>
    public IEnumerable<(string Block, int Count)> Broken => _broken.OrderByDescending(entry => entry.Value)
        .Select(entry => (_game.Registry.TryGetBlockId(entry.Key, out ushort id) ? _game.Registry.GetDisplayName(id) : entry.Key, entry.Value));

    private void Open() => _game.ShowPage(new LogPage(this));

    private void Count(Vector3 place, ushort block)
    {
        // By name: the numbers of blocks change with the mods.
        string name = _game.Registry.GetBlockName(block);
        _broken[name] = _broken.GetValueOrDefault(name) + 1;
    }

    public void Save()
    {
        if (_file != null) File.WriteAllText(_file, JsonSerializer.Serialize(_broken));
    }

    public void Exit() => _game.Player.BlockBroken -= Count;
}
