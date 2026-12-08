using System.Numerics;

namespace EdwinCraft.Audio;

/// <summary>Counts the distance walked on the ground and reports a step every <see cref="Stride"/> blocks.</summary>
public sealed class Footsteps
{
    /// <summary>Blocks between two steps: about 2.5 steps per second at walking speed.</summary>
    public const float Stride = 2f;
    /// <summary>Larger moves in one frame (teleport, respawn) are not walking.</summary>
    private const float MaxFrameDistance = 2f;

    private Vector3? _last;
    private float _distance;

    /// <summary>Feeds the feet position of this frame; true when a step sound is due.</summary>
    public bool Advance(Vector3 feet, bool walkingOnGround)
    {
        Vector3? last = _last;
        _last = feet;
        if (!walkingOnGround || last is not { } previous)
        {
            // Landing or starting to walk again begins a fresh stride, so the first step comes half a stride in.
            _distance = Stride / 2;
            return false;
        }
        float moved = new Vector2(feet.X - previous.X, feet.Z - previous.Z).Length();
        if (moved > MaxFrameDistance) return false;
        _distance += moved;
        if (_distance < Stride) return false;
        _distance -= Stride;
        return true;
    }
}
