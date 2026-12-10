using System.Numerics;

namespace EdwinCraft.Core.Player;

/// <summary>
/// What a player wants to do in one step, independent of keys and cameras: the movement axes (X strafe right,
/// Y up/down, Z forward, each -1..1), the view yaw in degrees, sprint, and how much of the step the input was held.
/// Local play builds it from input every frame; a client will send numbered commands to a server, which applies the
/// same <see cref="PlayerMotion"/> to them. It carries no speed: speeds are session rules.
/// </summary>
public readonly record struct PlayerCommand(Vector3 Axes, float YawDegrees, bool Sprint = false, float MovementFraction = 1)
{
    /// <summary>Up held: jump (walking) or rise (flying).</summary>
    public bool Jump => Axes.Y > 0;
    /// <summary>Down held: sneak (walking) or sink (flying).</summary>
    public bool Sneak => Axes.Y < 0;
}

/// <summary>
/// How a <see cref="PlayerCommand"/> moves a player: the shared movement rules for local play, a server and client
/// prediction. Pure functions, so every side gets the same result for the same command and step.
/// </summary>
public static class PlayerMotion
{
    /// <summary>Walking speed in blocks per second; flight uses the session's fly speed.</summary>
    public const float WalkSpeed = 5f;
    /// <summary>Walking speed while sprinting.</summary>
    public const float SprintWalkSpeed = 8f;
    /// <summary>Walking speed while sneaking; sneaking also stops the player at edges.</summary>
    public const float SneakWalkSpeed = 1.5f;
    /// <summary>Flight speed multiplier while sprinting.</summary>
    public const float SprintFlightMultiplier = 3f;

    /// <summary>Horizontal forward for a yaw: follows the view without its pitch.</summary>
    public static Vector3 Forward(float yawDegrees)
    {
        float yaw = yawDegrees * (MathF.PI / 180f);
        return new Vector3(MathF.Cos(yaw), 0, MathF.Sin(yaw));
    }

    /// <summary>Horizontal right for a yaw.</summary>
    public static Vector3 Right(float yawDegrees)
    {
        var forward = Forward(yawDegrees);
        return new Vector3(-forward.Z, 0, forward.X);
    }

    /// <summary>Horizontal walking velocity in blocks per second (X, Z) for a command.</summary>
    public static Vector2 WalkVelocity(in PlayerCommand command)
    {
        var wish = Forward(command.YawDegrees) * command.Axes.Z + Right(command.YawDegrees) * command.Axes.X;
        if (wish == Vector3.Zero) return Vector2.Zero;
        float speed = command.Sneak ? SneakWalkSpeed : command.Sprint ? SprintWalkSpeed : WalkSpeed;
        wish = Vector3.Normalize(wish) * speed * command.MovementFraction;
        return new Vector2(wish.X, wish.Z);
    }

    /// <summary>How far a flying player moves in <paramref name="seconds"/> at <paramref name="flySpeed"/> blocks per second.</summary>
    public static Vector3 FlightOffset(in PlayerCommand command, float flySpeed, float seconds)
    {
        if (command.Axes == Vector3.Zero) return Vector3.Zero;
        var axes = Vector3.Normalize(command.Axes) * flySpeed * (command.Sprint ? SprintFlightMultiplier : 1) * seconds * command.MovementFraction;
        return Forward(command.YawDegrees) * axes.Z + Right(command.YawDegrees) * axes.X + Vector3.UnitY * axes.Y;
    }
}
