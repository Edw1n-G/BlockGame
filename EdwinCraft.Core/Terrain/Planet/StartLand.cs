namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// Lowers the land inside the start rim, so that it is gentle and lies deep below the cliffs wherever the start happens to
/// be on the planet. Every height becomes another one in the same order, so water still runs down and lakes stay level.
/// The step this makes at the line lies inside the rock of the rim.
/// </summary>
internal static class StartLand
{
    /// <summary>Where its lowest land lies when no sea reaches into it.</summary>
    private const float Lowest = 5;
    // The lowest blocks keep their shape, or shores would become swamps. What is higher keeps this part of its height.
    private const float Kept = 6, Part = 0.42f;
    // Wide water must stand on a multiple of this (see SeaSteps).
    private const int WaterStep = 8;

    /// <param name="height">The ground of the planet, changed inside the line, and with it <paramref name="level"/>, the surface of the water.</param>
    public static void Sink(PlanetSurface surface, RimLine rim, float[] height, float[] level)
    {
        var grid = surface.Grid;
        var inside = new List<int>();
        for (int p = 0; p < height.Length; p++)
            if (grid.Block(p) is var (x, z) && rim.Across(x, z) < 0) inside.Add(p);
        var land = inside.Where(p => !surface.Sea[p]).ToArray();
        if (land.Length == 0) return;
        bool atSea = land.Length < inside.Count;
        float from = atSea ? 0 : land.Min(p => level[p]), to = atSea ? 0 : Lowest;
        var wide = land.Where(surface.IsLake).GroupBy(p => MathF.Round(level[p])).Where(lake => lake.Count() >= PlanetAtlas.LeastBroad * height.Length / 4)
            .Select(lake => (From: lake.Key, To: MathF.Round(Sunk(lake.Key) / WaterStep) * WaterStep)).OrderBy(lake => lake.From).ToArray();
        foreach (int p in land)
        {
            float depth = level[p] - height[p], now = MathF.Max(PlanetBuilder.LowestLand, AtWater(level[p]));
            (level[p], height[p]) = (now, now - depth);
        }

        float Sunk(float at) => to + MathF.Min(Kept, at - from) + Part * MathF.Max(0, at - from - Kept);

        // Between two wide waters the land goes evenly from the one to the other.
        float AtWater(float at)
        {
            float own = Sunk(at);
            if (wide.Length == 0) return own;
            int above = Array.FindIndex(wide, lake => lake.From >= at);
            if (above <= 0) return own + (above < 0 ? wide[^1] : wide[0]) switch { var lake => lake.To - Sunk(lake.From) };
            var (lower, higher) = (wide[above - 1], wide[above]);
            return float.Lerp(lower.To, higher.To, (own - Sunk(lower.From)) / (Sunk(higher.From) - Sunk(lower.From)));
        }
    }
}
