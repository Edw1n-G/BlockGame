using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Content;

namespace EdwinCraft.Tests;

/// <summary>Fronts, rain, storms and haze of a planet, on a coarse map.</summary>
public sealed class PlanetWeatherTests(PlanetClimateTests.Planet planet) : IClassFixture<PlanetClimateTests.Planet>
{
    private const double Start = 5000;
    private readonly PlanetAtlas _atlas = planet.Atlas;
    private readonly PlanetWeather _weather = new(planet.Atlas);

    private IEnumerable<(int Point, int X, int Z)> Places => Enumerable.Range(0, _atlas.Grid.Count / 61).Select(i => i * 61)
        .Select(p => (p, _atlas.Grid.Block(p).X, _atlas.Grid.Block(p).Z));

    [Fact]
    public void ItRainsOftenOnWetLandAndRarelyOnDryLandButNeverEverywhere()
    {
        int wet = 0, wetRain = 0, dry = 0, dryRain = 0;
        for (double t = Start; t < Start + 40_000; t += 800)
        {
            int raining = 0, all = 0;
            foreach (var (point, x, z) in Places)
            {
                bool rains = _weather.At(x, z, t).Rain > 0.25f;
                all++;
                if (rains) raining++;
                if (_atlas.RainAt(point) > 0.9f) { wet++; if (rains) wetRain++; }
                if (_atlas.RainAt(point) < 0.3f) { dry++; if (rains) dryRain++; }
            }
            Assert.InRange(raining / (float)all, 0.02f, 0.4f);
        }
        Assert.InRange(wetRain / (float)wet, 0.08f, 0.35f);
        Assert.True(dryRain / (float)dry < 0.6f * wetRain / wet, $"dry {dryRain / (float)dry:P1}, wet {wetRain / (float)wet:P1}");
    }

    [Fact]
    public void TheSkyChangesSlowlyAndTheSameWayForEveryone()
    {
        var other = new PlanetWeather(_atlas);
        other.At(0, 0, 99_999); // Whatever was asked before.
        foreach (var (_, x, z) in Places)
            for (double t = Start; t < Start + 3000; t += 300)
            {
                var sky = _weather.At(x, z, t);
                Assert.Equal(sky, other.At(x, z, t));
                Assert.True(Math.Abs(sky.Rain - _weather.At(x, z, t + 1).Rain) < 0.1f);
                Assert.InRange(sky.Cover, 0, 1);
                Assert.True(sky.Rain <= 0.3f || sky.Cover > 0.7f, "Rain falls from a clear sky.");
            }
    }

    [Fact]
    public void FrontsMoveWithTheWind()
    {
        var before = _weather.FrontsAt(Start).ToArray();
        var after = _weather.FrontsAt(Start + 60).ToArray();
        int with = 0, same = 0;
        for (int i = 0; i < before.Length; i++)
        {
            if (before[i].Number != after[i].Number) continue;
            same++;
            var way = after[i].Place - before[i].Place;
            Assert.InRange(way.Length(), 30, 60 * PlanetWeather.FastestWind);
            var place = before[i].Place;
            if (Vector2.Dot(Vector2.Normalize(way), Vector2.Normalize(_weather.WindAt(place.X, place.Y))) > 0.7f) with++;
        }
        Assert.True(with > 0.9 * same);
    }

    [Fact]
    public void AForecastComesTrue()
    {
        int told = 0;
        foreach (var (_, x, z) in Places)
        {
            if (_weather.Next(x, z, Start, 600) is not { } next) continue;
            told++;
            Assert.InRange(next.Seconds, 1, 600);
            Assert.True(_weather.At(x, z, Start + next.Seconds).Rain >= 0.25f);
            Assert.Equal(1, next.From.Length(), 3);
        }
        Assert.True(told > 5, $"{told} places expect rain.");
    }

    [Fact]
    public void TheMapShowsTheSkyOfEveryPlace()
    {
        var map = new uint[PlanetWeather.MapSize * PlanetWeather.MapSize];
        _weather.Paint(Start, map);
        float spacing = _weather.Period / PlanetWeather.MapSize;
        for (int point = 0; point < map.Length; point += 7)
        {
            float x = (point % PlanetWeather.MapSize + 0.5f) * spacing - _weather.Period / 2, z = (point / PlanetWeather.MapSize + 0.5f) * spacing - _weather.Period / 2;
            var sky = _weather.At(x, z, Start);
            Assert.Equal(sky.Cover, (map[point] & 255) / 255f, 0.01f);
            Assert.Equal(sky.Rain, (map[point] >> 8 & 255) / 255f, 0.01f);
            Assert.Equal(_weather.WindAt(x, z).X, ((map[point] >> 16 & 255) / 255f * 2 - 1) * PlanetWeather.FastestWind, 0.1f);
        }
    }

    [Fact]
    public void LightningStrikesOnlyBelowThunderstorms()
    {
        int strikes = 0;
        foreach (var (_, x, z) in Places.Where((_, i) => i % 8 == 0))
            for (double t = Start; t < Start + 20 * Storm.SlotSeconds; t += Storm.SlotSeconds)
            {
                if (_weather.LastStrike(x, z, t, 1500) is not { } strike) continue;
                strikes++;
                Assert.True(strike.Time <= t && strike.Distance <= 1500);
                var place = new Vector3(x, 0, z) + strike.Direction * strike.Distance;
                Assert.True(_weather.At(place.X, place.Z, strike.Time).Thunder > 0.3f);
            }
        Assert.True(strikes > 10, $"{strikes} strikes.");
    }

    [Fact]
    public void NothingFallsAboveTheClouds()
    {
        var (_, x, z) = Places.First(p => _weather.At(p.X, p.Z, Start).Rain > 0.9f);
        Assert.True(_weather.RainAt(new Vector3(x, 20, z), Start) > 0.9f);
        Assert.Equal(0, _weather.RainAt(new Vector3(x, PlanetWeather.CloudTop, z), Start));
    }

    [Fact]
    public void WithoutAPlanetOrWithWeatherOffNothingIsLocal()
    {
        var settings = new GameSettings { Weather = true };
        var clock = new WorldClock(settings, weatherSeconds: Rain.CycleSeconds - Rain.RainSeconds / 2);
        Assert.Equal(1, new LocalWeather(clock, null).RainAt(Vector3.Zero));
        Assert.Null(new LocalWeather(clock, null).Next(Vector3.Zero, 600));
        var local = new LocalWeather(clock, _weather);
        Assert.NotNull(local.Planet);
        settings.Weather = false;
        Assert.Null(local.Planet);
        Assert.Equal(0, local.RainAt(Vector3.Zero));
    }

    [Fact]
    public void HazeClosesInAtSeaInRainAndInClouds()
    {
        const float farthest = 8192;
        var haze = new PlanetHaze(_atlas);
        var land = Places.MinBy(p => haze.SeaAround(p.X, p.Z));
        var sea = Places.Where(p => haze.GloomAt(new(p.X, 10, p.Z)) == 0).MaxBy(p => haze.SeaAround(p.X, p.Z));
        var fine = new SkyOver(0.2f, 0, 0);
        var storm = new SkyOver(1, 1, 1);
        Assert.Equal(farthest, haze.ViewFrom(new(land.X, 40, land.Z), fine, farthest), 1f);
        Assert.Equal(PlanetHaze.OnSea, haze.ViewFrom(new(sea.X, 10, sea.Z), fine, farthest), 5f);
        Assert.Equal(farthest, haze.ViewFrom(new(sea.X, 300, sea.Z), fine, farthest), 1f);
        Assert.Equal(PlanetHaze.InRain, haze.ViewFrom(new(land.X, 40, land.Z), storm, farthest), 5f);
        Assert.Equal(PlanetHaze.InCloud, haze.ViewFrom(new(land.X, PlanetWeather.CloudBase + 40, land.Z), storm, farthest), 5f);
        var gloomy = Places.Where(p => haze.SeaAround(p.X, p.Z) == 0).MaxBy(p => haze.GloomAt(new(p.X, 20, p.Z)));
        Assert.Equal(PlanetHaze.InGloom, haze.ViewFrom(new(gloomy.X, 20, gloomy.Z), fine, farthest), 5f);
        // A short view stays as it is.
        Assert.Equal(300, haze.ViewFrom(new(sea.X, 10, sea.Z), fine, 300));
        Assert.Equal(0, PlanetHaze.CloudAt(PlanetWeather.CloudTop + 20, storm));
        Assert.Equal(0, PlanetHaze.CloudAt(100, storm));
    }

    [Theory]
    [InlineData(1, 0.2f, "east"), InlineData(-1, 0.2f, "west"), InlineData(0.2f, 1, "south"), InlineData(0.2f, -1, "north")]
    public void ResidentsTellWhereRainComesFrom(float x, float z, string direction)
    {
        var resident = CharacterModel.LoadContent().Values.First(m => m.Npc.Resident);
        var random = new Random(1);
        var lines = Enumerable.Range(0, 200).Select(_ => SmallTalk.Pick(resident, false, false, false, UiText.All.ContainsKey, random, null, new Vector2(x, z))).ToHashSet();
        Assert.Contains($"npc.any.forecast.{direction}.0", lines);
        Assert.Contains($"npc.any.forecast.{direction}.1", lines);
        Assert.DoesNotContain(lines, l => l!.StartsWith("npc.any.forecast") && !l.Contains(direction));
    }
}
