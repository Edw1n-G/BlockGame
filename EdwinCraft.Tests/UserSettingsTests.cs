using EdwinCraft.Core.Settings;

namespace EdwinCraft.Tests;

public class UserSettingsTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "edwincraft-settings-" + Guid.NewGuid().ToString("N"), UserSettings.FileName);

    public void Dispose()
    {
        var dir = Path.GetDirectoryName(_path)!;
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    [Fact]
    public void SettingsRoundTripThroughTheFile()
    {
        var source = new GameSettings { Fog = false, DayNight = false, Lod = false, SkyGradient = false };
        source.SetRenderDistance(12);
        source.SetSeed(77);
        source.SetMouseSensitivity(0.3f);
        source.SetFieldOfView(70f);
        source.InvertMouseY = true;
        source.SetSoundVolume(0.25f);
        source.PlayerName = "Edwin";
        source.ServerAddress = "example.org:41858";
        Assert.True(UserSettings.From(source).TrySave(_path));

        var target = new GameSettings();
        UserSettings.TryLoad(_path)!.ApplyTo(target);
        Assert.Equal(12, target.RenderDistance);
        Assert.Equal(77, target.Seed);
        Assert.Equal(0.3f, target.MouseSensitivity);
        Assert.Equal(70f, target.FieldOfView);
        Assert.True(target.InvertMouseY);
        Assert.Equal(0.25f, target.SoundVolume);
        Assert.False(target.Fog);
        Assert.False(target.DayNight);
        Assert.False(target.Lod);
        Assert.False(target.SkyGradient);
        Assert.True(target.SeeThroughWater);
        Assert.Equal("Edwin", target.PlayerName);
        Assert.Equal("example.org:41858", target.ServerAddress);
    }

    [Fact]
    public void MissingFieldsKeepDefaultsAndBadValuesAreClampedOrIgnored()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, """{ "RenderDistance": 1, "Seed": 5, "Unknown": true }""");
        var target = new GameSettings();
        UserSettings.TryLoad(_path)!.ApplyTo(target);
        Assert.Equal(GameSettings.MinimumRenderDistance, target.RenderDistance);
        Assert.Equal(5, target.Seed);
        var defaults = new GameSettings();
        Assert.Equal(defaults.VerticalRenderDistance, target.VerticalRenderDistance);
        Assert.Equal(defaults.MouseSensitivity, target.MouseSensitivity);
        Assert.Equal(GameSettings.DefaultSoundVolume, target.SoundVolume);
        Assert.True(target.Fog);

        File.WriteAllText(_path, "not json");
        Assert.Null(UserSettings.TryLoad(_path));
        File.Delete(_path);
        Assert.Null(UserSettings.TryLoad(_path));
    }

    [Fact]
    public void FieldOfViewIsClampedAndDefaultsWhenMissing()
    {
        var settings = new GameSettings();
        Assert.Equal(GameSettings.DefaultFieldOfView, settings.FieldOfView);
        settings.SetFieldOfView(500f);
        Assert.Equal(GameSettings.MaxFieldOfView, settings.FieldOfView);
        settings.SetFieldOfView(1f);
        Assert.Equal(GameSettings.MinFieldOfView, settings.FieldOfView);
        settings.SetFieldOfView(float.NaN);
        Assert.Equal(GameSettings.MinFieldOfView, settings.FieldOfView);

        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, """{ "Seed": 5 }""");
        var loaded = new GameSettings();
        UserSettings.TryLoad(_path)!.ApplyTo(loaded);
        Assert.Equal(GameSettings.DefaultFieldOfView, loaded.FieldOfView);
    }

    [Fact]
    public void InvertMouseYFlipsOnlyTheVerticalLook()
    {
        var settings = new GameSettings();
        settings.SetMouseSensitivity(0.5f);
        var normal = EdwinCraft.Player.RealMovementInput.LookDelta(new System.Numerics.Vector2(10, 4), settings, zoomed: false);
        Assert.Equal(new System.Numerics.Vector2(5, 2), normal);
        settings.InvertMouseY = true;
        var inverted = EdwinCraft.Player.RealMovementInput.LookDelta(new System.Numerics.Vector2(10, 4), settings, zoomed: false);
        Assert.Equal(new System.Numerics.Vector2(5, -2), inverted);
        var zoomed = EdwinCraft.Player.RealMovementInput.LookDelta(new System.Numerics.Vector2(10, 4), settings, zoomed: true);
        Assert.Equal(inverted * EdwinCraft.Graphics.Renderer.ZoomFactor, zoomed);
    }

    [Fact]
    public void ACustomWorldGraphIsSavedAndTheDefaultIsNot()
    {
        var custom = new GameSettings { Worldtype = "Ag@BBABA==" };
        Assert.Equal("Ag@BBABA==", UserSettings.From(custom).Worldtype);
        Assert.Null(UserSettings.From(new GameSettings()).Worldtype);

        Assert.True(UserSettings.From(custom).TrySave(_path));
        var loaded = new GameSettings();
        UserSettings.TryLoad(_path)!.ApplyTo(loaded);
        Assert.Equal("Ag@BBABA==", loaded.Worldtype);

        File.WriteAllText(_path, """{ "Worldtype": "not a tree" }""");
        var fallback = new GameSettings { Worldtype = "Ag@BBABA==" };
        UserSettings.TryLoad(_path)!.ApplyTo(fallback);
        Assert.Equal(GameSettings.DefaultWorldtype, fallback.Worldtype);
    }

    [Theory]
    [InlineData(-1f, 0f)]
    [InlineData(2f, 1f)]
    [InlineData(float.NaN, GameSettings.DefaultSoundVolume)]
    public void SoundVolumeIsClampedAndIgnoresNaN(float input, float expected)
    {
        var settings = new GameSettings();
        settings.SetSoundVolume(input);
        Assert.Equal(expected, settings.SoundVolume);
    }
}
