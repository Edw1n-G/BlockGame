using System.Numerics;
using System.Text.Json;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Core.Vegetation;

/// <summary>How a species builds its crown.</summary>
public enum TreeForm
{
    /// <summary>Broadleaf (decurrent): the trunk splits into a few leaders above the crown base; round, wide crown.</summary>
    Broadleaf,
    /// <summary>Conifer (excurrent): one straight trunk runs to the tip; whorls of drooping branches form a cone.</summary>
    Conifer
}

/// <summary>Bark texture layer of <see cref="TreeTextures"/>.</summary>
public enum BarkKind { Oak, Birch, Spruce }

/// <summary>Leaf card texture layer of <see cref="TreeTextures"/>.</summary>
public enum LeafKind { Broad, Needle, Blossom }

/// <summary>Where a species grows: trees share the 8×8 tree cells, shrubs fill their own denser grid between the trees.</summary>
public enum TreeLayer { Tree, Shrub }

/// <summary>
/// One kind of tree, read from <c>Content/&lt;namespace&gt;/Trees/&lt;name&gt;.json</c>. Every size is in blocks (1 block
/// = 1 m, the player is 1.8 tall), for a full-grown tree; <see cref="TreeGrowth"/> scales them for younger stages.
/// The numbers only steer <see cref="TreeSkeleton.Grow"/>; nothing about a species is written in code.
/// </summary>
public sealed class TreeSpecies
{
    /// <summary>File name without extension ("oak"); saves store it.</summary>
    public string Name { get; init; } = "";
    public TreeForm Form { get; init; } = TreeForm.Broadleaf;
    /// <summary>Tree (one per 8×8 cell) or shrub (one per 4×4 cell, away from trees; saplings never grow into shrubs).</summary>
    public TreeLayer Layer { get; init; } = TreeLayer.Tree;
    /// <summary>Height of a full-grown tree, and how much single trees differ (0.2 = ±20 %).</summary>
    public float Height { get; init; } = 16;
    public float SizeVariation { get; init; } = 0.15f;
    /// <summary>Trunk radius just above the root flare of a full-grown tree.</summary>
    public float TrunkRadius { get; init; } = 0.4f;
    /// <summary>Share of the height without branches (the clear bole).</summary>
    public float CrownBase { get; init; } = 0.3f;
    /// <summary>Broadleaf: share of the height where the trunk splits into <see cref="Leaders"/> leaders.</summary>
    public float LeaderStart { get; init; } = 0.6f;
    public int Leaders { get; init; } = 3;
    /// <summary>Main branches on the trunk of a full-grown tree.</summary>
    public int Branches { get; init; } = 8;
    /// <summary>Angle between a main branch and the trunk, in degrees, and its random spread.</summary>
    public float BranchAngle { get; init; } = 55;
    public float BranchAngleVariation { get; init; } = 12;
    /// <summary>Longest main branch as a share of the tree height.</summary>
    public float BranchLength { get; init; } = 0.4f;
    /// <summary>How strongly branches bend up (positive) or droop (negative) along their length.</summary>
    public float BranchUpturn { get; init; } = 0.4f;
    /// <summary>Side branches on each main branch, their angle (degrees) and length as a share of their parent.</summary>
    public int Twigs { get; init; } = 5;
    public float TwigAngle { get; init; } = 45;
    public float TwigLength { get; init; } = 0.45f;
    /// <summary>How far the trunk leans (degrees) and how much every branch wiggles (degrees per segment).</summary>
    public float Lean { get; init; } = 4;
    public float Wobble { get; init; } = 7;
    /// <summary>Width of one leaf card in blocks, and leaf cards per block of leafy branch.</summary>
    public float LeafSize { get; init; } = 1.4f;
    public float LeafDensity { get; init; } = 1f;
    public LeafKind Leaves { get; init; } = LeafKind.Broad;
    public BarkKind Bark { get; init; } = BarkKind.Oak;
    /// <summary>Leaf and bark colours (multiplied with the textures), 0..1.</summary>
    public float[] LeafColor { get; init; } = [0.36f, 0.56f, 0.2f];
    public float[] BarkColor { get; init; } = [1, 1, 1];
    /// <summary>Minutes a sapling needs to become full grown while its area is loaded.</summary>
    public float GrowMinutes { get; init; } = 40;
    /// <summary>Block that the fruit of a grown tree gives when its branch is cut ("core:apple"), and how many hang per hundred leaf clusters; none when empty.</summary>
    public string Fruit { get; init; } = "";
    public float FruitPerHundredLeaves { get; init; }
    /// <summary>How a hanging fruit looks: width in blocks, colour, and how many hang together as one (berries).</summary>
    public float FruitSize { get; init; } = 0.3f;
    public float[] FruitColor { get; init; } = [0.8f, 0.15f, 0.12f];
    public int FruitPieces { get; init; } = 1;
    /// <summary>Chance per 8×8 cell that this species stands there, per biome ("forest": 0.5). Missing biomes get none.</summary>
    public Dictionary<string, float> Biomes { get; init; } = new();
    /// <summary>Where it likes to grow on a planet, which has no fixed biomes; null for a species that goes by <see cref="Biomes"/> there too.</summary>
    public Habitat? Habitat { get; init; }

    /// <summary>How it grows season by season; null for a species that has only the fixed form. The game does not use it yet.</summary>
    public Growth.GrowthRules? Growth { get; init; }

    public Vector3 LeafRgb => Rgb(LeafColor);
    public Vector3 BarkRgb => Rgb(BarkColor);
    public Vector3 FruitRgb => Rgb(FruitColor);

    private static Vector3 Rgb(float[] c) => c is [var r, var g, var b] ? new Vector3(r, g, b) : Vector3.One;

    /// <summary>Chance per placement cell in <paramref name="biome"/>.</summary>
    public float DensityIn(Biome biome) => (_densities ??= ReadDensities())[(int)biome];

    /// <summary>Chance per placement cell where biomes meet: the mean of theirs.</summary>
    public float DensityIn(in BiomeMix biomes) => biomes.Mean(_densities ??= ReadDensities());

    // Per biome, looked up once: placement asks millions of times for the far terrain.
    private float[]? _densities;
    private float[] ReadDensities() => Enum.GetValues<Biome>()
        .Select(b => Biomes.TryGetValue(b.ToString().ToLowerInvariant(), out float d) ? Math.Clamp(d, 0, 1) : 0).ToArray();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>Parses one species file; <paramref name="name"/> is the file name without extension.</summary>
    public static TreeSpecies Parse(string name, string json)
    {
        var species = JsonSerializer.Deserialize<TreeSpecies>(json, JsonOptions) ?? throw new FormatException($"Empty tree species {name}");
        if (species.Height <= 0 || species.TrunkRadius <= 0 || species.LeafSize <= 0 || species.GrowMinutes <= 0)
            throw new FormatException($"Tree species {name}: height, trunkRadius, leafSize and growMinutes must be positive");
        return new TreeSpecies
        {
            Name = name, Form = species.Form, Layer = species.Layer, Height = species.Height, SizeVariation = Math.Clamp(species.SizeVariation, 0, 0.9f),
            TrunkRadius = species.TrunkRadius, CrownBase = Math.Clamp(species.CrownBase, 0, 0.95f),
            LeaderStart = Math.Clamp(species.LeaderStart, 0.2f, 1), Leaders = Math.Clamp(species.Leaders, 1, 6),
            Branches = Math.Clamp(species.Branches, 0, 80), BranchAngle = species.BranchAngle,
            BranchAngleVariation = species.BranchAngleVariation, BranchLength = Math.Max(0, species.BranchLength),
            BranchUpturn = species.BranchUpturn, Twigs = Math.Clamp(species.Twigs, 0, 16), TwigAngle = species.TwigAngle,
            TwigLength = Math.Max(0, species.TwigLength), Lean = species.Lean, Wobble = species.Wobble,
            LeafSize = species.LeafSize, LeafDensity = Math.Clamp(species.LeafDensity, 0.1f, 4), Leaves = species.Leaves,
            Bark = species.Bark, LeafColor = species.LeafColor, BarkColor = species.BarkColor, GrowMinutes = species.GrowMinutes,
            Fruit = species.Fruit ?? "", FruitPerHundredLeaves = Math.Clamp(species.FruitPerHundredLeaves, 0, 100),
            FruitSize = Math.Clamp(species.FruitSize, 0.02f, 2), FruitColor = species.FruitColor, FruitPieces = Math.Clamp(species.FruitPieces, 1, 8),
            Growth = species.Growth?.Clamped(), Habitat = species.Habitat?.Checked(),
            Biomes = new Dictionary<string, float>(species.Biomes, StringComparer.OrdinalIgnoreCase)
        };
    }

    public const string Folder = "Trees";

    /// <summary>
    /// Every species in the Trees folders of all content namespaces, by name (a later namespace replaces a file with
    /// the same name). Broken files are logged and skipped.
    /// </summary>
    public static IReadOnlyList<TreeSpecies> LoadAll(string? contentRoot = null)
    {
        var byName = new SortedDictionary<string, TreeSpecies>(StringComparer.Ordinal);
        foreach (var file in Content.ContentFolders.Files(Folder, contentRoot))
        {
            try { byName[file.Name] = Parse(file.Name, file.ReadText()); }
            catch (Exception e) when (e is JsonException or FormatException or IOException)
            {
                Console.Error.WriteLine($"[Trees] {file.Path}: {e.Message}");
            }
        }
        return [.. byName.Values];
    }
}
