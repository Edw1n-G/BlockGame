using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Vegetation;

/// <summary>
/// The pictures distant plants are drawn with: each species at a few growth stages, in a few individual shapes. Which
/// one a plant shows follows from its seed and maturity, so it looks the same whenever it is drawn.
/// </summary>
public sealed class PlantSprites
{
    /// <summary>Maturity each stage's picture is made at.</summary>
    public static readonly float[] StageMaturity = [0.1f, 0.35f, 0.65f, 1f, 1.4f];
    public const int Variants = 3;
    /// <summary>A packed plant has eight bits for its picture.</summary>
    public const int MaxCount = 256;
    private static readonly int PerSpecies = StageMaturity.Length * Variants;

    private readonly Dictionary<TreeSpecies, int> _index = new();

    public IReadOnlyList<TreeSpecies> Species { get; }
    public int Count => Species.Count * PerSpecies;

    public PlantSprites(IReadOnlyList<TreeSpecies> species)
    {
        if (species.Count * PerSpecies > MaxCount)
            Console.Error.WriteLine($"[Trees] Only the first {MaxCount / PerSpecies} of {species.Count} species show in the distance");
        Species = species.Take(MaxCount / PerSpecies).ToArray();
        for (int i = 0; i < Species.Count; i++) _index[Species[i]] = i;
    }

    /// <summary>The picture for a plant; -1 for a species without one.</summary>
    public int For(TreeSpecies species, uint seed, float maturity)
    {
        if (!_index.TryGetValue(species, out int index)) return -1;
        int stage = 0;
        while (stage + 1 < StageMaturity.Length && maturity > (StageMaturity[stage] + StageMaturity[stage + 1]) / 2) stage++;
        return (index * StageMaturity.Length + stage) * Variants + (int)((seed >> 7) % Variants);
    }

    /// <summary>The tree picture <paramref name="sprite"/> shows.</summary>
    public TreeSkeleton Skeleton(int sprite) =>
        TreeSkeleton.Grow(Species[sprite / PerSpecies], 11u + (uint)(sprite % Variants) * 7919u, StageMaturity[sprite / Variants % StageMaturity.Length]);
}

/// <summary>
/// One distant plant in 8 bytes, as <c>fartree.vert</c> reads it: the ground block inside its
/// <see cref="VegetationTile"/> (8 bits per axis), the picture, the plant's height, and which stored tile it belongs to.
/// </summary>
public readonly record struct FarPlant(uint Place, uint Shape)
{
    public const int SizeInBytes = 8;
    /// <summary>Tiles a renderer can tell apart (16 bits).</summary>
    public const int MaxTiles = 65536;
    private const float HeightUnit = 1 / 256f;

    public static FarPlant Pack(VegetationTile tile, int x, int y, int z, int sprite, float height) => new(
        (uint)(x - tile.X * VegetationTile.Size) | (uint)(y - 1 - tile.Y * VegetationTile.Size) << 8 |
        (uint)(z - tile.Z * VegetationTile.Size) << 16 | (uint)sprite << 24,
        (uint)Math.Clamp(height / HeightUnit, 1, 65535));

    /// <summary>The same plant, marked with its tile's number in the renderer.</summary>
    public FarPlant InTile(int slot) => this with { Shape = Shape & 65535 | (uint)slot << 16 };

    /// <summary>The cell the trunk base stands in.</summary>
    public (int X, int Y, int Z) Cell(VegetationTile tile) => (
        tile.X * VegetationTile.Size + (int)(Place & 255), tile.Y * VegetationTile.Size + (int)(Place >> 8 & 255) + 1,
        tile.Z * VegetationTile.Size + (int)(Place >> 16 & 255));

    public int Sprite => (int)(Place >> 24);
    public float Height => (Shape & 65535) * HeightUnit;

    /// <summary>The plants of the untouched world.</summary>
    public static FarPlant[] Pack(VegetationTile tile, IReadOnlyList<GeneratedPlant> plants, PlantSprites sprites)
    {
        var packed = new List<FarPlant>(plants.Count);
        foreach (var p in plants)
            if (sprites.For(p.Species, p.Seed, p.Maturity) is >= 0 and int sprite)
                packed.Add(Pack(tile, p.X, p.Y, p.Z, sprite, TreeSkeleton.HeightOf(p.Species, p.Seed, p.Maturity)));
        return [.. packed];
    }

    /// <summary>The plants of a tile the player has been to, as they are now.</summary>
    public static FarPlant[] Pack(VegetationTile tile, IEnumerable<Tree> trees, PlantSprites sprites)
    {
        var packed = new List<FarPlant>();
        foreach (var t in trees)
            if (sprites.For(t.Species, t.Seed, t.Maturity) is >= 0 and int sprite)
                packed.Add(Pack(tile, t.X, t.Y, t.Z, sprite, TreeSkeleton.HeightOf(t.Species, t.Seed, t.Maturity)));
        return [.. packed];
    }
}

/// <summary>
/// Which tiles hold vegetation the distance shows: every tile within <see cref="Radius"/> of the player, nearest first.
/// </summary>
public static class FarPlantSelection
{
    /// <summary>
    /// How far vegetation is drawn: to the end of LOD4 (5,120 blocks with the default detail setting), where a tall tree
    /// is about 3 pixels high on a 1080p screen. Beyond, only the ground colour is left of a forest.
    /// </summary>
    public const int LastLodLevel = 4;

    public static float Radius(Settings.GameSettings settings) => !settings.Lod ? 0
        : Math.Min(settings.ViewDistance, settings.Lod1Distance * (float)(16 << LastLodLevel));

    public static List<VegetationTile> Around(System.Numerics.Vector3 center, float radius)
    {
        const int size = VegetationTile.Size;
        var found = new List<(VegetationTile Tile, float Distance)>();
        int reach = (int)MathF.Ceiling(radius / size) + 1;
        var home = VegetationTile.Of((int)MathF.Floor(center.X), (int)MathF.Floor(center.Y), (int)MathF.Floor(center.Z));
        int firstX = home.X - reach, lastX = home.X + reach, firstZ = home.Z - reach, lastZ = home.Z + reach;
        if (WorldWrap.Enabled)
        {
            // Every tile once, wherever its nearest copy is.
            firstX = firstZ = VegetationTile.Of(-WorldWrap.HalfBlocks, 0, 0).X;
            lastX = lastZ = VegetationTile.Of(WorldWrap.HalfBlocks - 1, 0, 0).X;
        }
        float limit = radius * radius;
        for (int x = firstX; x <= lastX; x++)
        {
            float dx = Gap(x, center.X, wraps: true);
            if (dx * dx > limit) continue;
            for (int z = firstZ; z <= lastZ; z++)
            {
                float dz = Gap(z, center.Z, wraps: true), flat = dx * dx + dz * dz;
                if (flat > limit) continue;
                for (int y = home.Y - reach; y <= home.Y + reach; y++)
                {
                    float dy = Gap(y, center.Y, wraps: false), distance = flat + dy * dy;
                    if (distance <= limit) found.Add((new VegetationTile(x, y, z), distance));
                }
            }
        }
        found.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        return found.ConvertAll(f => f.Tile);

        // Blocks between the position and the tile along one axis.
        static float Gap(int tile, float at, bool wraps)
        {
            float middle = (tile + 0.5f) * size;
            if (wraps) middle = WorldWrap.NearestImage(middle, at);
            return MathF.Max(0, MathF.Abs(middle - at) - size / 2f);
        }
    }
}
