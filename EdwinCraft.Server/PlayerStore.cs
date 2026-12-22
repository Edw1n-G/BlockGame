using System.Numerics;
using System.Text.Json;
using EdwinCraft.Core.Player;
using EdwinCraft.Networking;

namespace EdwinCraft.Server;

/// <summary>
/// Where each player was last, by name, so they come back there instead of at the spawn, and the key that owns the
/// name (<see cref="ClientIdentity"/>): whoever joins under a free name first. Removing a player's entry, or only its Key, from the
/// file while the server is stopped frees the name. Owner-thread only.
/// </summary>
public sealed class PlayerStore
{
    /// <summary>Most names kept; who was away longest is forgotten first, so made-up names cannot grow the file forever.</summary>
    public const int MaxPlayers = 1000;
    /// <summary>Positions beyond this are not believed.</summary>
    private const float MaxCoordinate = 10_000_000;

    private sealed record Saved(string Name, float X, float Y, float Z, float Yaw, float Pitch, bool Walking, string? Key = null);

    // Longest away first.
    private readonly List<Saved> _players = new();

    public int Count => _players.Count;

    /// <summary>The player file that belongs to an edits file.</summary>
    public static string PathFor(string editsFile) => editsFile + ".players.json";

    /// <param name="key">The key the player proved; null leaves the name's owner as it is.</param>
    public void Remember(string name, in PlayerSimState state, string? key = null)
    {
        key ??= Entry(name)?.Key;
        _players.RemoveAll(p => PlayerNames.Same(p.Name, name));
        _players.Add(new Saved(name, state.Feet.X, state.Feet.Y, state.Feet.Z, state.YawDegrees, state.PitchDegrees, state.Walking, key));
        if (_players.Count > MaxPlayers) _players.RemoveAt(0);
    }

    /// <summary>Where the player was, standing still; null for a new name.</summary>
    public PlayerSimState? Find(string name) =>
        Entry(name) is { } p ? new PlayerSimState(new Vector3(p.X, p.Y, p.Z), 0, false, p.Yaw, p.Pitch, p.Walking) : null;

    /// <summary>Whether the name is free or belongs to <paramref name="key"/>.</summary>
    public bool MayUse(string name, string key) => Entry(name)?.Key is not { } owner || owner == key;

    private Saved? Entry(string name) => _players.Find(p => PlayerNames.Same(p.Name, name));

    public void Save(string path)
    {
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_players));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Reads the file; entries with impossible places are left out.</summary>
    /// <exception cref="InvalidDataException">The file is broken; starting without it would give every name away.</exception>
    public static PlayerStore Load(string path)
    {
        var store = new PlayerStore();
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<List<Saved?>>(File.ReadAllText(path)) is { } saved)
                store._players.AddRange(saved.OfType<Saved>().Where(IsValid).TakeLast(MaxPlayers));
        }
        catch (JsonException e) { throw new InvalidDataException($"{path} is not a list of players: {e.Message}", e); }
        return store;
    }

    private static bool IsValid(Saved p) => p.Name != null && Math.Abs(p.X) < MaxCoordinate && Math.Abs(p.Y) < MaxCoordinate &&
        Math.Abs(p.Z) < MaxCoordinate && float.IsFinite(p.Yaw) && float.IsFinite(p.Pitch);
}
