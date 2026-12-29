using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Vegetation;

/// <summary>How likely each of some species stands in a placement cell (<see cref="TreePlacement"/>), by place. Thread safe.</summary>
public abstract class PlantChances(IReadOnlyList<TreeSpecies> species)
{
    public IReadOnlyList<TreeSpecies> Species { get; } = species;

    /// <summary>No place gives all species together a higher chance than this.</summary>
    public abstract float Most { get; }

    /// <summary>Writes the chance of each species at a column.</summary>
    public abstract void At(int x, int z, Span<float> chances);
}

/// <summary>Chances from the biomes of a column.</summary>
public sealed class BiomeChances(Func<int, int, BiomeMix> biomeAt, IReadOnlyList<TreeSpecies> species) : PlantChances(species)
{
    public override float Most { get; } = Enum.GetValues<Biome>().Max(b => species.Sum(s => s.DensityIn(b)));

    public override void At(int x, int z, Span<float> chances)
    {
        var biome = biomeAt(x, z);
        for (int i = 0; i < chances.Length; i++) chances[i] = Species[i].DensityIn(biome);
    }
}
