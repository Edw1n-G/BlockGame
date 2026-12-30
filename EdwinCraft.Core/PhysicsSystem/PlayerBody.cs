using System.Numerics;
using EdwinCraft.Core.Blocks;

namespace EdwinCraft.Core.PhysicsSystem;

/// <summary>
/// Axis-aligned body (the player's size unless told otherwise) with gravity, jumping and voxel collision. Position is the
/// center of the feet. Collision resolves one axis at a time (Y, then X, then Z) and
/// ignores cells the body already overlaps, so a body inside a freshly placed block or an
/// unloaded chunk can still move out instead of getting stuck.
/// </summary>
public sealed class PlayerBody
{
    public const float HalfWidth = 0.3f;
    public const float Height = 1.8f;
    public const float EyeHeight = 1.62f;
    public const float Gravity = 28f;
    public const float JumpSpeed = 8.4f;
    public const float TerminalSpeed = 55f;
    /// <summary>Longer frames are clamped so a hitch cannot tunnel the body through terrain.</summary>
    public const float MaxStepSeconds = 0.1f;
    /// <summary>Upward speed while holding jump in water, and the slow sinking speed otherwise.</summary>
    public const float SwimSpeed = 4f;
    public const float SinkSpeed = 2f;
    private const float Epsilon = 1e-4f;

    private readonly Func<int, int, int, bool> _isSolid;
    private readonly Func<int, int, int, bool>? _isFluid;
    private readonly Func<int, int, int, BlockShape>? _shapeAt;
    private readonly Func<Vector3, Vector2>? _current;
    private readonly float _halfWidth, _height;

    /// <summary>Whether the body's lower half is in fluid.</summary>
    public bool InFluid => _isFluid != null &&
        _isFluid((int)MathF.Floor(Position.X), (int)MathF.Floor(Position.Y + MathF.Min(0.4f, _height / 2)), (int)MathF.Floor(Position.Z));

    public Vector3 Position { get; set; }
    public float VerticalVelocity { get; private set; }
    public bool OnGround { get; private set; }

    /// <param name="isSolid">Returns whether the block cell blocks movement; treat unloaded cells as solid.</param>
    /// <param name="shapeAt">What shape the block in a solid cell has; every solid cell is whole when missing.</param>
    /// <param name="current">What fluid carries the body with at a place, in blocks per second along X and Z.</param>
    public PlayerBody(Vector3 feetPosition, Func<int, int, int, bool> isSolid, Func<int, int, int, bool>? isFluid = null,
        float halfWidth = HalfWidth, float height = Height, Func<int, int, int, BlockShape>? shapeAt = null, Func<Vector3, Vector2>? current = null)
    {
        Position = feetPosition;
        _isSolid = isSolid;
        _isFluid = isFluid;
        _halfWidth = halfWidth;
        _height = height;
        _shapeAt = shapeAt;
        _current = current;
    }

    public Vector3 EyePosition => Position + new Vector3(0, EyeHeight, 0);

    /// <summary>
    /// How far the view still trails below the feet after a step up, in blocks. Physics moves
    /// the body onto a ledge in one tick; the camera catches up over a short time instead of
    /// snapping. Purely visual: collision, saving and any future networking use
    /// <see cref="Position"/>.
    /// </summary>
    public float StepLag { get; private set; }

    /// <summary>Eye position for the camera: <see cref="EyePosition"/> lowered by <see cref="StepLag"/>.</summary>
    public Vector3 SmoothedEyePosition => EyePosition - new Vector3(0, StepLag, 0);

    /// <summary>Share of the remaining step lag closed per second (exponential ease-out).</summary>
    public const float StepLagRate = 14f;
    /// <summary>Slowest catch-up, in blocks per second, so the ease ends instead of creeping.</summary>
    public const float StepLagMinSpeed = 1.5f;

    public AABB Bounds => BoundsAt(Position, _halfWidth, _height);

    public static AABB BoundsAt(Vector3 feet, float halfWidth = HalfWidth, float height = Height) => new()
    {
        MinX = feet.X - halfWidth, MaxX = feet.X + halfWidth,
        MinY = feet.Y, MaxY = feet.Y + height,
        MinZ = feet.Z - halfWidth, MaxZ = feet.Z + halfWidth
    };

    /// <summary>Whether the body overlaps the given block cell, or the part of it that a <paramref name="shape"/> fills.</summary>
    public bool Overlaps(int x, int y, int z, BlockShape shape = BlockShape.Whole)
    {
        foreach (ref readonly var part in BlockShapes.Boxes(shape))
            if (Bounds.Intersects(new AABB
                {
                    MinX = x + part.MinX, MinY = y + part.MinY, MinZ = z + part.MinZ, MaxX = x + part.MaxX, MaxY = y + part.MaxY, MaxZ = z + part.MaxZ
                })) return true;
        return false;
    }

    /// <summary>Throws the body up with <paramref name="speed"/> (a hit, a launch), unless it already rises faster.</summary>
    public void Launch(float speed)
    {
        VerticalVelocity = Math.Max(VerticalVelocity, speed);
        OnGround = false;
    }

    public void Stop()
    {
        VerticalVelocity = 0;
        StepLag = 0;
        OnGround = false;
    }

    /// <summary>
    /// Puts the body into a saved state (a server's authoritative state, or a state to replay commands from). The
    /// step-up view lag is presentation only and is cleared.
    /// </summary>
    public void Restore(Vector3 feet, float verticalVelocity, bool onGround)
    {
        Position = feet;
        VerticalVelocity = verticalVelocity;
        OnGround = onGround;
        StepLag = 0;
    }

    /// <summary>Advances the body with a horizontal world-space velocity in blocks per second.</summary>
    /// <param name="sneak">While sneaking on the ground, horizontal moves that would leave no block under the body are cancelled, so the body never walks off an edge.</param>
    public void Step(float seconds, Vector2 horizontalVelocity, bool jump, bool sneak = false)
    {
        float dt = Math.Clamp(seconds, 0, MaxStepSeconds);
        if (dt == 0) return;
        if (StepLag > 0) StepLag = Math.Max(0, StepLag - Math.Max(StepLag * StepLagRate, StepLagMinSpeed) * dt);
        // A current alone lifts nobody onto the bank.
        bool walks = horizontalVelocity != Vector2.Zero;
        if (InFluid)
        {
            if (_current != null) horizontalVelocity += _current(Position);
            // Holding jump swims up (and out onto a shore); otherwise sink slowly.
            VerticalVelocity = jump ? SwimSpeed : Math.Max(VerticalVelocity - Gravity * dt, -SinkSpeed);
        }
        else
        {
            if (jump && OnGround) VerticalVelocity = JumpSpeed;
            VerticalVelocity = Math.Max(VerticalVelocity - Gravity * dt, -TerminalSpeed);
        }

        var box = Bounds;
        float wantY = VerticalVelocity * dt;
        float dy = MoveAxis(box, 1, wantY);
        OnGround = wantY < 0 && dy > wantY;
        if (dy != wantY) VerticalVelocity = 0;
        Offset(ref box, 1, dy);
        var start = box;
        float wantX = horizontalVelocity.X * dt, wantZ = horizontalVelocity.Y * dt;
        bool guard = sneak && OnGround && !InFluid;
        float dx = MoveAxis(box, 0, wantX);
        if (guard && dx != 0 && !HasGroundBelow(Shifted(box, 0, dx))) dx = 0;
        Offset(ref box, 0, dx);
        float dz = MoveAxis(box, 2, wantZ);
        if (guard && dz != 0 && !HasGroundBelow(Shifted(box, 2, dz))) dz = 0;
        if (!guard && walks && OnGround && (dx != wantX || dz != wantZ) && TryStepUp(start, wantX, wantZ, out var stepped)
            && MathF.Abs(stepped.X) + MathF.Abs(stepped.Z) > MathF.Abs(dx) + MathF.Abs(dz) + Epsilon)
        {
            Position += new Vector3(stepped.X, dy + stepped.Y, stepped.Z);
            StepLag = Math.Min(StepLag + Math.Max(0, stepped.Y), StepHeight);
            return;
        }
        Position += new Vector3(dx, dy, dz);
        // Falling or jumping closes the gap too, so the view never sinks below where it was.
        if (StepLag > 0 && dy != 0) StepLag = Math.Max(0, StepLag - MathF.Abs(dy));
    }

    /// <summary>Highest ledge, in blocks, that walking climbs without jumping.</summary>
    public const float StepHeight = 1f;

    // Repeats the horizontal move from StepHeight higher (less under a low ceiling, enough for a slab), then settles back down onto the ledge.
    private bool TryStepUp(AABB box, float wantX, float wantZ, out Vector3 moved)
    {
        moved = default;
        float rise = MoveAxis(box, 1, StepHeight);
        if (rise <= Epsilon) return false;
        Offset(ref box, 1, rise);
        float dx = MoveAxis(box, 0, wantX);
        Offset(ref box, 0, dx);
        float dz = MoveAxis(box, 2, wantZ);
        Offset(ref box, 2, dz);
        float fall = MoveAxis(box, 1, -rise);
        moved = new Vector3(dx, rise + fall, dz);
        return true;
    }

    private static AABB Shifted(AABB box, int axis, float d)
    {
        Offset(ref box, axis, d);
        return box;
    }

    // Whether any solid cell lies directly under the box's footprint.
    private bool HasGroundBelow(AABB box)
    {
        int y = Floor(box.MinY - Epsilon);
        for (int x = Floor(box.MinX + Epsilon); x <= Floor(box.MaxX - Epsilon); x++)
        for (int z = Floor(box.MinZ + Epsilon); z <= Floor(box.MaxZ - Epsilon); z++)
        {
            if (!_isSolid(x, y, z)) continue;
            foreach (ref readonly var part in BlockShapes.Boxes(ShapeAt(x, y, z)))
                if (MathF.Abs(y + part.MaxY - box.MinY) < 2 * Epsilon && box.MaxX > x + part.MinX + Epsilon && box.MinX < x + part.MaxX - Epsilon
                    && box.MaxZ > z + part.MinZ + Epsilon && box.MinZ < z + part.MaxZ - Epsilon) return true;
        }
        return false;
    }

    private BlockShape ShapeAt(int x, int y, int z) => _shapeAt?.Invoke(x, y, z) ?? BlockShape.Whole;

    // Returns the allowed displacement along one axis, stopping at the first solid side entered. Sides of slabs and stairs
    // also lie in the middle of a cell, even of the one the body is in.
    private float MoveAxis(AABB box, int axis, float delta)
    {
        if (delta == 0) return 0;
        int a = (axis + 1) % 3, b = (axis + 2) % 3;
        int aMin = Floor(Min(box, a) + Epsilon), aMax = Floor(Max(box, a) - Epsilon);
        int bMin = Floor(Min(box, b) + Epsilon), bMax = Floor(Max(box, b) - Epsilon);
        bool forward = delta > 0;
        float edge = forward ? Max(box, axis) : Min(box, axis), end = edge + delta;
        int step = forward ? 1 : -1, last = Floor(forward ? end - Epsilon : end + Epsilon);
        float? stop = null;
        Span<int> cell = stackalloc int[3];
        for (int c = Floor(forward ? edge - Epsilon : edge + Epsilon); stop == null && (forward ? c <= last : c >= last); c += step)
        for (int i = aMin; i <= aMax; i++)
        for (int j = bMin; j <= bMax; j++)
        {
            cell[axis] = c; cell[a] = i; cell[b] = j;
            if (!_isSolid(cell[0], cell[1], cell[2])) continue;
            foreach (ref readonly var part in BlockShapes.Boxes(ShapeAt(cell[0], cell[1], cell[2])))
            {
                if (Max(box, a) <= i + Min(part, a) + Epsilon || Min(box, a) >= i + Max(part, a) - Epsilon
                    || Max(box, b) <= j + Min(part, b) + Epsilon || Min(box, b) >= j + Max(part, b) - Epsilon) continue;
                float side = c + (forward ? Min(part, axis) : Max(part, axis));
                // Behind the edge: the body is already inside. Beyond the end: not reached.
                if (forward ? side < edge - Epsilon || side >= end : side > edge + Epsilon || side <= end) continue;
                stop = stop is not { } nearest ? side : forward ? MathF.Min(nearest, side) : MathF.Max(nearest, side);
            }
        }
        if (stop is not { } at) return delta;
        return forward ? Math.Max(0, at - edge) : Math.Min(0, at - edge);
    }

    private static int Floor(float value) => (int)MathF.Floor(value);
    private static float Min(in AABB box, int axis) => axis switch { 0 => box.MinX, 1 => box.MinY, _ => box.MinZ };
    private static float Max(in AABB box, int axis) => axis switch { 0 => box.MaxX, 1 => box.MaxY, _ => box.MaxZ };

    private static void Offset(ref AABB box, int axis, float d)
    {
        switch (axis)
        {
            case 0: box.MinX += d; box.MaxX += d; break;
            case 1: box.MinY += d; box.MaxY += d; break;
            default: box.MinZ += d; box.MaxZ += d; break;
        }
    }
}
