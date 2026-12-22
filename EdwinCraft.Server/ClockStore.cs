using System.Text.Json;

namespace EdwinCraft.Server;

/// <summary>The server's clocks on disk, next to the block edits, so a restart goes on at the same time of day.</summary>
public static class ClockStore
{
    private sealed record Saved(float TimeOfDay, double WeatherSeconds);

    /// <summary>The clock file that belongs to an edits file.</summary>
    public static string PathFor(string editsFile) => editsFile + ".clock.json";

    public static void Save(string path, float timeOfDay, double weatherSeconds)
    {
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new Saved(timeOfDay, weatherSeconds)));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Null when there is no usable file: the time of day is not worth refusing to start for.</summary>
    public static (float TimeOfDay, double WeatherSeconds)? Load(string path)
    {
        try
        {
            return File.Exists(path) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(path)) is { TimeOfDay: >= 0 and < 1, WeatherSeconds: >= 0 } saved
                ? (saved.TimeOfDay, saved.WeatherSeconds) : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }
}
