using System.Collections.Concurrent;
using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Terrain.Caverns;

/// <summary>
/// Where caverns lie: the world is divided into regions of <see cref="RegionSize"/> blocks, and many hold one large
/// room deep in the rock with a way down from the surface. A pure function of the world seed and the terrain density,
/// like the houses, so the server and every client agree without loading anything. Only full-resolution chunks show
/// them: from outside there is nothing to see but the mouth. Thread safe.
/// </summary>
public sealed partial class CavernPlacement
{
    public const int RegionSize = 192;
    /// <summary>Share of regions that look for a place.</summary>
    public const float Chance = 0.85f;
    private const int Attempts = 6, Directions = 8;
    /// <summary>Climb of the way per block of distance: little enough to walk up without jumping.</summary>
    private const float Climb = 0.6f;
    private const float WayStep = 1.5f;
    /// <summary>Highest mouth.</summary>
    private const int MaxMouthY = 72;
    // Built caverns stay in memory while the chunks around them load; they are quick to build again.
    private const int KeptVoxels = 6;

    private readonly TerrainGenerator terrain;
    private readonly IReadOnlyList<Cavern> caverns;
    private readonly ushort stone;
    private readonly Func<ushort, bool> isSolid;
    private readonly ConcurrentDictionary<(int X, int Z), Lazy<CavernSite?>> _regions = new();
    private readonly List<(CavernSite Site, Lazy<CavernVoxels> Voxels)> _built = [];

    public CavernPlacement(TerrainGenerator terrain, IReadOnlyList<Cavern> caverns, ushort stone, Func<ushort, bool> isSolid)
    {
        (this.terrain, this.stone, this.isSolid) = (terrain, stone, isSolid);
        this.caverns = [.. caverns.Where(c => !c.Definition.UnderIslands)];
        var under = caverns.Where(c => c.Definition.UnderIslands).ToArray();
        if (under.Length > 0 && terrain.Islands is { } islands)
            _halls = [.. islands.Middles.Select((island, i) => new Hall(island.X, island.Z, new(() => FindHall(under[i % under.Length], island.X, island.Z, i))))];
    }

    /// <summary>The cavern of a region (<see cref="RegionSize"/> blocks, canonical coordinates), if it has one.</summary>
    public CavernSite? InRegion(int x, int z) => _regions.GetOrAdd((x, z), region => new(() => Find(region.X, region.Z))).Value;

    public static int Region(int block) => (int)MathF.Floor(block / (float)RegionSize);

    /// <summary>Digs the part of a cavern that lies in a full-resolution chunk.</summary>
    public void Place(ChunkCoord coord, ushort[] blocks)
    {
        // A region is a whole number of chunks and a cavern stays inside its region.
        int cx = coord.X * 16, cy = coord.Y * 16, cz = coord.Z * 16;
        if (cy <= MaxMouthY + Planet.PlanetAtlas.MiddleLift + 8 && InRegion(Region(cx), Region(cz)) is { } site) Dig(site, blocks, cx, cy, cz);
        // Dug last, so its walls close what runs into them.
        if (HallAt(ref cx, ref cz) is { } hall)
        {
            Dig(hall, blocks, cx, cy, cz);
            hall.PlaceMarks(blocks, cx, cy, cz);
        }
    }

    private void Dig(CavernSite site, ushort[] blocks, int cx, int cy, int cz)
    {
        if (!site.Meets(cx, cy, cz, cx + 15, cy + 15, cz + 15)) return;
        site.DigWay(blocks, cx, cy, cz, stone, isSolid);
        Voxels(site).Place(blocks, cx, cy, cz, stone, isSolid);
    }

    /// <summary>Whether a plant whose base is at this block (canonical coordinates) would stand in or over a mouth.</summary>
    public bool Blocks(int x, int y, int z, int distance)
    {
        if (y <= MaxMouthY + Planet.PlanetAtlas.MiddleLift + 8 && InRegion(Region(x), Region(z)) is { } site && Blocks(site, x, y, z, distance)) return true;
        return HallAt(ref x, ref z) is { } hall && Blocks(hall, x, y, z, distance);
    }

    private static bool Blocks(CavernSite site, int x, int y, int z, int distance)
    {
        float clear = CavernSite.WayRadius + distance;
        // Only the last steps run so close below the ground that they open it.
        for (int i = site.Way.Length - 1; i >= 0 && site.Way[i].Y > y - CavernSite.WayRadius - 4; i--)
        {
            var p = site.Way[i];
            float dx = p.X - x - 0.5f, dz = p.Z - z - 0.5f;
            if (dx * dx + dz * dz < clear * clear && MathF.Abs(p.Y - y) < CavernSite.WayRadius + 4) return true;
        }
        return false;
    }

    internal CavernVoxels Voxels(CavernSite site)
    {
        Lazy<CavernVoxels> voxels;
        lock (_built)
        {
            int at = _built.FindIndex(b => ReferenceEquals(b.Site, site));
            voxels = at >= 0 ? _built[at].Voxels : new(() => new CavernVoxels(site));
            if (at >= 0) _built.RemoveAt(at);
            else if (_built.Count == KeptVoxels) _built.RemoveAt(0);
            _built.Add((site, voxels));
        }
        return voxels.Value;
    }

    private CavernSite? Find(int regionX, int regionZ)
    {
        int seed = terrain.Settings.Seed;
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            ulong hash = TerrainGenerator.TreeHash(seed ^ 0xCA7E + attempt * 7919, regionX, regionZ);
            if (attempt == 0 && (hash >> 40) / (float)(1 << 24) >= Chance) return null;
            float Roll(int salt) => (TerrainGenerator.TreeHash((int)hash, salt, attempt) >> 40) / (float)(1 << 24);
            // Around the middle of the region, so its rooms stay inside.
            var middle = new Vector3(regionX * RegionSize + 64 + Roll(1) * 64, 0, regionZ * RegionSize + 64 + Roll(2) * 64);
            var biome = terrain.Biomes.At((int)MathF.Floor(middle.X), (int)MathF.Floor(middle.Z));
            if (Pick(biome, Roll(3)) is not { } cavern) continue;
            var d = cavern.Definition;
            middle.Y = d.MinY + Roll(4) * (d.MaxY - d.MinY) + terrain.LiftAt(middle.X, middle.Z);

            var rooms = new CavernRoom[1 + (int)(Roll(5) * 3)];
            rooms[0] = new CavernRoom(middle, new Vector3(15 + Roll(6) * 8, 9 + Roll(7) * 4, 15 + Roll(8) * 8));
            for (int i = 1; i < rooms.Length; i++)
            {
                // Side rooms overlap the main one far enough to open into it.
                var radius = new Vector3(10 + Roll(i * 10) * 6, 7 + Roll(i * 10 + 1) * 3, 10 + Roll(i * 10 + 2) * 6);
                float turn = Roll(i * 10 + 3) * MathF.Tau;
                rooms[i] = new CavernRoom(middle + new Vector3(MathF.Cos(turn) * rooms[0].Radius.X, -1, MathF.Sin(turn) * rooms[0].Radius.Z), radius);
            }
            // One below a rim would be a way to the other side.
            if (rooms.Any(r => terrain.MayBeRim(r.Middle, r.Radius.X + CavernSite.Shell)) || !IsInRock(rooms)) continue;
            int floor = (int)MathF.Round(middle.Y - rooms[0].Radius.Y * 0.45f);
            if (WayDown(rooms, floor, regionX, regionZ, Roll) is { } way) return new CavernSite(cavern, rooms, floor, way, (int)hash) { ClosedBelow = ClosedBelow(middle) };
        }
        return null;
    }

    private int ClosedBelow(Vector3 middle) => TerrainGenerator.SeaLevel + terrain.LiftAt(middle.X, middle.Z);

    private Cavern? Pick(Biome biome, float roll)
    {
        float pick = roll * caverns.Where(c => c.Definition.Biomes.Contains(biome)).Sum(c => c.Definition.Weight);
        foreach (var c in caverns)
            if (c.Definition.Biomes.Contains(biome) && (pick -= c.Definition.Weight) < 0) return c;
        return null;
    }

    // Rock all around the rooms, checked at points on two shells.
    private bool IsInRock(CavernRoom[] rooms)
    {
        var cells = new List<Vector3>();
        foreach (var room in rooms)
        {
            var reach = room.Radius + new Vector3(CavernSite.Shell + 4);
            cells.Add(room.Middle);
            for (int ring = -2; ring <= 2; ring++)
            {
                float up = ring * MathF.PI / 5, across = MathF.Cos(up);
                for (int k = 0; k < 12; k++)
                {
                    var (sin, cos) = MathF.SinCos(k * MathF.Tau / 12);
                    var direction = new Vector3(cos * across, MathF.Sin(up), sin * across);
                    cells.Add(room.Middle + direction * reach * CavernVoxels.Rough);
                    cells.Add(room.Middle + direction * reach * 0.6f);
                }
            }
            cells.Add(room.Middle + new Vector3(0, reach.Y * CavernVoxels.Rough, 0));
        }
        return !Solid(cells).Contains(false);
    }

    /// <summary>
    /// A winding way from the edge of the main room up to the first open ground above the sea. Null when every direction
    /// runs into water, out of the region or into a house.
    /// </summary>
    private Vector3[]? WayDown(CavernRoom[] rooms, int floor, int regionX, int regionZ, Func<int, float> roll)
    {
        var room = rooms[0];
        float first = roll(100) * MathF.Tau, highest = MaxMouthY + terrain.LiftAt(room.Middle.X, room.Middle.Z);
        for (int k = 0; k < Directions; k++)
        {
            float heading = first + k * MathF.Tau / Directions, bend = (roll(101 + k) - 0.5f) * 0.05f;
            var points = new List<Vector3>();
            var (sin, cos) = MathF.SinCos(heading);
            var p = new Vector3(room.Middle.X + cos * room.Radius.X * 0.8f, floor + CavernSite.WayRadius + 1, room.Middle.Z + sin * room.Radius.Z * 0.8f);
            bool outside = false; // It climbs only behind the last wall, so there is always a floor under it.
            while (p.Y < highest && IsInRegion(p, regionX, regionZ))
            {
                points.Add(p);
                p += new Vector3(MathF.Cos(heading) * WayStep, outside ? Climb * WayStep : 0, MathF.Sin(heading) * WayStep);
                heading += bend * WayStep;
                outside = outside || !IsInside(rooms, p);
            }
            if (Mouth(points, ClosedBelow(room.Middle)) is not { } end) continue;
            var way = points.Take(end + 1).ToArray();
            if (way.Any(w => terrain.MayBeRim(w, CavernSite.WayRadius + CavernSite.Shell))) continue;
            if (terrain.Structures is { } houses && way.Any(w => w.Y > ClosedBelow(room.Middle) && houses.Blocks((int)MathF.Floor(w.X), (int)MathF.Floor(w.Y), (int)MathF.Floor(w.Z), 6))) continue;
            return way;
        }
        return null;
    }

    private static bool IsInside(CavernRoom[] rooms, Vector3 p)
    {
        foreach (var room in rooms) if (room.Distance(p) < CavernVoxels.Rough + 0.1f) return true;
        return false;
    }

    private bool IsInRegion(Vector3 p, int regionX, int regionZ)
    {
        const int margin = 8;
        float x = p.X - regionX * RegionSize, z = p.Z - regionZ * RegionSize;
        return x is >= margin and < RegionSize - margin && z is >= margin and < RegionSize - margin
            && terrain.IsOnMap((int)MathF.Floor(p.X), (int)MathF.Floor(p.Z));
    }

    // Index of the first point in the open, or null when the sea or a gap below comes near the way before it.
    // On a steep slope the ground may lie up to maxDrop blocks below the last step.
    private int? Mouth(List<Vector3> points, int sea, float maxDrop = 0)
    {
        // Most ways never leave the rock, which their middle alone tells.
        if (!Solid(points).Contains(false)) return null;
        const float around = CavernSite.WayRadius + CavernSite.Shell + 1;
        const int perPoint = 7;
        var cells = new List<Vector3>(points.Count * perPoint);
        foreach (var p in points)
        {
            cells.Add(p);
            cells.Add(p + new Vector3(0, around, 0));
            cells.Add(p - new Vector3(0, around, 0));
            cells.Add(p + new Vector3(around, 0, 0));
            cells.Add(p - new Vector3(around, 0, 0));
            cells.Add(p + new Vector3(0, 0, around));
            cells.Add(p - new Vector3(0, 0, around));
        }
        var solid = Solid(cells);
        for (int i = 0; i < points.Count; i++)
        {
            int c = i * perPoint;
            if (points[i].Y - around <= sea + 1)
            {
                // Everything around must be rock as long as the sea could run in.
                for (int k = 0; k < perPoint; k++) if (!solid[c + k]) return null;
            }
            // Ground must stay under the feet, but nothing may be above the last step.
            else if (!solid[c + 2])
                return !solid[c] && i > 0 && terrain.GroundAt(OnMap(points[i].X), OnMap(points[i].Z)) is var ground && ground > points[i].Y - maxDrop
                    && IsDry(points[i], ground) ? i - 1 : null;
            else if (!solid[c] && !solid[c + 1])
                return IsDry(points[i], points[i].Y) ? i : null;
        }
        return null;
    }

    // No water stands at a mouth or right beside it, where it would run in.
    private bool IsDry(Vector3 mouth, float ground)
    {
        const float beside = CavernSite.WayRadius + 2;
        bool Is(float x, float z, float above) => above > terrain.WaterAt(OnMap(mouth.X + x), OnMap(mouth.Z + z));
        float bottom = mouth.Y - CavernSite.WayRadius;
        return Is(0, 0, ground) && Is(beside, 0, bottom) && Is(-beside, 0, bottom) && Is(0, beside, bottom) && Is(0, -beside, bottom);
    }

    private bool[] Solid(List<Vector3> cells) =>
        terrain.SampleSolid(cells.Count, i => (OnMap(cells[i].X), MathF.Floor(cells[i].Y), OnMap(cells[i].Z)));
}
