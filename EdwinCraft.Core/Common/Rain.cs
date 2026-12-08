using System.Numerics;

namespace EdwinCraft.Core.Common;

/// <summary>
/// Simple rain: a deterministic weather schedule plus drops that fall in a column around the
/// camera. Drops that start or land inside a solid block vanish, so there is no rain in caves or
/// under overhangs. Pure simulation (no GL); main thread only.
/// </summary>
public sealed class Rain
{
    public const int MaxDrops = 1500;
    public const float Radius = 18f;
    public const float SpawnHeight = 16f;
    public const float FallSpeed = 22f;
    /// <summary>Drops above the snow line fall as snowflakes at this speed.</summary>
    public const float SnowFallSpeed = 3f;
    /// <summary>World height above which drops are snow (<see cref="Terrain.Generation.TerrainGenerator.SnowLine"/>).</summary>
    public const float SnowLine = Terrain.Generation.TerrainGenerator.SnowLine;

    /// <summary>Whether a drop at this height is a snowflake.</summary>
    public static bool IsSnow(Vector3 drop) => drop.Y > SnowLine;
    /// <summary>Length of the weather cycle in seconds; it rains during the last <see cref="RainSeconds"/>.</summary>
    public const double CycleSeconds = 900;
    public const double RainSeconds = 180;
    private const double FadeSeconds = 20;

    private readonly Vector3[] _drops = new Vector3[MaxDrops];
    private readonly Random _random;
    public int Count { get; private set; }
    public ReadOnlySpan<Vector3> Drops => _drops.AsSpan(0, Count);

    public Rain(int seed = 1) => _random = new Random(seed);

    /// <summary>Rain strength in [0, 1] after <paramref name="seconds"/> of play: dry, then a shower that fades in and out.</summary>
    public static float Intensity(double seconds)
    {
        double t = seconds % CycleSeconds;
        if (t < 0) t += CycleSeconds;
        double start = CycleSeconds - RainSeconds;
        if (t < start) return 0;
        double into = t - start, left = CycleSeconds - t;
        return (float)Math.Clamp(Math.Min(into, left) / FadeSeconds, 0, 1);
    }

    /// <summary>
    /// Moves drops down, removes those that hit a solid block or the ground plane far below,
    /// and spawns new ones above the camera up to <c>intensity * MaxDrops</c>.
    /// </summary>
    public void Update(float seconds, Vector3 camera, float intensity, Func<int, int, int, bool> isSolid)
    {
        if (seconds <= 0) return;
        for (int i = 0; i < Count;)
        {
            ref var drop = ref _drops[i];
            drop.Y -= (IsSnow(drop) ? SnowFallSpeed : FallSpeed) * seconds;
            bool outside = drop.Y < camera.Y - SpawnHeight
                || MathF.Abs(drop.X - camera.X) > Radius || MathF.Abs(drop.Z - camera.Z) > Radius;
            if (outside || isSolid((int)MathF.Floor(drop.X), (int)MathF.Floor(drop.Y), (int)MathF.Floor(drop.Z)))
            {
                _drops[i] = _drops[--Count];
                continue;
            }
            i++;
        }

        int target = (int)(Math.Clamp(intensity, 0, 1) * MaxDrops);
        // Spawn at most a share per update so drops spread over heights instead of falling as a sheet.
        int spawn = Math.Min(target - Count, Math.Max(1, (int)(MaxDrops * seconds * 1.5f)));
        for (int n = 0; n < spawn; n++)
        {
            var p = new Vector3(
                camera.X + ((float)_random.NextDouble() * 2 - 1) * Radius,
                camera.Y + SpawnHeight * (0.5f + 0.5f * (float)_random.NextDouble()),
                camera.Z + ((float)_random.NextDouble() * 2 - 1) * Radius);
            if (isSolid((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y), (int)MathF.Floor(p.Z))) continue;
            _drops[Count++] = p;
        }
    }

    public void Clear() => Count = 0;

    /// <summary>Moves every drop, e.g. when the player wrapped to the other side of the world.</summary>
    public void Shift(Vector3 offset)
    {
        for (int i = 0; i < Count; i++) _drops[i] += offset;
    }
}
