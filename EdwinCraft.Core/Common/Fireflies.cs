using System.Numerics;

namespace EdwinCraft.Core.Common;

/// <summary>
/// Fireflies on summer nights: small glowing points that hover and blink a little above grass near the camera.
/// They appear as the light fades (the same night curve as the crickets) and stay away in rain.
/// Pure simulation (no graphics card); main thread only.
/// </summary>
public sealed class Fireflies
{
    public const int MaxFlies = 64;
    /// <summary>Horizontal distance from the camera within which flies live.</summary>
    public const float Radius = 16f;
    /// <summary>How far above and below the camera a grass surface is searched for.</summary>
    public const int SearchHeight = 12;
    private const float MinLife = 10f, MaxLife = 25f, FadeSeconds = 2f;

    public struct Fly
    {
        public Vector3 Anchor;
        public Vector3 Position;
        public float Phase;
        public float Age;
        public float Life;
        /// <summary>Brightness in [0, 1]: blinking times the fade in and out.</summary>
        public float Glow;
    }

    private readonly Fly[] _flies = new Fly[MaxFlies];
    private readonly Random _random;
    private float _time;

    public int Count { get; private set; }
    public ReadOnlySpan<Fly> Flies => _flies.AsSpan(0, Count);

    public Fireflies(int seed = 1) => _random = new Random(seed);

    /// <summary>How many flies a night strength (0 day, 1 deep night) and rain strength allow.</summary>
    public static int Target(float night, float rain) =>
        (int)(MaxFlies * Math.Clamp(night, 0, 1) * (1 - Math.Clamp(rain, 0, 1)));

    public void Clear() => Count = 0;

    /// <summary>Moves every fly, e.g. when the player wrapped to the other side of the world.</summary>
    public void Shift(Vector3 offset)
    {
        for (int i = 0; i < Count; i++) { _flies[i].Anchor += offset; _flies[i].Position += offset; }
    }

    /// <summary>
    /// Ages and moves the flies, removes old or far ones and spawns new ones above grass
    /// (<paramref name="isGrass"/>) with air above (<paramref name="isAir"/>) until <see cref="Target"/> is reached.
    /// </summary>
    public void Update(float seconds, Vector3 camera, float night, float rain,
        Func<int, int, int, bool> isGrass, Func<int, int, int, bool> isAir)
    {
        if (seconds <= 0) return;
        _time += seconds;
        int target = Target(night, rain);
        for (int i = 0; i < Count;)
        {
            ref var fly = ref _flies[i];
            fly.Age += seconds;
            bool far = MathF.Abs(fly.Anchor.X - camera.X) > Radius * 1.3f || MathF.Abs(fly.Anchor.Z - camera.Z) > Radius * 1.3f;
            // Extra flies (dawn, rain) shorten their life so they fade out instead of vanishing.
            if (i >= target && fly.Life - fly.Age > FadeSeconds) fly.Life = fly.Age + FadeSeconds;
            if (fly.Age >= fly.Life || far)
            {
                _flies[i] = _flies[--Count];
                continue;
            }
            float t = _time * 0.6f + fly.Phase;
            fly.Position = fly.Anchor + new Vector3(MathF.Sin(t * 1.3f) * 1.2f, MathF.Sin(t * 0.9f + 1f) * 0.4f, MathF.Cos(t * 1.1f) * 1.2f);
            float fade = Math.Min(Math.Min(fly.Age, fly.Life - fly.Age) / FadeSeconds, 1f);
            float blink = MathF.Pow(0.5f + 0.5f * MathF.Sin(_time * 2.2f + fly.Phase * 3f), 2f);
            fly.Glow = fade * (0.3f + 0.7f * blink);
            i++;
        }

        // A few tries per update so a missing surface (water, forest floor) costs little.
        for (int tries = 0; tries < 6 && Count < target; tries++)
        {
            int x = (int)MathF.Floor(camera.X + ((float)_random.NextDouble() * 2 - 1) * Radius);
            int z = (int)MathF.Floor(camera.Z + ((float)_random.NextDouble() * 2 - 1) * Radius);
            int top = (int)MathF.Floor(camera.Y) + SearchHeight;
            for (int y = top; y > top - 2 * SearchHeight; y--)
            {
                if (!isAir(x, y, z)) continue;
                if (!isAir(x, y - 1, z))
                {
                    if (isGrass(x, y - 1, z))
                    {
                        var anchor = new Vector3(x + 0.5f, y + 0.6f + 1.6f * (float)_random.NextDouble(), z + 0.5f);
                        _flies[Count++] = new Fly
                        {
                            Anchor = anchor, Position = anchor, Phase = (float)_random.NextDouble() * 100f,
                            Life = MinLife + (MaxLife - MinLife) * (float)_random.NextDouble(),
                        };
                    }
                    break;
                }
            }
        }
    }
}
