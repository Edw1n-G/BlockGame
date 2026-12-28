using System.Numerics;

namespace EdwinCraft.Core.Giants;

/// <summary>
/// One leg of a <see cref="Giant"/>: its foot stands still in the world until the leg takes a step, and then swings in an
/// arc to the next foothold. All points are in the world.
/// </summary>
public sealed class GiantLeg(GiantLegKind kind)
{
    public GiantLegKind Kind { get; } = kind;

    /// <summary>Where the foot is now: the ground under it, not the ankle.</summary>
    public Vector3 Foot { get; private set; }
    /// <summary>Whether it is in the air on the way to a foothold.</summary>
    public bool Swinging { get; private set; }
    /// <summary>Whether the foot stands on something that holds it.</summary>
    public bool Stands { get; internal set; }
    /// <summary>Hits it still takes.</summary>
    public float Health { get; internal set; }
    /// <summary>Whether it was hit so often that it no longer carries.</summary>
    public bool Broken => Health <= 0;
    /// <summary>How far the knee is turned out of its usual plane, in radians, to keep it out of blocks.</summary>
    internal float Swivel { get; set; }
    internal float SwivelGoal { get; set; }
    /// <summary>How far along the step it is, 0 to 1.</summary>
    public float Progress { get; private set; }

    private Vector3 _from;
    private float _seconds, _top, _strikeAt;

    /// <summary>Where the step ends.</summary>
    public Vector3 Goal { get; private set; }

    internal void Put(Vector3 foot, bool stands) => (Foot, Goal, Swinging, Stands) = (foot, foot, false, stands);

    /// <param name="top">Height the foot rises to on the way.</param>
    internal void Step(Vector3 goal, float seconds, float top)
    {
        (_from, Goal, _seconds, _top, _strikeAt) = (Foot, goal, seconds, MathF.Max(top, MathF.Max(Foot.Y, goal.Y)), 0);
        (Swinging, Stands, Progress) = (true, false, 0);
    }

    /// <summary>A step that rises slowly, waits and comes down with force.</summary>
    internal void Strike(Vector3 goal, float seconds, float top)
    {
        Step(goal, seconds, top);
        _strikeAt = 0.78f;
    }

    internal void Aim(Vector3 goal) => Goal = goal;

    /// <summary>Moves the foot on; true when it has just come down.</summary>
    internal bool Advance(float seconds)
    {
        if (!Swinging) return false;
        Progress = MathF.Min(1, Progress + seconds / _seconds);
        if (_strikeAt > 0)
        {
            // Up and over the target, then straight down.
            float up = MathF.Min(1, Progress / _strikeAt), down = MathF.Max(0, (Progress - _strikeAt) / (1 - _strikeAt));
            up = Smooth(MathF.Min(1, up * 1.3f));
            var above = Vector3.Lerp(_from, Goal, up) with { Y = _from.Y + (_top - _from.Y) * up };
            Foot = above with { Y = above.Y + (Goal.Y - above.Y) * down * down };
        }
        else
        {
            var flat = Vector3.Lerp(_from, Goal, Smooth(Progress));
            // Two half arcs, so that the foot leaves the ground and comes down steeply whatever the difference in height.
            float height = Progress < 0.5f ? _from.Y + (_top - _from.Y) * MathF.Sin(Progress * MathF.PI) : Goal.Y + (_top - Goal.Y) * MathF.Sin(Progress * MathF.PI);
            Foot = flat with { Y = height };
        }
        if (Progress < 1) return false;
        (Foot, Swinging, Stands) = (Goal, false, true);
        return true;
    }

    internal void Shift(Vector3 offset) => (Foot, Goal, _from, _top) = (Foot + offset, Goal + offset, _from + offset, _top + offset.Y);

    private static float Smooth(float t) => t * t * (3 - 2 * t);
}
