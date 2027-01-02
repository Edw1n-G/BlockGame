namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// Temperature from latitude and height, wind in belts as on Earth, and rain from the moisture this wind carries inland
/// from the sea. Deserts appear behind mountains and near 30 degrees by themselves; they are only kept from taking too much land.
/// </summary>
internal sealed class Climate(int seed)
{
    /// <summary>Degrees lost per block of height.</summary>
    public const float Lapse = 0.05f;
    /// <summary>Land at least this warm with less rain than this is desert; 1 is the mean rain over all land.</summary>
    public const float DesertWarmth = PlanetClimate.DesertWarmth, DesertRain = PlanetClimate.DesertMoisture;
    /// <summary>Deserts may take this part of the land. Where the wind left more of it dry, all but the driest gets some more rain.</summary>
    public const float MostDesert = 0.14f;
    // Far from the sea much land gets no rain at all. This slow noise, as rain, decides which of it stays desert.
    private const float Stray = 0.15f;
    private const int StrayLength = 5;

    // Wind and moisture change slowly, so a coarse grid does. The numbers below belong to its 64 blocks per point.
    private const int CoarseSize = 256;
    private const int Rounds = 260, FirstCounted = 160;

    /// <summary>Degrees at sea level; the middle of the map is the equator.</summary>
    public static float AtSeaLevel(float latitude)
    {
        float part = latitude / 90;
        return 28 - 42 * part * part;
    }

    public (float[] Temperature, float[] Rain) Calculate(PlanetGrid grid, float[] height, bool[] sea, CancellationToken cancel)
    {
        var coarse = new PlanetGrid(Math.Min(CoarseSize, grid.Size), grid.Period);
        var (ground, water) = Shrink(grid, coarse, height, sea);
        var (windX, windZ) = Wind(coarse, ground);
        var temperatureThere = new float[coarse.Count];
        coarse.ForEach(p => temperatureThere[p] = Temperature(coarse, p, ground[p]));
        var rainThere = RainOf(coarse, ground, water, windX, windZ, temperatureThere, cancel);

        float perPoint = coarse.Size / (float)grid.Size;
        var temperature = new float[grid.Count];
        var rain = new float[grid.Count];
        grid.ForEach(p =>
        {
            temperature[p] = Temperature(grid, p, MathF.Max(0, height[p]));
            rain[p] = coarse.Between(rainThere, (grid.Column(p) + 0.5f) * perPoint - 0.5f, (grid.Row(p) + 0.5f) * perPoint - 0.5f);
        });
        LimitDeserts(grid, temperature, rain, sea);
        return (temperature, rain);
    }

    private float Temperature(PlanetGrid grid, int p, float height) => AtSeaLevel(grid.Latitude(grid.Row(p))) - Lapse * height
        + 2.5f * PlanetNoise.Fractal(grid.Column(p) / (float)grid.Size, grid.Row(p) / (float)grid.Size, 8, 3, seed + 720);

    // The mean height and the part of water around every coarse point.
    private static (float[] Ground, float[] Water) Shrink(PlanetGrid grid, PlanetGrid coarse, float[] height, bool[] sea)
    {
        int each = grid.Size / coarse.Size;
        var ground = new float[coarse.Count];
        var water = new float[coarse.Count];
        coarse.ForEach(p =>
        {
            for (int row = 0; row < each; row++)
            for (int column = 0; column < each; column++)
            {
                int from = grid.At(coarse.Column(p) * each + column, coarse.Row(p) * each + row);
                ground[p] += MathF.Max(0, height[from]) / (each * each);
                if (sea[from]) water[p] += 1f / (each * each);
            }
        });
        return (ground, water);
    }

    /// <summary>The wind over a finished planet, to the east and south; about 1 is a fresh one.</summary>
    public (PlanetGrid Grid, float[] X, float[] Z) WindOver(PlanetAtlas atlas)
    {
        var coarse = new PlanetGrid(Math.Min(CoarseSize, atlas.Grid.Size), atlas.Grid.Period);
        var ground = new float[coarse.Count];
        coarse.ForEach(p =>
        {
            var (x, z) = coarse.Block(p);
            // As when the planet was made; high land that wide turns no wind aside.
            ground[p] = MathF.Max(0, atlas.Unlifted(x, z));
        });
        var (windX, windZ) = Wind(coarse, ground);
        return (coarse, windX, windZ);
    }

    // From the east in the tropics, from the west in the middle, from the east at the cold belt; mountains turn it aside.
    private (float[] X, float[] Z) Wind(PlanetGrid coarse, float[] ground)
    {
        var x = new float[coarse.Count];
        var z = new float[coarse.Count];
        coarse.ForEach(p =>
        {
            float u = (coarse.Column(p) + 0.5f) / coarse.Size, v = (coarse.Row(p) + 0.5f) / coarse.Size;
            float latitude = coarse.Latitude(coarse.Row(p)), belt = MathF.Sin(6 * latitude * MathF.PI / 180);
            float east = -belt - 0.35f * MathF.Cos(latitude * MathF.PI / 180) + 0.55f * PlanetNoise.Fractal(u, v, 4, 2, seed + 700);
            float south = (v < 0.5f ? -1 : 1) * 0.45f * belt + 0.55f * PlanetNoise.Fractal(u, v, 4, 2, seed + 710);
            float slopeX = (ground[coarse.Next(p, 0)] - ground[coarse.Next(p, 4)]) / (2 * coarse.Spacing);
            float slopeZ = (ground[coarse.Next(p, 2)] - ground[coarse.Next(p, 6)]) / (2 * coarse.Spacing);
            float uphill = MathF.Max(0, east * slopeX + south * slopeZ);
            (x[p], z[p]) = (east - 2 * slopeX * uphill, south - 2 * slopeZ * uphill);
        });
        return (x, z);
    }

    private static float[] RainOf(PlanetGrid coarse, float[] ground, float[] water, float[] windX, float[] windZ, float[] temperature, CancellationToken cancel)
    {
        var broad = Blurred(coarse, ground, 6);
        float[] moisture = new float[coarse.Count], next = new float[coarse.Count], rain = new float[coarse.Count];
        for (int round = 0; round < Rounds; round++)
        {
            cancel.ThrowIfCancellationRequested();
            bool counted = round >= FirstCounted;
            float[] from = moisture, to = next;
            coarse.ForEach(p =>
            {
                float column = coarse.Column(p), row = coarse.Row(p), latitude = coarse.Latitude(row);
                float arriving = coarse.Between(from, column - windX[p] * 1.4f, row - windZ[p] * 1.4f);
                float climb = MathF.Max(0, broad[p] - coarse.Between(broad, column - windX[p] * 3, row - windZ[p] * 3));
                // Rising air at the equator and near 54 degrees rains out, sinking air near 28 does not.
                float belt = 0.55f + 1.1f * Bell(latitude, 0, 160) - 0.42f * Bell(latitude, 28, 110) + 0.45f * Bell(latitude, 54, 180);
                float warmth = Math.Clamp((temperature[p] + 12) / 38, 0.05f, 1);
                float falls = arriving * (0.014f * belt + 0.0045f * climb) + MathF.Max(0, arriving - 0.25f - 1.1f * warmth) * 0.5f;
                falls = MathF.Min(falls, arriving * 0.6f);
                // The sea gives moisture, and so do plants: most of the rain over land rises again, or no place far inland would get any.
                to[p] = arriving - falls + water[p] * 0.05f * warmth * MathF.Max(0, 1.3f - arriving) + (1 - water[p]) * falls * 0.7f;
                if (counted) rain[p] += falls;
            });
            (moisture, next) = (next, moisture);
            if (round % 2 == 0) (moisture, next) = (Mixed(coarse, moisture, next), moisture); // Sideways, against streaks.
        }
        float mean = 0, land = 0;
        for (int p = 0; p < rain.Length; p++)
            if (water[p] < 0.5f) (mean, land) = (mean + rain[p], land + 1);
        mean = MathF.Max(1e-6f, mean / MathF.Max(1, land));
        for (int p = 0; p < rain.Length; p++) rain[p] /= mean;
        return rain;
    }

    private static float Bell(float at, float middle, float width) => MathF.Exp(-(at - middle) * (at - middle) / width);

    private static float[] Mixed(PlanetGrid coarse, float[] from, float[] to)
    {
        coarse.ForEach(p => to[p] = 0.6f * from[p] + 0.1f * (from[coarse.Next(p, 0)] + from[coarse.Next(p, 2)] + from[coarse.Next(p, 4)] + from[coarse.Next(p, 6)]));
        return to;
    }

    private static float[] Blurred(PlanetGrid coarse, float[] values, int times)
    {
        for (int i = 0; i < times; i++)
        {
            float[] from = values, to = new float[coarse.Count];
            coarse.ForEach(p =>
            {
                float sum = from[p];
                for (int d = 0; d < 8; d++) sum += from[coarse.Next(p, d)];
                to[p] = sum / 9;
            });
            values = to;
        }
        return values;
    }

    private void LimitDeserts(PlanetGrid grid, float[] temperature, float[] rain, bool[] sea)
    {
        var dry = new List<float>();
        int land = 0;
        for (int p = 0; p < rain.Length; p++)
        {
            if (sea[p]) continue;
            land++;
            if (temperature[p] > DesertWarmth && rain[p] < DesertRain) dry.Add(Wetness(p));
        }
        int allowed = (int)(land * MostDesert);
        if (dry.Count <= allowed) return;
        dry.Sort();
        // Nothing is given to the driest place and little to most of the desert, but just enough to the first place beyond the limit.
        float driest = dry[0], range = MathF.Max(1e-6f, dry[allowed] - driest);
        grid.ForEach(p =>
        {
            float part = Math.Clamp((Wetness(p) - driest) / range, 0, 1);
            rain[p] = MathF.Max(rain[p], (DesertRain + 0.02f) * part * part * part);
        });

        float Wetness(int p) => rain[p] + Stray * PlanetNoise.Fractal(grid.Column(p) / (float)grid.Size, grid.Row(p) / (float)grid.Size, StrayLength, 4, seed + 730);
    }
}
