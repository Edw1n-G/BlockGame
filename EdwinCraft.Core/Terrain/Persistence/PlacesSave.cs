using System.Text.Json;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Core.Terrain.Persistence;

/// <summary>A player's places in one world, stored as <c>places.json</c> next to <c>player.json</c>.</summary>
/// <param name="Death">Where the player last died.</param>
/// <param name="Target">The number of the target in <paramref name="Own"/>, -1 for the bed, -2 for the place of death; null for none.</param>
public sealed record PlacesSave(List<PlacesSave.Named>? Own, int[]? Death, int? Target)
{
    public const string FileName = "places.json";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private const int BedTarget = -1, DeathTarget = -2;

    public sealed record Named(string? Name, int[]? Position);

    public static PlacesSave From(Places places) => new(
        [.. places.Own.Select(p => new Named(p.Name, [p.X, p.Y, p.Z]))],
        places.Death is { } death ? [death.X, death.Y, death.Z] : null,
        places.Target switch
        {
            null => null,
            { Kind: PlaceKind.Bed } => BedTarget,
            { Kind: PlaceKind.Death } => DeathTarget,
            var own => places.Own.ToList().IndexOf(own)
        });

    /// <summary>Puts the saved places into an empty list that already knows the bed; what cannot be read is left out.</summary>
    public void Restore(Places places)
    {
        if (Death is [int dx, int dy, int dz]) places.SetDeath(dx, dy, dz);
        var own = (Own ?? []).Select(p => p is { Name: { } name, Position: [int x, int y, int z] } ? places.Add(name, x, y, z) : null).ToList();
        places.Head(Target switch
        {
            BedTarget => places.Bed,
            DeathTarget => places.Death,
            { } i when i >= 0 && i < own.Count => own[i],
            _ => null
        });
    }

    /// <summary>Loads the saved state, or returns null when it is missing or unreadable.</summary>
    public static PlacesSave? TryLoad(string worldDirectory)
    {
        try
        {
            string path = Path.Combine(worldDirectory, FileName);
            return File.Exists(path) ? JsonSerializer.Deserialize<PlacesSave>(File.ReadAllText(path), Options) : null;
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
