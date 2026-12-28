using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Selection;
using EdwinCraft.Input;
using EdwinCraft.Systems;

namespace EdwinCraft.Tests;

public sealed class KeepLiveTreeTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "edwincraft-keep-" + Guid.NewGuid().ToString("N"), UserSettings.FileName);
    private readonly GameSettings _settings = new();
    private readonly EngineSession _session;
    private readonly NodeEditorSession _link;

    public KeepLiveTreeTests()
    {
        _session = new EngineSession(_settings);
        var requestor = new ChunkRequestor(new TestChunkFocus(), _session.ChunkProvider, _settings);
        _link = new NodeEditorSession(_session.Context.NoiseCalculator, _settings, _session.ChunkProvider, requestor, new InputManager(), () => { });
    }

    public void Dispose()
    {
        _session.Dispose();
        var dir = Path.GetDirectoryName(_path)!;
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    [Fact]
    public void KeepingTheLiveTreeMakesItTheSavedWorldGraph()
    {
        const string checkerboard = "Ag@BBABA==";
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        _link.LiveTree = checkerboard;

        Assert.True(_link.KeepLiveTreeAsWorldGraph(_path));

        Assert.Equal(checkerboard, _settings.Worldtype);
        var reloaded = new GameSettings();
        UserSettings.TryLoad(_path)!.ApplyTo(reloaded);
        Assert.Equal(checkerboard, reloaded.Worldtype);
    }

    [Fact]
    public void WithoutALiveTreeNothingChanges()
    {
        Assert.False(_link.KeepLiveTreeAsWorldGraph(_path));
        Assert.Equal(GameSettings.DefaultWorldtype, _settings.Worldtype);
        Assert.False(File.Exists(_path));
    }
}
