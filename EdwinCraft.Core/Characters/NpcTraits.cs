using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Characters;

/// <summary>When an NPC kind comes out.</summary>
public enum NpcTime { Any, Day, Night }

/// <summary>
/// What an animal gives some time after it was fed: <paramref name="Block"/>, after <paramref name="Seconds"/>. It lays it
/// on the ground, or, with <paramref name="Into"/>, waits for a player who holds that block and gets the product for it
/// (milk into a jug). Blocks are named as in recipes.
/// </summary>
public sealed record NpcProduct(string Block, float Seconds, string? Into);

/// <summary>
/// How an NPC kind spawns and behaves, from the <c>"npc"</c> block of its character file (see docs/characters.md):
/// how often it is picked, in which biomes and at what time of day, how far it strolls from where it appeared, and
/// which sound is its call. A new NPC kind is a character file with this block, with no code changes.
/// </summary>
public sealed record NpcTraits
{
    public static readonly NpcTraits Default = new();

    /// <summary>Relative chance among the kinds that may spawn at a place and time.</summary>
    public float Weight { get; init; } = 1;
    /// <summary>Biomes it spawns in; empty means all.</summary>
    public IReadOnlyList<Biome> Biomes { get; init; } = [];
    public NpcTime Time { get; init; } = NpcTime.Any;
    /// <summary>How far it strolls from where it appeared before it heads back.</summary>
    public float HomeRadius { get; init; } = 10;
    /// <summary>Sound name of its call (variants <c>name_0.wav</c>, ...); null uses <c>npc_&lt;kind&gt;</c>.</summary>
    public string? Voice { get; init; }
    /// <summary>Animals have their own limit in the population, so they never keep people from appearing.</summary>
    public bool Animal { get; init; }
    /// <summary>Whether it may live in a house (<see cref="Residence"/>).</summary>
    public bool Resident { get; init; }
    /// <summary>Most members that appear together; they share a home and run away together.</summary>
    public int Herd { get; init; } = 1;

    /// <summary>What it gives and wants for it, as block names like in a crafting recipe.</summary>
    public IReadOnlyList<Player.RecipeDefinition> Trades { get; init; } = [];

    /// <summary>What it gives after being fed; null for nothing.</summary>
    public NpcProduct? Product { get; init; }

    public bool SpawnsIn(Biome biome) => Biomes.Count == 0 || Biomes.Contains(biome) || Biomes.Contains(Terrain.Generation.Biomes.Family(biome));

    public bool SpawnsAt(bool night) => Time switch
    {
        NpcTime.Day => !night,
        NpcTime.Night => night,
        _ => true,
    };
}
