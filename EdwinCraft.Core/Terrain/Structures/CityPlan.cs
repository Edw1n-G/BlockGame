using EdwinCraft.Core.Common;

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

/// <summary>A rectangle of ground, by its lowest corner in canonical coordinates.</summary>
public readonly record struct CityGround(int X, int Z, int SizeX, int SizeZ)
{
    /// <summary>Whether another one (canonical, too) comes nearer than <paramref name="margin"/> blocks, also over the border of the planet.</summary>
    public bool Meets(int x, int z, int sizeX, int sizeZ, int margin)
    {
        int dx = WorldWrap.Block(x - X), dz = WorldWrap.Block(z - Z);
        return dx < SizeX + margin && dx + sizeX > -margin && dz < SizeZ + margin && dz + sizeZ > -margin;
    }
}

/// <summary>A whole city, cut into the regions of <see cref="StructurePlacement"/>.</summary>
/// <param name="Regions">What stands in each region it reaches. None lies partly in another settlement.</param>
/// <param name="Market">The market square.</param>
/// <param name="Quarters">The quarters with the streets around them; the walls stand outside.</param>
/// <param name="Forecourts">The ground in front of the gates.</param>
public sealed record CityPlan(IReadOnlyDictionary<(int X, int Z), StructureRegion> Regions, IReadOnlyList<CityLot> Lots, CityGround Market,
    IReadOnlyList<CityGround> Quarters, IReadOnlyList<CityGround> Forecourts)
{
    // Room for the wall, its towers and a strip of meadow in front of them.
    private const int WallRoom = 14;

    /// <summary>Whether part of a rectangle (canonical coordinates) lies on the streets or between them.</summary>
    public bool IsInside(int x, int z, int sizeX, int sizeZ) => Quarters.Any(q => q.Meets(x, z, sizeX, sizeZ, 0));

    /// <summary>Whether a rectangle (canonical coordinates) stays clear of the city, its walls and the ways out of the gates.</summary>
    public bool IsOutside(int x, int z, int sizeX, int sizeZ) =>
        !Quarters.Any(q => q.Meets(x, z, sizeX, sizeZ, WallRoom)) && !Forecourts.Any(f => f.Meets(x, z, sizeX, sizeZ, 0));

    public IEnumerable<StructureSite> Sites => Regions.Values.SelectMany(r => r.Sites);
}
