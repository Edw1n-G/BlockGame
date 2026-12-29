using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Graphics;

namespace EdwinCraft.Tests;

/// <summary>Where grass stands high on a planet, and on which blocks.</summary>
public sealed class PlanetMeadowsTests(PlanetGroundTests.Planet planet) : IClassFixture<PlanetGroundTests.Planet>
{
    [Fact]
    public void GrassIsHighWhereItIsMoistAndShortWhereItIsDryOrLivedIn()
    {
        var atlas = planet.Atlas;
        var growth = new PlanetMeadows(atlas).Growth.ToArray();
        Assert.Equal(atlas.Grid.Count, growth.Length);
        var mild = Enumerable.Range(0, growth.Length).Where(p => !atlas.IsSea(p) && atlas.TemperatureAt(p) > 8 && atlas.SlopeAt(p) < 0.3f).ToArray();
        double Mean(Func<int, bool> of) => mild.Where(of).Average(p => (double)growth[p]);
        Assert.True(Mean(p => atlas.MoistureAt(p) > 1) > 200);
        Assert.True(Mean(p => atlas.MoistureAt(p) < 0.4f) < 30);
        Assert.All(Enumerable.Range(0, growth.Length).Where(p => atlas.TemperatureAt(p) < -5), p => Assert.Equal(0, growth[p]));
        Assert.All(atlas.Places.Where(p => p.Kind is PlaceKind.City or PlaceKind.Village), p => Assert.True(growth[p.Point] <= 64));
    }

    [Fact]
    public void BlockFilesSayWhereBladesStand()
    {
        var registry = new BlockRegistry();
        registry.InitializeHeadless();
        var tops = registry.GrassTops();
        Assert.InRange(tops.Count, 3, GrassRenderer.MostTops);
        ushort Top(string name) => registry.TryGetBlockId(name, out ushort id) ? (ushort)registry.Get(id, BlockDefinitionLoader.Top) : ushort.MaxValue;
        var grass = Assert.Single(tops, t => t.Layer == Top("core:grass"));
        Assert.True(grass.Tinted && grass.High > 1);
        Assert.False(Assert.Single(tops, t => t.Layer == Top("core:dry_grass")).Tinted);
        Assert.DoesNotContain(tops, t => t.Layer == Top("core:stone"));
        Assert.Equal(GrassRenderer.MostTops, GrassRenderer.Tops(tops).Length);
        Assert.Equal(-1, GrassRenderer.Tops([])[0].X);
    }
}
