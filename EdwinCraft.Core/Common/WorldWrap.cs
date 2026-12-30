using System.Numerics;
using System.Runtime.CompilerServices;

namespace EdwinCraft.Core.Common;

/// <summary>
/// Horizontal wrap-around ("planet") world: X and Z repeat every <see cref="PeriodBlocks"/> blocks,
/// so walking straight ahead ends at the starting point. Y does not wrap.
/// <para>
/// Every position and chunk coordinate the engine keeps is canonical: chunk X/Z in
/// [-<see cref="HalfChunks"/>, <see cref="HalfChunks"/>) (shifted right by the LOD level) and player
/// X/Z in [-<see cref="HalfBlocks"/>, <see cref="HalfBlocks"/>). <see cref="ChunkCoord"/> canonicalizes
/// in its constructor, so neighbour lookups, selections, edits and saves need no special cases.
/// Code that walks through space (raycasts, collision, the area around the player) may use
/// unwrapped integer block positions; they reach the canonical chunk through <see cref="ChunkCoord"/>.
/// Rendering draws each chunk at its image nearest the player (<see cref="NearestImage(float, float)"/>,
/// and the same rule in <c>shader.vert</c>).
/// </para>
/// <para>
/// The state is process-wide because <see cref="ChunkCoord"/> is a plain value type that cannot see
/// the engine context. <c>Game</c> configures it when a world starts; tests and benchmarks leave it
/// disabled unless they opt in (tests that do must not run in parallel with others).
/// </para>
/// </summary>
public static class WorldWrap
{
    /// <summary>
    /// Highest LOD level with an even number of chunks per period (LOD2 = 64 blocks). The period is a multiple of
    /// 8 LOD0 chunks, so LOD3 chunks tile it too (odd counts work); far levels that do not tile are left out.
    /// </summary>
    public const int MaxLod = 2;
    /// <summary>Width of the band before the +X/+Z border where terrain blends into the other side, in chunks.</summary>
    public const int BlendChunks = 16;

    private const int ChunkSize = 16;

    /// <summary>Whether a chunk of a LOD level fits into the world; there are no coordinates for larger ones.</summary>
    public static bool HasLevel(int lodLevel) => _config is not { } config || config.PeriodChunks >> lodLevel > 0;

    private sealed record Config(int PeriodChunks, int PeriodBlocks, int BlendBlocks);
    private static volatile Config? _config;

    public static bool Enabled => _config != null;
    /// <summary>Wrap period in LOD0 chunks; 0 when wrapping is off.</summary>
    public static int PeriodChunks => _config?.PeriodChunks ?? 0;
    public static int HalfChunks => PeriodChunks / 2;
    /// <summary>Wrap period in blocks; 0 when wrapping is off.</summary>
    public static int PeriodBlocks => _config?.PeriodBlocks ?? 0;
    public static int HalfBlocks => PeriodBlocks / 2;
    /// <summary>Width of the seam blend band in blocks; 0 when wrapping is off.</summary>
    public static int BlendBlocks => _config?.BlendBlocks ?? 0;

    /// <summary>
    /// Period for a map size (chunks from the origin to the border): the map's full width, rounded up
    /// so every LOD up to <see cref="MaxLod"/> has an even number of chunks per period.
    /// </summary>
    public static int PeriodForMapSize(int mapSize)
    {
        const int multiple = 2 << MaxLod;
        int width = 2 * Math.Max(1, mapSize);
        return (width + multiple - 1) / multiple * multiple;
    }

    /// <summary>Turns wrapping on for a map size in chunks (see <see cref="PeriodForMapSize"/>).</summary>
    public static void Configure(int mapSize)
    {
        int period = PeriodForMapSize(mapSize);
        // At most a quarter of the world blends, so most of it keeps the generator's exact terrain.
        int blend = Math.Min(BlendChunks, period / 4) * ChunkSize;
        _config = new Config(period, period * ChunkSize, blend);
    }

    public static void Disable() => _config = null;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Mod(int value, int period)
    {
        int r = value % period;
        return r < 0 ? r + period : r;
    }

    /// <summary>Canonical chunk X or Z at a LOD level; unchanged when wrapping is off.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Chunk(int chunk, int lodLevel)
    {
        var config = _config;
        if (config is null) return chunk;
        int period = config.PeriodChunks >> lodLevel;
        int half = period >> 1;
        return Mod(chunk + half, period) - half;
    }

    /// <summary>
    /// Shortest signed X or Z distance between two chunk coordinates of one LOD level. Without
    /// wrapping it is the short-wrapped difference the chunk grid always used.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ChunkDelta(int difference, int lodLevel) =>
        _config is null ? (short)difference : Chunk(difference, lodLevel);

    /// <summary>Largest horizontal selection radius (in chunks of a LOD level) that sees no chunk twice.</summary>
    public static int ClampRadius(int radius, int lodLevel, int margin = 0)
    {
        var config = _config;
        if (config is null) return radius;
        return Math.Max(0, Math.Min(radius, ((config.PeriodChunks >> lodLevel) >> 1) - 1 - margin));
    }

    /// <summary>Canonical block X or Z.</summary>
    public static int Block(int block)
    {
        var config = _config;
        if (config is null) return block;
        int half = config.PeriodBlocks >> 1;
        return Mod(block + half, config.PeriodBlocks) - half;
    }

    /// <summary>Canonical position X or Z in [-HalfBlocks, HalfBlocks).</summary>
    public static float Position(float value)
    {
        var config = _config;
        if (config is null || !float.IsFinite(value)) return value;
        float period = config.PeriodBlocks, half = period * 0.5f;
        if (value >= -half && value < half) return value;
        float wrapped = value - period * MathF.Floor((value + half) / period);
        // Float rounding can land exactly on +half; that point is -half on the other side.
        return wrapped >= half ? wrapped - period : wrapped;
    }

    /// <summary>A position with canonical X and Z; Y is unchanged.</summary>
    public static Vector3 Position(Vector3 position) =>
        _config is null ? position : new Vector3(Position(position.X), position.Y, Position(position.Z));

    /// <summary>
    /// The copy of an X or Z value nearest to <paramref name="reference"/>. Matches the shader:
    /// value - P * floor((value - reference) / P + 0.5).
    /// </summary>
    public static float NearestImage(float value, float reference)
    {
        var config = _config;
        if (config is null) return value;
        float period = config.PeriodBlocks;
        return value - period * MathF.Floor((value - reference) / period + 0.5f);
    }

    /// <summary>A point moved horizontally to its copy nearest <paramref name="reference"/>.</summary>
    public static Vector3 NearestImage(Vector3 value, Vector3 reference) =>
        _config is null ? value : new Vector3(NearestImage(value.X, reference.X), value.Y, NearestImage(value.Z, reference.Z));

    /// <summary>
    /// How much terrain at canonical block X (or Z) takes from the other side of the world: 0 outside
    /// the band before the +border, rising smoothly to 1 at the border itself, where the other side
    /// (the -border) starts with weight 0. Terrain is then <c>(1-w) f(x) + w f(x - Period)</c>, which
    /// meets <c>f(-Half)</c> exactly at the border, so the world has no seam.
    /// </summary>
    public static float BlendWeight(int block)
    {
        var config = _config;
        if (config is null || config.BlendBlocks <= 0) return 0;
        int start = (config.PeriodBlocks >> 1) - config.BlendBlocks;
        if (block <= start) return 0;
        float t = Math.Min(1f, (block - start) / (float)config.BlendBlocks);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Whether any block in [first, last] (canonical X or Z) lies in the blend band.</summary>
    public static bool InBlendBand(int first, int last)
    {
        var config = _config;
        if (config is null || config.BlendBlocks <= 0) return false;
        int start = (config.PeriodBlocks >> 1) - config.BlendBlocks;
        return last > start && first < (config.PeriodBlocks >> 1) + 1;
    }
}
