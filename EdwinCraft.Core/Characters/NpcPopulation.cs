using System.Numerics;
using EdwinCraft.Core.Entities;

namespace EdwinCraft.Core.Characters;

/// <summary>
/// Keeps a handful of wandering NPCs around the player: spawns them into the <see cref="EntityWorld"/> on dry, loaded
/// ground a short walk away and removes them once the player is far off. It does not move them: the entity world
/// ticks every entity (<see cref="Crowding"/> only sets how they give way). Nothing is saved; NPCs are scenery for now.
/// </summary>
public sealed class NpcPopulation
{
    public const int DefaultMaxCount = 6;
    /// <summary>Animals (<see cref="NpcTraits.Animal"/>) are counted apart from people.</summary>
    public const int DefaultMaxAnimals = 10;
    /// <summary>Largest <see cref="NpcTraits.Herd"/>, and how far from its first member the others appear.</summary>
    public const int MaxHerd = 8, HerdSpread = 4;
    public const float MinSpawnDistance = 12f, MaxSpawnDistance = 36f;
    /// <summary>NPCs farther than this from the player are removed.</summary>
    public const float DespawnDistance = 72f;
    /// <summary>Seconds between spawn attempts.</summary>
    public const float SpawnInterval = 1f;
    /// <summary>Blocks above and below the player's feet searched for ground.</summary>
    public const int SpawnSearchHeight = 24;

    private readonly List<Npc> _npcs = [];
    private readonly IReadOnlyList<CharacterModel> _kinds;
    private readonly Func<int, int, int, bool> _isSolid;
    private readonly Func<int, int, int, bool> _isFluid;
    private readonly Func<int, int, int, bool> _isGround;
    private readonly Random _random;
    private readonly Func<int, int, Terrain.Generation.Biome>? _biomeAt;
    private readonly Func<bool>? _isNight;
    private float _untilSpawn;

    /// <summary>Most people around the player.</summary>
    public int MaxCount { get; set; } = DefaultMaxCount;
    /// <summary>Most animals around the player.</summary>
    public int MaxAnimals { get; set; } = DefaultMaxAnimals;
    public IReadOnlyList<Npc> Npcs => _npcs;
    /// <summary>Where spawned NPCs live (and are ticked).</summary>
    public EntityWorld Entities { get; }

    /// <param name="kinds">Models to pick from when spawning.</param>
    /// <param name="isSolid">Collision test that treats unloaded cells as solid.</param>
    /// <param name="isGround">Whether a cell is loaded, solid and not fluid (a place to stand on).</param>
    public NpcPopulation(IReadOnlyList<CharacterModel> kinds, Func<int, int, int, bool> isSolid, Func<int, int, int, bool> isFluid,
        Func<int, int, int, bool> isGround, Random? random = null, EntityWorld? entities = null,
        Func<int, int, Terrain.Generation.Biome>? biomeAt = null, Func<bool>? isNight = null)
    {
        _biomeAt = biomeAt;
        _isNight = isNight;
        Entities = entities ?? new EntityWorld();
        _kinds = kinds;
        _isSolid = isSolid;
        _isFluid = isFluid;
        _isGround = isGround;
        _random = random ?? new Random();
    }

    public void Update(float seconds, Vector3 playerFeet)
    {
        _npcs.RemoveAll(n =>
        {
            if (HorizontalDistance(n.Body.Position, playerFeet) <= DespawnDistance) return false;
            Entities.Remove(n);
            return true;
        });
        Crowding.Update(_npcs, playerFeet);
        _untilSpawn -= seconds;
        if (_untilSpawn > 0 || _kinds.Count == 0) return;
        int animalRoom = MaxAnimals - _npcs.Count(n => n.Animator.Model.Npc.Animal);
        int peopleRoom = MaxCount - _npcs.Count(n => !n.Animator.Model.Npc.Animal);
        if (animalRoom <= 0 && peopleRoom <= 0) return;
        _untilSpawn = SpawnInterval;
        if (FindSpawn(playerFeet) is { } feet && PickKind(feet, peopleRoom > 0, animalRoom > 0) is { } kind)
            SpawnHerd(kind, feet, Math.Min(kind.Npc.Herd, kind.Npc.Animal ? animalRoom : peopleRoom));
    }

    // Usually fewer than the most: the herd size is random, and a member whose spot does not fit is left out.
    private void SpawnHerd(CharacterModel kind, Vector3 feet, int most)
    {
        var herd = new List<Npc> { Spawn(kind, feet) };
        for (int others = _random.Next(most / 2, most); others > 0; others--)
        {
            int x = (int)MathF.Floor(feet.X) + _random.Next(-HerdSpread, HerdSpread + 1), z = (int)MathF.Floor(feet.Z) + _random.Next(-HerdSpread, HerdSpread + 1);
            if (GroundAt(x, z, (int)MathF.Floor(feet.Y) + HerdSpread, 2 * HerdSpread) is { } spot && !herd.Any(n => n.Body.Position == spot))
                herd.Add(Spawn(kind, spot));
        }
        if (herd.Count == 1) return;
        foreach (var member in herd) (member.Herd, member.Home) = (herd, feet);
    }

    private Npc Spawn(CharacterModel kind, Vector3 feet)
    {
        var npc = Entities.Add(new Npc(kind, feet, _isSolid, _isFluid, _random));
        _npcs.Add(npc);
        return npc;
    }

    /// <summary>
    /// A kind that may spawn at <paramref name="feet"/> now (its biomes and time of day, see <see cref="NpcTraits"/>),
    /// picked by weight; null when none fits. People or animals can be left out.
    /// </summary>
    internal CharacterModel? PickKind(Vector3 feet, bool people = true, bool animals = true)
    {
        var biome = _biomeAt?.Invoke((int)MathF.Floor(feet.X), (int)MathF.Floor(feet.Z));
        bool night = _isNight?.Invoke() ?? false;
        float total = 0;
        foreach (var kind in _kinds)
            if (Fits(kind)) total += kind.Npc.Weight;
        if (total <= 0) return null;
        float pick = (float)_random.NextDouble() * total;
        foreach (var kind in _kinds)
        {
            if (!Fits(kind)) continue;
            pick -= kind.Npc.Weight;
            if (pick < 0) return kind;
        }
        return _kinds.Last(Fits);

        bool Fits(CharacterModel kind) => (kind.Npc.Animal ? animals : people)
            && (biome is not { } b || kind.Npc.SpawnsIn(b)) && kind.Npc.SpawnsAt(night);
    }

    public void Clear()
    {
        foreach (var npc in _npcs) Entities.Remove(npc);
        _npcs.Clear();
    }

    /// <summary>One random try: a column at spawn distance with ground under two free, dry cells; null when that spot does not fit.</summary>
    internal Vector3? FindSpawn(Vector3 playerFeet)
    {
        float angle = (float)(_random.NextDouble() * MathF.Tau);
        float distance = MinSpawnDistance + (float)_random.NextDouble() * (MaxSpawnDistance - MinSpawnDistance);
        int x = (int)MathF.Floor(playerFeet.X + MathF.Sin(angle) * distance);
        int z = (int)MathF.Floor(playerFeet.Z + MathF.Cos(angle) * distance);
        return GroundAt(x, z, (int)MathF.Floor(playerFeet.Y) + SpawnSearchHeight, 2 * SpawnSearchHeight);
    }

    // On the first ground in a column from top down, when two free, dry cells are above it.
    private Vector3? GroundAt(int x, int z, int top, int depth)
    {
        for (int y = top; y >= top - depth; y--)
        {
            if (!_isGround(x, y, z)) continue;
            bool free = !_isSolid(x, y + 1, z) && !_isSolid(x, y + 2, z) && !_isFluid(x, y + 1, z) && !_isFluid(x, y + 2, z);
            return free ? new Vector3(x + 0.5f, y + 1, z + 0.5f) : null;
        }
        return null;
    }

    private static float HorizontalDistance(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();
}
