using EdwinCraft.Core.Player;
using EdwinCraft.Core.Engine;
using EdwinCraft.Input;
using EdwinCraft.Core.Settings;
using System.Numerics;

namespace EdwinCraft.Player;

/// <summary>Applies movement and look input to the player or active debug camera.</summary>
public class PlayerMovement : IDisposable
{
    private readonly PlayerCharacter _player;
    private readonly IMovementInput _input;
    private readonly GameSettings _settings;
    private Camera _activeCamera;
    public const float WalkSpeed = PlayerMotion.WalkSpeed;
    public const float SprintWalkSpeed = PlayerMotion.SprintWalkSpeed;
    public const float SneakWalkSpeed = PlayerMotion.SneakWalkSpeed;
    public const float SprintFlightMultiplier = PlayerMotion.SprintFlightMultiplier;

    public PlayerMovement(PlayerCharacter player, InputManager inputManager, GameSettings? settings = null)
        : this(player, new RealMovementInput(inputManager, settings ?? GameSettings.Current), settings) { }

    public PlayerMovement(PlayerCharacter player, IMovementInput input, GameSettings? settings = null)
    {
        _player = player; _input = input;
        _settings = settings ?? EngineContext.Current?.Settings ?? GameSettings.Current;
        _activeCamera = player.Camera;
    }

    public void Dispose() { if (_input is IDisposable disposable) disposable.Dispose(); }

    /// <summary>
    /// While true (playing on a server), input still turns the player camera but does not move the player: the
    /// newest command is kept in <see cref="LastCommand"/> for the network tick, and the server's simulation moves it.
    /// The debug camera keeps flying locally.
    /// </summary>
    public bool NetworkDriven { get; set; }
    /// <summary>The player's command from the newest frame (movement axes held, view yaw, sprint).</summary>
    public PlayerCommand LastCommand { get; private set; }

    public void SetActiveCamera(Camera camera)
    {
        _activeCamera = camera;
        _input.ResetLook();
    }

    /// <summary>Drops look input gathered while the mouse was free (e.g. while paused).</summary>
    public void ResetLook() => _input.ResetLook();

    public void UsePlayerCamera()
    {
        _activeCamera = _player.Camera;
        _input.ResetLook();
    }

    /// <summary>
    /// Reads input, turns the active camera, and moves it by the shared movement rules (<see cref="PlayerMotion"/>):
    /// the player walks or flies; the debug camera flies without raising chunk-streaming events.
    /// </summary>
    public void MovementUpdate(double deltaTime)
    {
        var sample = _input.Read(deltaTime);
        _activeCamera.Rotate(sample.LookDegrees.X, sample.LookDegrees.Y);
        var command = new PlayerCommand(sample.Direction, _activeCamera.Yaw, sample.Sprint, sample.MovementFraction);
        bool player = ReferenceEquals(_activeCamera, _player.Camera);
        LastCommand = player ? command : new PlayerCommand(default, _player.Camera.Yaw);
        if (player && NetworkDriven) return;

        if (_player.IsWalking && player)
        {
            // Gravity runs even without input.
            _player.Walk((float)deltaTime, PlayerMotion.WalkVelocity(command), command.Jump, command.Sneak);
            return;
        }

        if (player && !_player.CanFly)
        {
            _player.Land();
            return;
        }

        var offset = PlayerMotion.FlightOffset(command, _settings.PlayerMoveSpeed, (float)deltaTime);
        if (offset == Vector3.Zero) return;
        if (player) _player.Move(offset);
        else _activeCamera.Position += offset;
    }

    /// <summary>Stands still instead of reading input: a menu is open while a server keeps moving the player.</summary>
    public void Hold() => LastCommand = new PlayerCommand(default, _player.Camera.Yaw);

    public void LookUpdate(Vector2 mousePosition)
    {
        if (_input is RealMovementInput real) real.LookUpdate(mousePosition);
    }
}
