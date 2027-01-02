namespace EdwinCraft.Core.Blocks;

/// <summary>
/// Jobs the engine gives to particular blocks. Which block does which job is data: <c>Content/&lt;Namespace&gt;/Blocks/roles.json</c>
/// maps each role to a block name, so no engine code names a block. A role that is missing, or names a block that does
/// not exist, resolves to air (0) and switches the feature that needs it off; the terrain generator requires
/// <see cref="Dirt"/>, <see cref="Grass"/>, <see cref="Stone"/> and <see cref="Snow"/>.
/// </summary>
public static class BlockRoles
{
    /// <summary>Below the surface layer; bare dirt is where grass grows back, and grass under a block turns into it.</summary>
    public const string Dirt = "dirt";
    /// <summary>Top block of land; spreads onto nearby dirt, and fireflies hover over it at night.</summary>
    public const string Grass = "grass";
    /// <summary>Deep terrain.</summary>
    public const string Stone = "stone";
    /// <summary>Rock that only good tools break (see <c>Player.Toolbox</c>), for cliffs that are to bar the way.</summary>
    public const string HardRock = "hard_rock";
    /// <summary>Rock no tool breaks, which closes the deep world of a planet. Without it there is none.</summary>
    public const string ClosedRock = "closed_rock";
    /// <summary>In the deep world: what the ground is covered with, the stem and the cap of its mushrooms, and its glowing crystals.</summary>
    public const string DeepSoil = "deep_soil", DeepStem = "deep_stem", DeepCap = "deep_cap", DeepCrystal = "deep_crystal";
    /// <summary>Top block above the snow line and in snowy biomes.</summary>
    public const string Snow = "snow";
    /// <summary>Top block of beaches, shallow sea floors and deserts.</summary>
    public const string Sand = "sand";
    /// <summary>Tree trunks.</summary>
    public const string Log = "log";
    /// <summary>Tree crowns and bushes.</summary>
    public const string Leaves = "leaves";
    /// <summary>Desert plants.</summary>
    public const string Cactus = "cactus";
    /// <summary>Fills seas, lakes and flooded caves below sea level.</summary>
    public const string Water = "water";
    /// <summary>Fills caves below <c>TerrainGenerator.LavaLevel</c>; its file's <c>contactDamage</c> hurts walking players.</summary>
    public const string Lava = "lava";
    /// <summary>Using it while walking sets the respawn point and sleeps through the night (see <c>Rules.Sleep</c>).</summary>
    public const string Bed = "bed";
    /// <summary>Using it while walking opens it; blocks can be stored in it (see <c>Player.Chests</c>).</summary>
    public const string Chest = "chest";
    /// <summary>Using it while walking opens it; it melts and burns what is put in while it has fuel (see <c>Player.Furnaces</c>).</summary>
    public const string Furnace = "furnace";
    /// <summary>What a <see cref="Furnace"/> is while its fire burns; needs that role, too.</summary>
    public const string FurnaceLit = "furnace_lit";
    /// <summary>Placed on soil it becomes a young tree that grows (see <c>Vegetation.Forest</c>); felled trees give some back.</summary>
    public const string Sapling = "sapling";
    /// <summary>Ways between the houses of a village, and from one to the next on a planet.</summary>
    public const string Path = "path";
    /// <summary>The streets and the market of a city on a planet.</summary>
    public const string Street = "street";
    /// <summary>What carries such a way over a river.</summary>
    public const string Bridge = "bridge";
    /// <summary>Holds up the floating islands of a planet and shows on their lower side.</summary>
    public const string SkyCrystal = "sky_crystal";
    /// <summary>Tilled soil: what dirt and grass turn into when something is sown on them.</summary>
    public const string Field = "field";
    /// <summary>What a player throws a line with, and what bites (see <c>Player.Angling</c>).</summary>
    public const string FishingRod = "fishing_rod", Fish = "fish";
    /// <summary>Block a new player holds before choosing one.</summary>
    public const string StartingBlock = "starting_block";

    /// <summary>
    /// Stands where a saved block is no longer known, because its mod is gone or took it away. The saves remember which
    /// block it was, so it comes back with the mod. Without this role such cells are air.
    /// </summary>
    public const string Placeholder = "placeholder";

    /// <summary>Every role the engine reads, for checks and documentation.</summary>
    public static IReadOnlyList<string> All { get; } = [Dirt, Grass, Stone, HardRock, ClosedRock, DeepSoil, DeepStem, DeepCap, DeepCrystal, Snow, Sand, Log, Leaves, Cactus, Water, Lava, Bed, Chest, Furnace, FurnaceLit, Sapling, Path, Street, Bridge, SkyCrystal, Field, FishingRod, Fish, StartingBlock, Placeholder];
}
