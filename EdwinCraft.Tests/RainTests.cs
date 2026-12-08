using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;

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
            Assert.InRange(d.X, camera.X - Rain.Radius, camera.X + Rain.Radius);
            Assert.InRange(d.Z, camera.Z - Rain.Radius, camera.Z + Rain.Radius);
            Assert.InRange(d.Y, camera.Y - Rain.SpawnHeight, camera.Y + Rain.SpawnHeight);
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
        Assert.True(Rain.IsSnow(new Vector3(0, Rain.SnowLine + 1, 0)));
        Assert.False(Rain.IsSnow(new Vector3(0, Rain.SnowLine, 0)));

        bool Open(int x, int y, int z) => false;
        var high = new Rain(seed: 3);
        var camera = new Vector3(0, Rain.SnowLine + 40, 0);
        high.Update(1 / 60f, camera, 1, Open);
        var before = high.Drops.ToArray();
        Assert.All(before, d => Assert.True(Rain.IsSnow(d)));
        high.Update(0.5f, camera, 0, Open);
        Assert.Equal(before[0].Y - Rain.SnowFallSpeed * 0.5f, high.Drops[0].Y, 3);

        var low = new Rain(seed: 3);
        low.Update(1 / 60f, new Vector3(0, 0, 0), 1, Open);
        float y = low.Drops[0].Y;
        low.Update(0.1f, new Vector3(0, 0, 0), 0, Open);
        Assert.Equal(y - Rain.FallSpeed * 0.1f, low.Drops[0].Y, 3);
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
