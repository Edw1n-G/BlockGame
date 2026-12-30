using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Core.Societies;

/// <summary>
/// Makes the settlements of a new world out of the places of its planet: what the land around gives, who leads, who is
/// near along the roads, and what is there on the first day. The same planet always gives the same.
/// </summary>
public sealed class SocietyFounding(PlanetAtlas atlas, SocietyRules rules)
{
    // Roads further than this are not worth a caravan.
    private const float LongestWay = 6000;
    private const int MaxNeighbours = 8;
    // How far people go for wood and game, in points of the atlas to each side.
    private const int Reach = 12;
    private const int PeoplePerHouse = 4;

    /// <summary>The places people live at, in the order of <see cref="SocietyRounds.Settlements"/>.</summary>
    public static IReadOnlyList<PlanetPlace> Inhabited(PlanetAtlas atlas) => [.. atlas.Places.Where(place => place.Kind <= PlaceKind.Outpost)];

    public IReadOnlyList<Settlement> Found()
    {
        var places = Inhabited(atlas);
        var neighbours = Neighbours(places);
        var names = new HashSet<string>();
        var settlements = new List<Settlement>(places.Count);
        foreach (var place in places)
        {
            int index = settlements.Count;
            var (x, z) = atlas.Grid.Block(place.Point);
            var land = LandAround(place);
            settlements.Add(new Settlement(index, place.Kind, x, z, NameOf(place.Point, names), land,
                rules.Personalities[Pick(place.Point, 1, rules.Personalities.Count)], neighbours[index], FirstDay(place, land)));
        }
        return settlements;
    }

    // Houses there on the first day, houses there is room for, and how far the settlement is fed from (as a factor).
    // The houses are what StructurePlacement plans on average; a city has 35 to 54 within its walls.
    private static (int Houses, int MaxHouses, float Hands) SizeOf(PlaceKind kind) => kind switch
    {
        PlaceKind.City => (46, 130, 4),
        PlaceKind.Town => (15, 50, 2),
        PlaceKind.Village => (7, 24, 1),
        _ => (2, 5, 0.5f)
    };

    private Land LandAround(PlanetPlace place)
    {
        var grid = atlas.Grid;
        float forest = 0, wild = 0, rock = 0;
        int count = 0;
        var thrives = rules.Crops.Select(_ => new List<float>()).ToArray();
        for (int row = -Reach; row <= Reach; row += 2)
        for (int column = -Reach; column <= Reach; column += 2)
        {
            count++;
            int point = grid.Offset(place.Point, column, row);
            if (atlas.IsSea(point) || atlas.IsLake(point)) continue;
            var here = new LocalValues(atlas.TemperatureAt(point), atlas.MoistureAt(point), atlas.SlopeAt(point), atlas.MagicAt(point), 0);
            float green = Math.Clamp((here.Moisture - 0.25f) * 1.1f, 0, 1.3f) * Math.Clamp((here.Temperature + 6) / 8, 0, 1);
            forest += green;
            wild += 0.3f + green;
            rock += Math.Clamp(here.Slope * 4, 0, 1.6f);
            for (int crop = 0; crop < thrives.Length; crop++) thrives[crop].Add(rules.Crops[crop].Habitat.Likes(here));
        }
        var (_, maxHouses, hands) = SizeOf(place.Kind);
        // Ore lies in veins that have nothing to do with what can be seen above.
        float vein = 0.2f + 1.3f * Chance(place.Point, 2);
        float best = 0;
        var fields = new float[thrives.Length];
        for (int crop = 0; crop < fields.Length; crop++)
        {
            // Fields lie where it suits the plants, not just anywhere.
            fields[crop] = thrives[crop].OrderDescending().Take(count / 4).DefaultIfEmpty(0).Average();
            best = MathF.Max(best, fields[crop]);
        }
        return new Land((20 + 420 * forest / count) * hands, (25 + 110 * wild / count) * hands, 0.15f + 1.1f * rock / count, (0.05f + rock / count) * vein,
            maxHouses, maxHouses * PeoplePerHouse * (1.2f + 1.2f * best), fields);
    }

    private Ledger FirstDay(PlanetPlace place, Land land)
    {
        var (houses, _, _) = SizeOf(place.Kind);
        var ledger = new Ledger(rules) { People = houses * PeoplePerHouse, Forest = land.Forest, Wild = land.Wild };
        for (int i = 0; i < rules.Goods.Count; i++) ledger.Stock[i] = rules.Goods[i].NeedOf(ledger.People) * 0.6f;
        Put("house", houses);
        Put("field", Math.Max(1, (int)(ledger.People * 0.9f / 20)));
        if (houses >= 5) Put("workshop", 1 + houses / 20);
        if (houses >= 10) Put("store", houses / 10);
        for (int i = 0; i < rules.Jobs.Count; i++) ledger.Shares[i] = rules.Jobs[i].Usual;
        if (rules.Tools.Count > 0) for (int kind = 0; kind < rules.ToolKinds.Count; kind++) ledger.ToolsOf(kind, 0) = ledger.People * 0.1f;
        // The fields are at every stage of growing, so there is a harvest every day.
        for (int field = 0; field < rules.Buildings.Count; field++)
        {
            if (rules.Buildings[field].Field is not { } level || ledger.Built[field] == 0) continue;
            int crop = Enumerable.Range(0, rules.Crops.Count).DefaultIfEmpty(-1).MaxBy(i => i < 0 ? 0 : land.Thrives[i] * rules.Crops[i].Food / rules.Crops[i].Seconds);
            if (crop < 0 || land.Thrives[crop] <= 0) continue;
            const int ages = 6;
            for (int age = 0; age < ages; age++) ledger.Sow(new Sowing(crop, field, ledger.Built[field] * level.Plots / ages, age / (float)ages));
        }
        for (int crop = 0; crop < rules.Crops.Count; crop++) ledger.Seeds[crop] = ledger.Plots * (land.Thrives[crop] > 0 ? 0.5f : 0.05f);
        return ledger;

        void Put(string building, int count)
        {
            if (rules.BuildingAt(building) is >= 0 and var at) ledger.Built[at] = count;
        }
    }

    private string NameOf(int point, HashSet<string> taken)
    {
        string name = "";
        // With few names in the files some places have the same.
        for (int salt = 10; salt < 30; salt++)
        {
            name = rules.FirstNames[Pick(point, salt, rules.FirstNames.Count)] + rules.SecondNames[Pick(point, salt + 100, rules.SecondNames.Count)];
            if (taken.Add(name)) break;
        }
        return name;
    }

    private int Pick(int point, int salt, int count) => Math.Min(count - 1, (int)(Chance(point, salt) * count));

    private float Chance(int point, int salt)
    {
        ulong h = (uint)point * 0x9E3779B97F4A7C15UL ^ (uint)salt * 0xBF58476D1CE4E5B9UL ^ (uint)atlas.Seed * 0x94D049BB133111EBUL;
        h = (h ^ (h >> 30)) * 0xBF58476D1CE4E5B9UL;
        h = (h ^ (h >> 27)) * 0x94D049BB133111EBUL;
        return ((h ^ (h >> 31)) >> 40) / (float)(1 << 24);
    }

    // The nearest places along the roads.
    private Neighbour[][] Neighbours(IReadOnlyList<PlanetPlace> places)
    {
        var next = new Dictionary<int, HashSet<int>>();
        foreach (var road in atlas.Roads)
            for (int i = 1; i < road.Points.Length; i++)
            {
                Of(road.Points[i - 1]).Add(road.Points[i]);
                Of(road.Points[i]).Add(road.Points[i - 1]);
            }
        var placeAt = new Dictionary<int, int>();
        for (int i = 0; i < places.Count; i++) placeAt.TryAdd(places[i].Point, i);
        Neighbour[][] near = [.. places.Select((place, index) => From(place.Point, index))];
        // Little grows where outposts stand, so each belongs to the nearest place that can feed it.
        for (int i = 0; i < places.Count; i++)
        {
            if (places[i].Kind != PlaceKind.Outpost) continue;
            int home = Array.FindIndex(near[i], neighbour => places[neighbour.To].Kind != PlaceKind.Outpost);
            if (home < 0) continue;
            var (to, way, _) = near[i][home];
            near[to] = [.. near[to].Where(neighbour => neighbour.To != i).Append(new Neighbour(i, way, Supplied: true)).OrderBy(neighbour => neighbour.Way)];
        }
        return near;

        HashSet<int> Of(int point) => next.TryGetValue(point, out var set) ? set : next[point] = [];

        Neighbour[] From(int start, int self)
        {
            var found = new List<Neighbour>();
            var ways = new Dictionary<int, float> { [start] = 0 };
            var open = new PriorityQueue<int, (float, int)>();
            open.Enqueue(start, (0, start));
            while (found.Count < MaxNeighbours && open.TryDequeue(out int point, out var at))
            {
                if (at.Item1 > ways[point]) continue;
                if (placeAt.TryGetValue(point, out int place) && place != self) found.Add(new(place, at.Item1));
                if (!next.TryGetValue(point, out var beside)) continue;
                foreach (int to in beside)
                {
                    float way = at.Item1 + atlas.Grid.Distance(point, to);
                    if (way > LongestWay || ways.TryGetValue(to, out float known) && known <= way) continue;
                    ways[to] = way;
                    open.Enqueue(to, (way, to));
                }
            }
            return [.. found];
        }
    }
}
