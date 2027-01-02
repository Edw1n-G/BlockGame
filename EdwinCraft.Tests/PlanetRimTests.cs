using System.Numerics;
using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Tests;

/// <summary>The closed cliffs around the start and around the middle lands, on coarse maps.</summary>
public sealed class PlanetRimTests(PlanetTests.Planets planets) : IClassFixture<PlanetTests.Planets>
{
    private const float Outside = RimLine.Half + 20;

    [Theory, InlineData(1), InlineData(7)]
    public void CitiesLieOutsideTheStartLand_AndOnlyWhoeverJumpsClimbsOutOfIt(int seed)
    {
        var atlas = planets.BySeed[seed];
        var rim = atlas.Relief.Rims[0];
        Assert.Same(atlas.StartRim, rim.Line);
        Assert.Empty(rim.Line.Gates);
        Assert.All(atlas.Places.Where(p => p.Kind == PlaceKind.City), p => Assert.True(Across(atlas, rim.Line, p.Point) > RimLine.Half));
        Assert.NotEmpty(rim.Ways);

        Func<Vector2, bool> walking = Walk(atlas, rim, jumps: false), jumping = Walk(atlas, rim, jumps: true);
        Assert.All(rim.Ways, w => Assert.True(walking(w.Inner) && !walking(w.Outer) && jumping(w.Outer), w.ToString()));
    }

    [Theory, InlineData(1), InlineData(7)]
    public void WithoutItsClimbsNobodyWalksJumpsOrSwimsOut(int seed)
    {
        var atlas = planets.BySeed[seed];
        var open = atlas.Relief.Rims[0];
        // No room anywhere, so none is made.
        var shut = new PlanetRim(atlas.Grid, seed, open.Line, atlas.WaterDepth, atlas.Unlifted, atlas.LiftAt, (_, _) => 0);
        Assert.Empty(shut.Ways);
        var reached = Walk(atlas, shut, jumps: true);
        Assert.All(open.Ways, w => Assert.True(reached(w.Inner) && !reached(w.Outer), w.ToString()));
    }

    [Theory, InlineData(1), InlineData(3), InlineData(5), InlineData(7), InlineData(10)]
    public void RoadsCrossTheFarRimOnlyInCanyonsBehindCities(int seed)
    {
        var atlas = planets.BySeed.TryGetValue(seed, out var known) ? known : new PlanetBuilder(seed, 256).Build();
        var far = atlas.FarRim!;
        int start = atlas.Start!.Value;
        Assert.NotEmpty(far.Gates);
        Assert.All(far.Gates, gate =>
        {
            Assert.Contains(atlas.Places, p => p.Kind is PlaceKind.City or PlaceKind.Town && p.Point == gate.City);
            // The whole city lies on the near side.
            Assert.True(Across(atlas, far, gate.City) < -RimLine.Half);
            Assert.InRange(Vector2.Distance(PlanetStrips.Middle(atlas.Grid, start) + PlanetStrips.Way(atlas.Grid, start, gate.City), gate.At), RimLine.Half, 400);
            Assert.False(far.Closes(gate.At.X, gate.At.Y));
        });
        Assert.All(atlas.Roads.SelectMany(r => r.Points), p =>
        {
            var (x, z) = atlas.Grid.Block(p);
            Assert.False(atlas.StartRim!.Closes(x, z) || far.Closes(x, z));
        });
        Assert.True(Across(atlas, far, atlas.Start!.Value) < 0);
    }

    [Theory, InlineData(1), InlineData(7)]
    public void ARimHasNoEnd_NotEvenInTheSea(int seed)
    {
        var atlas = planets.BySeed[seed];
        bool overSea = false;
        foreach (var rim in atlas.Relief.Rims)
            for (float angle = 0; angle < MathF.Tau; angle += 0.004f)
            {
                var at = rim.Line.Middle + rim.Line.Radius(angle, out _) * new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                if (rim.Line.FromGate(at.X, at.Y) < 60) continue;
                float height = atlas.Height(at.X, at.Y), water = height + atlas.WaterDepth(at.X, at.Y);
                Assert.True(rim.Shape(at.X, at.Y, atlas.Unlifted(at.X, at.Y), out var made));
                // Climbs lie lower, and so does the foot of a cliff that hangs over.
                if (rim.Line.Shape.AtCities) Assert.True(made.Height > water - atlas.LiftAt(at.X, at.Y) + PlanetAtlas.MiddleLift + 20, $"{at} {made.Height} {water}");
                overSea |= atlas.Unlifted(at.X, at.Y) < 0;
            }
        Assert.True(overSea);
    }

    [Theory, InlineData(1), InlineData(7)]
    public void TheMiddleLandsLieAsHighAsTheStartRim_AndTheFarOnesLowAgain(int seed)
    {
        var atlas = planets.BySeed[seed];
        for (int point = 0; point < atlas.Grid.Count; point++)
        {
            float fromStart = Across(atlas, atlas.StartRim!, point), toFar = Across(atlas, atlas.FarRim!, point);
            if (MathF.Abs(fromStart) < RimLine.Half || MathF.Abs(toFar) < RimLine.Half || atlas.Grid.Block(point) is var (x, z) && atlas.FarRim!.Ramp(x, z, 0) != null) continue;
            bool middle = fromStart > 0 && toFar < 0;
            Assert.Equal(middle, atlas.IsLifted(point));
            Assert.Equal(middle ? PlanetAtlas.MiddleLift : 0, atlas.LiftAt(x, z));
            // The water comes along, so the ocean of the middle lands is a lake high above the other one.
            if (atlas.IsEnd(point)) Assert.Equal((!middle, middle ? PlanetAtlas.MiddleLift : 0), (atlas.IsSea(point), atlas.LevelAt(point)));
        }
        // The cliff around the start land ends on the height of the land behind.
        var rim = atlas.Relief.Rims[0];
        var around = Enumerable.Range(0, 360).Select(i => i * MathF.Tau / 360).Select(angle =>
        {
            var (sin, cos) = MathF.SinCos(angle);
            Vector2 At(float across) => rim.Line.Middle + (rim.Line.Radius(angle, out _) + across) * new Vector2(cos, sin);
            float Ground(Vector2 at) => atlas.Relief.At(at.X, at.Y, atlas.Unlifted(at.X, at.Y)).Height;
            return (Inside: Ground(At(-100)), Top: Ground(At(20)), Outside: Ground(At(100)));
        }).ToArray();
        Assert.InRange(around.Average(a => a.Top - a.Inside), 90, 190);
        Assert.InRange(around.Average(a => a.Top - a.Outside), -25, 25);
    }

    [Theory, InlineData(1), InlineData(7)]
    public void TheCliffAroundTheStartHangsOverHereAndThere(int seed)
    {
        var atlas = planets.BySeed[seed];
        var line = atlas.StartRim!;
        int over = 0, all = 0;
        for (float angle = 0; angle < MathF.Tau; angle += 0.01f)
        {
            bool hangs = false;
            for (float across = -RimLine.Half - 20; across < -20; across++)
            {
                var at = line.Middle + (line.Radius(angle, out _) + across) * new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                var column = atlas.Relief.At(at.X, at.Y, atlas.Unlifted(at.X, at.Y));
                if (!column.HasArch || column.Deep <= 0) continue;
                hangs = true;
                // One stands below it, and it is thick enough for whoever stands on it.
                Assert.True(column.Low > column.Height + 3 && column.High > column.Low + 3, column.ToString());
            }
            all++;
            if (hangs) over++;
        }
        Assert.InRange(over / (float)all, 0.3f, 0.95f);
    }

    [Theory, InlineData(1), InlineData(7)]
    public void GoingDownThroughAGateTakesNoJump(int seed)
    {
        var atlas = planets.BySeed[seed];
        var far = atlas.FarRim!;
        foreach (var (at, city) in far.Gates)
        {
            var outwards = Vector2.Normalize(PlanetStrips.Way(atlas.Grid, atlas.Start!.Value, city));
            float before = atlas.LiftAt(at.X - 120 * outwards.X, at.Y - 120 * outwards.Y);
            Assert.Equal(PlanetAtlas.MiddleLift, before);
            for (int along = -119; along < 260; along++)
            {
                float lift = atlas.LiftAt(at.X + along * outwards.X, at.Y + along * outwards.Y);
                Assert.InRange(before - lift, -0.01f, 0.5f);
                before = lift;
            }
            Assert.Equal(0, before);
        }
    }

    [Fact]
    public void ItGetsDarkBehindTheFarRim()
    {
        var atlas = planets.BySeed[7];
        var haze = new PlanetHaze(atlas);
        var (x, z) = atlas.Grid.Block(atlas.Start!.Value);
        Assert.Equal(0, haze.GloomAt(new(x, 20, z)));
        var dark = Enumerable.Range(0, atlas.Grid.Count).MaxBy(p => Across(atlas, atlas.FarRim!, p));
        (x, z) = atlas.Grid.Block(dark);
        Assert.Equal(1, haze.GloomAt(new(x, 20, z)), 0.01f);
        Assert.InRange(haze.GloomAt(new(x, 300, z)), 0.3f, 0.9f);
        Assert.Equal(1, atlas.Relief.GloomAt(x, z), 0.01f);
    }

    private static float Across(PlanetAtlas atlas, RimLine line, int point) => atlas.Grid.Block(point) is var (x, z) ? line.Across(x, z) : 0;

    // Where one comes from inside of a rim by steps of one block up, and down as far as one likes, or by swimming, and by jumps over gaps.
    private static Func<Vector2, bool> Walk(PlanetAtlas atlas, PlanetRim rim, bool jumps)
    {
        var line = rim.Line;
        int reach = (int)line.Radii.Max() + 150, size = 2 * reach;
        var ground = new int[size * size];
        Parallel.For(0, size, row =>
        {
            for (int column = 0; column < size; column++)
            {
                float x = line.Middle.X + column - reach, z = line.Middle.Y + row - reach;
                float across = line.Across(x, z), height = atlas.Height(x, z);
                height = MathF.Abs(across) < Outside && rim.Shape(x, z, atlas.Unlifted(x, z), out var made) ? made.Height : height + atlas.WaterDepth(x, z);
                ground[row * size + column] = (int)MathF.Floor(MathF.Max(0, height));
            }
        });
        var seen = new bool[size * size];
        var open = new Queue<int>();
        for (int row = 1; row < size - 1; row++)
        for (int column = 1; column < size - 1; column++)
            if (line.Across(line.Middle.X + column - reach, line.Middle.Y + row - reach) < -Outside)
            {
                seen[row * size + column] = true;
                open.Enqueue(row * size + column);
            }
        while (open.TryDequeue(out int at))
        {
            bool edge = false;
            foreach (int next in new[] { at - 1, at + 1, at - size, at + size })
            {
                if (next < 0 || next >= seen.Length) continue;
                edge |= ground[next] < ground[at] - 1;
                if (ground[next] <= ground[at] + 1) See(next);
            }
            if (!jumps || !edge) continue;
            // So far one comes with a run-up.
            const int reach2 = 19, most = 4;
            for (int row = -most; row <= most; row++)
            for (int column = -most; column <= most; column++)
            {
                if (row * row + column * column is < 4 or > reach2 || at + row * size + column is var landing && (landing < 0 || landing >= seen.Length || seen[landing] || ground[landing] > ground[at])) continue;
                bool free = true;
                for (int i = 1; i < 8 && free; i++) free = ground[at + (int)MathF.Round(row * i / 8f) * size + (int)MathF.Round(column * i / 8f)] <= ground[at];
                if (free) See(landing);
            }
        }
        void See(int place)
        {
            if (seen[place]) return;
            seen[place] = true;
            open.Enqueue(place);
        }

        return place =>
        {
            int x = (int)(place.X - line.Middle.X) + reach, z = (int)(place.Y - line.Middle.Y) + reach;
            for (int row = z - 4; row <= z + 4; row++)
            for (int column = x - 4; column <= x + 4; column++)
                if (seen[row * size + column]) return true;
            return false;
        };
    }
}
