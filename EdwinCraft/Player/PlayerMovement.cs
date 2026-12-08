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
    /// <summary>Walking speed in blocks per second; flight keeps using PlayerMoveSpeed.</summary>
    public const float WalkSpeed = 5f;
    /// <summary>Walking speed while Sprint (left Ctrl) is held.</summary>
    public const float SprintWalkSpeed = 8f;
    /// <summary>Walking speed while sneaking (Shift); sneaking also stops the player at edges.</summary>
    public const float SneakWalkSpeed = 1.5f;
    /// <summary>Flight speed multiplier while Sprint is held.</summary>
    public const float SprintFlightMultiplier = 3f;

    public PlayerMovement(PlayerCharacter player, InputManager inputManager, GameSettings? settings = null)
        : this(player, new RealMovementInput(inputManager, settings ?? GameSettings.Current), settings) { }

    public PlayerMovement(PlayerCharacter player, IMovementInput input, GameSettings? settings = null)
    {
        _player = player; _input = input;
        _settings = settings ?? EngineContext.Current?.Settings ?? GameSettings.Current;
        _activeCamera = player.Camera;
    }

    public void Dispose() { if (_input is IDisposable disposable) disposable.Dispose(); }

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

    public void MovementUpdate(double deltaTime)
    {
        var sample = _input.Read(deltaTime);
        _activeCamera.Rotate(sample.LookDegrees.X, sample.LookDegrees.Y);
        Vector3 direction = sample.Direction;

        if (_player.IsWalking && ReferenceEquals(_activeCamera, _player.Camera))
        {
            // Down (Shift) sneaks; Up jumps. Gravity runs even without input.
            Vector3 front = Vector3.Normalize(new Vector3(_activeCamera.Front.X, 0, _activeCamera.Front.Z));
            Vector3 wish = front * direction.Z + _activeCamera.Right * direction.X;
            wish.Y = 0;
            bool sneak = direction.Y < 0;
            float speed = sneak ? SneakWalkSpeed : sample.Sprint ? SprintWalkSpeed : WalkSpeed;
            if (wish != Vector3.Zero) wish = Vector3.Normalize(wish) * speed * sample.MovementFraction;
            _player.Walk((float)deltaTime, new Vector2(wish.X, wish.Z), direction.Y > 0, sneak);
            return;
        }

        if (direction == Vector3.Zero)
            return;

        direction = Vector3.Normalize(direction) * _settings.PlayerMoveSpeed * (sample.Sprint ? SprintFlightMultiplier : 1) * (float)deltaTime * sample.MovementFraction;
        
        // Only movement of the player camera triggers chunk streaming.
        if (ReferenceEquals(_activeCamera, _player.Camera))
        {
            _player.Move(direction);
            return;
        }

        // The debug camera moves freely without raising chunk-streaming events.
        MoveCamera(_activeCamera, direction);
    }

    public void LookUpdate(Vector2 mousePosition)
    {
        if (_input is RealMovementInput real) real.LookUpdate(mousePosition);
    }

    private static void MoveCamera(Camera camera, Vector3 direction)
    {
        Vector3 groundedFront = Vector3.Normalize(new Vector3(camera.Front.X, 0, camera.Front.Z));
        camera.Position += groundedFront * direction.Z;
        camera.Position += camera.Right * direction.X;
        camera.Position += camera.GlobalUp * direction.Y;
    }
}