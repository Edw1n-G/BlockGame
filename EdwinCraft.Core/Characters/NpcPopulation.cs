using System.Numerics;
using EdwinCraft.Core.Entities;

namespace EdwinCraft.Core.Characters;

/// <summary>
/// Keeps a handful of wandering NPCs around each player: spawns them into the <see cref="EntityWorld"/> on dry, loaded
/// ground a short walk away and removes them once every player is far off. It does not move them: the entity world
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
    private readonly Func<int, int, Terrain.Planet.LocalValues>? _valuesAt;
    private readonly Func<bool>? _isNight;
    private readonly Func<Vector3, float, IEnumerable<Residence>>? _housesNear;
    private readonly Func<Vector3, bool>? _badWeather;
    private readonly Func<int, int, int, bool> _isSolidForPeople;
    private readonly Func<int, int, int, Blocks.BlockShape>? _shapeAt;
    private readonly Func<float>? _timeOfDay;
    private readonly VillageLife _village;
    private float _untilSpawn;
    // The player whose surroundings are looked at next; all had their turn when it is past the last one.
    private int _nextPlayer = int.MaxValue;

    /// <summary>Most people around the player.</summary>
    public int MaxCount { get; set; } = DefaultMaxCount;
    /// <summary>Most animals around the player.</summary>
    public int MaxAnimals { get; set; } = DefaultMaxAnimals;
    /// <summary>The models NPCs are picked from.</summary>
    public IReadOnlyList<CharacterModel> Kinds => _kinds;
    public IReadOnlyList<Npc> Npcs => _npcs;
    /// <summary>Where spawned NPCs live (and are ticked).</summary>
    public EntityWorld Entities { get; }

    /// <param name="kinds">Models to pick from when spawning.</param>
    /// <param name="isSolid">Collision test that treats unloaded cells as solid.</param>
    /// <param name="isSolidForPeople">Collision test for people, who get through closed doors; the same for all when missing.</param>
    /// <param name="shapeAt">What shape the block in a solid cell has, see <see cref="PhysicsSystem.PlayerBody"/>.</param>
    /// <param name="housesNear">Inhabited houses around a place; each gets one person, who is not counted in <see cref="MaxCount"/>.</param>
    /// <param name="badWeather">Whether it rains or snows on a place: then those people stay inside also by day.</param>
    /// <param name="timeOfDay">The time in [0, 1), which people in villages plan their day by; without it they stay in front of their houses.</param>
    /// <param name="valuesAt">On a planet, what a column is like, for kinds that name a habitat; null elsewhere.</param>
    /// <param name="isGround">Whether a cell is loaded, solid and not fluid (a place to stand on).</param>
    public NpcPopulation(IReadOnlyList<CharacterModel> kinds, Func<int, int, int, bool> isSolid, Func<int, int, int, bool> isFluid,
        Func<int, int, int, bool> isGround, Random? random = null, EntityWorld? entities = null,
        Func<int, int, Terrain.Generation.Biome>? biomeAt = null, Func<bool>? isNight = null,
        Func<Vector3, float, IEnumerable<Residence>>? housesNear = null, Func<Vector3, bool>? badWeather = null,
        Func<int, int, int, bool>? isSolidForPeople = null, Func<int, int, int, Blocks.BlockShape>? shapeAt = null,
        Func<float>? timeOfDay = null, Func<int, int, Terrain.Planet.LocalValues>? valuesAt = null)
    {
        _valuesAt = valuesAt;
        _timeOfDay = timeOfDay;
        _shapeAt = shapeAt;
        _isSolidForPeople = isSolidForPeople ?? isSolid;
        _housesNear = housesNear;
        _badWeather = badWeather;
        _biomeAt = biomeAt;
        _isNight = isNight;
        Entities = entities ?? new EntityWorld();
        _kinds = kinds;
        _isSolid = isSolid;
        _isFluid = isFluid;
        _isGround = isGround;
        _random = random ?? new Random();
        _village = new VillageLife(GroundAt, _random);
    }

    public void Update(float seconds, Vector3 playerFeet) => Update(seconds, [playerFeet]);

    /// <param name="players">Feet of all players; those who stand together share the NPCs around them.</param>
    /// <param name="offerFood">Which of them hold food, that animals come to; nobody when missing.</param>
    public void Update(float seconds, IReadOnlyList<Vector3> players, IReadOnlyList<bool>? offerFood = null)
    {
        _npcs.RemoveAll(n =>
        {
            if (players.Any(p => HorizontalDistance(n.Body.Position, p) <= DespawnDistance)) return false;
            Entities.Remove(n);
            Remember(n);
            return true;
        });
        Crowding.Update(_npcs, players);
        foreach (var npc in _npcs)
            if (npc.House is { } home) npc.SeeksShelter = IsShelterTime(home);
        bool night = _isNight?.Invoke() ?? false;
        foreach (var npc in _npcs) LookAround(npc, night, players, offerFood);
        foreach (var npc in _npcs)
            if (npc.HasProduct && npc.Body.OnGround && npc.Animator.Model.Npc.Product is { Tool: null } product
                && Lay?.Invoke((int)MathF.Floor(npc.Body.Position.X), (int)MathF.Floor(npc.Body.Position.Y + 0.01f), (int)MathF.Floor(npc.Body.Position.Z), product.Block) == true)
                npc.TakeProduct();
        Families(seconds);
        if (_timeOfDay != null) _village.Update(seconds, _npcs, _timeOfDay());
        _untilSpawn -= seconds;
        if (_nextPlayer >= players.Count)
        {
            if (_untilSpawn > 0 || _kinds.Count == 0) return;
            _nextPlayer = 0;
        }
        // Looking for places can generate terrain. With many players it is spread over half the interval, or all would wait for it at once.
        for (int turns = (int)MathF.Ceiling(players.Count * seconds / (SpawnInterval / 2)); turns > 0 && _nextPlayer < players.Count; turns--)
            SpawnAround(players[_nextPlayer++]);
    }

    // What it does about the players around it, and about the night.
    private static void LookAround(Npc npc, bool night, IReadOnlyList<Vector3> players, IReadOnlyList<bool>? offerFood)
    {
        bool animal = npc.Animator.Model.Npc.Animal, disturbed = false;
        for (int i = 0; i < players.Count; i++)
        {
            float distance = Vector3.Distance(npc.Body.Position, players[i]);
            if (!animal && distance <= Npc.GreetDistance) npc.Notice(players[i]);
            if (!animal) continue;
            disturbed |= distance <= Npc.WakeDistance;
            if ((offerFood?[i] == true || npc.IsFed) && distance <= Npc.FoodDistance) npc.Lure(players[i]);
        }
        npc.Rests = animal && night && !disturbed;
    }

    /// <summary>So many fed animals around one that has just been fed keep it from having young.</summary>
    public const int CrowdedHerd = 16;
    /// <summary>Young ones stay this near to the nearest grown-up of their kind, and look this far for one.</summary>
    private const float ParentRadius = 2.5f, ParentDistance = 16f;
    /// <summary>One in so many members of a herd in the wild is young.</summary>
    private const int WildYoung = 5;
    private float _untilFamilies;

    // Once a second: young ones follow their elders and grow up, and two fed animals of a kind have young.
    private void Families(float seconds)
    {
        if ((_untilFamilies -= seconds) > 0) return;
        float passed = MathF.Max(1, seconds);
        _untilFamilies = 1;
        // Those far away grow too.
        for (int i = 0; i < _away.Count; i++)
            if (KindOf(_away[i]) is { Grown: not null }) _away[i] = _away[i] with { Age = _away[i].Age + passed };
        foreach (var npc in _npcs.ToArray())
        {
            if (npc.Animator.Model.Grown is { } grown)
            {
                if (npc.Age >= grown.Npc.Young!.GrowSeconds && HasRoom(grown, npc.Body.Position)) GrowUp(npc, grown);
                else if (Nearest(npc, ParentDistance, n => n.Animator.Model == grown) is { } parent)
                    (npc.Home, npc.HomeRadiusOverride) = (parent.Body.Position, ParentRadius);
                else npc.HomeRadiusOverride = null;
            }
            else if (npc.WantsYoung && Nearest(npc, Npc.MateDistance, n => n.WantsYoung && n.Animator.Model == npc.Animator.Model) is { } mate
                && _npcs.Count(n => n.IsTame && HorizontalDistance(n.Body.Position, npc.Body.Position) < ParentDistance) < CrowdedHerd)
            {
                npc.HadYoung();
                mate.HadYoung();
                Spawn(npc.Animator.Model.Young!, npc.Body.Position).IsTame = true;
            }
        }
    }

    private Npc? Nearest(Npc to, float within, Func<Npc, bool> fits) => _npcs
        .Where(n => n != to && fits(n) && Vector3.Distance(n.Body.Position, to.Body.Position) <= within)
        .MinBy(n => Vector3.DistanceSquared(n.Body.Position, to.Body.Position));

    // Whether a body of this kind touches no wall here; under a low roof a young one waits.
    private bool HasRoom(CharacterModel kind, Vector3 feet)
    {
        float half = kind.Body.Width / 2;
        for (int x = (int)MathF.Floor(feet.X - half); x <= (int)MathF.Floor(feet.X + half); x++)
            for (int z = (int)MathF.Floor(feet.Z - half); z <= (int)MathF.Floor(feet.Z + half); z++)
                for (int y = (int)MathF.Floor(feet.Y + 0.01f); y <= (int)MathF.Floor(feet.Y + kind.Body.Height); y++)
                    if (_isSolid(x, y, z)) return false;
        return true;
    }

    private void GrowUp(Npc young, CharacterModel kind)
    {
        Entities.Remove(young);
        _npcs.Remove(young);
        Spawn(kind, young.Body.Position).GrewFrom(young);
    }

    private CharacterModel? KindOf(TameAnimal animal) => _kinds.FirstOrDefault(k => k.Name == animal.Kind);

    private void SpawnAround(Vector3 playerFeet)
    {
        if (_housesNear != null)
        {
            _untilSpawn = SpawnInterval;
            foreach (var house in _housesNear(playerFeet, HouseDistance))
                if (!_npcs.Any(n => n.House?.Seed == house.Seed)) MoveIn(house);
        }
        if (_away.Count > 0)
        {
            _untilSpawn = SpawnInterval;
            ReturnTame(playerFeet);
        }
        int animalRoom = MaxAnimals, peopleRoom = MaxCount;
        foreach (var npc in _npcs)
        {
            // Those around another player far away do not count.
            if (npc.House != null || npc.IsTame || npc.Journey != null || HorizontalDistance(npc.Body.Position, playerFeet) > DespawnDistance) continue;
            if (npc.Animator.Model.Npc.Animal) animalRoom--;
            else peopleRoom--;
        }
        if (animalRoom <= 0 && peopleRoom <= 0) return;
        _untilSpawn = SpawnInterval;
        if (FindSpawn(playerFeet) is { } feet && PickKind(feet, peopleRoom > 0, animalRoom > 0) is { } kind)
            SpawnHerd(kind, feet, Math.Min(kind.Npc.Herd, kind.Npc.Animal ? animalRoom : peopleRoom));
    }

    /// <summary>Puts the block with this name where an animal laid it; false when the cell is not free, then it tries on elsewhere.</summary>
    public Func<int, int, int, string, bool>? Lay { get; set; }

    /// <summary>What residents who have a field do with its plants; without it they do not work.</summary>
    public FieldWork? Fields { get => _village.Fields; set => _village.Fields = value; }

    /// <summary>What the resident of a house does in the morning, null for nothing; without it only those with a field work.</summary>
    public Func<Residence, Occupation?>? OccupationOf { get => _village.OccupationOf; set => _village.OccupationOf = value; }

    // Fed animals that no player is near to.
    private readonly List<TameAnimal> _away = [];

    /// <summary>Every animal someone fed, those around the players and those far from them; they do not count in <see cref="MaxAnimals"/>.</summary>
    public IReadOnlyList<TameAnimal> Tame => [.. _away, .. _npcs.Where(n => n.IsTame).Select(n => AsTame(n))];

    /// <summary>Takes over saved animals; each appears when a player comes near.</summary>
    public void RestoreTame(IEnumerable<TameAnimal> animals) => _away.AddRange(animals);

    private void Remember(Npc npc)
    {
        if (npc.IsTame) _away.Add(AsTame(npc));
    }

    private static TameAnimal AsTame(Npc npc) => new(npc.Kind, npc.Body.Position, npc.Age, npc.ProductIn);

    private void ReturnTame(Vector3 playerFeet) => _away.RemoveAll(animal =>
    {
        if (HorizontalDistance(animal.Feet, playerFeet) > HouseDistance || KindOf(animal) is not { } kind) return false;
        // Its chunk may not be loaded yet.
        if (GroundAt((int)MathF.Floor(animal.Feet.X), (int)MathF.Floor(animal.Feet.Z), (int)MathF.Floor(animal.Feet.Y) + 1, 6) is not { } feet) return false;
        // Exactly where it was, unless it was in the air.
        if (MathF.Abs(feet.Y - animal.Feet.Y) < 1) feet = animal.Feet;
        var npc = Spawn(kind, feet);
        (npc.IsTame, npc.Age) = (true, animal.Age);
        if (kind.Npc.Product is { } product && animal.ProductIn is { } left) npc.ProductIn = Math.Clamp(left, 0, product.Seconds);
        return true;
    });

    /// <summary>People move into houses this near to the player; not farther than the removal distance, or they would come and go.</summary>
    public const float HouseDistance = 56f;
    /// <summary>How far they stroll in front of their house.</summary>
    private const float GardenRadius = 5f;

    /// <summary>
    /// Someone who travels appears where they are on their way; null when there is no ground to stand on there or it is not
    /// loaded yet. They stay until nobody is near any more, and count in no limit.
    /// </summary>
    /// <param name="seed">Decides who it is, so the same traveller is the same person.</param>
    /// <param name="home">Where they come from.</param>
    /// <param name="near">Ground is looked for above and below this height.</param>
    public Npc? AddTraveller(ulong seed, Vector3 home, Vector2 place, float near, Travel travel)
    {
        if (GroundAt((int)MathF.Floor(place.X), (int)MathF.Floor(place.Y), (int)MathF.Floor(near) + SpawnSearchHeight, 2 * SpawnSearchHeight) is not { } feet) return null;
        if (PickResident(seed, home) is not { } kind) return null;
        var traveller = Spawn(kind, feet);
        traveller.Journey = travel;
        return traveller;
    }

    /// <summary>Where a traveller is to be now; null when the journey is over and they stay as someone who strolls around here.</summary>
    public static void Lead(Npc traveller, Travel? travel)
    {
        if (travel == null) traveller.Home = traveller.Body.Position;
        traveller.Journey = travel;
    }

    /// <summary>Takes someone out of the world.</summary>
    public void Remove(Npc npc)
    {
        Entities.Remove(npc);
        _npcs.Remove(npc);
    }

    private bool IsShelterTime(Residence house) => (_isNight?.Invoke() ?? false) || (_badWeather?.Invoke(house.Door) ?? false);

    private void MoveIn(Residence house)
    {
        bool shelter = IsShelterTime(house);
        var at = shelter ? house.Inside : house.Door;
        // Its chunk may not be loaded yet, or someone built on the spot.
        if (GroundAt((int)MathF.Floor(at.X), (int)MathF.Floor(at.Z), (int)at.Y + 1, 3) is not { } feet) return;
        if (PickResident(house.Seed, house.Door) is not { } kind) return;
        var resident = Spawn(kind, feet);
        (resident.House, resident.Home, resident.HomeRadiusOverride) = (house, house.Garden, GardenRadius);
        resident.SeeksShelter = resident.Indoors = shelter;
    }

    /// <summary>Who lives in a house: a kind of its biome, or any that lives in houses, by weight. Its time of day does not matter: at home it is inside at night.</summary>
    internal CharacterModel? PickResident(ulong seed, Vector3 home)
    {
        var all = _kinds.Where(k => k.Npc.Resident).ToList();
        var biome = _biomeAt?.Invoke((int)MathF.Floor(home.X), (int)MathF.Floor(home.Z));
        var fitting = all.Where(k => biome is not { } b || k.Npc.SpawnsIn(b)).ToList();
        if (fitting.Count == 0) fitting = all;
        // The low bits decided the place of the house, the middle ones its kind and turn.
        float pick = (seed >> 48) / 65536f * fitting.Sum(k => k.Npc.Weight);
        foreach (var kind in fitting)
            if ((pick -= kind.Npc.Weight) < 0) return kind;
        return fitting.LastOrDefault();
    }

    // Usually fewer than the most: the herd size is random, and a member whose spot does not fit is left out.
    private void SpawnHerd(CharacterModel kind, Vector3 feet, int most)
    {
        var herd = new List<Npc> { Spawn(kind, feet) };
        for (int others = _random.Next(most / 2, most); others > 0; others--)
        {
            int x = (int)MathF.Floor(feet.X) + _random.Next(-HerdSpread, HerdSpread + 1), z = (int)MathF.Floor(feet.Z) + _random.Next(-HerdSpread, HerdSpread + 1);
            if (GroundAt(x, z, (int)MathF.Floor(feet.Y) + HerdSpread, 2 * HerdSpread) is { } spot && !herd.Any(n => n.Body.Position == spot))
                herd.Add(Spawn(kind.Young != null && _random.Next(WildYoung) == 0 ? kind.Young : kind, spot));
        }
        if (herd.Count == 1) return;
        foreach (var member in herd) (member.Herd, member.Home) = (herd, feet);
    }

    private Npc Spawn(CharacterModel kind, Vector3 feet)
    {
        var npc = Entities.Add(new Npc(kind, feet, kind.Npc.Animal ? _isSolid : _isSolidForPeople, _isFluid, _random, _shapeAt));
        _npcs.Add(npc);
        return npc;
    }

    /// <summary>
    /// A kind that may spawn at <paramref name="feet"/> now (its biomes and time of day, see <see cref="NpcTraits"/>),
    /// picked by weight; null when none fits, and on a planet more often the less the place suits the kind. People or animals can be left out.
    /// </summary>
    internal CharacterModel? PickKind(Vector3 feet, bool people = true, bool animals = true)
    {
        int x = (int)MathF.Floor(feet.X), z = (int)MathF.Floor(feet.Z);
        var biome = _biomeAt?.Invoke(x, z);
        var values = _valuesAt?.Invoke(x, z);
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
            if (pick < 0) return Stays(kind);
        }
        return Stays(_kinds.Last(Fits));

        CharacterModel? Stays(CharacterModel kind) => Likes(kind) is var likes && (likes >= 1 || _random.NextDouble() < likes) ? kind : null;
        float Likes(CharacterModel kind) => values is { } place && kind.Npc.Habitat is { } habitat ? habitat.Likes(place) : 1;

        bool Fits(CharacterModel kind) => kind.Grown == null && (kind.Npc.Animal ? animals : people)
            && (values is not null && kind.Npc.Habitat is not null ? Likes(kind) > 0 : biome is not { } b || kind.Npc.SpawnsIn(b)) && kind.Npc.SpawnsAt(night);
    }

    public void Clear()
    {
        foreach (var npc in _npcs)
        {
            Entities.Remove(npc);
            Remember(npc);
        }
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

    // Across the border of a wrap-around world, too.
    private static float HorizontalDistance(Vector3 a, Vector3 b) => HorizontalLength(Common.WorldWrap.NearestImage(a, b) - b);
    private static float HorizontalLength(Vector3 way) => new Vector2(way.X, way.Z).Length();
}
