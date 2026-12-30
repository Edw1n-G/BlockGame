using System.Numerics;

namespace EdwinCraft.Core.Characters;

/// <summary>Where a resident is by day.</summary>
public enum Pastime { AtHome, Visiting, AtTheSquare, InTheField, AtWork }

/// <summary>A place in a circle of people who stand together and talk.</summary>
/// <param name="Slot">Which of the <see cref="VillageLife.Slots"/> places in the circle.</param>
public readonly record struct Meeting(Vector3 Centre, int Slot, Vector3 Spot);

/// <summary>
/// The day of people who live in a village: in the morning some work and others visit a neighbour, in the afternoon everyone meets
/// at the square, and in between they are in front of their own house. This only says who stands where and who talks;
/// <see cref="Npc"/> finds the way. Nothing is saved: the plan follows from the time of day and the house.
/// </summary>
public sealed class VillageLife
{
    /// <summary>Most people in one circle, and how far they stand from its middle.</summary>
    public const int Slots = 6;
    public const float CircleRadius = 1.3f;
    /// <summary>When neighbours are visited and when everyone is at the square, as times of day (see <see cref="Common.DayCycle"/>).</summary>
    public const float VisitFrom = 0.36f, VisitTo = 0.47f, SquareFrom = 0.56f, SquareTo = 0.72f;
    /// <summary>When those with a field work on it.</summary>
    public const float FieldFrom = 0.31f, FieldTo = 0.48f;
    /// <summary>Until when those work who have something else to do.</summary>
    public const float WorkTo = 0.54f;
    /// <summary>Each person is up to this much earlier or later than the others.</summary>
    private const float Unpunctual = 0.012f;
    /// <summary>How long one person talks before it is someone's turn again.</summary>
    private const float TurnSeconds = 2.5f;
    // The circle stands beside the well, not on it.
    private const float BesideSquare = 4.5f;
    private const float ReplanSeconds = 1f;

    // Two people face each other, a third joins at the side.
    private static readonly int[] SlotOrder = [0, 3, 1, 4, 2, 5];

    private readonly Func<int, int, int, int, Vector3?> _groundAt;
    private readonly Random _random;
    private float _untilPlan, _untilTurn;

    /// <param name="groundAt">Feet of someone on the first ground of a column (x, z), searched from a height down for a number of blocks; null without a free place.</param>
    public VillageLife(Func<int, int, int, int, Vector3?> groundAt, Random random) => (_groundAt, _random) = (groundAt, random);

    /// <summary>What people with a field do there; without it they stay at home.</summary>
    public FieldWork? Fields { get; set; }

    /// <summary>What someone does in the morning; null for nothing. Asked again and again, as it may change.</summary>
    public Func<Residence, Occupation?>? OccupationOf { get; set; }

    /// <summary>What someone does at a time of day. About half of all people are visitors, the others are at home then; those with a field or another occupation work.</summary>
    public static Pastime PastimeAt(float time, ulong seed, bool hasField = false, bool works = false)
    {
        time += ((seed >> 40 & 0xFF) / 255f * 2 - 1) * Unpunctual;
        if (time is >= SquareFrom and < SquareTo) return Pastime.AtTheSquare;
        if (hasField) return time is >= FieldFrom and < FieldTo ? Pastime.InTheField : Pastime.AtHome;
        if (works) return time is >= FieldFrom and < WorkTo ? Pastime.AtWork : Pastime.AtHome;
        return IsVisitor(seed) && time is >= VisitFrom and < VisitTo ? Pastime.Visiting : Pastime.AtHome;
    }

    private static bool IsVisitor(ulong seed) => (seed >> 39 & 1) != 0;

    private static Pastime PastimeOf(Npc npc, float time) => PastimeAt(time, npc.House!.Value.Seed, npc.House.Value.Field != null, npc.Occupation != null);

    /// <summary>Sends the residents among <paramref name="npcs"/> to their meetings and back.</summary>
    public void Update(float seconds, IReadOnlyList<Npc> npcs, float timeOfDay)
    {
        _untilPlan -= seconds;
        _untilTurn -= seconds;
        if (_untilPlan <= 0)
        {
            _untilPlan = ReplanSeconds;
            SendToWork(npcs, timeOfDay);
            foreach (var village in npcs.Where(n => n.House?.Square != null).GroupBy(n => n.House!.Value.Square!.Value)) Plan(village.Key, [.. village], timeOfDay);
        }
        if (_untilTurn > 0) return;
        _untilTurn = TurnSeconds;
        foreach (var npc in npcs) npc.Talks = false;
        foreach (var circle in npcs.Where(n => n.IsMeeting).GroupBy(n => n.Meeting!.Value.Centre))
        {
            var people = circle.ToList();
            if (people.Count > 1) people[_random.Next(people.Count)].Talks = true;
        }
    }

    private void SendToWork(IReadOnlyList<Npc> npcs, float time)
    {
        foreach (var npc in npcs)
        {
            if (npc.House is not { } house) continue;
            npc.Occupation = OccupationOf?.Invoke(house);
            var pastime = PastimeOf(npc, time);
            if (npc.WorkDone && house.Field != null && npc.Task is { } done) Fields?.Reap(done.X, done.Y, done.Z);
            if (npc.SeeksShelter || npc.Indoors || pastime is not (Pastime.InTheField or Pastime.AtWork)) npc.StopWork();
            else if (!npc.CannotWork && (npc.Task == null || npc.WorkDone))
                npc.Task = pastime == Pastime.AtWork ? NextTask(npc, npc.Occupation!.Value, npcs) : Fields == null ? null : NextTask(npc, house.Field!.Value, npcs);
        }
    }

    // A free spot near the place, another one each time.
    private WorkTask? NextTask(Npc npc, in Occupation work, IReadOnlyList<Npc> npcs)
    {
        const int tries = 8, climb = 6;
        for (int i = 0; i < tries; i++)
        {
            int x = (int)MathF.Floor(work.Place.X) + _random.Next(-work.Around, work.Around + 1), z = (int)MathF.Floor(work.Place.Z) + _random.Next(-work.Around, work.Around + 1);
            if (_groundAt(x, z, (int)MathF.Floor(work.Place.Y) + climb, 2 * climb) is not { } spot) continue;
            if (npcs.Any(n => n != npc && n.Task is { } other && Vector3.Distance(other.Spot, spot) < 1.2f)) continue;
            float turn = (float)_random.NextDouble() * MathF.Tau;
            var target = work.LooksAt ?? spot + new Vector3(MathF.Sin(turn), 0, MathF.Cos(turn));
            return new WorkTask(spot, (int)MathF.Floor(target.X), (int)MathF.Floor(target.Y), (int)MathF.Floor(target.Z), Npc.LongWorkSeconds, work.Tool);
        }
        return null;
    }

    // The nearest ripe plant nobody else is at; without one any plant, to look after it.
    private WorkTask? NextTask(Npc npc, in VillageField field, IReadOnlyList<Npc> npcs)
    {
        var plants = new List<(int X, int Z)>();
        for (int x = field.MinX; x <= field.MaxX; x++)
            for (int z = field.MinZ; z <= field.MaxZ; z++)
                if (Fields!.IsPlant(x, field.Y, z) && !npcs.Any(n => n.Task is { } t && t.X == x && t.Z == z)) plants.Add((x, z));
        if (plants.Count == 0) return null;
        int y = field.Y;
        ushort tool = npc.Occupation?.Tool ?? 0;
        var feet = npc.Body.Position;
        float Distance((int X, int Z) p) => new Vector2(p.X + 0.5f - feet.X, p.Z + 0.5f - feet.Z).LengthSquared();
        var ripe = plants.Where(p => Fields!.IsRipe(p.X, y, p.Z)).ToList();
        foreach (var plant in ripe.Count > 0 ? ripe.OrderBy(Distance) : plants.OrderBy(_ => _random.Next()))
        {
            // From the side it comes from, else from any other.
            var spot = new (int X, int Z)[] { (1, 0), (-1, 0), (0, 1), (0, -1) }.Select(side => (X: plant.X + side.X, Z: plant.Z + side.Z)).OrderBy(Distance)
                .Select(at => _groundAt(at.X, at.Z, y, 2)).FirstOrDefault(ground => ground is { } g && MathF.Abs(g.Y - y) < 0.1f);
            if (spot is { } stand) return new WorkTask(stand, plant.X, y, plant.Z, Npc.WorkSeconds, tool);
        }
        return null;
    }

    private void Plan(Vector3 square, List<Npc> people, float time)
    {
        var free = people.Where(n => !n.SeeksShelter && !n.Indoors && !n.KnockedOut).ToList();
        var atSquare = free.Where(n => PastimeOf(n, time) == Pastime.AtTheSquare).ToList();
        var hosts = free.Where(n => !IsVisitor(n.House!.Value.Seed) && n.House.Value.Field == null && n.Occupation == null && !atSquare.Contains(n)).ToList();
        // Always the same neighbour, the nearest one: with few people around, visitors may share a host or find none.
        var visits = free.Where(n => hosts.Count > 0 && PastimeOf(n, time) == Pastime.Visiting)
            .GroupBy(n => hosts.MinBy(h => Vector3.DistanceSquared(h.House!.Value.Garden, n.House!.Value.Garden))!).ToList();

        var busy = new HashSet<Npc>();
        Gather(atSquare, square, BesideSquare, busy);
        foreach (var visit in visits) Gather([visit.Key, .. visit], visit.Key.House!.Value.Garden, 0, busy);
        foreach (var npc in people)
            if (!busy.Contains(npc)) npc.Meeting = null;
    }

    private void Gather(List<Npc> people, Vector3 place, float beside, HashSet<Npc> busy)
    {
        // Those who already stand together stay where they are.
        bool Fits(Meeting m) => new Vector2(m.Centre.X - place.X, m.Centre.Z - place.Z).Length() <= beside + 0.1f;
        Vector3? centre = people.Select(n => n.Meeting).FirstOrDefault(m => m is { } known && Fits(known))?.Centre ?? FindCentre(place, beside);
        if (centre is not { } middle) return;
        var taken = people.Where(n => n.Meeting?.Centre == middle).Select(n => n.Meeting!.Value.Slot).ToHashSet();
        foreach (var npc in people)
        {
            if (npc.Meeting?.Centre != middle)
            {
                if (SlotOrder.Where(s => !taken.Contains(s)).Cast<int?>().FirstOrDefault() is not { } slot || SpotAt(middle, slot) is not { } spot) continue;
                taken.Add(slot);
                npc.Meeting = new Meeting(middle, slot, spot);
            }
            busy.Add(npc);
        }
    }

    // A place for the whole circle on level ground; null when there is none (or it is not loaded yet).
    private Vector3? FindCentre(Vector3 place, float beside)
    {
        for (int turn = 0; turn < (beside > 0 ? 8 : 1); turn++)
        {
            var centre = place + new Vector3(MathF.Sin(turn * MathF.Tau / 8), 0, MathF.Cos(turn * MathF.Tau / 8)) * beside;
            if (Ground(centre) is not { } ground) continue;
            centre.Y = ground.Y;
            if (Enumerable.Range(0, Slots).All(slot => SpotAt(centre, slot) != null)) return centre;
        }
        return null;
    }

    private Vector3? SpotAt(Vector3 centre, int slot)
    {
        float angle = slot * MathF.Tau / Slots;
        var spot = centre + new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle)) * CircleRadius;
        return Ground(spot) is { } ground && MathF.Abs(ground.Y - centre.Y) <= 1 ? spot with { Y = ground.Y } : null;
    }

    private Vector3? Ground(Vector3 place) => _groundAt((int)MathF.Floor(place.X), (int)MathF.Floor(place.Z), (int)MathF.Floor(place.Y) + 2, 6);
}
