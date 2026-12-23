using System.Numerics;

namespace EdwinCraft.Core.Common;

/// <summary>
/// Small pieces of a block's texture: debris of a broken block, water splashing up, dust of a hard landing. Pure
/// simulation (no graphics card): pieces fly outward, fall with gravity, come to rest on the ground and sink into it at the end of
/// their lifetime. Main thread only.
/// </summary>
public sealed class BlockParticles
{
    public const int PerBlock = 12;
    public const int MaxParticles = 1024;
    public const float Gravity = 20f;
    public const float Lifetime = 1.6f;
    /// <summary>In its last seconds a piece on the ground sinks away instead of popping out of sight.</summary>
    public const float SinkSeconds = 0.25f, SinkSpeed = 0.5f;

    public struct Particle
    {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Age;
        public float Layer;
        /// <summary>Corner of the block texture this piece shows, in 0..0.75 per axis.</summary>
        public Vector2 TextureOffset;
        /// <summary>A drop: gone as soon as it touches the ground or falls back into a fluid.</summary>
        public bool Wet;
        public bool Resting;
        /// <summary>Share of its edge a smaller piece (a crumb) lacks, in 0..1; 0 for the usual size.</summary>
        public float Smaller;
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

    /// <summary>
    /// Throws <paramref name="count"/> pieces outward and up from around <paramref name="center"/>, a point on a surface.
    /// </summary>
    /// <param name="outward">Fastest speed away from the center, in blocks per second.</param>
    /// <param name="up">Fastest upward speed.</param>
    /// <param name="wet">Drops instead of solid pieces, see <see cref="Particle.Wet"/>.</param>
    /// <param name="smaller">See <see cref="Particle.Smaller"/>.</param>
    public void Burst(Vector3 center, float textureLayer, int count, float outward, float up, bool wet, float smaller = 0)
    {
        for (int i = 0; i < count; i++)
        {
            int slot = Count < MaxParticles ? Count++ : _random.Next(MaxParticles);
            var (sin, cos) = MathF.SinCos(Next(0, MathF.Tau));
            var direction = new Vector3(sin, 0, cos);
            _particles[slot] = new Particle
            {
                Position = center + direction * Next(0.1f, 0.4f) + new Vector3(0, 0.05f, 0),
                Velocity = direction * outward * Next(0.4f, 1f) + new Vector3(0, up * Next(0.4f, 1f), 0),
                Age = Next(0f, 0.4f),
                Layer = textureLayer,
                TextureOffset = new Vector2(_random.Next(4) * 0.25f, _random.Next(4) * 0.25f),
                Wet = wet,
                Smaller = smaller
            };
        }
    }

    /// <summary>Moves pieces and drops the expired ones (unordered swap-remove).</summary>
    /// <param name="isSolid">Cells that stop pieces; null lets them fall through everything.</param>
    /// <param name="isFluid">Cells that swallow drops; null when there are none.</param>
    public void Update(float seconds, Func<int, int, int, bool>? isSolid = null, Func<int, int, int, bool>? isFluid = null)
    {
        if (seconds <= 0) return;
        for (int i = 0; i < Count;)
        {
            ref var p = ref _particles[i];
            p.Age += seconds;
            if (p.Age >= Lifetime || !Move(ref p, seconds, isSolid, isFluid))
            {
                _particles[i] = _particles[--Count];
                continue;
            }
            i++;
        }
    }

    // False when the piece is gone.
    private static bool Move(ref Particle p, float seconds, Func<int, int, int, bool>? isSolid, Func<int, int, int, bool>? isFluid)
    {
        if (p.Resting)
        {
            // The ground may be dug away under it.
            if (Hits(isSolid, p.Position - new Vector3(0, SurfaceGap * 2, 0)) || p.Age > Lifetime - SinkSeconds)
            {
                if (p.Age > Lifetime - SinkSeconds) p.Position.Y -= SinkSpeed * seconds;
                return true;
            }
            p.Resting = false;
        }
        p.Velocity.Y -= Gravity * seconds;
        var next = p.Position + p.Velocity * seconds;
        // One axis at a time, so a piece slides down a wall. One that starts inside a block (chips of a tree trunk) flies free.
        if (isSolid != null && !Hits(isSolid, p.Position))
        {
            if (Hits(isSolid, p.Position with { X = next.X })) { next.X = p.Position.X; p.Velocity.X = 0; }
            if (Hits(isSolid, next with { Y = p.Position.Y })) { next.Z = p.Position.Z; p.Velocity.Z = 0; }
            if (Hits(isSolid, next))
            {
                if (p.Wet) return false;
                if (p.Velocity.Y < 0)
                {
                    next.Y = MathF.Floor(next.Y) + 1 + SurfaceGap;
                    p.Resting = true;
                }
                else next.Y = p.Position.Y;
                p.Velocity = Vector3.Zero;
            }
        }
        p.Position = next;
        return !(p.Wet && p.Velocity.Y < 0 && Hits(isFluid, next));
    }

    // Keeps a resting piece out of the block under it, about half its drawn size.
    private const float SurfaceGap = 0.03f;

    private static bool Hits(Func<int, int, int, bool>? cells, Vector3 at) =>
        cells != null && cells((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y), (int)MathF.Floor(at.Z));

    public void Clear() => Count = 0;

    /// <summary>Moves every piece, e.g. when the player wrapped to the other side of the world.</summary>
    public void Shift(Vector3 offset)
    {
        for (int i = 0; i < Count; i++) _particles[i].Position += offset;
    }

    private float Next(float min, float max) => min + (float)_random.NextDouble() * (max - min);
}
