using System.Numerics;

namespace EdwinCraft.Core.Terrain.Caverns;

/// <summary>
/// The halls deep under the floating islands of a planet: the same crystal that holds up the islands grows there, so who
/// sees an island knows what lies below it. A way winds around the hall up to the ground, where crystals stand around its mouth.
/// </summary>
public sealed partial class CavernPlacement
{
    /// <summary>Distance of the way from the middle of a hall: just outside its walls, and so much farther where the ground above asks for it.</summary>
    private const float Winding = 52, Wider = 6;
    private const int Widths = 4;
    /// <summary>No part of a hall is farther from its middle.</summary>
    private const int HallReach = 92;

    private readonly record struct Hall(float X, float Z, Lazy<CavernSite?> Site);

    private readonly Hall[] _halls = [];

    /// <summary>The halls under the floating islands; those left out found no way down.</summary>
    public IEnumerable<CavernSite> Halls => _halls.Select(h => h.Site.Value).OfType<CavernSite>();

    private int OnMap(float block) => (int)MathF.Floor(terrain.Islands?.Canonical(block) ?? block);

    // The hall near a column, and the column as the hall counts it: one at the seam of the map reaches over it.
    private CavernSite? HallAt(ref int x, ref int z)
    {
        foreach (var hall in _halls)
        {
            float dx = terrain.Islands!.Short(x - hall.X), dz = terrain.Islands.Short(z - hall.Z);
            if (MathF.Abs(dx) > HallReach + 16 || MathF.Abs(dz) > HallReach + 16) continue;
            (x, z) = ((int)MathF.Round(hall.X + dx), (int)MathF.Round(hall.Z + dz));
            return hall.Site.Value;
        }
        return null;
    }

    private CavernSite? FindHall(Cavern cavern, float x, float z, int number)
    {
        int seed = (int)Generation.TerrainGenerator.TreeHash(terrain.Settings.Seed ^ 0x4A11, number, 0);
        float Roll(int salt) => (Generation.TerrainGenerator.TreeHash(seed, salt, 0) >> 40) / (float)(1 << 24);
        var d = cavern.Definition;
        var middle = new Vector3(x, d.MinY + Roll(1) * (d.MaxY - d.MinY) + terrain.LiftAt(x, z), z);
        for (int k = 0; k < 2 * Directions * Widths; k++)
        {
            // Every try leaves the hall on another side, half of them turning the other way.
            float heading = Roll(2) * MathF.Tau + (k + k / (2 * Directions) / (float)Widths) * MathF.Tau / Directions, turn = k / Directions % 2 == 0 ? 1 : -1;
            var rooms = new CavernRoom[3];
            rooms[0] = new CavernRoom(middle, new Vector3(34 + Roll(3) * 5, 17 + Roll(4) * 4, 34 + Roll(5) * 5));
            for (int i = 1; i < rooms.Length; i++)
            {
                // Behind the way, which has climbed above them when it comes around.
                var radius = new Vector3(16 + Roll(i * 10) * 6, 10 + Roll(i * 10 + 1) * 4, 16 + Roll(i * 10 + 2) * 6);
                var (sin, cos) = MathF.SinCos(heading + turn * (MathF.PI + (i == 1 ? -0.7f : 0.7f)));
                rooms[i] = new CavernRoom(middle + new Vector3(cos * rooms[0].Radius.X, -2, sin * rooms[0].Radius.Z), radius);
            }
            int floor = (int)MathF.Round(middle.Y - rooms[0].Radius.Y * 0.45f);
            var points = Wind(rooms[0], floor, heading, turn, Winding + k / (2 * Directions) * Wider);
            if (Mouth(points, ClosedBelow(middle), maxDrop: 9) is not { } end) continue;
            var way = points.Take(end + 1).ToArray();
            // Deep below a house or road it is in nobody's way.
            if (terrain.Structures is { } houses && way.Any(w => w.Y > terrain.GroundAt(OnMap(w.X), OnMap(w.Z)) - 12 && houses.Blocks(OnMap(w.X), (int)MathF.Floor(w.Y), OnMap(w.Z), 6))) continue;
            return new CavernSite(cavern, rooms, floor, way, seed) { Marks = Marks(way, Roll), ClosedBelow = ClosedBelow(middle) };
        }
        return null;
    }

    // Level out of the hall, then around it and up.
    private List<Vector3> Wind(CavernRoom room, int floor, float heading, float turn, float distance)
    {
        var points = new List<Vector3>();
        float away = room.Radius.X * 0.8f, y = floor + CavernSite.WayRadius + 1, highest = Planet.PlanetGround.Ceiling;
        while (y < highest)
        {
            var (sin, cos) = MathF.SinCos(heading);
            points.Add(new Vector3(room.Middle.X + cos * away, y, room.Middle.Z + sin * away));
            if (away < distance) away += WayStep;
            else
            {
                heading += turn * WayStep / away;
                y += Climb * WayStep;
            }
        }
        return points;
    }

    private List<(int, int, int, int)> Marks(Vector3[] way, Func<int, float> roll)
    {
        var marks = new List<(int, int, int, int)>();
        var mouth = way[^1];
        for (int i = 0; i < 9; i++)
        {
            var (sin, cos) = MathF.SinCos((i + roll(200 + i)) * MathF.Tau / 9);
            float away = CavernSite.WayRadius + 3 + 4 * roll(220 + i);
            int x = (int)MathF.Floor(mouth.X + cos * away), z = (int)MathF.Floor(mouth.Z + sin * away);
            int ground = terrain.GroundAt(OnMap(x), OnMap(z));
            // Not in the open way, which goes on in front of the mouth, nor on or under a cliff beside it.
            if (MathF.Abs(ground - mouth.Y) > 7 || ground <= terrain.WaterAt(OnMap(x), OnMap(z))) continue;
            if (way.Any(p => MathF.Abs(p.Y - ground) < 6 && Vector2.Distance(new(p.X, p.Z), new(x + 0.5f, z + 0.5f)) < CavernSite.WayRadius + 1.6f)) continue;
            marks.Add((x, ground + 1, z, 2 + (int)(roll(240 + i) * 5)));
        }
        return marks;
    }
}
