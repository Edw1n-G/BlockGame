using System.Text.Json;

namespace EdwinCraft.Core.Terrain.Persistence;

/// <summary>
/// The player's state in one world, stored as <c>player.json</c> next to the world's chunk files.
/// Resetting the world deletes it together with the chunks.
/// </summary>
public sealed record PlayerSave(float X, float Y, float Z, float Yaw, float Pitch, bool Walking, string? SelectedBlock)
{
    public const string FileName = "player.json";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Loads the saved state, or returns null when it is missing, unreadable or not finite.</summary>
    public static PlayerSave? TryLoad(string worldDirectory)
    {
        try
        {
            string path = Path.Combine(worldDirectory, FileName);
            if (!File.Exists(path)) return null;
            var save = JsonSerializer.Deserialize<PlayerSave>(File.ReadAllText(path), Options);
            return save != null && float.IsFinite(save.X) && float.IsFinite(save.Y) && float.IsFinite(save.Z)
                && float.IsFinite(save.Yaw) && float.IsFinite(save.Pitch) ? save : null;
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
