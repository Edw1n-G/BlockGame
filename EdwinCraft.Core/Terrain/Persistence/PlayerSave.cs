using System.Text.Json;

namespace EdwinCraft.Core.Terrain.Persistence;

/// <summary>
/// The player's state in one world (and the world's time of day), stored as <c>player.json</c> next to the world's chunk files.
/// Resetting the world deletes it together with the chunks. <c>Bed</c> is the block (x, y, z) of the bed the player
/// last slept in, their respawn point; null for none. <c>Stacks</c> is what the player carries and in which slot, and
/// <c>Slot</c> the selected bar slot while walking; saves from before the inventory had slots hold the counts by name in
/// <c>Inventory</c> instead. <c>Hotbar</c> and <c>SelectedBlock</c> are the bar and the block of the flying player.
/// <c>ToolWear</c> counts the uses of worn tools by name.
/// </summary>
public sealed record PlayerSave(float X, float Y, float Z, float Yaw, float Pitch, bool Walking, string? SelectedBlock, float? TimeOfDay = null, float? Health = null,
    Dictionary<string, int>? Inventory = null, string?[]? Hotbar = null, int[]? Bed = null,
    List<Player.SavedStack>? Stacks = null, int? Slot = null,
    Dictionary<string, int>? ToolWear = null)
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
                && float.IsFinite(save.Yaw) && float.IsFinite(save.Pitch)
                ? save with { TimeOfDay = save.TimeOfDay is { } t && float.IsFinite(t) ? t - MathF.Floor(t) : null } : null;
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
