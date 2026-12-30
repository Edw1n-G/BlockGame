namespace EdwinCraft.Core.Terrain.Structures;

/// <summary>What the buildings of a city are for (<see cref="StructureDefinition.City"/>).</summary>
public static class CityUse
{
    /// <summary>These line the streets. How often each stands there is its weight.</summary>
    public const string House = "house", Workshop = "workshop", Inn = "inn", Store = "store";
    /// <summary>One of each for a city, the first two on the market.</summary>
    public const string Hall = "hall", Temple = "temple", Keep = "keep";
    /// <summary>On the market.</summary>
    public const string Fountain = "fountain", Stall = "stall";
    /// <summary>At the corners of the streets.</summary>
    public const string Lamp = "lamp";
    /// <summary>Around the city. A wall is a pattern repeated along its x axis; all look out of the city with their front.</summary>
    public const string Wall = "wall", Tower = "tower", Gate = "gate";

    /// <summary>Where the city is open to the water: both lie on it with their ground layer, the front out to the water.</summary>
    public const string Pier = "pier", Boat = "boat";

    /// <summary>What may stand on any lot.</summary>
    public static IReadOnlyList<string> AlongStreets { get; } = [House, Workshop, Inn, Store];
}

/// <summary>A place on a street of a city where nothing stands yet, for whoever builds there later.</summary>
/// <param name="X">Lowest corner, in canonical coordinates.</param>
/// <param name="SizeX">Its size in the world, not seen from the street.</param>
/// <param name="FloorY">Height of the street in front, which is the height of the floor.</param>
/// <param name="Turns">Quarter turns with which a building has its front to the street.</param>
/// <param name="Use">What would fit there, one of <see cref="CityUse"/>.</param>
public readonly record struct CityLot(int X, int Z, int SizeX, int SizeZ, int FloorY, int Turns, string Use);

/// <summary>A whole city, cut into the regions of <see cref="StructurePlacement"/>.</summary>
/// <param name="Regions">What stands in each region it reaches. None lies partly in another settlement.</param>
/// <param name="Market">Lowest corner and size of the market square, in canonical coordinates.</param>
public sealed record CityPlan(IReadOnlyDictionary<(int X, int Z), StructureRegion> Regions, IReadOnlyList<CityLot> Lots, (int X, int Z, int SizeX, int SizeZ) Market)
{
    public IEnumerable<StructureSite> Sites => Regions.Values.SelectMany(r => r.Sites);
}
