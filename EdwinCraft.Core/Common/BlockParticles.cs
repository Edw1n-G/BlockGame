using System.Numerics;

namespace EdwinCraft.Core.Common;

/// <summary>
/// Small debris pieces thrown out when a block breaks. Pure simulation (no GL): pieces fly
/// outward, fall with gravity and disappear after their lifetime. Main thread only.
/// </summary>
public sealed class BlockParticles
{
    public const int PerBlock = 12;
    public const int MaxParticles = 1024;
    public const float Gravity = 20f;
    public const float Lifetime = 0.9f;

    public struct Particle
    {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Age;
        public float Layer;
        /// <summary>Corner of the block texture this piece shows, in 0..0.75 per axis.</summary>
        public Vector2 TextureOffset;
    }

    private readonly Particle[] _particles = new Particle[MaxParticles];
    private readonly Random _random;

    public int Count { get; private set; }
    public ReadOnlySpan<Particle> Active => _particles.AsSpan(0, Count);

    public BlockParticles(int seed = 1) => _random = new Random(seed);

    /// <summary>Spawns debris for the block at integer world position <paramref name="block"/>.</summary>
    public void Spawn(Vector3 block, float textureLayer)
    {
        for (int i = 0; i < PerBlock; i++)
        {
            // When full, overwrite the oldest slot range from the start (rare: >85 blocks within a second).
            int slot = Count < MaxParticles ? Count++ : _random.Next(MaxParticles);
            var offset = new Vector3(Next(0.15f, 0.85f), Next(0.15f, 0.85f), Next(0.15f, 0.85f));
            var outward = offset - new Vector3(0.5f);
            _particles[slot] = new Particle
            {
                Position = block + offset,
                Velocity = outward * 6f + new Vector3(0, Next(1.5f, 4f), 0),
                Age = Next(0f, 0.2f),
                Layer = textureLayer,
                TextureOffset = new Vector2(_random.Next(4) * 0.25f, _random.Next(4) * 0.25f)
            };
        }
    }

    /// <summary>Moves pieces and drops the expired ones (unordered swap-remove).</summary>
    public void Update(float seconds)
    {
        if (seconds <= 0) return;
        for (int i = 0; i < Count;)
        {
            ref var p = ref _particles[i];
            p.Age += seconds;
            if (p.Age >= Lifetime)
            {
                _particles[i] = _particles[--Count];
                continue;
            }
            p.Velocity.Y -= Gravity * seconds;
            p.Position += p.Velocity * seconds;
            i++;
        }
    }

    public void Clear() => Count = 0;

    /// <summary>Moves every piece, e.g. when the player wrapped to the other side of the world.</summary>
    public void Shift(Vector3 offset)
    {
        for (int i = 0; i < Count; i++) _particles[i].Position += offset;
    }

    private float Next(float min, float max) => min + (float)_random.NextDouble() * (max - min);
}
