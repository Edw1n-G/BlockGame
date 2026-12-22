using EdwinCraft.Core.Common;
using EdwinCraft.Systems;
using EdwinCraft.Audio;

namespace EdwinCraft.Tests;

public class SoundLibraryTests
{
    private static readonly string[] OneShots =
        [.. Enum.GetValues<SoundMaterial>().SelectMany(m => new[] { SoundLibrary.BreakSound(m), SoundLibrary.StepSound(m) }).Distinct(),
         SoundLibrary.Place, SoundLibrary.Splash, SoundLibrary.Land, SoundLibrary.Eat];

    private static int Peak(short[] s) => s.Max(v => Math.Abs((int)v));

    [Fact]
    public void EveryOneShotIsShortAudibleAndClickFree()
    {
        foreach (string name in OneShots)
            foreach (var clip in SoundLibrary.Load(name))
            {
                Assert.Equal(22050, clip.SampleRate);
                Assert.InRange(clip.Seconds, 0.05f, 1.2f);
                Assert.True(Peak(clip.Samples) > short.MaxValue / 2, $"{name} audible");
                Assert.True(Math.Abs((int)clip.Samples[0]) < 2000, $"{name} no click at the start");
                Assert.True(Math.Abs((int)clip.Samples[^1]) < 500, $"{name} fades out");
            }
    }

    [Fact]
    public void StepsHaveSeveralVariants()
    {
        foreach (var material in Enum.GetValues<SoundMaterial>())
            Assert.True(SoundLibrary.Load(SoundLibrary.StepSound(material)).Count >= 2, material.ToString());
    }

    [Theory]
    [InlineData("core:stone", SoundMaterial.Stone)]
    [InlineData("core:tree_log", SoundMaterial.Wood)]
    [InlineData("core:wood_planks", SoundMaterial.Wood)]
    [InlineData("core:tree_leaves", SoundMaterial.Leaves)]
    [InlineData("core:snow", SoundMaterial.Snow)]
    [InlineData("core:grass", SoundMaterial.Dirt)]
    public void BlocksMapToMaterials(string block, SoundMaterial expected)
    {
        using var session = new EdwinCraft.Core.Engine.EngineSession(new EdwinCraft.Core.Settings.GameSettings());
        var registry = session.BlockRegistry;
        Assert.Equal(expected, SoundLibrary.MaterialFor(registry.GetSoundMaterial(registry.GetBlockId(block))));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("glass")]
    [InlineData("12")]
    public void MissingOrUnknownMaterialsSoundLikeDirt(string? material) =>
        Assert.Equal(SoundMaterial.Dirt, SoundLibrary.MaterialFor(material));

    [Fact]
    public void MaterialNamesIgnoreCase() => Assert.Equal(SoundMaterial.Wood, SoundLibrary.MaterialFor("Wood"));

    [Theory]
    [InlineData(SoundLibrary.RainLoop)]
    [InlineData(SoundLibrary.CricketLoop)]
    [InlineData(SoundLibrary.BirdLoop)]
    public void AmbientLoopsLoopWithoutAJumpAtTheSeam(string name)
    {
        var loop = SoundLibrary.Load(name).Single().Samples;
        Assert.True(loop.Length >= 22050 * 4, "long enough not to sound repetitive");
        double typicalStep = Enumerable.Range(1, loop.Length - 1).Average(i => Math.Abs(loop[i] - loop[i - 1]));
        Assert.True(Math.Abs(loop[0] - loop[^1]) < typicalStep * 6, $"seam {loop[0] - loop[^1]}, typical step {typicalStep}");
        Assert.True(Peak(loop) > short.MaxValue / 20, "audible");
    }

    [Fact]
    public void ReadWavRejectsStereo()
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            w.Write("RIFF"u8); w.Write(36 + 4); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(22050); w.Write(22050 * 4); w.Write((short)4); w.Write((short)16);
            w.Write("data"u8); w.Write(4); w.Write(0);
        }
        ms.Position = 0;
        Assert.Throws<InvalidDataException>(() => SoundLibrary.ReadWav(ms));
    }

    [Theory]
    [InlineData(1f, PrecipitationKind.Rain, true, false, 1f)]
    [InlineData(1f, PrecipitationKind.Snow, true, false, 0.25f)]  // snow is quiet
    [InlineData(1f, PrecipitationKind.None, true, false, 0f)]     // desert
    [InlineData(1f, PrecipitationKind.Rain, false, false, 0f)]    // sounds off
    [InlineData(1f, PrecipitationKind.Rain, true, true, 0f)]      // under water
    [InlineData(0f, PrecipitationKind.Rain, true, false, 0f)]     // dry weather
    public void RainLoudnessFollowsWeatherAndPlace(float intensity, PrecipitationKind kind, bool soundOn, bool underWater, float expected) =>
        Assert.Equal(expected, EdwinCraft.Systems.Ambience.RainLoudness(intensity, kind, soundOn, underWater));

    [Theory]
    [InlineData(1f, 0f, true, false, 0f)]           // day
    [InlineData(0.25f, 0f, true, false, 1f)]        // midnight
    [InlineData(0.25f, 1f, true, false, 0f)]        // heavy rain
    [InlineData(0.25f, 0f, false, false, 0f)]       // sounds off
    [InlineData(0.25f, 0f, true, true, 0f)]         // below sea level
    public void CricketsSingAtNightOutdoorsWhenDry(float daylight, float rain, bool soundOn, bool below, float expected) =>
        Assert.Equal(expected, EdwinCraft.Systems.Ambience.CricketLoudness(daylight, rain, soundOn, below), 3);

    [Theory]
    [InlineData(1f, 0f, true, false, 1f)]           // day
    [InlineData(0.25f, 0f, true, false, 0f)]        // midnight
    [InlineData(0.75f, 0f, true, false, 0.5f)]      // dusk
    [InlineData(1f, 1f, true, false, 0f)]           // heavy rain
    [InlineData(1f, 0f, false, false, 0f)]          // sounds off
    [InlineData(1f, 0f, true, true, 0f)]            // underground or in the snow
    public void BirdsSingByDayOutdoorsWhenDry(float daylight, float rain, bool soundOn, bool away, float expected) =>
        Assert.Equal(expected, EdwinCraft.Systems.Ambience.BirdLoudness(daylight, rain, soundOn, away), 3);

    [Theory]
    [InlineData(0f, true, false, 0.25f)]            // clear weather
    [InlineData(1f, true, false, 0.6f)]             // heavy rain
    [InlineData(0.5f, false, false, 0f)]            // sounds off
    [InlineData(0.5f, true, true, 0f)]              // underground or under water
    public void WindBlowsOutdoorsLouderInRain(float rain, bool soundOn, bool underground, float expected) =>
        Assert.Equal(expected, EdwinCraft.Systems.Ambience.WindLoudness(rain, soundOn, underground), 3);
}
