using EdwinCraft.Core.Settings;

namespace EdwinCraft.Tests;

public class AntialiasingTests
{
    [Theory]
    [InlineData(-3, 1)]
    [InlineData(0, 1)]
    [InlineData(3, 2)]
    [InlineData(4, 4)]
    [InlineData(100, GameSettings.MaxAntialiasing)]
    public void SamplesAreAPowerOfTwoAndSaved(int asked, int expected)
    {
        var settings = new GameSettings();
        settings.SetAntialiasing(asked);
        Assert.Equal(expected, settings.Antialiasing);
        var loaded = new GameSettings();
        UserSettings.From(settings).ApplyTo(loaded);
        Assert.Equal(expected, loaded.Antialiasing);
    }
}
