using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Tests;

public class RainTests
{
    [Fact]
    public void ScheduleIsDryThenFadesInAndOut()
    {
        Assert.Equal(0f, Rain.Intensity(0));
        Assert.Equal(0f, Rain.Intensity(Rain.CycleSeconds - Rain.RainSeconds - 1));
        Assert.InRange(Rain.Intensity(Rain.CycleSeconds - Rain.RainSeconds + 10), 0.4f, 0.6f);
        Assert.Equal(1f, Rain.Intensity(Rain.CycleSeconds - Rain.RainSeconds / 2));
        Assert.Equal(Rain.Intensity(100), Rain.Intensity(100 + Rain.CycleSeconds));
    }

    [Fact]
    public void DropsFallAroundTheCameraAndStopAtSolidBlocks()
    {
        var rain = new Rain(seed: 2);
        var camera = new Vector3(100, 50, -40);
        bool Open(int x, int y, int z) => false;
        for (int i = 0; i < 120; i++) rain.Update(1 / 60f, camera, 1, Open);
        Assert.True(rain.Count > Rain.MaxDrops / 2);
        foreach (var d in rain.Drops)
        {
            Assert.InRange(d.Position.X, camera.X - Rain.Radius, camera.X + Rain.Radius);
            Assert.InRange(d.Position.Z, camera.Z - Rain.Radius, camera.Z + Rain.Radius);
            Assert.InRange(d.Position.Y, camera.Y - Rain.SpawnHeight, camera.Y + Rain.SpawnHeight);
        }

        // A roof right above the camera: drops spawned in or falling into it disappear.
        bool Roof(int x, int y, int z) => y >= 52;
        var covered = new Rain(seed: 2);
        for (int i = 0; i < 120; i++) covered.Update(1 / 60f, camera, 1, Roof);
        Assert.Equal(0, covered.Count);

        rain.Update(1 / 60f, camera, 0, Open);
        rain.Clear();
        Assert.Equal(0, rain.Count);
    }

    [Fact]
    public void AboveTheSnowLineDropsAreSnowAndFallSlowly()
    {
        bool Open(int x, int y, int z) => false;
        var high = new Rain(seed: 3);
        var camera = new Vector3(0, TerrainGenerator.SnowLine + 40, 0);
        high.Update(1 / 60f, camera, 1, Open);
        var before = high.Drops.ToArray();
        Assert.All(before, d => Assert.True(d.Snow));
        high.Update(0.5f, camera, 0, Open);
        Assert.Equal(before[0].Position.Y - Rain.SnowFallSpeed * 0.5f, high.Drops[0].Position.Y, 3);

        var low = new Rain(seed: 3);
        low.Update(1 / 60f, new Vector3(0, 0, 0), 1, Open);
        float y = low.Drops[0].Position.Y;
        low.Update(0.1f, new Vector3(0, 0, 0), 0, Open);
        Assert.Equal(y - Rain.FallSpeed * 0.1f, low.Drops[0].Position.Y, 3);
    }

    [Theory]
    [InlineData(Biome.Meadow, 0f, PrecipitationKind.Rain)]
    [InlineData(Biome.Snowy, 0f, PrecipitationKind.Snow)]
    [InlineData(Biome.Desert, 0f, PrecipitationKind.None)]
    [InlineData(Biome.Forest, TerrainGenerator.SnowLine, PrecipitationKind.Rain)]
    [InlineData(Biome.Forest, TerrainGenerator.SnowLine + 1, PrecipitationKind.Snow)]
    [InlineData(Biome.Desert, TerrainGenerator.SnowLine + 1, PrecipitationKind.Snow)] // the generator puts snow there too
    public void WhatFallsMatchesTheGround(Biome biome, float y, PrecipitationKind expected) =>
        Assert.Equal(expected, Precipitation.At(biome, y));

    [Fact]
    public void AtABiomeBorderEachSideGetsItsOwnWeather()
    {
        var rain = new Rain(seed: 4, kindAt: p => Precipitation.At(p.X < 0 ? Biome.Snowy : p.X < 8 ? Biome.Desert : Biome.Meadow, p.Y));
        for (int i = 0; i < 30; i++) rain.Update(1 / 60f, Vector3.Zero, 1, (_, _, _) => false);
        var drops = rain.Drops.ToArray();
        Assert.Contains(drops, d => d.Snow);
        Assert.Contains(drops, d => !d.Snow);
        // A flake may sway a little over the border, rain falls straight down.
        Assert.All(drops, d => Assert.True(d.Snow ? d.Position.X < 1 : d.Position.X >= 8));
    }

    [Fact]
    public void RainSplashesOnGroundAndWaterAndSnowDoesNot()
    {
        bool Below(int x, int y, int z) => y < 0;
        bool Nothing(int x, int y, int z) => false;
        foreach (bool water in new[] { false, true })
        {
            var rain = new Rain(seed: 5);
            for (int i = 0; i < 90; i++) rain.Update(1 / 60f, new Vector3(0, 2, 0), 1, water ? Nothing : Below, water ? Below : Nothing);
            Assert.InRange(rain.SplashCount, 1, Rain.MaxSplashes);
            Assert.All(rain.Splashes.ToArray(), s => Assert.Equal(0.02f, s.Position.Y, 3));
            Assert.All(rain.Drops.ToArray(), d => Assert.True(d.Position.Y >= 0));
            rain.Update(Rain.SplashSeconds, new Vector3(0, 2, 0), 0, Nothing);
            Assert.Equal(0, rain.SplashCount);
        }

        var snow = new Rain(seed: 5, kindAt: _ => PrecipitationKind.Snow);
        for (int i = 0; i < 600; i++) snow.Update(1 / 60f, new Vector3(0, 2, 0), 1, Below);
        Assert.True(snow.Count > 0);
        Assert.Equal(0, snow.SplashCount);
    }

    [Fact]
    public void WeatherIsOnByDefaultPersistedAndOffForFrameBenchmarks()
    {
        Assert.True(new GameSettings().Weather);
        Assert.False(new GameSettings { Weather = false }.Clone().Weather);
        var target = new GameSettings();
        UserSettings.From(new GameSettings { Weather = false }).ApplyTo(target);
        Assert.False(target.Weather);
        Assert.False(EdwinCraft.Diagnostics.FrameBenchmarkOptions.Parse(["--benchmark", "--render-distance", "12"]).Settings().Weather);
    }
}
