using EdwinCraft.Core.Diagnostics;
using EdwinCraft.Diagnostics;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Graphics.UI.Hud;

namespace EdwinCraft.Systems;

/// <summary>
/// With <see cref="Core.Settings.GameSettings.PerformanceTips"/>: measures once per second what the game waits for and
/// shows what the player can change about it. The judgement is <see cref="PerformanceAdvisor"/>'s.
/// </summary>
internal sealed class PerformanceTips : IGameFeature
{
    public static int Order => 310;

    private readonly GameWorld _game;
    private readonly SystemLoad _load = new();
    private readonly PerformanceWatch _watch = new(new PerformanceAdvisor());
    private readonly System.Diagnostics.Stopwatch _sinceSample = System.Diagnostics.Stopwatch.StartNew();

    public static IGameSystem? Create(GameWorld game) => new PerformanceTips(game);

    private PerformanceTips(GameWorld game)
    {
        _game = game;
        game.AddToDisplay(new PerformanceView(game.Settings, () => game.Host.Paused, () => _watch.Report));
    }

    // The times are in the display's state already, and it is filled while paused too.
    public void FillHud(HudState hud)
    {
        if (!_game.Settings.PerformanceTips)
        {
            _watch.Reset();
            return;
        }
        var size = _game.Window.FramebufferSize;
        if (hud.Paused || size.X == 0 || size.Y == 0) _watch.Interrupt();
        if (_sinceSample.Elapsed.TotalSeconds < 1) return;
        _sinceSample.Restart();
        double? others = _load.Others();
        if (hud.Paused || hud.FrameMilliseconds <= 0) return;
        var setup = PerformanceSetup.Of(_game.Settings, _game.Window.Monitor?.VideoMode.RefreshRate, (size.X, size.Y), _game.Gpu.Rays != null);
        _watch.Add(new(hud.FrameMilliseconds, hud.CpuMilliseconds, hud.GpuTimes?.Frame, hud.GpuTimes?.Grass, others), setup,
            loaded: !_game.Chunks.IsUpdating && _game.Renderer.FarTerrainSettled);
    }
}
