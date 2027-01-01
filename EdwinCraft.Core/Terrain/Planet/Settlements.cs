namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>The planet as the choice of places sees it: ground, water and climate are done.</summary>
internal sealed record PlanetSurface(PlanetGrid Grid, bool[] Sea, float[] Height, float[] Level, float[] Discharge, int[] Down, float[] Slope,
    float[] Temperature, float[] Rain)
{
    public bool IsLake(int point) => !Sea[point] && Level[point] - Height[point] > PlanetAtlas.LakeDepth;
    public bool IsRiver(int point) => !Sea[point] && Discharge[point] > PlanetAtlas.RiverDischarge;
}

/// <summary>
/// Puts cities, towns and villages where people would build them: flat ground, fresh water, a climate for fields, harbours,
/// river mouths and places where rivers join.
/// </summary>
internal sealed class Settlements(PlanetSurface surface, int seed)
{
    private const float FlatEnough = 0.22f, WorthBuilding = 0.12f;
    /// <summary>Nobody builds on the beach or in a marsh: the ground is this high, there and on this share of the land around.</summary>
    private const float DryHeight = 3, DryShare = 0.65f;
    /// <summary>Wetter ground than this may turn into a swamp nearby.</summary>
    private const float DrySoil = PlanetClimate.SwampMoisture - 0.3f;
    private readonly PlanetGrid _grid = surface.Grid;

    public List<PlanetPlace> Choose()
    {
        var worth = new float[_grid.Count];
        _grid.ForEach(p => worth[p] = Worth(p));
        var best = Enumerable.Range(0, _grid.Count).Where(p => worth[p] > WorthBuilding).ToArray();
        Array.Sort(best, (a, b) => worth[b] != worth[a] ? worth[b].CompareTo(worth[a]) : a.CompareTo(b));
        var places = new List<PlanetPlace>();
        Pick(PlaceKind.City, most: 9, apart: 2300, fromOthers: 2300);
        Pick(PlaceKind.Town, most: 32, apart: 900, fromOthers: 700);
        Pick(PlaceKind.Village, most: 170, apart: 420, fromOthers: 380);
        return places;

        void Pick(PlaceKind kind, int most, float apart, float fromOthers)
        {
            int left = most;
            foreach (int point in best)
            {
                if (left == 0) break;
                if (places.Any(p => _grid.Distance(p.Point, point) < (p.Kind == kind ? apart : fromOthers))) continue;
                places.Add(new PlanetPlace(kind, point));
                left--;
            }
        }
    }

    private float Worth(int point)
    {
        if (surface.Sea[point] || surface.IsLake(point) || surface.Height[point] < DryHeight) return 0;
        float steepest = 0;
        int dry = 0;
        for (int row = -3; row <= 3; row++)
        for (int column = -3; column <= 3; column++)
        {
            int near = _grid.Offset(point, column, row);
            steepest = MathF.Max(steepest, surface.Slope[near]);
            if (surface.Height[near] >= DryHeight && !surface.IsLake(near)) dry++;
        }
        if (steepest > FlatEnough || dry < DryShare * 49) return 0;

        float river = 0;
        int sea = 0, lake = 0;
        bool joining = false;
        for (int row = -5; row <= 5; row++)
        for (int column = -5; column <= 5; column++)
        {
            int near = _grid.Offset(point, column, row);
            if (surface.Sea[near])
            {
                sea++;
                continue;
            }
            river = MathF.Max(river, surface.Discharge[near]);
            if (surface.IsLake(near)) lake++;
            joining |= surface.IsRiver(near) && Tributaries(near) > 1;
        }
        float temperature = surface.Temperature[point], rain = surface.Rain[point];
        float fields = MathF.Exp(-(temperature - 14) * (temperature - 14) / 130) * Math.Clamp(rain / 0.5f, 0, 1) * Math.Clamp(2.4f - rain * 0.6f, 0.2f, 1);
        bool hasRiver = river > PlanetAtlas.RiverDischarge;
        float drink = hasRiver ? 0.5f + 0.25f * MathF.Log10(river / PlanetAtlas.RiverDischarge) : lake > 3 ? 0.4f : 0;
        float harbour = sea is > 8 and < 70 ? 0.25f + (river > 2 * PlanetAtlas.RiverDischarge ? 0.5f : 0) : 0;
        return fields * ((1 - 2.5f * steepest) * (0.35f + drink) + harbour + (joining ? 0.2f : 0))
            + 0.02f * PlanetNoise.Random(_grid.Column(point), _grid.Row(point), seed);
    }

    private int Tributaries(int point)
    {
        int count = 0;
        for (int d = 0; d < 8; d++)
        {
            int next = _grid.Next(point, d);
            if (surface.IsRiver(next) && surface.Down[next] == point) count++;
        }
        return count;
    }

    /// <summary>
    /// Where a new player starts: a village in mild, gentle land, but not in a swamp. Rather inland and away from cities, as
    /// cliffs around it close the start land (<see cref="RimShape.Start"/>), and the sea leaves them open. Null when there is none.
    /// </summary>
    /// <param name="moisture">The rain and what seeps from rivers and lakes.</param>
    public int? Start(IReadOnlyList<PlanetPlace> places, float[] moisture)
    {
        int[] cities = [.. places.Where(p => p.Kind == PlaceKind.City).Select(p => p.Point)];
        return places.Where(p => p.Kind == PlaceKind.Village)
            .OrderBy(p => MathF.Abs(surface.Temperature[p.Point] - 15) + 4 * MathF.Abs(surface.Rain[p.Point] - 1) + 20 * surface.Slope[p.Point]
                + 20 * MathF.Max(0, moisture[p.Point] - DrySoil) + 40 * SeaAround(p.Point)
                + (cities.Any(c => _grid.Distance(c, p.Point) < RimShape.Start.Nearest + 450) ? 15 : 0))
            .Select(p => (int?)p.Point).FirstOrDefault();
    }

    // The part of what the start land may cover that is sea.
    private float SeaAround(int point)
    {
        const int rings = 4, directions = 24;
        int sea = 0;
        var middle = PlanetStrips.Middle(_grid, point);
        for (int ring = 1; ring <= rings; ring++)
        for (int d = 0; d < directions; d++)
        {
            var (sin, cos) = MathF.SinCos(d * MathF.Tau / directions);
            float far = RimShape.Start.Best * ring / rings;
            if (surface.Sea[_grid.PointAt(middle.X + far * cos, middle.Y + far * sin)]) sea++;
        }
        return sea / (float)(rings * directions);
    }
}
