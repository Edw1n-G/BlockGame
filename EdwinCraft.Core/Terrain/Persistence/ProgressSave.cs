using System.Text.Json;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Core.Terrain.Persistence;

/// <summary>A player's goals and statistics in one world, stored as <c>progress.json</c> next to <c>player.json</c>.</summary>
public sealed record ProgressSave(List<string>? Goals, PlayerStats? Stats)
{
    public const string FileName = "progress.json";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static ProgressSave From(PlayerProgress progress) => new([.. progress.ReachedIds.Order(StringComparer.Ordinal)], progress.Stats);

    /// <summary>Loads the saved state, or returns null when it is missing or unreadable.</summary>
    public static ProgressSave? TryLoad(string worldDirectory)
    {
        try
        {
            string path = Path.Combine(worldDirectory, FileName);
            return File.Exists(path) ? JsonSerializer.Deserialize<ProgressSave>(File.ReadAllText(path), Options) : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Writes the state atomically (temporary file, then move). Returns false on I/O failure.</summary>
    public bool TrySave(string worldDirectory)
    {
        try
        {
            Directory.CreateDirectory(worldDirectory);
            string path = Path.Combine(worldDirectory, FileName);
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Options));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
