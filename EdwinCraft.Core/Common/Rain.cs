using System.Numerics;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Common;

/// <summary>
/// Simple rain: a deterministic weather schedule plus drops that fall in a column around the
/// camera, as rain or snowflakes depending on the place (<see cref="Precipitation"/>). Drops that start or land inside a
/// solid block vanish, so there is no rain in caves or under overhangs; rain splashes where it lands. Pure simulation
/// (no graphics card); main thread only.
/// </summary>
public sealed class Rain
{
    public const int MaxDrops = 1500;
    public const float Radius = 18f;
    public const float SpawnHeight = 16f;
    public const float FallSpeed = 22f;
    /// <summary>Snowflakes fall at this speed.</summary>
    public const float SnowFallSpeed = 3f;
    /// <summary>World height above which it snows in every biome.</summary>
    public const float SnowLine = TerrainGenerator.SnowLine;
    /// <summary>How fast snowflakes sway sideways, in blocks per second.</summary>
    public const float SnowSway = 0.7f;

    /// <summary>Splashes alive at most, and how long one lasts.</summary>
    public const int MaxSplashes = 512;
    public const float SplashSeconds = 0.2f;

    /// <summary>A falling drop; it stays rain or snow for its whole way down.</summary>
    public readonly record struct Drop(Vector3 Position, bool Snow);
    /// <summary>Where a rain drop landed, <paramref name="Age"/> seconds ago.</summary>
    public readonly record struct Splash(Vector3 Position, float Age);

    /// <summary>Length of the weather cycle in seconds; it rains during the last <see cref="RainSeconds"/>.</summary>
    public const double CycleSeconds = 900;
    public const double RainSeconds = 180;
    private const double FadeSeconds = 20;

    private readonly Drop[] _drops = new Drop[MaxDrops];
    private readonly Splash[] _splashes = new Splash[MaxSplashes];
    private readonly Random _random;
    private readonly Func<int, int, Biome>? _biomeAt;
    public int Count { get; private set; }
    public ReadOnlySpan<Drop> Drops => _drops.AsSpan(0, Count);
    public int SplashCount { get; private set; }
    public ReadOnlySpan<Splash> Splashes => _splashes.AsSpan(0, SplashCount);

    /// <param name="biomeAt">Biome of a column; null means meadow everywhere (biomes off).</param>
    public Rain(int seed = 1, Func<int, int, Biome>? biomeAt = null)
    {
        _random = new Random(seed);
        _biomeAt = biomeAt;
    }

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
    /// Moves drops down, removes those that hit a solid block, a fluid or the ground plane far below,
    /// and spawns new ones above the camera up to <c>intensity * MaxDrops</c>.
    /// </summary>
    /// <param name="isFluid">Fluid cells stop drops too; null when there are none.</param>
    public void Update(float seconds, Vector3 camera, float intensity, Func<int, int, int, bool> isSolid, Func<int, int, int, bool>? isFluid = null)
    {
        if (seconds <= 0) return;
        AgeSplashes(seconds);
        for (int i = 0; i < Count;)
        {
            var (p, snow) = _drops[i];
            p.Y -= (snow ? SnowFallSpeed : FallSpeed) * seconds;
            // The height and the place are phase enough: neighbours sway differently, and a flake needs no extra state.
            if (snow) p.X += MathF.Sin(p.Y * 1.1f + p.Z * 2.3f) * SnowSway * seconds;
            bool outside = p.Y < camera.Y - SpawnHeight
                || MathF.Abs(p.X - camera.X) > Radius || MathF.Abs(p.Z - camera.Z) > Radius;
            if (outside || Stops(p))
            {
                if (!outside && !snow) AddSplash(p);
                _drops[i] = _drops[--Count];
                continue;
            }
            _drops[i] = new Drop(p, snow);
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
            var kind = Precipitation.At(_biomeAt?.Invoke((int)MathF.Floor(p.X), (int)MathF.Floor(p.Z)) ?? Biome.Meadow, p.Y);
            if (kind == PrecipitationKind.None || Stops(p)) continue;
            _drops[Count++] = new Drop(p, kind == PrecipitationKind.Snow);
        }

        bool Stops(Vector3 p)
        {
            int x = (int)MathF.Floor(p.X), y = (int)MathF.Floor(p.Y), z = (int)MathF.Floor(p.Z);
            return isSolid(x, y, z) || isFluid?.Invoke(x, y, z) == true;
        }
    }

    private void AgeSplashes(float seconds)
    {
        for (int i = 0; i < SplashCount;)
        {
            var aged = _splashes[i] with { Age = _splashes[i].Age + seconds };
            if (aged.Age < SplashSeconds) _splashes[i++] = aged;
            else _splashes[i] = _splashes[--SplashCount];
        }
    }

    // On top of the cell the drop fell into.
    private void AddSplash(Vector3 drop)
    {
        if (SplashCount < MaxSplashes) _splashes[SplashCount++] = new Splash(drop with { Y = MathF.Floor(drop.Y) + 1.02f }, 0);
    }

    public void Clear() => Count = SplashCount = 0;

    /// <summary>Moves every drop, e.g. when the player wrapped to the other side of the world.</summary>
    public void Shift(Vector3 offset)
    {
        for (int i = 0; i < Count; i++) _drops[i] = _drops[i] with { Position = _drops[i].Position + offset };
        for (int i = 0; i < SplashCount; i++) _splashes[i] = _splashes[i] with { Position = _splashes[i].Position + offset };
    }
}
