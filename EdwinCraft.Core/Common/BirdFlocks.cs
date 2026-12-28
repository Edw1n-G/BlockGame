using System.Numerics;

namespace EdwinCraft.Core.Common;

/// <summary>
/// Small flocks of birds that cross the sky on dry days. A flock appears far away, passes near the viewer some way
/// above the ground, climbs over hills and disappears far away again. Pure simulation (no graphics card); main thread only.
/// </summary>
public sealed class BirdFlocks
{
    public const int MaxFlocks = 3, MaxBirdsPerFlock = 9;
    public const int MaxBirds = MaxFlocks * MaxBirdsPerFlock;
    /// <summary>Horizontal distance from the viewer at which flocks appear, and beyond which they are dropped.</summary>
    public const float SpawnDistance = 130f, LeaveDistance = 170f;
    /// <summary>How far above the ground a flock flies.</summary>
    public const float MinClearance = 16f, MaxClearance = 34f;
    /// <summary>Seconds a flock takes to grow to full size or to vanish, so birds never pop in or out.</summary>
    public const float FadeSeconds = 3f;
    /// <summary>How far up and down the ground is searched for.</summary>
    public const int GroundSearch = 96;

    private const float MinPause = 10f, MaxPause = 40f, ClimbSpeed = 6f, SinkSpeed = 2.5f, LookSeconds = 0.25f;

    public struct Bird
    {
        public Vector3 Position;
        public Vector3 Velocity;
        /// <summary>Angle of the wing beat in radians; the wings follow its sine.</summary>
        public float WingPhase;
        /// <summary>Strength of the wing beat in [0, 1]; 0 while gliding.</summary>
        public float Beat;
        /// <summary>Sideways lean in radians, positive to the right.</summary>
        public float Bank;
        /// <summary>Size in [0, 1] while the flock appears or leaves.</summary>
        public float Scale;
        /// <summary>A white water bird instead of a dark one.</summary>
        public bool White;
        internal Vector3 Slot; // Place in the flock: right, up, back.
        internal float Rhythm; // Own random number in [0, 1).
    }

    private sealed class Flock
    {
        public Vector3 Center;
        public float Heading, Turn, Speed, Clearance, Age, Fade;
        public bool Leaving;
        public float? HighestGround;
        public float UntilLook;
        public readonly Bird[] Birds = new Bird[MaxBirdsPerFlock];
        public int Count;
    }

    private readonly List<Flock> _flocks = new();
    private readonly Bird[] _birds = new Bird[MaxBirds];
    private readonly Random _random;
    private float _untilNext;

    /// <summary>All birds of all flocks, valid until the next <see cref="Update"/>.</summary>
    public ReadOnlySpan<Bird> Birds => _birds.AsSpan(0, Count);
    public int Count { get; private set; }
    public int FlockCount => _flocks.Count;

    public BirdFlocks(int? seed = null)
    {
        _random = seed is { } s ? new Random(s) : new Random();
        _untilNext = Between(0, MinPause);
    }

    /// <summary>Whether birds fly: by day and in dry weather, like the birdsong.</summary>
    public static bool FlyingWeather(float daylight, float rain) => daylight > 0.7f && rain < 0.3f;

    /// <summary>Moves everything, e.g. when the player wrapped to the other side of the world.</summary>
    public void Shift(Vector3 offset)
    {
        foreach (var flock in _flocks)
        {
            flock.Center += offset;
            for (int i = 0; i < flock.Count; i++) flock.Birds[i].Position += offset;
        }
        for (int i = 0; i < Count; i++) _birds[i].Position += offset;
    }

    /// <param name="ground">Height of the ground or water surface at (x, z), searched around a height; null where no terrain is loaded.</param>
    /// <param name="isWater">Whether that surface is water.</param>
    public void Update(float seconds, Vector3 viewer, bool flyingWeather, Func<int, int, int, int?> ground, Func<int, int, int, bool> isWater)
    {
        if (seconds <= 0) return;
        // A long frame must not throw birds out of their flock.
        seconds = Math.Min(seconds, 0.1f);
        if (flyingWeather && _flocks.Count < MaxFlocks && (_untilNext -= seconds) <= 0)
        {
            _untilNext = Between(MinPause, MaxPause);
            _flocks.Add(Spawn(viewer, ground, isWater));
        }
        Count = 0;
        for (int i = _flocks.Count - 1; i >= 0; i--)
        {
            var flock = _flocks[i];
            var away = flock.Center - viewer;
            flock.Leaving |= !flyingWeather || away.X * away.X + away.Z * away.Z > LeaveDistance * LeaveDistance;
            Move(flock, seconds, ground);
            if (flock.Leaving && flock.Fade <= 0) { _flocks.RemoveAt(i); continue; }
            flock.Birds.AsSpan(0, flock.Count).CopyTo(_birds.AsSpan(Count));
            Count += flock.Count;
        }
    }

    private Flock Spawn(Vector3 viewer, Func<int, int, int, int?> ground, Func<int, int, int, bool> isWater)
    {
        float from = Between(0, MathF.Tau);
        var (sin, cos) = MathF.SinCos(from);
        var flock = new Flock
        {
            // Towards the viewer, but usually past them.
            Heading = from + MathF.PI + Between(-0.5f, 0.5f),
            Speed = Between(8, 11),
            Clearance = Between(MinClearance, MaxClearance),
            Count = _random.Next(4, MaxBirdsPerFlock + 1),
        };
        float x = viewer.X + cos * SpawnDistance, z = viewer.Z + sin * SpawnDistance;
        // Terrain that far out is often not loaded: then the ground below the viewer is the best guess.
        int? below = ground((int)MathF.Floor(viewer.X), (int)MathF.Floor(viewer.Y), (int)MathF.Floor(viewer.Z));
        float surface = ground((int)MathF.Floor(x), (int)MathF.Floor(viewer.Y), (int)MathF.Floor(z)) ?? below ?? viewer.Y;
        flock.Center = new Vector3(x, surface + flock.Clearance, z);
        bool white = below is { } y && isWater((int)MathF.Floor(viewer.X), y, (int)MathF.Floor(viewer.Z)) || _random.NextDouble() < 0.25;
        var (forward, right) = Axes(flock.Heading);
        for (int i = 0; i < flock.Count; i++)
        {
            // A loose wedge: the first bird leads, the others alternate to its sides.
            int row = (i + 1) / 2, side = i % 2 == 0 ? 1 : -1;
            var slot = new Vector3(side * row * 2.6f + Between(-0.6f, 0.6f), Between(-0.8f, 0.8f), row * 2.2f + Between(-0.6f, 0.6f));
            flock.Birds[i] = new Bird
            {
                Slot = slot, Rhythm = (float)_random.NextDouble(), White = white, WingPhase = Between(0, MathF.Tau),
                Position = flock.Center + right * slot.X + Vector3.UnitY * slot.Y - forward * slot.Z, Velocity = forward * flock.Speed,
            };
        }
        return flock;
    }

    private void Move(Flock flock, float seconds, Func<int, int, int, int?> ground)
    {
        flock.Age += seconds;
        flock.Fade = Math.Clamp(flock.Fade + (flock.Leaving ? -seconds : seconds) / FadeSeconds, 0, 1);
        flock.Turn = Math.Clamp(flock.Turn + Between(-0.5f, 0.5f) * seconds, -0.12f, 0.12f);
        flock.Heading += flock.Turn * seconds;
        var (forward, right) = Axes(flock.Heading);

        // The highest ground on the next stretch, so the flock climbs before a hill instead of into it.
        if ((flock.UntilLook -= seconds) <= 0)
        {
            flock.UntilLook = LookSeconds;
            flock.HighestGround = null;
            int from = (int)MathF.Floor(flock.Center.Y);
            for (int step = 0; step <= 3; step++)
            {
                var ahead = flock.Center + forward * (flock.Speed * step);
                if (ground((int)MathF.Floor(ahead.X), from, (int)MathF.Floor(ahead.Z)) is { } height)
                    flock.HighestGround = Math.Max(flock.HighestGround ?? height, height);
            }
        }
        float climb = 0;
        if (flock.HighestGround is { } top) climb = Math.Clamp(top + flock.Clearance - flock.Center.Y, -SinkSpeed, ClimbSpeed);
        flock.Center += (forward * flock.Speed + Vector3.UnitY * climb) * seconds;

        for (int i = 0; i < flock.Count; i++)
        {
            ref var bird = ref flock.Birds[i];
            float t = flock.Age + bird.Rhythm * 100;
            var sway = new Vector3(MathF.Sin(t * 0.7f) * 0.7f, MathF.Sin(t * 0.9f + 2) * 0.5f, MathF.Cos(t * 0.6f) * 0.6f);
            var place = bird.Slot + sway;
            var target = flock.Center + right * place.X + Vector3.UnitY * place.Y - forward * place.Z;
            // Every bird follows its place a little late and in its own time, so a turn runs through the flock.
            var wanted = forward * flock.Speed + Vector3.UnitY * climb + (target - bird.Position) * (0.8f + 0.5f * bird.Rhythm);
            var before = bird.Velocity;
            bird.Velocity = Vector3.Lerp(before, wanted, 1 - MathF.Exp(-3 * seconds));
            bird.Position += bird.Velocity * seconds;

            float sideways = Vector3.Dot(bird.Velocity - before, right) / seconds;
            bird.Bank += (Math.Clamp(sideways * 0.25f, -0.6f, 0.6f) - bird.Bank) * Math.Min(1, 4 * seconds);
            // A few beats, then a glide; always beating while climbing.
            float beat = climb > 1.5f || MathF.Sin(t * 1.1f) > -0.2f ? 1 : 0;
            bird.Beat += (beat - bird.Beat) * Math.Min(1, 5 * seconds);
            bird.WingPhase = (bird.WingPhase + (11 + 3 * bird.Rhythm) * seconds) % MathF.Tau;
            bird.Scale = flock.Fade;
        }
    }

    /// <summary>Forward and right of a heading in radians, counted from +X towards +Z.</summary>
    private static (Vector3 Forward, Vector3 Right) Axes(float heading)
    {
        var (sin, cos) = MathF.SinCos(heading);
        return (new Vector3(cos, 0, sin), new Vector3(-sin, 0, cos));
    }

    /// <summary>
    /// The block height of the surface at a column: from <paramref name="y"/> up out of solid ground or down to it,
    /// at most <see cref="GroundSearch"/> blocks; null when there is none.
    /// </summary>
    public static int? FindGround(int x, int y, int z, Func<int, int, int, bool> isGround)
    {
        if (isGround(x, y, z))
        {
            for (int up = 1; up <= GroundSearch; up++)
                if (!isGround(x, y + up, z)) return y + up - 1;
            return y + GroundSearch;
        }
        for (int down = 1; down <= GroundSearch; down++)
            if (isGround(x, y - down, z)) return y - down;
        return null;
    }

    private float Between(float min, float max) => min + (max - min) * (float)_random.NextDouble();
}
