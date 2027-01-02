namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>What the calculation of a planet is doing; each has a text on the loading screen.</summary>
public enum PlanetStage { Continents, Mountains, Rivers, Climate, Places, Roads }

/// <summary>How far the calculation is.</summary>
/// <param name="Done">0..1.</param>
/// <param name="Picture">A new picture of the planet so far, or null.</param>
public sealed record PlanetProgress(PlanetStage Stage, float Done, PlanetPicture? Picture);

/// <summary>
/// Calculates a <see cref="PlanetAtlas"/>. Every step uses the ones before: coasts and plates, rising mountains that
/// rivers cut down, wind and rain over them, the rivers again with that rain, then places and roads. The ground starts on
/// a coarse grid that is refined twice, because large valleys need long to form and small ones do not.
/// </summary>
/// <param name="size">Points along one side of the finished map.</param>
/// <param name="period">Blocks around the planet.</param>
public sealed class PlanetBuilder(int seed, int size = PlanetBuilder.DefaultSize, int period = PlanetBuilder.DefaultPeriod)
{
    public const int DefaultSize = 1024, DefaultPeriod = 16_384;
    /// <summary>Land stands at least this far above the sea, and the sea floor as far below.</summary>
    internal const float LowestLand = 0.5f;
    private const int CoarseSteps = 120, MiddleSteps = 30, FineSteps = 11, StepsBeforeBumps = 8;

    // Share of the time that is over after each part, measured at the default size.
    private const float CoarseDone = 0.1f, MiddleDone = 0.24f, FirstClimateDone = 0.3f, FineDone = 0.68f, SecondClimateDone = 0.75f, WaterDone = 0.8f, PlacesDone = 0.88f;

    /// <summary>Takes some seconds. The result went through <see cref="PlanetFile"/>, so it is the same as when it is read from there.</summary>
    /// <param name="report">Called on this thread now and then.</param>
    /// <param name="file">Gets the contents of the file, too.</param>
    public PlanetAtlas Build(Action<PlanetProgress>? report = null, Action<byte[]>? file = null, CancellationToken cancel = default)
    {
        var landform = new Landform(seed);
        var climate = new Climate(seed);

        var grid = new PlanetGrid(size / 4, period);
        var above = landform.AboveCoast(grid);
        var (uplift, _) = landform.Rise(grid, above);
        var sea = SeaOf(above);
        SeaSteps? seas = null;
        var height = new float[grid.Count];
        for (int p = 0; p < height.Length; p++) height[p] = sea[p] ? Landform.SeaDepth(above[p]) : 2 + above[p] * 30;
        Report(PlanetStage.Continents, 0.01f, height);
        Erode(CoarseSteps, 2.5f, null, PlanetStage.Mountains, 0.01f, CoarseDone);

        Refine();
        Erode(MiddleSteps, 1.5f, null, PlanetStage.Mountains, CoarseDone, MiddleDone);
        var (temperature, rain) = climate.Calculate(grid, height, sea, cancel);
        Report(PlanetStage.Climate, FirstClimateDone, height);

        rain = Finer(grid, rain);
        Refine();
        seas = new SeaSteps(grid, seed, sea, uplift);
        (sea, var allSeas) = (seas.Sea, sea);
        grid.ForEach(p => height[p] = sea[p] ? seas.Bottom(p, above[p])
            // What was a strait is low land now.
            : seas.Lift[p] + (allSeas[p] ? 3 + 30 * MathF.Min(0.1f, -above[p]) : height[p]));
        float bumpsAt = FirstClimateDone + (FineDone - FirstClimateDone) * StepsBeforeBumps / FineSteps;
        Erode(StepsBeforeBumps, 0.8f, rain, PlanetStage.Rivers, FirstClimateDone, bumpsAt);
        grid.ForEach(p => { if (!sea[p]) height[p] = MathF.Max(LowestAt(p), height[p] + landform.Bumps(grid, p, height[p] - seas.Lift[p])); });
        Erode(FineSteps - StepsBeforeBumps, 0.8f, rain, PlanetStage.Rivers, bumpsAt, FineDone);
        (temperature, rain) = climate.Calculate(grid, height, sea, cancel);
        Report(PlanetStage.Climate, SecondClimateDone, height, temperature, rain);

        var water = new Drainage(grid, sea, height, seas.Level);
        water.Route();
        seas.Open(water, height);
        // From here on the higher seas are lakes.
        grid.ForEach(p => sea[p] = seas.SeaOf(p) == 1);
        water = new Drainage(grid, sea, height);
        water.Route();
        // A deeper outlet may drain a lake on its way, which then is no longer on a step.
        for (int round = 0; round < 3 && seas.LowerLakes(water, height); round++) water.Route();
        water.Collect(rain);
        var slope = new float[grid.Count];
        grid.ForEach(p => slope[p] = PlanetAtlas.SlopeOf(grid, height, p));
        var surface = new PlanetSurface(grid, sea, height, water.Level, water.Discharge, water.Down, slope, temperature, rain);
        var (_, border) = landform.Rise(grid, above);
        var wonders = new Wonders(surface, border, seed);
        var wonderPlaces = wonders.Choose();
        (var magic, rain) = wonders.Shape(wonderPlaces);
        var moisture = GroundWater.Calculate(surface, rain);
        Report(PlanetStage.Rivers, WaterDone, height, temperature, moisture, water.Discharge);

        cancel.ThrowIfCancellationRequested();
        var settlements = new Settlements(surface, seed);
        var places = settlements.Choose();
        int? start = settlements.Start(places, moisture);
        PlanetPlace[] known = [.. places, .. wonderPlaces];
        RimLine?[] rims = [RimOf(RimShape.Start), RimOf(RimShape.Far)];
        RimLine? RimOf(RimShape shape) => start is { } middle ? RimLine.Choose(surface, known, middle, shape) : null;
        var closed = new bool[grid.Count];
        grid.ForEach(p => closed[p] = grid.Block(p) is var (x, z) && rims.Any(rim => rim?.Closes(x, z) == true));
        places.RemoveAll(p => closed[p.Point]);
        Report(PlanetStage.Places, PlacesDone, null);
        var roads = new Roads(surface, closed);
        var ways = roads.Connect(places, cancel);
        ways.AddRange(roads.JoinVillages(places, ways, start, cancel));
        var (outposts, trails) = roads.CrossMountains(places, ways, cancel);
        places.AddRange(outposts);
        places.AddRange(wonderPlaces);
        ways.AddRange(trails);

        var level = new float[grid.Count];
        var down = new byte[grid.Count];
        grid.ForEach(p =>
        {
            // The level is tilted a little for the water to find its way, which is not worth a lake.
            level[p] = sea[p] ? 0 : surface.IsLake(p) ? water.Level[p] : height[p];
            down[p] = PlanetFields.NoWay;
            if (sea[p]) return;
            for (byte d = 0; d < 8; d++)
                if (grid.Next(p, d) == water.Down[p]) down[p] = d;
        });
        // Last, as all that was decided before also fits the gentler land.
        if (rims[0] is { } around) StartLand.Sink(surface, around, height, level);
        var contents = new MemoryStream();
        PlanetFile.Write(contents, grid, seed, new PlanetFields(height, level, temperature, rain, moisture, magic, water.Discharge, down), places, ways, start, rims);
        file?.Invoke(contents.ToArray());
        contents.Position = 0;
        var atlas = PlanetFile.Read(contents, seed, size, period)!;
        report?.Invoke(new PlanetProgress(PlanetStage.Roads, 1, PlanetPicture.Of(atlas)));
        return atlas;

        void Erode(int steps, float time, float[]? rainThere, PlanetStage stage, float from, float to)
        {
            var drainage = new Drainage(grid, sea, height, seas?.Level);
            int lastReport = 0;
            for (int i = 1; i <= steps; i++)
            {
                cancel.ThrowIfCancellationRequested();
                drainage.Erode(time, uplift, rainThere);
                // A dozen pictures per part are enough to see it grow.
                bool picture = i * 12 / steps != lastReport;
                lastReport = i * 12 / steps;
                if (picture || i == steps) Report(stage, from + (to - from) * i / steps, drainage.Height);
            }
            height = drainage.Height;
            grid.ForEach(p => { if (!sea[p]) height[p] = MathF.Max(LowestAt(p), height[p]); });
        }

        float LowestAt(int point) => LowestLand + (seas?.Floor[point] ?? 0);

        void Refine()
        {
            (height, uplift) = (Finer(grid, height), Finer(grid, uplift));
            grid = new PlanetGrid(grid.Size * 2, period);
            above = landform.AboveCoast(grid);
            sea = SeaOf(above);
            // The coast is drawn anew, sharper: what is land now must stand above the water.
            for (int p = 0; p < height.Length; p++) height[p] = sea[p] ? Landform.SeaDepth(above[p]) : MathF.Max(LowestLand, height[p]);
        }

        void Report(PlanetStage stage, float done, float[]? ground, float[]? warmth = null, float[]? wet = null, float[]? discharge = null) =>
            report?.Invoke(new PlanetProgress(stage, done, ground == null ? null : PlanetPicture.Of(grid, ground, sea, warmth, wet, discharge)));
    }

    private static bool[] SeaOf(float[] aboveCoast) => Array.ConvertAll(aboveCoast, above => above < 0);

    // The same values on a grid with twice as many points along each side.
    private static float[] Finer(PlanetGrid grid, float[] values)
    {
        var finer = new PlanetGrid(grid.Size * 2, grid.Period);
        var result = new float[finer.Count];
        finer.ForEach(p =>
        {
            int column = finer.Column(p), row = finer.Row(p), x = column / 2, z = row / 2, x1 = x + (column & 1), z1 = z + (row & 1);
            result[p] = 0.25f * (values[grid.At(x, z)] + values[grid.At(x1, z)] + values[grid.At(x, z1)] + values[grid.At(x1, z1)]);
        });
        return result;
    }
}
