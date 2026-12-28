using System.Collections.Immutable;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Graphics.Vulkan;
using Egui;
using Silk.NET.Input;
using Silk.NET.Windowing;

namespace EdwinCraft.Input;

/// <summary>
/// Wraps the package integration, suppresses Egui pointer movement while the game locks the mouse and spares Egui work:
/// without a key, a click or a move of the mouse little changes, so it runs <see cref="RunsPerSecond"/> times and its last
/// picture is drawn in the frames between.
/// </summary>
public sealed class GameEguiIntegration : IDisposable
{
    private readonly EguiPainter _integration;
    private readonly InputManager _inputManager;
    private readonly IWindow _window;
    private Silk.NET.Maths.Vector2D<int> _size;
    private long _lastRun;

    /// <summary>How often the UI is made anew without input. Making it takes the processor longer than the world does.</summary>
    internal const double RunsPerSecond = 30;

    public GameEguiIntegration(
        Gpu gpu,
        Context context,
        IWindow window,
        IInputContext input,
        InputManager inputManager)
    {
        _integration = new EguiPainter(gpu, context, window, input, text => inputManager.SetClipboardText(text));
        _inputManager = inputManager;
        _window = window;
    }

    /// <param name="chosenSize">How large the player wants the UI; less when the window is too small for it.</param>
    public void Run(Action<Ui> uiAction, float chosenSize = 1)
    {
        var points = _integration.WindowPoints;
        float scale = UiTheme.SizeFor(chosenSize, points.X, points.Y);
        var events = _integration._rawInput.Events;
        if (!events.IsDefaultOrEmpty)
            _integration._rawInput.Events = events = Prepare(events, _inputManager.IsMouseLocked, scale, KeyNames.Printed);

        var size = _window.FramebufferSize;
        double seconds = System.Diagnostics.Stopwatch.GetElapsedTime(_lastRun).TotalSeconds;
        if (!NeedsRun(!events.IsDefaultOrEmpty, size != _size, seconds))
        {
            _integration.DrawAgain();
            return;
        }
        (_size, _lastRun) = (size, System.Diagnostics.Stopwatch.GetTimestamp());
        _integration.Run(uiAction, scale);
    }

    /// <summary>Whether the UI has to be made anew; otherwise the last picture still does.</summary>
    internal static bool NeedsRun(bool input, bool resized, double secondsSinceLast) =>
        input || resized || secondsSinceLast >= 1 / RunsPerSecond;

    /// <summary>
    /// The collected input as Egui should see it: no pointer moves while the mouse is locked, and wheel turns as moves.
    /// The package leaves their phase at Start, which only announces a gesture, so no list would ever scroll. It also
    /// knows nothing of a larger UI, so places are given in its points here.
    /// Shortcuts need two more things that it leaves out: Egui listens to "Command", which is Ctrl on Windows and Linux,
    /// and to the letter printed on the key, while the package names keys by their place on a US keyboard.
    /// </summary>
    /// <param name="printed">What is printed on a key, like <see cref="KeyNames.Printed"/>; null for a US keyboard.</param>
    internal static ImmutableArray<Event> Prepare(ImmutableArray<Event> events, bool mouseLocked, float scale = 1,
        Func<Silk.NET.Input.Key, string?>? printed = null)
    {
        var builder = ImmutableArray.CreateBuilder<Event>(events.Length);
        foreach (var e in events)
        {
            if (mouseLocked && e.Inner is Event.PointerMoved) continue;
            builder.Add(e.Inner switch
            {
                Event.MouseWheel wheel => wheel with { Phase = TouchPhase.Move },
                Event.PointerMoved moved => moved with { Value = Scaled(moved.Value) },
                Event.PointerButton button => button with { Pos = Scaled(button.Pos) },
                Event.Key key => key with { LogicalKey = Letter(key.LogicalKey), Modifiers = key.Modifiers with { Command = key.Modifiers.Ctrl } },
                _ => e
            });
        }
        return builder.ToImmutable();

        Egui.Key Letter(Egui.Key key) =>
            key is >= Egui.Key.A and <= Egui.Key.Z
            && printed?.Invoke(Silk.NET.Input.Key.A + (key - Egui.Key.A)) is { Length: 1 } text
            && char.ToUpperInvariant(text[0]) is >= 'A' and <= 'Z' and var letter
                ? Egui.Key.A + (letter - 'A')
                : key;

        EPos2 Scaled(EPos2 at) => new(at.X / scale, at.Y / scale);
    }

    public void Dispose() => _integration.Dispose();
}