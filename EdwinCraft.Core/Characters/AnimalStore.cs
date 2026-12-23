using System.Numerics;
using System.Text.Json;
using EdwinCraft.Core.Terrain.Persistence;

namespace EdwinCraft.Core.Characters;

/// <summary>
/// An animal someone fed, as it is remembered while no player is near and in the save. <paramref name="Age"/> is the
/// seconds a young one has lived; it does not matter for the others. <paramref name="ProductIn"/> is as in <see cref="Npc.ProductIn"/>; it does not count on
/// meanwhile.
/// </summary>
public sealed record TameAnimal(string Kind, Vector3 Feet, float Age = 0, float? ProductIn = null);

/// <summary>
/// The animals people fed (<see cref="NpcPopulation.Tame"/>) on disk, for a world folder and beside a server's edits
/// file. Written with <see cref="SafeFile"/>, so a crash costs at most the last autosave.
/// </summary>
public static class AnimalStore
{
    /// <summary>Name in a world folder; a server appends it to the name of its edits file.</summary>
    public const string FileName = "animals.json";

    private sealed record Saved(string? Kind, float X, float Y, float Z, float Age = 0, float? ProductIn = null);

    /// <summary>Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> when the file cannot be written.</summary>
    public static void Save(string path, IReadOnlyList<TameAnimal> animals)
    {
        if (animals.Count == 0 && !File.Exists(path)) return;
        SafeFile.Write(path, stream => JsonSerializer.Serialize(stream, animals.Select(a => new Saved(a.Kind, a.Feet.X, a.Feet.Y, a.Feet.Z, a.Age, a.ProductIn))));
    }

    /// <summary>The animals in a file, none when it is absent. Throws <see cref="InvalidDataException"/> for a broken one.</summary>
    public static IReadOnlyList<TameAnimal> Load(string path)
    {
        var saved = SafeFile.Read(path, stream => JsonSerializer.Deserialize<List<Saved?>>(stream)) ?? [];
        return [.. saved.OfType<Saved>().Where(a => a.Kind != null && float.IsFinite(a.X + a.Y + a.Z + a.Age)).Select(a => new TameAnimal(a.Kind!, new Vector3(a.X, a.Y, a.Z), a.Age, a.ProductIn))];
    }
}
