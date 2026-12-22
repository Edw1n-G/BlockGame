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
    public void SunRisesInTheEastIsOverheadAtNoonAndBelowAtMidnight()
    {
        Assert.True(DayCycle.SunDirection(0.5f).Y > 0.9f);
        Assert.True(DayCycle.SunDirection(0f).Y < -0.9f);
        Assert.True(DayCycle.SunDirection(0.3f).X > 0.5f);
        Assert.True(DayCycle.SunDirection(0.7f).X < -0.5f);
        Assert.Equal(1f, DayCycle.SunDirection(0.37f).Length(), 4);
        Assert.Equal(DayCycle.DayZenith, DayCycle.ZenithColor(0.5f));
        Assert.Equal(DayCycle.NightZenith, DayCycle.ZenithColor(0f));
        Assert.Equal(1f, DayCycle.Night(0f), 4);
        Assert.Equal(0f, DayCycle.Night(0.5f), 4);
    }

    [Fact]
    public void SkyInverseViewProjectionMapsTheScreenCenterToTheViewDirection()
    {
        var camera = new EdwinCraft.Player.Camera(new System.Numerics.Vector3(100, 50, -20));
        camera.Rotate(30, -20);
        var view = camera.GetViewMatrix();
        var projection = System.Numerics.Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, 1.5f, 0.1f, 1000f);
        var inverse = EdwinCraft.Graphics.Sky.InverseViewProjection(view, projection);
        var p = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(0, 0, 1, 1), inverse);
        var direction = System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(p.X, p.Y, p.Z) / p.W);
        Assert.True(System.Numerics.Vector3.Dot(direction, camera.Front) > 0.999f);
    }

    [Fact]
    public void SkyGradientIsOnByDefaultClonedAndOffForFrameBenchmarks()
    {
        Assert.True(new GameSettings().SkyGradient);
        Assert.False(new GameSettings { SkyGradient = false }.Clone().SkyGradient);
        Assert.False(FrameBenchmarkOptions.Parse(["--benchmark", "--render-distance", "12"]).Settings().SkyGradient);
    }

    [Fact]
    public void DayNightIsOnByDefaultClonedAndOffForFrameBenchmarks()
    {
        Assert.True(new GameSettings().DayNight);
        Assert.False(new GameSettings { DayNight = false }.Clone().DayNight);
        Assert.Equal(120f, new GameSettings { DayLengthSeconds = 120 }.Clone().DayLengthSeconds);
        Assert.False(FrameBenchmarkOptions.Parse(["--benchmark", "--render-distance", "12"]).Settings().DayNight);
    }

    [Fact]
    public void TheMoonIsFullAtFirst_NewHalfACycleLater_AndRepeats()
    {
        const float day = 600;
        Assert.Equal(0.5f, DayCycle.MoonPhase(0, day));
        Assert.Equal(0.75f, DayCycle.MoonPhase(day * DayCycle.MoonDays / 4, day), 4);
        Assert.Equal(0f, DayCycle.MoonPhase(day * DayCycle.MoonDays / 2, day), 4);
        Assert.Equal(DayCycle.MoonPhase(1234, day), DayCycle.MoonPhase(1234 + 1000.0 * day * DayCycle.MoonDays, day), 3);
        Assert.Equal(0.5f, DayCycle.MoonPhase(1234, 0));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.13f)]
    [InlineData(0.9f)]
    public void TheSkyTurnsWithTheSun(float time)
    {
        // The direction the sun has at midnight, turned by the angle, is where the sun is now.
        var (sin, cos) = MathF.SinCos(DayCycle.SkyAngle(time));
        var midnight = DayCycle.SunDirection(0);
        var turned = new System.Numerics.Vector3(cos * midnight.X - sin * midnight.Y, sin * midnight.X + cos * midnight.Y, midnight.Z);
        Assert.True((turned - DayCycle.SunDirection(time)).Length() < 1e-5f);
    }
}
