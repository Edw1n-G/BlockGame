using System.Numerics;
using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Tests;

/// <summary>The closed cliffs around the start and around the middle lands, on coarse maps.</summary>
public sealed class PlanetRimTests(PlanetTests.Planets planets) : IClassFixture<PlanetTests.Planets>
{
    private const float Outside = RimLine.Half + 20;

    [Theory, InlineData(1), InlineData(7)]
    public void CitiesLieOutsideTheStartLand_AndHiddenWaysLeadOutOfIt(int seed)
    {
        var atlas = planets.BySeed[seed];
        var rim = atlas.Relief.Rims[0];
        Assert.Same(atlas.StartRim, rim.Line);
        Assert.Empty(rim.Line.Gates);
        Assert.All(atlas.Places.Where(p => p.Kind == PlaceKind.City), p => Assert.True(Across(atlas, rim.Line, p.Point) > RimLine.Half));
        Assert.Contains(rim.Ways, w => w.Cave);
        Assert.Contains(rim.Ways, w => !w.Cave);

        var reached = Walk(atlas, rim);
        Assert.All(rim.Ways, w => Assert.True(reached(w.Inner) && reached(w.Outer), w.ToString()));
    }

    [Theory, InlineData(1), InlineData(7)]
    public void WithoutItsHiddenWaysNobodyWalksOut(int seed)
    {
        var atlas = planets.BySeed[seed];
        var open = atlas.Relief.Rims[0];
        // No room anywhere, so none is made.
        var shut = new PlanetRim(atlas.Grid, seed, open.Line, atlas.IsSea, atlas.Height, (_, _) => 0);
        Assert.Empty(shut.Ways);
        var reached = Walk(atlas, shut);
        Assert.All(open.Ways, w => Assert.True(reached(w.Inner) && !reached(w.Outer), w.ToString()));
    }

    // 3, 5 and 10 have cities on headlands, which lead nowhere.
    [Theory, InlineData(1), InlineData(3), InlineData(5), InlineData(7), InlineData(10)]
    public void RoadsCrossTheFarRimOnlyInCities(int seed)
    {
        var atlas = planets.BySeed.TryGetValue(seed, out var known) ? known : new PlanetBuilder(seed, 256).Build();
        var far = atlas.FarRim!;
        Assert.NotEmpty(far.Gates);
        Assert.All(far.Gates, at => Assert.Contains(atlas.Places, p => p.Kind is PlaceKind.City or PlaceKind.Town && PlanetStrips.Middle(atlas.Grid, p.Point) == at));
        Assert.All(atlas.Roads.SelectMany(r => r.Points), p =>
        {
            var (x, z) = atlas.Grid.Block(p);
            Assert.False(atlas.StartRim!.Closes(x, z) || far.Closes(x, z));
        });
        Assert.True(Across(atlas, far, atlas.Start!.Value) < 0);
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

    // Where one comes from inside of a rim by steps of one block up, and down as far as one likes, without swimming.
    private static Func<Vector2, bool> Walk(PlanetAtlas atlas, PlanetRim rim)
    {
        var line = rim.Line;
        int reach = (int)line.Radii.Max() + 150, size = 2 * reach;
        const int shut = int.MaxValue;
        var ground = new int[size * size];
        Parallel.For(0, size, row =>
        {
            for (int column = 0; column < size; column++)
            {
                float x = line.Middle.X + column - reach, z = line.Middle.Y + row - reach;
                float across = line.Across(x, z), height = MathF.Abs(across) < Outside ? atlas.Height(x, z) : 0;
                bool shaped = MathF.Abs(across) < Outside && rim.Shape(x, z, height, out var made) && (height = made.Height) > 0;
                ground[row * size + column] = MathF.Abs(across) >= Outside || !shaped && height <= 0 ? shut : (int)MathF.Floor(height);
            }
        });
        var seen = new bool[size * size];
        var open = new Queue<int>();
        for (int row = 1; row < size - 1; row++)
        for (int column = 1; column < size - 1; column++)
            if (ground[row * size + column] != shut && line.Across(line.Middle.X + column - reach, line.Middle.Y + row - reach) < 2 - Outside)
            {
                seen[row * size + column] = true;
                open.Enqueue(row * size + column);
            }
        while (open.TryDequeue(out int at))
            foreach (int next in new[] { at - 1, at + 1, at - size, at + size })
                if (!seen[next] && ground[next] != shut && ground[next] <= ground[at] + 1)
                {
                    seen[next] = true;
                    open.Enqueue(next);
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
