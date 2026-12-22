using System.Numerics;
using System.Text.Json;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Server;

/// <summary>
/// Where each player was last, by name, so they come back there instead of at the spawn. Names are not proven (anyone
/// can join under any name), so nothing of value belongs in here. Owner-thread only.
/// </summary>
public sealed class PlayerStore
{
    /// <summary>Most names kept; who was away longest is forgotten first, so made-up names cannot grow the file forever.</summary>
    public const int MaxPlayers = 1000;
    /// <summary>Positions beyond this are not believed.</summary>
    private const float MaxCoordinate = 10_000_000;

    private sealed record Saved(string Name, float X, float Y, float Z, float Yaw, float Pitch, bool Walking);

    // Longest away first.
    private readonly List<Saved> _players = new();

    public int Count => _players.Count;

    /// <summary>The player file that belongs to an edits file.</summary>
    public static string PathFor(string editsFile) => editsFile + ".players.json";

    public void Remember(string name, in PlayerSimState state)
    {
        _players.RemoveAll(p => p.Name == name);
        _players.Add(new Saved(name, state.Feet.X, state.Feet.Y, state.Feet.Z, state.YawDegrees, state.PitchDegrees, state.Walking));
        if (_players.Count > MaxPlayers) _players.RemoveAt(0);
    }

    /// <summary>Where the player was, standing still; null for a new name.</summary>
    public PlayerSimState? Find(string name) =>
        _players.Find(p => p.Name == name) is { } p ? new PlayerSimState(new Vector3(p.X, p.Y, p.Z), 0, false, p.Yaw, p.Pitch, p.Walking) : null;

    public void Save(string path)
    {
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_players));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Reads the file; a missing or broken one is no players, since a lost position only means the spawn.</summary>
    public static PlayerStore Load(string path)
    {
        var store = new PlayerStore();
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<List<Saved?>>(File.ReadAllText(path)) is { } saved)
                store._players.AddRange(saved.OfType<Saved>().Where(IsValid).TakeLast(MaxPlayers));
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        return store;
    }

    private static bool IsValid(Saved p) => p.Name != null && Math.Abs(p.X) < MaxCoordinate && Math.Abs(p.Y) < MaxCoordinate &&
        Math.Abs(p.Z) < MaxCoordinate && float.IsFinite(p.Yaw) && float.IsFinite(p.Pitch);
}
