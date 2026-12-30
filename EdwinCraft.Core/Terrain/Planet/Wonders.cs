namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// The magic of the planet: it runs along the borders between plates. Where it is strong, islands float and giant trees grow.
/// Climate alone would leave some planets without giant forests, so their places are always chosen, and made to fit.
/// </summary>
internal sealed class Wonders(PlanetSurface surface, float[] border, int seed)
{
    public const int GiantForests = 6;
    private const int MostIslands = 14;
    private const float ForestsApart = 1400, IslandsApart = 1100, IslandGround = 90;
    /// <summary>Half the width of a magic line, as a part of the planet.</summary>
    private const float LineWidth = 0.008f;
    /// <summary>A giant forest is whole within the first distance and gone at the second.</summary>
    public const float ForestCore = 220, ForestEdge = 480;
    /// <summary>The rain a giant forest needs at least.</summary>
    public const float ForestRain = 1.7f;

    // How strong the magic is along the borders between plates; only in a giant forest it is stronger.
    private const float LineMagic = 0.6f;

    /// <summary>How much of a giant forest a place with this magic is: 1 in the middle, 0 outside.</summary>
    public static float GiantForestAt(float magic) => Math.Clamp((magic - LineMagic) / (1 - LineMagic), 0, 1);

    private readonly PlanetGrid _grid = surface.Grid;

    public List<PlanetPlace> Choose()
    {
        var places = new List<PlanetPlace>();
        Pick(PlaceKind.GiantForest, GiantForests, ForestsApart, ForestWorth);
        Pick(PlaceKind.FloatingIslands, MostIslands, IslandsApart, IslandWorth);
        return places;

        void Pick(PlaceKind kind, int most, float apart, Func<int, float> worthOf)
        {
            var worth = new float[_grid.Count];
            _grid.ForEach(p => worth[p] = worthOf(p));
            foreach (int point in Enumerable.Range(0, _grid.Count).Where(p => !float.IsNegativeInfinity(worth[p])).OrderByDescending(p => worth[p]).ThenBy(p => p))
            {
                if (places.Any(p => p.Kind == kind && _grid.Distance(p.Point, point) < apart)) continue;
                places.Add(new PlanetPlace(kind, point));
                if (--most == 0) break;
            }
        }
    }

    // Everything is a wish here, nothing a condition but dry land, so there is always a best place.
    private float ForestWorth(int point)
    {
        if (surface.Sea[point] || surface.IsLake(point)) return float.NegativeInfinity;
        float cold = MathF.Max(0, 9 - surface.Temperature[point]) + MathF.Max(0, surface.Temperature[point] - 25);
        float high = MathF.Max(0, surface.Height[point] - 80) / 40;
        return MathF.Min(surface.Rain[point], 2) - 4 * surface.Slope[point] - 0.4f * cold - high + 1.5f * Line(point) + 0.5f * Roll(point, 902);
    }

    private float IslandWorth(int point) => surface.Sea[point] || surface.Height[point] < IslandGround || border[point] > 0.006f
        ? float.NegativeInfinity : surface.Height[point] + 60 * Roll(point, 900);

    private float Roll(int point, int salt) => PlanetNoise.Random(_grid.Column(point), _grid.Row(point), seed + salt);
    private float Line(int point) => MathF.Exp(-border[point] * border[point] / (LineWidth * LineWidth));

    /// <summary>How strong the magic is everywhere, 0..1, and the rain with what the giant forests need added to it.</summary>
    public (float[] Magic, float[] Rain) Shape(IReadOnlyList<PlanetPlace> places)
    {
        var forests = places.Where(p => p.Kind == PlaceKind.GiantForest).Select(p => p.Point).ToArray();
        var magic = new float[_grid.Count];
        var rain = new float[_grid.Count];
        _grid.ForEach(p =>
        {
            float forest = 0;
            foreach (int middle in forests) forest = MathF.Max(forest, 1 - Math.Clamp((_grid.Distance(middle, p) - ForestCore) / (ForestEdge - ForestCore), 0, 1));
            magic[p] = MathF.Max(forest, LineMagic * Line(p));
            rain[p] = surface.Rain[p] + forest * MathF.Max(0, ForestRain - surface.Rain[p]);
        });
        return (magic, rain);
    }
}
