using System.Text.Json;

namespace EdwinCraft.Core.Characters;

/// <summary>
/// The favours residents ask for (<see cref="NpcTraits.Errands"/>): two in three houses have one each day, always the
/// same for a house and a day, so only the ones already done have to be remembered.
/// </summary>
public sealed class Errands
{
    /// <summary>Name in a world folder.</summary>
    public const string FileName = "errands.json";

    // The day each house last got what it asked for.
    private readonly Dictionary<ulong, long> _done = [];

    /// <summary>Which of its errands a resident has for the player today; null for none, or when it is done.</summary>
    /// <param name="house">The resident's <see cref="Residence.Seed"/>.</param>
    /// <param name="choices">How many errands its kind has.</param>
    public int? For(ulong house, int choices, long day)
    {
        if (choices <= 0 || _done.TryGetValue(house, out long done) && done == day) return null;
        ulong hash = Mix(house ^ Mix((ulong)day));
        return hash % 3 == 0 ? null : (int)((hash >> 8) % (ulong)choices);
    }

    public void Complete(ulong house, long day) => _done[house] = day;

    // SplitMix64.
    private static ulong Mix(ulong x)
    {
        x += 0x9E3779B97F4A7C15;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EB;
        return x ^ (x >> 31);
    }

    /// <summary>Writes the errands done on <paramref name="day"/>; older ones no longer matter. Throws like <see cref="AnimalStore.Save"/>.</summary>
    public void Save(string path, long day)
    {
        var today = _done.Where(d => d.Value == day).ToDictionary();
        if (today.Count == 0 && !File.Exists(path)) return;
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(today));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>The errands in a file, none when it is absent. Throws <see cref="InvalidDataException"/> for a broken one.</summary>
    public static Errands Load(string path)
    {
        var errands = new Errands();
        if (!File.Exists(path)) return errands;
        try
        {
            foreach (var (house, day) in JsonSerializer.Deserialize<Dictionary<ulong, long>>(File.ReadAllText(path)) ?? []) errands._done[house] = day;
        }
        catch (JsonException e) { throw new InvalidDataException($"{path} is not an errands file: {e.Message}"); }
        return errands;
    }
}
