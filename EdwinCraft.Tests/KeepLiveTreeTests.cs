using EdwinCraft.Systems;
using EdwinCraft.Core.Settings;
using EdwinCraft.States;

namespace EdwinCraft.Tests;

[Collection("StaticFacades")]
public class KeepLiveTreeTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "edwincraft-keep-" + Guid.NewGuid().ToString("N"), UserSettings.FileName);

    public void Dispose()
    {
        NodeEditorSession.LiveTree = null;
        var dir = Path.GetDirectoryName(_path)!;
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    [Fact]
    public void KeepingTheLiveTreeMakesItTheSavedWorldGraph()
    {
        const string checkerboard = "Ag@BBABA==";
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var settings = new GameSettings();
        NodeEditorSession.LiveTree = checkerboard;

        Assert.True(NodeEditorSession.KeepLiveTreeAsWorldGraph(settings, _path));

        Assert.Equal(checkerboard, settings.Worldtype);
        var reloaded = new GameSettings();
        UserSettings.TryLoad(_path)!.ApplyTo(reloaded);
        Assert.Equal(checkerboard, reloaded.Worldtype);
    }

    [Fact]
    public void WithoutALiveTreeNothingChanges()
    {
        var settings = new GameSettings();
        NodeEditorSession.LiveTree = null;
        Assert.False(NodeEditorSession.KeepLiveTreeAsWorldGraph(settings, _path));
        Assert.Equal(GameSettings.DefaultWorldtype, settings.Worldtype);
        Assert.False(File.Exists(_path));
    }
}
