using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using EdwinCraft.Core.Settings;
using System.Numerics;

namespace EdwinCraft.Player;

public sealed class RealMovementInput : IMovementInput, IDisposable
{
    private readonly InputManager _input;
    private readonly GameSettings _settings;
    private Vector2? _last;
    private Vector2 _look;
    public RealMovementInput(InputManager input, GameSettings settings)
    {
        _input = input; _settings = settings;
        input.MouseMoved += LookUpdate;
    }
    /// <summary>Mouse movement in pixels to look degrees: sensitivity, zoom and the invert-Y setting.</summary>
    public static Vector2 LookDelta(Vector2 pixels, GameSettings settings, bool zoomed)
    {
        var delta = pixels * settings.MouseSensitivity * (zoomed ? EdwinCraft.Graphics.Renderer.ZoomFactor : 1);
        if (settings.InvertMouseY) delta.Y = -delta.Y;
        return delta;
    }
    public void LookUpdate(Vector2 position)
    {
        if (_last is { } last) _look += LookDelta(position - last, _settings, _input.IsActionPressed(Actions.Zoom));
        _last = position;
    }
    public MovementSample Read(double deltaSeconds)
    {
        float Axis(Actions positive, Actions negative) =>
            (_input.IsActionPressed(positive) ? 1 : 0) - (_input.IsActionPressed(negative) ? 1 : 0);
        var result = new MovementSample(new Vector3(Axis(Actions.Right, Actions.Left),
            Axis(Actions.Up, Actions.Down), Axis(Actions.Forward, Actions.Backward)), _look, 1, _input.IsActionPressed(Actions.Sprint));
        _look = default;
        return result;
    }
    public void ResetLook() { _last = null; _look = default; }
    public void Dispose() => _input.MouseMoved -= LookUpdate;
}
