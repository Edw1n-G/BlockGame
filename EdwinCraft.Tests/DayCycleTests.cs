using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Diagnostics;

namespace EdwinCraft.Tests;

public class DayCycleTests
{
    [Fact]
    public void NoonIsFullyLitAndMidnightIsDark()
    {
        Assert.Equal(1f, DayCycle.Light(0.5f), 3);
        Assert.Equal(DayCycle.NightLight, DayCycle.Light(0f), 3);
        Assert.Equal(DayCycle.DaySky, DayCycle.SkyColor(0.5f));
        Assert.Equal(DayCycle.NightSky, DayCycle.SkyColor(0f));
        Assert.True(DayCycle.Light(DayCycle.StartTime) > 0.9f);
    }

    [Fact]
    public void SunsetIsTintedAndLightChangesMonotonicallyFromMidnightToNoon()
    {
        Assert.True(DayCycle.SkyColor(0.75f).X > DayCycle.SkyColor(0.5f).X);
        float previous = DayCycle.Light(0);
        for (float t = 0.01f; t <= 0.5f; t += 0.01f)
        {
            float light = DayCycle.Light(t);
            Assert.True(light >= previous - 1e-5f);
            previous = light;
        }
        Assert.Equal(DayCycle.Light(0.3f), DayCycle.Light(0.7f), 3);
    }

    [Fact]
    public void TimeAdvancesWrapsAndFormatsAsAClock()
    {
        Assert.Equal(0.6f, DayCycle.Advance(0.5f, 60, 600), 4);
        Assert.Equal(0.1f, DayCycle.Advance(0.9f, 120, 600), 4);
        Assert.Equal(0.4f, DayCycle.Advance(0.4f, 10, 0), 4);
        Assert.Equal("12:00", DayCycle.Clock(0.5f));
        Assert.Equal("06:00", DayCycle.Clock(1.25f));
    }

    [Fact]
    public void DayNightIsOnByDefaultClonedAndOffForFrameBenchmarks()
    {
        Assert.True(new GameSettings().DayNight);
        Assert.False(new GameSettings { DayNight = false }.Clone().DayNight);
        Assert.Equal(120f, new GameSettings { DayLengthSeconds = 120 }.Clone().DayLengthSeconds);
        Assert.False(FrameBenchmarkOptions.Parse(["--benchmark", "--render-distance", "12"]).Settings().DayNight);
    }
}
