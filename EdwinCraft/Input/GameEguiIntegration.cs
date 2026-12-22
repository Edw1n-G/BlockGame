using System.Collections.Immutable;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Graphics.Vulkan;
using Egui;
using Silk.NET.Input;
using Silk.NET.Windowing;

namespace EdwinCraft.Input;

/// <summary>Wraps the package integration and suppresses Egui pointer movement while the game locks the mouse.</summary>
public sealed class GameEguiIntegration : IDisposable
{
    private readonly EguiPainter _integration;
    private readonly InputManager _inputManager;

    public GameEguiIntegration(
        Gpu gpu,
        Context context,
        IWindow window,
        IInputContext input,
        InputManager inputManager)
    {
        _integration = new EguiPainter(gpu, context, window, input);
        _inputManager = inputManager;
    }

    public void Run(Action<Ui> uiAction)
    {
        var events = _integration._rawInput.Events;
        if (!events.IsDefaultOrEmpty)
            _integration._rawInput.Events = Prepare(events, _inputManager.IsMouseLocked);

        _integration.Run(uiAction);
    }

    /// <summary>
    /// The collected input as Egui should see it: no pointer moves while the mouse is locked, and wheel turns as moves.
    /// The package leaves their phase at Start, which only announces a gesture, so no list would ever scroll.
    /// </summary>
    internal static ImmutableArray<Event> Prepare(ImmutableArray<Event> events, bool mouseLocked)
    {
        var builder = ImmutableArray.CreateBuilder<Event>(events.Length);
        foreach (var e in events)
        {
            if (mouseLocked && e.Inner is Event.PointerMoved) continue;
            builder.Add(e.Inner is Event.MouseWheel wheel ? wheel with { Phase = TouchPhase.Move } : e);
        }
        return builder.ToImmutable();
    }

    public void Dispose() => _integration.Dispose();
}