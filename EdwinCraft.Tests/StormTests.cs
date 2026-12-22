using EdwinCraft.Audio;
using EdwinCraft.Core.Common;
using System.Numerics;

namespace EdwinCraft.Tests;

public class StormTests
{
    private static List<LightningStrike> Strikes(double from, double to)
    {
        var strikes = new List<LightningStrike>();
        for (long slot = (long)(from / Storm.SlotSeconds); slot * Storm.SlotSeconds < to; slot++)
            if (Storm.StrikeIn(slot) is { } strike) strikes.Add(strike);
        return strikes;
    }

    [Fact]
    public void EveryOtherShowerBringsLightning_OnlyWhileItRainsHard()
    {
        var first = Strikes(0, Rain.CycleSeconds);
        Assert.InRange(first.Count, 8, 17);
        Assert.All(first, s => Assert.True(Rain.Intensity(s.Time) >= Storm.MinRain));
        Assert.Empty(Strikes(Rain.CycleSeconds + 20, 2 * Rain.CycleSeconds));
        Assert.NotEmpty(Strikes(2 * Rain.CycleSeconds, 3 * Rain.CycleSeconds));
    }

    // Safe for photosensitive players: far below three flashes per second.
    [Fact]
    public void FlashesAreSecondsApart_AndDifferFromEachOther()
    {
        var strikes = Strikes(0, 40 * Rain.CycleSeconds);
        for (int i = 1; i < strikes.Count; i++) Assert.True(strikes[i].Time - strikes[i - 1].Time > 3);
        Assert.All(strikes, s => Assert.InRange(s.Distance, Storm.MinDistance, Storm.MaxDistance));
        Assert.True(strikes.Max(s => s.Distance) - strikes.Min(s => s.Distance) > 250);
        Assert.Equal(4, strikes.Select(s => (int)(s.Angle / (MathF.Tau / 4))).Distinct().Count());
    }

    [Fact]
    public void Latest_IsTheNewestStrikeSoFar_AndThunderFollowsIt()
    {
        var strike = Strikes(0, Rain.CycleSeconds)[3];
        Assert.NotEqual(strike, Storm.Latest(strike.Time - 0.01));
        Assert.Equal(strike, Storm.Latest(strike.Time + 0.01));
        Assert.Equal(strike, Storm.Latest(strike.ThunderTime));
        Assert.InRange(strike.ThunderTime - strike.Time, 0.5, 2.5);
        Assert.Null(Storm.Latest(10));
    }

    [Fact]
    public void Flash_RisesOnce_ThenFades()
    {
        Assert.Equal(0, Storm.Flash(-0.1));
        Assert.Equal(1, Storm.Flash(0.04), 2);
        float last = 1;
        for (double age = 0.05; age < 1; age += 0.01)
        {
            Assert.True(Storm.Flash(age) <= last);
            last = Storm.Flash(age);
        }
        Assert.Equal(0, last);
    }

    [Fact]
    public void Bolt_JoinsItsEnds_AndIsRepeatable()
    {
        Vector3 top = new(10, 200, 5), bottom = new(10, 0, 5);
        var a = new Vector3[18];
        var b = new Vector3[18];
        Storm.Bolt(top, bottom, 7, a);
        Storm.Bolt(top, bottom, 7, b);
        Assert.Equal(a, b);
        Assert.Equal(top, a[0]);
        Assert.Equal(bottom, a[^1]);
        Assert.Contains(a, p => MathF.Abs(p.X - 10) > 3);
        Storm.Bolt(top, bottom, 8, b);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void ThunderSoundIsShipped() =>
        Assert.InRange(SoundLibrary.Load(EdwinCraft.Systems.Thunderstorm.Sound)[0].Seconds, 1, 6);
}
