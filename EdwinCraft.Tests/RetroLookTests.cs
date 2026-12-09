using EdwinCraft.Core.Settings;
using EdwinCraft.Graphics;

namespace EdwinCraft.Tests;

public class RetroLookTests
{
    [Theory]
    [InlineData(1920, 1080, 427, 240)]
    [InlineData(800, 600, 320, 240)]
    [InlineData(2560, 1440, 427, 240)]
    [InlineData(300, 200, 300, 200)]   // never upscaled past the window
    [InlineData(0, 600, 1, 1)]          // minimized window
    public void SceneKeepsTheWindowAspectAt240Lines(int width, int height, int expectedWidth, int expectedHeight)
        => Assert.Equal((expectedWidth, expectedHeight), RetroPostProcess.SceneSize(width, height));

    [Fact]
    public void VerticesSnapToWholeScenePixels()
    {
        // One grid cell per scene pixel: NDC spans 2 units over the scene width, so half the size per unit.
        Assert.Equal(new System.Numerics.Vector2(160, 120), RetroPostProcess.SnapGrid((320, 240)));
        Assert.Equal(new System.Numerics.Vector2(213.5f, 120), RetroPostProcess.SnapGrid((427, 240)));
    }

    [Fact]
    public void RetroLookIsOffByDefaultAndPersists()
    {
        Assert.False(new GameSettings().RetroLook);
        var settings = new GameSettings { RetroLook = true };
        string path = Path.Combine(Path.GetTempPath(), $"retro-{Guid.NewGuid():N}.json");
        try
        {
            Assert.True(UserSettings.From(settings).TrySave(path));
            var restored = new GameSettings();
            UserSettings.TryLoad(path)!.ApplyTo(restored);
            Assert.True(restored.RetroLook);
        }
        finally { File.Delete(path); }
    }
}
