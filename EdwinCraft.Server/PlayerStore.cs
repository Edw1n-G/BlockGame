using System.Numerics;
using System.Text.Json;
using EdwinCraft.Core.Player;
using EdwinCraft.Networking;

namespace EdwinCraft.Server;

/// <summary>What a player has, with blocks by name so that it survives changed block numbers. <c>Bed</c> is x, y, z or null, <c>Wear</c> counts the uses of worn tools.</summary>
public sealed record SavedBelongings(List<SavedStack>? Stacks, int Slot, float Health, int[]? Bed, Dictionary<string, int>? Wear = null, float? Food = null)
{
    public static SavedBelongings From(Belongings b, Func<ushort, string?> nameOf) => new(
        [.. b.Stacks.Where(s => nameOf(s.Item) != null).Select(s => new SavedStack(s.Slot, nameOf(s.Item)!, s.Count))], b.Slot, b.Health,
        b.Bed is { } bed ? [bed.X, bed.Y, bed.Z] : null,
        b.Wear.Count == 0 ? null : b.Wear.Where(w => nameOf(w.Item) != null).ToDictionary(w => nameOf(w.Item)!, w => (int)w.Uses), b.Food);

    /// <summary>Takes over what <paramref name="before"/> holds of a missing mod. The player never saw those things, so they cannot have used them up.</summary>
    public SavedBelongings KeepingLost(SavedBelongings? before, Func<string, ushort?> idOf)
    {
        var stacks = (before?.Stacks ?? []).Where(s => s?.Item != null && idOf(s.Item) == null).ToList();
        var wear = (before?.Wear ?? []).Where(w => idOf(w.Key) == null).ToList();
        return stacks.Count + wear.Count == 0 ? this : this with { Stacks = [.. Stacks ?? [], .. stacks], Wear = wear.Count == 0 ? Wear : new((Wear ?? []).Concat(wear)) };
    }

    /// <summary>Blocks that do not exist are left out (<see cref="KeepingLost"/> keeps them for later).</summary>
    public Belongings ToWire(Func<string, ushort?> idOf) => new(
        OwnSlots((Stacks ?? []).Where(s => s?.Item != null && s.Slot is >= 0 and < Protocol.MaxStacks && s.Count is > 0 and <= Inventory.MaxCount && idOf(s.Item) != null)
            .Select(s => new WireStack((ushort)s.Slot, idOf(s.Item)!.Value, (ushort)s.Count))),
        (byte)Math.Clamp(Slot, 0, Inventory.HotbarSlots - 1), float.IsFinite(Health) ? Health : PlayerHealth.Max, Bed is [int x, int y, int z] ? (x, y, z) : null,
        [.. (Wear ?? []).Where(w => w.Value is > 0 and <= ushort.MaxValue && idOf(w.Key) != null).Select(w => new WireWear(idOf(w.Key)!.Value, (ushort)w.Value))],
        Food is { } food && float.IsFinite(food) ? food : PlayerHealth.Max);

    // Something may lie by now where the things of a mod that came back used to be: those move into the backpack.
    private static List<WireStack> OwnSlots(IEnumerable<WireStack> stacks)
    {
        var all = stacks.ToList();
        var taken = all.Select(s => (int)s.Slot).ToHashSet();
        var used = new HashSet<int>();
        int free = Inventory.HotbarSlots;
        var result = new List<WireStack>();
        foreach (var stack in all)
        {
            if (used.Add(stack.Slot)) { result.Add(stack); continue; }
            while (taken.Contains(free)) free++;
            if (free >= Protocol.MaxStacks) break;
            taken.Add(free);
            result.Add(stack with { Slot = (ushort)free });
        }
        return result;
    }
}

/// <summary>
/// Where each player was last, by name, so they come back there instead of at the spawn, what they had, and the key that owns the
/// name (<see cref="ClientIdentity"/>): whoever joins under a free name first. Removing a player's entry, or only its Key, from the
/// file while the server is stopped frees the name. Owner-thread only.
/// </summary>
public sealed class PlayerStore
{
    /// <summary>Most names kept; who was away longest is forgotten first, so made-up names cannot grow the file forever.</summary>
    public const int MaxPlayers = 1000;
    /// <summary>Positions beyond this are not believed.</summary>
    private const float MaxCoordinate = 10_000_000;

    private sealed record Saved(string Name, float X, float Y, float Z, float Yaw, float Pitch, bool Walking, string? Key = null, SavedBelongings? Belongings = null);

    // Longest away first.
    private readonly List<Saved> _players = new();

    public int Count => _players.Count;

    /// <summary>The player file that belongs to an edits file.</summary>
    public static string PathFor(string editsFile) => editsFile + ".players.json";

    /// <param name="key">The key the player proved; null leaves the name's owner as it is.</param>
    /// <param name="belongings">What the player has; null leaves what is stored as it is.</param>
    public void Remember(string name, in PlayerSimState state, string? key = null, SavedBelongings? belongings = null)
    {
        var before = Entry(name);
        key ??= before?.Key;
        belongings ??= before?.Belongings;
        _players.RemoveAll(p => PlayerNames.Same(p.Name, name));
        _players.Add(new Saved(name, state.Feet.X, state.Feet.Y, state.Feet.Z, state.YawDegrees, state.PitchDegrees, state.Walking, key, belongings));
        if (_players.Count > MaxPlayers) _players.RemoveAt(0);
    }

    /// <summary>Where the player was, standing still; null for a new name.</summary>
    public PlayerSimState? Find(string name) =>
        Entry(name) is { } p ? new PlayerSimState(new Vector3(p.X, p.Y, p.Z), 0, false, p.Yaw, p.Pitch, p.Walking) : null;

    /// <summary>What the player had; null when nothing is known.</summary>
    public SavedBelongings? BelongingsOf(string name) => Entry(name)?.Belongings;

    /// <summary>Whether somebody was here under this name.</summary>
    public bool Knows(string name) => Entry(name) != null;

    /// <summary>Deletes everything about a name; false when there is nothing.</summary>
    public bool Forget(string name) => _players.RemoveAll(p => PlayerNames.Same(p.Name, name)) > 0;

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
