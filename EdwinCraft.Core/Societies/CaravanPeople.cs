using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Core.Societies;

/// <summary>
/// The people one meets with a caravan (<see cref="Caravans"/>). They walk where the ledgers have the caravan and carry the most
/// valuable of its cargo; whether one sees them changes nothing. Only a player does: who knocks a carrier out gets
/// their share of the cargo, and who goes along is thanked.
/// </summary>
public sealed class CaravanPeople(SocietyRounds rounds, Caravans caravans, NpcPopulation people)
{
    public const int Carriers = 2;
    // Within the distance at which the population lets go of people, so nobody comes and goes.
    private const float Appears = 60, Vanishes = 68;
    private const float LookSeconds = 1;
    // Blocks between two on the road, and to the side of its middle.
    private const float Gap = 1.8f, Aside = 0.45f;
    /// <summary>Someone held up farther than this behind the caravan is taken along to it.</summary>
    private const float MostBehind = 24;
    /// <summary>A player this near goes along; for less than so many seconds, or half the way, nobody thanks them.</summary>
    private const float CompanyDistance = 24, LeastCompany = 120;

    private sealed class Group
    {
        public Caravan Caravan;
        public readonly Npc?[] Members = new Npc?[Carriers];
        public readonly bool[] Robbed = new bool[Carriers];
        public float Company;
    }

    private readonly Dictionary<(int Home, int Goal), Group> _groups = [];
    private float _untilLook;

    /// <summary>A caravan of this settlement that the player went along with has arrived.</summary>
    public event Action<Settlement>? Accompanied;

    /// <param name="now">The time in rounds, with the part of the one that runs.</param>
    public void Update(float seconds, Vector3 player, double now)
    {
        if ((_untilLook -= seconds) <= 0)
        {
            _untilLook = LookSeconds;
            Look(player, now);
        }
        foreach (var group in _groups.Values)
        {
            if (Distance(player, SpotOf(group.Caravan, 0, now)) < CompanyDistance) group.Company += seconds;
            for (int i = 0; i < Carriers; i++)
                if (group.Members[i] is { } member) NpcPopulation.Lead(member, TravelOf(group, i, now, member.Body.Position));
        }
    }

    private void Look(Vector3 player, double now)
    {
        var seen = new HashSet<(int, int)>();
        foreach (var caravan in caravans.Near(new(player.X, player.Z), Vanishes, now))
        {
            var key = (caravan.Letter.Home, caravan.Letter.Goal);
            seen.Add(key);
            if (!_groups.TryGetValue(key, out var group)) group = _groups[key] = new() { Caravan = caravan };
            // They have traded and turn round with something else.
            if (group.Caravan.Letter.Kind != caravan.Letter.Kind)
            {
                Arrived(group);
                Array.Clear(group.Robbed);
            }
            group.Caravan = caravan;
            for (int i = 0; i < Carriers; i++) Join(group, i, player, now);
        }
        foreach (var (key, group) in _groups.Where(entry => !seen.Contains(entry.Key)).ToList())
        {
            _groups.Remove(key);
            bool home = group.Caravan.Letter.Arrives <= now;
            if (home) Arrived(group);
            foreach (var member in group.Members)
            {
                if (member == null) continue;
                // At home they put down their load and are people like all others.
                if (home) NpcPopulation.Lead(member, null);
                else people.Remove(member);
            }
        }
    }

    private void Join(Group group, int i, Vector3 player, double now)
    {
        var spot = SpotOf(group.Caravan, i, now);
        if (group.Members[i] is { } member)
        {
            if (people.Npcs.Contains(member) && (member.KnockedOut || Distance(member.Body.Position, spot) < MostBehind)) return;
            people.Remove(member);
            group.Members[i] = null;
        }
        if (Distance(player, spot) > Appears) return;
        var (home, goal) = (rounds.Settlements[group.Caravan.Letter.Home], group.Caravan.Letter.Goal);
        ulong seed = ((ulong)home.Index << 32 | (uint)(goal * Carriers + i)) * 0x9E3779B97F4A7C15UL;
        spot = WorldWrap.NearestImage(spot, player);
        group.Members[i] = people.AddTraveller(seed, new(home.X, 0, home.Z), new(spot.X, spot.Z), player.Y, TravelOf(group, i, now, spot));
    }

    private void Arrived(Group group)
    {
        if (group.Company >= MathF.Max(LeastCompany, group.Caravan.Letter.Travel * SocietyRounds.RoundSeconds / 2))
        {
            var home = rounds.Settlements[group.Caravan.Letter.Home];
            rounds.Dealings.Accompanied(home);
            Accompanied?.Invoke(home);
        }
        group.Company = 0;
    }

    // Where one of them is to be, or so many blocks ahead of that. The height is not known.
    private static Vector3 SpotOf(in Caravan caravan, int i, double now, float ahead = 0)
    {
        var (place, way) = caravan.At(MathF.Max(0, caravan.Gone(now) - i * Gap) + ahead);
        place += new Vector2(-way.Y, way.X) * (i % 2 == 0 ? Aside : -Aside);
        return new(place.X, 0, place.Y);
    }

    private Travel TravelOf(Group group, int i, double now, Vector3 from) =>
        new(WorldWrap.NearestImage(SpotOf(group.Caravan, i, now, Travel.Lead), from), group.Caravan.Speed, group.Robbed[i] ? (ushort)0 : LoadOf(group.Caravan.Letter, i));

    // The first carries what is worth most, the next what comes after it, or the same when there is nothing else.
    private ushort LoadOf(Letter letter, int i)
    {
        var goods = rounds.Rules.Goods;
        ushort[] loads = [.. Enumerable.Range(0, goods.Count).Where(good => letter.Cargo[good] >= 1 && goods[good].PaysWith != 0)
            .OrderByDescending(good => letter.Cargo[good] * goods[good].Worth).Select(good => goods[good].PaysWith)];
        return loads.Length == 0 ? (ushort)0 : loads[i % loads.Length];
    }

    /// <summary>The caravan someone goes with; null for all others.</summary>
    public Letter? JourneyOf(Entities.Entity entity) => GroupOf(entity, out _)?.Caravan.Letter;

    private Group? GroupOf(Entities.Entity entity, out int at)
    {
        foreach (var group in _groups.Values)
            if ((at = Array.IndexOf(group.Members, entity)) >= 0) return group;
        at = -1;
        return null;
    }

    /// <summary>The player hit someone: their home hears of it, and who is knocked out loses their share of the cargo, which is returned.</summary>
    public IReadOnlyList<ItemStack> Hurt(Entities.Entity entity)
    {
        if (GroupOf(entity, out int at) is not { } group) return [];
        var letter = group.Caravan.Letter;
        var home = rounds.Settlements[letter.Home];
        rounds.Dealings.Hurt(home);
        if (!entity.KnockedOut || group.Robbed[at]) return [];
        if (rounds.Dealings.Rob(letter, rounds.Settlements[letter.To], home, 1f / group.Robbed.Count(robbed => !robbed)) is not { } taken) return [];
        group.Robbed[at] = true;
        // The letter is another one now.
        _untilLook = 0;
        var goods = rounds.Rules.Goods;
        return [.. taken.Select((amount, good) => goods[good].PaysWith is not 0 and var item ? new ItemStack(item, (int)(amount / goods[good].Items[item])) : default).Where(stack => !stack.IsEmpty)];
    }

    private static float Distance(Vector3 a, Vector3 b)
    {
        var way = Directions.Way(a, b);
        return new Vector2(way.X, way.Z).Length();
    }
}
