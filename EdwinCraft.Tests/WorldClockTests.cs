using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using System.Numerics;

namespace EdwinCraft.Tests;

public class WorldClockTests
{
    [Fact]
    public void TickAdvancesTimeOfDayAndWeather()
    {
        var settings = new GameSettings { DayNight = true, DayLengthSeconds = 100, Weather = true };
        var clock = new WorldClock(settings, 0.25f, 10);
        clock.Tick(10);
        Assert.Equal(0.35f, clock.TimeOfDay, 4);
        Assert.Equal(20, clock.WeatherSeconds);
        Assert.Equal(Rain.Intensity(20), clock.RainIntensity);
    }

    [Fact]
    public void SwitchedOffClocksStandStillOrReadClear()
    {
        var settings = new GameSettings { DayNight = false, Weather = false };
        var clock = new WorldClock(settings, 0.5f, -3);
        clock.Tick(50);
        Assert.Equal(0.5f, clock.TimeOfDay);
        Assert.Equal(50, clock.WeatherSeconds);
        Assert.Equal(0, clock.RainIntensity);
        Assert.Equal(1, clock.Daylight);
    }

    [Fact]
    public void NpcsAreDrawnBetweenTheirLastTwoTicks()
    {
        var model = CharacterModel.Parse("""{ "parts": [ { "name": "body", "shapes": [ { "type": "box", "from": [-0.2, 0, -0.2], "to": [0.2, 1.6, 0.2] } ] } ] }""", "test");
        var npc = new Npc(model, new Vector3(0.5f, 10, 0.5f), (_, _, _) => false, (_, _, _) => false, new Random(1));
        Assert.Equal(npc.Body.Position, npc.DrawPosition(0.5f));
        npc.Update(1 / 60f);
        var before = npc.PreviousPosition;
        var after = npc.Body.Position;
        Assert.NotEqual(before, after); // Falls: nothing is solid.
        Assert.Equal(Vector3.Lerp(before, after, 0.5f), npc.DrawPosition(0.5f));
        Assert.Equal(after, npc.DrawPosition(1));
    }
}
