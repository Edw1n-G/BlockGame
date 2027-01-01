namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>What a place on a planet is like for whatever may grow or live there.</summary>
/// <param name="Temperature">Degrees Celsius at the ground.</param>
/// <param name="Moisture">The water in the ground; 1 is about the mean rain of all land.</param>
/// <param name="Slope">Blocks up per block.</param>
/// <param name="Magic">0..1.</param>
/// <param name="Trees">How densely trees stand, as the chance of one per 8×8 blocks.</param>
/// <param name="Gloom">1 in the far, dark lands, 0 elsewhere.</param>
public readonly record struct LocalValues(float Temperature, float Moisture, float Slope, float Magic, float Trees, float Gloom = 0);

/// <summary>
/// The places a plant or an animal likes, on worlds with a planet. A range is four numbers: it does not live below the
/// first or above the last, and likes it best between the second and the third. A range that is left out does not matter.
/// </summary>
public sealed record Habitat
{
    /// <summary>For plants: the chance per placement cell where everything suits it.</summary>
    public float Density { get; init; }
    /// <summary>In degrees Celsius.</summary>
    public float[]? Temperature { get; init; }
    /// <summary>1 is about the mean rain of all land; beside water it is up to 1.2 more.</summary>
    public float[]? Moisture { get; init; }
    public float[]? Magic { get; init; }
    /// <summary>How well it does in the far, dark lands, 0..1 (default 0.25); with <see cref="OnlyInGloom"/> it grows nowhere else.</summary>
    public float Gloom { get; init; } = 0.25f;
    public bool OnlyInGloom { get; init; }
    /// <summary>For trees: the chance per placement cell in the giant forests of a planet, in every climate.</summary>
    public float GiantForest { get; init; }
    /// <summary>For animals: how densely trees stand, as the chance of one per 8×8 blocks.</summary>
    public float[]? Trees { get; init; }
    /// <summary>The steepest ground it stands on, in blocks up per block.</summary>
    public float Slope { get; init; } = 0.6f;
    /// <summary>For trees: the biome whose name and ground a place gets where this species is the most common; none when empty.</summary>
    public Generation.Biome? Land { get; init; }

    // Over the last bit below the steepest slope it becomes rare.
    private const float SlopeFade = 4;

    /// <summary>How much it likes a place, 0..1. The value that suits it least decides.</summary>
    public float Likes(in LocalValues place)
    {
        float likes = MathF.Min(Within(Temperature, place.Temperature), Within(Moisture, place.Moisture));
        likes = MathF.Min(likes, MathF.Min(Within(Magic, place.Magic), Within(Trees, place.Trees)));
        return likes * OnSlope(place) * float.Lerp(OnlyInGloom ? 0 : 1, Gloom, place.Gloom);
    }

    /// <summary>The chance per placement cell that the giant forests of the planet give it at a place.</summary>
    public float InGiantForest(in LocalValues place) => GiantForest * Wonders.GiantForestAt(place.Magic) * OnSlope(place);

    private float OnSlope(in LocalValues place) => Math.Clamp((Slope - place.Slope) * SlopeFade, 0, 1);

    private static float Within(float[]? range, float value)
    {
        if (range is null) return 1;
        if (value < range[1]) return value <= range[0] ? 0 : (value - range[0]) / (range[1] - range[0]);
        if (value > range[2]) return value >= range[3] ? 0 : (range[3] - value) / (range[3] - range[2]);
        return 1;
    }

    /// <summary>The same habitat if it makes sense.</summary>
    /// <exception cref="FormatException">A range does not have four numbers that rise.</exception>
    public Habitat Checked()
    {
        Check(Temperature, "temperature");
        Check(Moisture, "moisture");
        Check(Magic, "magic");
        Check(Trees, "trees");
        if (!(Slope > 0)) throw new FormatException("habitat slope must be above 0");
        if (Density is not (>= 0 and <= 1)) throw new FormatException("habitat density must be 0 to 1");
        if (GiantForest is not (>= 0 and <= 1)) throw new FormatException("habitat giantForest must be 0 to 1");
        return this;

        static void Check(float[]? range, string name)
        {
            if (range is null) return;
            if (range.Length != 4 || !(range[0] <= range[1] && range[1] <= range[2] && range[2] <= range[3]))
                throw new FormatException($"habitat {name} needs four numbers that rise");
        }
    }
}
