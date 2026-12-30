using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.PhysicsSystem;

namespace EdwinCraft.Core.Player;

/// <summary>
/// Everything that decides where a player is next tick: feet position, vertical speed, whether the body stood on
/// ground (jumps need it), view angles and movement mode. A server keeps one per player; a client keeps its predicted
/// one. Presentation-only state (step-up view lag, camera smoothing) is not part of it.
/// </summary>
public readonly record struct PlayerSimState(Vector3 Feet, float VerticalVelocity, bool OnGround, float YawDegrees, float PitchDegrees, bool Walking)
{
    /// <summary>Eye position for this state.</summary>
    public Vector3 Eye => Feet + new Vector3(0, PlayerBody.EyeHeight, 0);
}

/// <summary>
/// One fixed step of player movement from a <see cref="PlayerCommand"/>: walking through <see cref="PlayerBody"/>
/// collision, flying through <see cref="PlayerMotion.FlightOffset"/> (no collision, as in local play). The same input
/// state, command and step always give the same result, so a server and a predicting client agree and a client can
/// replay unacknowledged commands after a correction. Whoever crosses the border of a wrap-around world goes on at the
/// opposite side (<see cref="WorldWrap"/>), so blend between two states with <see cref="WorldWrap.NearestImage(Vector3, Vector3)"/>.
/// </summary>
public sealed class PlayerSimulation
{
    /// <summary>Simulation steps per second for networked players; rendering stays independent.</summary>
    public const int TickRate = 60;
    public const float TickSeconds = 1f / TickRate;
    /// <summary>Pitch is kept within this many degrees of level, like the local camera.</summary>
    public const float MaxPitch = 89f;

    private readonly PlayerBody _body;

    /// <param name="isSolid">Whether a block cell stops bodies (unloaded cells should count as solid).</param>
    /// <param name="isFluid">Whether a block cell holds fluid (swimming).</param>
    /// <param name="flySpeed">Flight speed in blocks per second (a session rule).</param>
    /// <param name="shapeAt">What shape the block in a solid cell has, see <see cref="PlayerBody"/>.</param>
    /// <param name="current">What the water of rivers carries a swimmer with, see <see cref="PlayerBody"/>.</param>
    public PlayerSimulation(Func<int, int, int, bool> isSolid, Func<int, int, int, bool>? isFluid, float flySpeed,
        Func<int, int, int, BlockShape>? shapeAt = null, Func<Vector3, Vector2>? current = null)
    {
        ArgumentNullException.ThrowIfNull(isSolid);
        if (!float.IsFinite(flySpeed) || flySpeed < 0) throw new ArgumentOutOfRangeException(nameof(flySpeed));
        _body = new PlayerBody(Vector3.Zero, isSolid, isFluid, shapeAt: shapeAt, current: current);
        FlySpeed = flySpeed;
    }

    public float FlySpeed { get; }

    /// <summary>
    /// Advances <paramref name="state"/> by one command. <paramref name="walk"/> is the movement mode the player asks
    /// for; switching from flying to walking starts the fall from rest. Yaw is wrapped to 0..360 and pitch clamped.
    /// </summary>
    public PlayerSimState Step(in PlayerSimState state, in PlayerCommand command, float pitchDegrees, bool walk, float seconds = TickSeconds)
    {
        float yaw = WrapYaw(command.YawDegrees);
        float pitch = float.IsFinite(pitchDegrees) ? Math.Clamp(pitchDegrees, -MaxPitch, MaxPitch) : state.PitchDegrees;
        var normalized = command with { YawDegrees = yaw };
        if (!walk)
        {
            var feet = state.Feet + PlayerMotion.FlightOffset(normalized, FlySpeed, seconds);
            return new PlayerSimState(WorldWrap.Position(feet), 0, false, yaw, pitch, false);
        }
        if (state.Walking) _body.Restore(state.Feet, state.VerticalVelocity, state.OnGround);
        else _body.Restore(state.Feet, 0, false);
        _body.Step(seconds, PlayerMotion.WalkVelocity(normalized), normalized.Jump, normalized.Sneak);
        return new PlayerSimState(WorldWrap.Position(_body.Position), _body.VerticalVelocity, _body.OnGround, yaw, pitch, true);
    }

    /// <summary>
    /// Moves a player by <paramref name="offset"/> (horizontal) as if shoved: a walking body slides through collision
    /// over a tenth of a second and leaves with upward speed <paramref name="lift"/>; a flying player just moves.
    /// </summary>
    public PlayerSimState Shove(in PlayerSimState state, Vector3 offset, float lift)
    {
        if (!state.Walking) return state with { Feet = WorldWrap.Position(state.Feet + offset) };
        const float duration = 0.1f;
        _body.Restore(state.Feet, Math.Max(state.VerticalVelocity, lift), false);
        _body.Step(duration, new Vector2(offset.X, offset.Z) / duration, false);
        return state with { Feet = WorldWrap.Position(_body.Position), VerticalVelocity = _body.VerticalVelocity, OnGround = _body.OnGround };
    }

    /// <summary>Yaw in 0..360 degrees; non-finite yaw becomes 0.</summary>
    public static float WrapYaw(float yawDegrees)
    {
        if (!float.IsFinite(yawDegrees)) return 0;
        float wrapped = yawDegrees % 360f;
        return wrapped < 0 ? wrapped + 360f : wrapped;
    }
}
