using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Vegetation;

/// <summary>A tree the world generator wants at a column: species, its own seed and how grown it starts.</summary>
public readonly record struct TreeCandidate(int X, int Z, TreeSpecies Species, uint Seed, float Maturity);

/// <summary>
/// Where trees stand: the world is divided into <see cref="CellSize"/>×<see cref="CellSize"/> block cells and each cell
/// holds at most one tree at a jittered spot, so trees keep a natural spacing. Whether a cell has a tree and of which
/// species comes from the species' per-biome chances. A pure function of the world seed and the cell, so near terrain,
/// far terrain levels and every client agree on where the trees are without loading anything.
/// </summary>
public static class TreePlacement
{
    public const int CellSize = 8;
    /// <summary>Distance a tree keeps from its cell border, so neighbouring trunks are at least twice this apart.</summary>
    public const int CellMargin = 1;

    /// <summary>The tree in cell (<paramref name="cellX"/>, <paramref name="cellZ"/>), or null when the cell has none.</summary>
    /// <param name="densest"><see cref="DensestTotal"/> of the species, for callers that ask for many cells.</param>
    public static TreeCandidate? InCell(int worldSeed, int cellX, int cellZ, Func<int, int, BiomeMix> biomeAt, IReadOnlyList<TreeSpecies> species, float? densest = null)
    {
        if (species.Count == 0) return null;
        ulong hash = TerrainGenerator.TreeHash(worldSeed ^ 0x7EE5EED, cellX, cellZ);
        int span = CellSize - 2 * CellMargin;
        int x = cellX * CellSize + CellMargin + (int)(hash % (ulong)span);
        int z = cellZ * CellSize + CellMargin + (int)((hash >> 8) % (ulong)span);
        float roll = ((hash >> 16) & 0xFFFF) / 65536f;
        if (roll >= (densest ?? DensestTotal(species))) return null; // In no biome: skip the biome lookup.
        BiomeMix biome = biomeAt(x, z);
        float total = 0;
        for (int i = 0; i < species.Count; i++) total += species[i].DensityIn(biome); // foreach would make garbage for every cell
        if (total <= 0) return null;
        if (roll >= Math.Min(0.95f, total)) return null;
        float pick = ((hash >> 32) & 0xFFFF) / 65536f * total;
        var chosen = Pick(species, biome, pick);
        return new TreeCandidate(x, z, chosen, (uint)(hash >> 24) ^ (uint)hash, StartMaturity(hash >> 48));
    }

    /// <summary>The highest chance per cell any biome gives these species together.</summary>
    public static float DensestTotal(IReadOnlyList<TreeSpecies> species)
    {
        float most = 0;
        for (var biome = Biome.Meadow; biome <= Biome.Tundra; biome++)
        {
            float total = 0;
            for (int i = 0; i < species.Count; i++) total += species[i].DensityIn(biome);
            most = Math.Max(most, total);
        }
        return most;
    }

    /// <summary>Shrub grid: <see cref="ShrubCellSize"/>×<see cref="ShrubCellSize"/> cells, aligned with the tree cells.</summary>
    public const int ShrubCellSize = 4;
    /// <summary>Horizontal distance a shrub keeps from any tree trunk.</summary>
    public const float ShrubClearance = 2.5f;

    /// <summary>
    /// The shrub in shrub cell (<paramref name="cellX"/>, <paramref name="cellZ"/>), or null. Shrubs come from their own
    /// hash and chances (<paramref name="shrubs"/>), and leave room around the tree of the surrounding tree cell.
    /// </summary>
    public static TreeCandidate? ShrubInCell(int worldSeed, int cellX, int cellZ, Func<int, int, BiomeMix> biomeAt,
        IReadOnlyList<TreeSpecies> shrubs, IReadOnlyList<TreeSpecies> trees, float? densest = null, float? densestTrees = null)
    {
        if (shrubs.Count == 0) return null;
        ulong hash = TerrainGenerator.TreeHash(worldSeed ^ 0x5B2B5, cellX, cellZ);
        int x = cellX * ShrubCellSize + (int)(hash % ShrubCellSize);
        int z = cellZ * ShrubCellSize + (int)((hash >> 8) % ShrubCellSize);
        float roll = ((hash >> 16) & 0xFFFF) / 65536f;
        if (roll >= (densest ?? DensestTotal(shrubs))) return null;
        BiomeMix biome = biomeAt(x, z);
        float total = 0;
        for (int i = 0; i < shrubs.Count; i++) total += shrubs[i].DensityIn(biome);
        if (total <= 0) return null;
        if (roll >= Math.Min(0.95f, total)) return null;
        int treeCellX = (int)MathF.Floor((float)x / CellSize), treeCellZ = (int)MathF.Floor((float)z / CellSize);
        for (int dx = -1; dx <= 1; dx++)
        for (int dz = -1; dz <= 1; dz++)
            if (InCell(worldSeed, treeCellX + dx, treeCellZ + dz, biomeAt, trees, densestTrees) is { } tree
                && new System.Numerics.Vector2(tree.X - x, tree.Z - z).Length() < ShrubClearance)
                return null;
        float pick = ((hash >> 32) & 0xFFFF) / 65536f * total;
        var chosen = Pick(shrubs, biome, pick);
        // Shrubs are mostly full-grown, a few young.
        float r = ((hash >> 48) & 0xFFFF) / 65536f;
        float maturity = r < 0.2f ? 0.3f + r / 0.2f * 0.6f : 0.9f + (r - 0.2f) / 0.8f * 0.6f;
        return new TreeCandidate(x, z, chosen, (uint)(hash >> 24) ^ (uint)hash, maturity);
    }

    /// <summary>
    /// How grown a generated tree starts, from 16 random bits: a mixed-age stand of mostly full-grown and old trees,
    /// some young ones and a few saplings.
    /// </summary>
    public static float StartMaturity(ulong bits)
    {
        float r = (bits & 0xFFFF) / 65536f;
        if (r < 0.08f) return 0.04f + r / 0.08f * 0.14f;
        if (r < 0.3f) return 0.3f + (r - 0.08f) / 0.22f * 0.55f;
        return 0.92f + (r - 0.3f) / 0.7f * 0.55f;
    }

    /// <summary>Which of a world's species a sapling can become: trees, unless there are only shrubs.</summary>
    public static IReadOnlyList<TreeSpecies> ToPlant(IReadOnlyList<TreeSpecies> species)
    {
        var trees = species.Where(s => s.Layer == TreeLayer.Tree).ToArray();
        return trees.Length > 0 ? trees : species;
    }

    /// <summary>The tree a sapling planted in cell (x, y, z) becomes; the roll decides species and shape, the same for every player.</summary>
    /// <param name="trees">See <see cref="ToPlant"/>.</param>
    public static GeneratedPlant? Planted(Biome biome, IReadOnlyList<TreeSpecies> trees, int x, int y, int z, uint roll, float maturity = 0) =>
        ForPlanting(biome, trees, roll) is { } species
            ? new GeneratedPlant(WorldWrap.Block(x), y, WorldWrap.Block(z), species, roll * 2654435761u ^ 0x9E37u, maturity) : null;

    /// <summary>A roll for <see cref="Planted"/> that gives a tree with this fruit; null when none grows in the biome.</summary>
    public static uint? RollFor(string fruit, Biome biome, IReadOnlyList<TreeSpecies> trees, Random random)
    {
        if (!trees.Any(s => s.Fruit == fruit && s.DensityIn(biome) > 0)) return null;
        for (int tries = 0; tries < 10_000; tries++)
        {
            uint roll = (uint)random.Next();
            if (ForPlanting(biome, trees, roll)?.Fruit == fruit) return roll;
        }
        return null;
    }

    /// <summary>The species for a sapling planted at a column: weighted by the biome's chances, else the first species.</summary>
    public static TreeSpecies? ForPlanting(Biome biome, IReadOnlyList<TreeSpecies> species, uint roll)
    {
        if (species.Count == 0) return null;
        float total = species.Sum(s => s.DensityIn(biome));
        if (total <= 0) return species[0];
        float pick = (roll & 0xFFFF) / 65536f * total;
        return Pick(species, biome, pick);
    }

    /// <summary>The species at <paramref name="pick"/>, from 0 to the sum of their chances in the biome.</summary>
    private static TreeSpecies Pick(IReadOnlyList<TreeSpecies> species, in BiomeMix biome, float pick)
    {
        for (int i = 0; i < species.Count; i++)
        {
            float density = species[i].DensityIn(biome);
            pick -= density;
            if (pick < 0 && density > 0) return species[i];
        }
        return species[^1];
    }
}
