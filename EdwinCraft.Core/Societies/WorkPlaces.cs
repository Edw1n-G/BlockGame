using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Structures;

namespace EdwinCraft.Core.Societies;

/// <summary>Someone who lives in a settlement.</summary>
/// <param name="Job">The number of their job, -1 for none.</param>
/// <param name="Work">Where they do it; null when there is no place to see it.</param>
public sealed record Villager(Settlement Home, int Job, Occupation? Work);

/// <summary>
/// Turns the shares of the ledger into people one sees at work: who lives in a house does one of the jobs, at a place that
/// fits it. Remembers for a while what it found, as it is asked about everyone every second. One thread only.
/// </summary>
/// <param name="buildings">What settlements built, null when nothing shows it.</param>
/// <param name="homeOf">The settlement a place belongs to, null for the wilderness.</param>
/// <param name="treeNear">The foot of a grown tree near a place, null when there is none.</param>
public sealed class WorkPlaces(SocietyRules rules, SettlementBuildings? buildings, Func<Vector3, Settlement?> homeOf, Func<Vector3, Vector3?> treeNear)
{
    /// <summary>Seconds until a change in the ledger is seen.</summary>
    private const double RememberSeconds = 20;
    // How far out of the village those go who work in the wild.
    private const float WayOut = 22;

    private readonly Dictionary<ulong, (double Until, Villager? Who)> _known = [];

    /// <param name="now">Seconds that only go forward.</param>
    public Villager? In(in Residence house, double now)
    {
        if (_known.TryGetValue(house.Seed, out var known) && known.Until > now) return known.Who;
        // Houses that are far away by now.
        if (_known.Count > 500) _known.Clear();
        var who = Find(house);
        // Not all at once.
        _known[house.Seed] = (now + RememberSeconds * (1 + (house.Seed & 7) / 8.0), who);
        return who;
    }

    private Villager? Find(in Residence house)
    {
        if (homeOf(house.Door) is not { } home) return null;
        var ledger = home.Look(rules).Ledger;
        // Whoever has a field of their own is a farmer, whatever the numbers say.
        int job = house.Field != null ? SocietyRules.IndexOf(rules.Jobs, one => one.At == WorkPlace.Fields) : Occupations.JobOf(ledger, house.Seed);
        if (job < 0) return new(home, -1, null);
        return new(home, job, PlaceFor(home, ledger, rules.Jobs[job].At, house) is { } at ? new(at.Place, at.Around, at.LooksAt, Occupations.ToolFor(rules, ledger, job)) : null);
    }

    private (Vector3 Place, int Around, Vector3? LooksAt)? PlaceFor(Settlement home, Ledger ledger, WorkPlace at, Residence house)
    {
        switch (at)
        {
            case WorkPlace.Fields: return Before(home, house, building => rules.Buildings[building.Kind].Field != null) ?? (house.Garden, 2, null);
            // Before their own house when nobody built a workshop yet.
            case WorkPlace.Workshop: return Before(home, house, building => rules.Buildings[building.Kind].Seats > 0) ?? (house.Garden, 1, house.Door);
            case WorkPlace.Site: return ledger.Project < 0 ? null
                : Before(home, house, building => !building.Site.IsComplete || building.Kind == rules.Buildings[ledger.Project].Replaces);
            case WorkPlace.Forest: return treeNear(house.Garden) is { } tree ? (tree, 1, tree) : null;
            default:
                // Away from the middle, everyone a little to another side.
                var way = Directions.Way(new Vector3(home.X, 0, home.Z), house.Garden);
                float turn = MathF.Atan2(way.X, way.Z) + ((house.Seed >> 24 & 0xFF) / 255f - 0.5f);
                return (house.Garden + new Vector3(MathF.Sin(turn), 0, MathF.Cos(turn)) * WayOut, 5, null);
        }
    }

    // Before the nearest building of a kind.
    private (Vector3, int, Vector3?)? Before(Settlement home, Residence house, Func<OwnBuilding, bool> fits)
    {
        var nearest = buildings?.Of(home.Index).Where(fits).MinBy(building => Directions.Way(house.Garden, MiddleOf(building.Site)).LengthSquared());
        if (nearest == null) return null;
        var site = nearest.Site;
        var (x, z) = site.Front(site.Structure.Definition.SizeX / 2, 2);
        return (new Vector3(site.X + x + 0.5f, site.FloorY + 1, site.Z + z + 0.5f), 2, MiddleOf(site));
    }

    private static Vector3 MiddleOf(StructureSite site) => new(site.X + site.SizeX / 2f, site.FloorY + 1, site.Z + site.SizeZ / 2f);
}
