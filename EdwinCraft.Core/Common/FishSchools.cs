using System.Numerics;

namespace EdwinCraft.Core.Common;

/// <summary>
/// Small schools of fish in the water around the viewer. A school wanders, turns before shores and the sea bed, and
/// darts away from a viewer who comes close. No fish ever leaves the water. Pure simulation (no graphics card); main thread only.
/// </summary>
public sealed class FishSchools
{
    public const int MaxSchools = 5, MaxFishPerSchool = 10, Kinds = 3;
    public const int MaxFish = MaxSchools * MaxFishPerSchool;
    /// <summary>Horizontal distance from the viewer at which schools appear, and the distance beyond which they are dropped.</summary>
    public const float MinSpawnDistance = 9f, MaxSpawnDistance = 26f, LeaveDistance = 44f;
    /// <summary>A viewer closer than this scares a school.</summary>
    public const float ScareDistance = 4.5f;
    /// <summary>Seconds a school takes to grow to full size or to vanish, so fish never pop in or out.</summary>
    public const float FadeSeconds = 1.5f;

    private const float TrySeconds = 0.5f, FleeSeconds = 1.6f, FleeSpeed = 3.5f, LookAhead = 2.5f;
    /// <summary>Water kept above and below a fish, so its back does not stick out of the surface.</summary>
    private const float Margin = 0.3f;
    /// <summary>Where water is searched for in a column: from this far above the viewer to this far below.</summary>
    private const int SearchAbove = 10, SearchBelow = 40, MaxDepth = 20;

    public struct Fish
    {
        public Vector3 Position;
        /// <summary>Unit vector the head points along.</summary>
        public Vector3 Facing;
        /// <summary>Angle of the tail beat in radians.</summary>
        public float TailPhase;
        /// <summary>Size, including the growing and shrinking while the school appears or leaves.</summary>
        public float Scale;
        /// <summary>Which of the <see cref="Kinds"/> it is; one kind per school.</summary>
        public int Kind;
        internal Vector3 Velocity;
        internal Vector3 Slot; // Place in the school: right, up, forward.
        internal float Size, Rhythm;
    }

    private sealed class School
    {
        public Vector3 Center;
        public float Heading, Turn, Rise, Speed, Fade, Flee, Age, UntilRise;
        public bool Leaving;
        public readonly Fish[] Fish = new Fish[MaxFishPerSchool];
        public int Count;
    }

    private readonly List<School> _schools = new();
    private readonly Fish[] _fish = new Fish[MaxFish];
    private readonly Random _random;
    private float _untilTry;

    /// <summary>All fish of all schools, valid until the next <see cref="Update"/>.</summary>
    public ReadOnlySpan<Fish> Fishes => _fish.AsSpan(0, Count);
    public int Count { get; private set; }
    public int SchoolCount => _schools.Count;

    public FishSchools(int? seed = null) => _random = seed is { } s ? new Random(s) : new Random();

    /// <summary>Moves everything, e.g. when the player wrapped to the other side of the world.</summary>
    public void Shift(Vector3 offset)
    {
        foreach (var school in _schools)
        {
            school.Center += offset;
            for (int i = 0; i < school.Count; i++) school.Fish[i].Position += offset;
        }
        for (int i = 0; i < Count; i++) _fish[i].Position += offset;
    }

    /// <param name="isWater">Whether a block is water; false where no terrain is loaded.</param>
    public void Update(float seconds, Vector3 viewer, Func<int, int, int, bool> isWater)
    {
        if (seconds <= 0) return;
        seconds = Math.Min(seconds, 0.1f); // A long frame must not carry fish through a wall.
        if (_schools.Count < MaxSchools && (_untilTry -= seconds) <= 0)
        {
            _untilTry = TrySeconds;
            if (Spawn(viewer, isWater) is { } school) _schools.Add(school);
        }
        Count = 0;
        for (int i = _schools.Count - 1; i >= 0; i--)
        {
            var school = _schools[i];
            // A school whose water was dug away or drained leaves too.
            school.Leaving |= Vector3.DistanceSquared(school.Center, viewer) > LeaveDistance * LeaveDistance || !Fits(school.Center, isWater);
            school.Fade = Math.Clamp(school.Fade + (school.Leaving ? -seconds : seconds) / FadeSeconds, 0, 1);
            if (school.Leaving && school.Fade <= 0) { _schools.RemoveAt(i); continue; }
            Steer(school, seconds, viewer, isWater);
            Swim(school, seconds, isWater);
            school.Fish.AsSpan(0, school.Count).CopyTo(_fish.AsSpan(Count));
            Count += school.Count;
        }
    }

    private School? Spawn(Vector3 viewer, Func<int, int, int, bool> isWater)
    {
        var (sin, cos) = MathF.SinCos(Between(0, MathF.Tau));
        float distance = Between(MinSpawnDistance, MaxSpawnDistance);
        float x = viewer.X + cos * distance, z = viewer.Z + sin * distance;
        int bx = (int)MathF.Floor(x), bz = (int)MathF.Floor(z), from = (int)MathF.Floor(viewer.Y) + SearchAbove;
        int top = from;
        while (!isWater(bx, top, bz))
            if (--top < from - SearchAbove - SearchBelow) return null;
        int bottom = top;
        while (bottom > top - MaxDepth && isWater(bx, bottom - 1, bz)) bottom--;
        if (top == bottom) return null; // Too shallow.

        var school = new School
        {
            Center = new Vector3(x, Between(bottom + 0.5f, top + 0.5f), z),
            Heading = Between(0, MathF.Tau), Speed = Between(0.8f, 1.5f), Count = _random.Next(4, MaxFishPerSchool + 1),
        };
        if (!Fits(school.Center, isWater)) return null;
        int kind = _random.Next(Kinds);
        var (forward, right) = Axes(school.Heading);
        for (int i = 0; i < school.Count; i++)
        {
            var slot = new Vector3(Between(-1.5f, 1.5f), Between(-0.6f, 0.6f), Between(-1.8f, 1.8f));
            var position = school.Center + right * slot.X + Vector3.UnitY * slot.Y + forward * slot.Z;
            school.Fish[i] = new Fish
            {
                // Those whose place is in a wall start in the middle and spread out from there.
                Position = Fits(position, isWater) ? position : school.Center, Facing = forward, Velocity = forward * school.Speed,
                Slot = slot, Kind = kind, Size = Between(0.75f, 1.2f), Rhythm = (float)_random.NextDouble(), TailPhase = Between(0, MathF.Tau),
            };
        }
        return school;
    }

    private void Steer(School school, float seconds, Vector3 viewer, Func<int, int, int, bool> isWater)
    {
        school.Age += seconds;
        school.Flee = Math.Max(0, school.Flee - seconds);
        var away = school.Center - viewer;
        if (away.LengthSquared() < ScareDistance * ScareDistance) school.Flee = FleeSeconds;

        school.Turn = Math.Clamp(school.Turn + Between(-1.5f, 1.5f) * seconds, -0.5f, 0.5f);
        float wanted = school.Heading + school.Turn;
        if (school.Flee > 0) wanted = MathF.Atan2(away.Z, away.X);
        // The free direction nearest to the wanted one.
        for (int step = 0; step <= 12; step++)
        {
            float angle = wanted + (step % 2 == 0 ? 1 : -1) * ((step + 1) / 2) * (MathF.PI / 6);
            if (!Fits(school.Center + Axes(angle).Forward * LookAhead, isWater)) continue;
            wanted = angle;
            break;
        }
        float turn = MathF.IEEERemainder(wanted - school.Heading, MathF.Tau);
        float fastest = (school.Flee > 0 ? 6f : 2f) * seconds;
        school.Heading += Math.Clamp(turn, -fastest, fastest);

        if ((school.UntilRise -= seconds) <= 0)
        {
            school.UntilRise = Between(2, 6);
            school.Rise = Between(-0.3f, 0.3f);
        }
        if (!Fits(school.Center + Vector3.UnitY * (MathF.Sign(school.Rise) * 0.8f), isWater)) school.Rise = 0;

        var velocity = Axes(school.Heading).Forward * Speed(school) + Vector3.UnitY * school.Rise;
        school.Center = Slide(school.Center, velocity * seconds, isWater);
    }

    private static float Speed(School school) => school.Speed + (FleeSpeed - school.Speed) * Math.Min(1, school.Flee / FleeSeconds * 1.5f);

    private static void Swim(School school, float seconds, Func<int, int, int, bool> isWater)
    {
        var (forward, right) = Axes(school.Heading);
        float speed = Speed(school);
        for (int i = 0; i < school.Count; i++)
        {
            ref var fish = ref school.Fish[i];
            float t = school.Age + fish.Rhythm * 100;
            var place = fish.Slot + new Vector3(MathF.Sin(t * 0.6f) * 0.4f, MathF.Sin(t * 0.5f + 2) * 0.2f, MathF.Cos(t * 0.45f) * 0.5f);
            var target = school.Center + right * place.X + Vector3.UnitY * place.Y + forward * place.Z;
            var wanted = forward * speed + (target - fish.Position) * (0.8f + 0.6f * fish.Rhythm);
            float length = wanted.Length(), most = speed * 1.8f;
            if (length > most) wanted *= most / length;
            fish.Velocity = Vector3.Lerp(fish.Velocity, wanted, 1 - MathF.Exp(-4 * seconds));
            fish.Position = Slide(fish.Position, fish.Velocity * seconds, isWater);

            // Fish swim almost level, also on their way up or down.
            var look = fish.Velocity with { Y = fish.Velocity.Y * 0.6f };
            if (look.LengthSquared() > 0.01f)
            {
                var facing = Vector3.Lerp(fish.Facing, Vector3.Normalize(look), 1 - MathF.Exp(-6 * seconds));
                // Halfway through an about-turn the blend can be nearly zero.
                fish.Facing = facing.LengthSquared() > 1e-4f ? Vector3.Normalize(facing) : right;
            }
            fish.TailPhase = (fish.TailPhase + (4 + 5 * fish.Velocity.Length()) * seconds) % MathF.Tau;
            fish.Scale = fish.Size * school.Fade;
        }
    }

    /// <summary>Moves a point axis by axis as far as there is water, so it slides along walls.</summary>
    private static Vector3 Slide(Vector3 position, Vector3 step, Func<int, int, int, bool> isWater)
    {
        for (int axis = 0; axis < 3; axis++)
        {
            var next = position;
            next[axis] += step[axis];
            if (Fits(next, isWater)) position = next;
        }
        return position;
    }

    private static bool Fits(Vector3 p, Func<int, int, int, bool> isWater)
    {
        int x = (int)MathF.Floor(p.X), z = (int)MathF.Floor(p.Z);
        int low = (int)MathF.Floor(p.Y - Margin), high = (int)MathF.Floor(p.Y + Margin);
        return isWater(x, low, z) && (high == low || isWater(x, high, z));
    }

    /// <summary>Forward and right of a heading in radians, counted from +X towards +Z.</summary>
    private static (Vector3 Forward, Vector3 Right) Axes(float heading)
    {
        var (sin, cos) = MathF.SinCos(heading);
        return (new Vector3(cos, 0, sin), new Vector3(-sin, 0, cos));
    }

    private float Between(float min, float max) => min + (max - min) * (float)_random.NextDouble();
}
