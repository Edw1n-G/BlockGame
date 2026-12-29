namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>What stands at a point of the planet.</summary>
public enum PlaceKind : byte
{
    City,
    Town,
    Village,
    /// <summary>A small post high in the mountains, where trails from both sides meet.</summary>
    Outpost,
    /// <summary>A forest of giant trees. Every planet has some, even if the climate has to be helped.</summary>
    GiantForest,
    /// <summary>A group of floating islands above high ground on a border between plates.</summary>
    FloatingIslands
}

/// <summary>One place on the planet, at a point of its grid.</summary>
public readonly record struct PlanetPlace(PlaceKind Kind, int Point);

/// <summary>A way between places, point by point; each is beside the one before.</summary>
/// <param name="Trail">A narrow path to a village or over the mountains instead of a road.</param>
public sealed record PlanetRoad(bool Trail, int[] Points);
