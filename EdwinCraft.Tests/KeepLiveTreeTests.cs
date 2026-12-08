using EdwinCraft.Core.Settings;
using EdwinCraft.States;

namespace EdwinCraft.Tests;

[Collection("StaticFacades")]
public class KeepLiveTreeTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "edwincraft-keep-" + Guid.NewGuid().ToString("N"), UserSettings.FileName);

    public void Dispose()
    {
        Game.LiveTree = null;
        var dir = Path.GetDirectoryName(_path)!;
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    [Fact]
    public void KeepingTheLiveTreeMakesItTheSavedWorldGraph()
    {
        const string checkerboard = "Ag@BBABA==";
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var settings = new GameSettings();
        Game.LiveTree = checkerboard;

        Assert.True(Game.KeepLiveTreeAsWorldGraph(settings, _path));

        Assert.Equal(checkerboard, settings.Worldtype);
        var reloaded = new GameSettings();
        UserSettings.TryLoad(_path)!.ApplyTo(reloaded);
        Assert.Equal(checkerboard, reloaded.Worldtype);
    }

    [Fact]
    public void WithoutALiveTreeNothingChanges()
    {
        var settings = new GameSettings();
        Game.LiveTree = null;
        Assert.False(Game.KeepLiveTreeAsWorldGraph(settings, _path));
        Assert.Equal(GameSettings.DefaultWorldtype, settings.Worldtype);
        Assert.False(File.Exists(_path));
    }
}
