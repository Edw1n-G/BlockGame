using System.Numerics;
using EdwinCraft.Audio;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Tests;

public class DistantCallsTests
{
    private static readonly ListeningPlace ForestNight = new(Night: true, Rain: 0, Cave: false, Muffled: false, Biome.Forest);
    private static readonly ListeningPlace Cave = new(Night: false, Rain: 0, Cave: true, Muffled: false, Biome.Forest);

    private static List<(string Sound, Vector3 Offset)> Listen(ListeningPlace place, float seconds = 3600, DistantCalls? calls = null)
    {
        calls ??= new DistantCalls(7);
        var heard = new List<(string, Vector3)>();
        for (float t = 0; t < seconds; t += 0.5f) calls.Update(0.5f, place, (sound, offset) => heard.Add((sound, offset)));
        return heard;
    }

    private static string[] Kinds(ListeningPlace place) => Listen(place).Select(c => c.Sound).Distinct().Order().ToArray();

    [Fact]
    public void ForestNightsHaveOwlsAndWolves() => Assert.Equal([DistantCalls.Owl, DistantCalls.Wolf], Kinds(ForestNight));

    [Fact]
    public void CavesDripAndHaveBats_DayAndNight()
    {
        Assert.Equal([DistantCalls.Bat, DistantCalls.Drip], Kinds(Cave));
        Assert.Equal([DistantCalls.Bat, DistantCalls.Drip], Kinds(Cave with { Night = true }));
    }

    [Fact]
    public void OwlsStayOutOfTheSnow_AndDesertsAreSilent()
    {
        Assert.Equal([DistantCalls.Wolf], Kinds(ForestNight with { Biome = Biome.Snowy }));
        Assert.Empty(Listen(ForestNight with { Biome = Biome.Desert }));
    }

    [Fact]
    public void DaysRainAndWaterAreSilent()
    {
        Assert.Empty(Listen(ForestNight with { Night = false }));
        Assert.Empty(Listen(ForestNight with { Rain = 0.8f }));
        Assert.Empty(Listen(ForestNight with { Muffled = true }));
        Assert.Empty(Listen(Cave with { Muffled = true }));
    }

    [Fact]
    public void CallsArePausedApart_AndDoNotPileUp()
    {
        // An hour with pauses of 35 to 110 seconds.
        Assert.InRange(Listen(ForestNight).Count(c => c.Sound == DistantCalls.Owl), 3600 / 110, 3600 / 35 + 1);
        var calls = new DistantCalls(7);
        Listen(ForestNight with { Night = false }, 3600, calls);
        Assert.InRange(Listen(ForestNight, 1, calls).Count, 0, 1);
    }

    [Fact]
    public void WolvesAreFarAway() =>
        Assert.All(Listen(ForestNight).Where(c => c.Sound == DistantCalls.Wolf), c => Assert.InRange(c.Offset.Length(), 25, 46));

    [Theory]
    [InlineData(0, false)]
    [InlineData(2, false)] // a house
    [InlineData(5, false)]
    [InlineData(6, true)]
    public void ACaveNeedsAThickRoof(int blocks, bool cave) =>
        Assert.Equal(cave, DistantCalls.IsCave(0, 10, 0, (_, y, _) => y > 13 && y <= 13 + blocks, (_, _) => 10));

    [Theory]
    [InlineData(2, 60, true)] // the rock behind the ceiling is not loaded
    [InlineData(2, 9, false)] // a house below a chunk of air that is not loaded
    [InlineData(0, 60, false)] // still loading
    public void WhereTheRoofIsNotLoadedTheGroundDecides(int loaded, int ground, bool cave) =>
        Assert.Equal(cave, DistantCalls.IsCave(0, 10, 0, (_, y, _) => y > 13 + loaded ? null : y > 13, (_, _) => ground));

    [Theory]
    [InlineData(DistantCalls.Owl, 2)]
    [InlineData(DistantCalls.Wolf, 1)]
    [InlineData(DistantCalls.Drip, 3)]
    [InlineData(DistantCalls.Bat, 1)]
    public void EveryCallHasItsSounds(string sound, int variants)
    {
        var clips = SoundLibrary.Load(sound);
        Assert.Equal(variants, clips.Count);
        Assert.All(clips, c => Assert.InRange(c.Seconds, 0.5f, 5f));
    }
}
