namespace EdwinCraft.Core.Player;

public enum PlaceKind { Own, Bed, Death }

/// <summary>A block position the player wants to find again.</summary>
/// <param name="name">What the player called it; null for the bed and the place of death.</param>
public sealed class Place(PlaceKind kind, string? name, int x, int y, int z)
{
    public PlaceKind Kind => kind;
    public string? Name => name;
    public int X => x;
    public int Y => y;
    public int Z => z;
}

/// <summary>The places of a world: those the player named, their bed and where they last died. One of them can be the target.</summary>
public sealed class Places
{
    public const int MaxNameLength = 40;
    public const int MaxOwn = 200;

    private readonly List<Place> _own = [];

    public Place? Bed { get; private set; }
    public Place? Death { get; private set; }
    public IReadOnlyList<Place> Own => _own;
    /// <summary>The place the player is being shown the way to; null for none.</summary>
    public Place? Target { get; private set; }

    /// <summary>All places, the bed and the place of death first.</summary>
    public IEnumerable<Place> All => new[] { Bed, Death }.OfType<Place>().Concat(_own);

    /// <summary>Remembers a place; null when the name is empty or there are too many.</summary>
    public Place? Add(string name, int x, int y, int z)
    {
        name = name.Trim();
        if (name.Length == 0 || _own.Count >= MaxOwn) return null;
        if (name.Length > MaxNameLength) name = name[..MaxNameLength];
        var place = new Place(PlaceKind.Own, name, x, y, z);
        _own.Add(place);
        return place;
    }

    public void Remove(Place place)
    {
        if (!_own.Remove(place)) return;
        if (Target == place) Target = null;
    }

    /// <summary>Makes a known place the target, or none.</summary>
    public void Head(Place? place) => Target = place != null && All.Contains(place) ? place : null;

    /// <summary>Follows the player's bed; null when they have none.</summary>
    public void SetBed((int X, int Y, int Z)? bed)
    {
        if (bed is not { } b) Bed = Replace(Bed, null);
        else if (Bed == null || (Bed.X, Bed.Y, Bed.Z) != b) Bed = Replace(Bed, new Place(PlaceKind.Bed, null, b.X, b.Y, b.Z));
    }

    public void SetDeath(int x, int y, int z) => Death = Replace(Death, new Place(PlaceKind.Death, null, x, y, z));

    // Whoever is on the way to the old one goes on to the new one.
    private Place? Replace(Place? old, Place? now)
    {
        if (old != null && Target == old) Target = now;
        return now;
    }
}
