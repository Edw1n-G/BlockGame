using System.Numerics;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Terrain.Caverns;

/// <summary>One of the rounded rooms that make up a cavern.</summary>
public readonly record struct CavernRoom(Vector3 Middle, Vector3 Radius)
{
    /// <summary>Distance from the middle as a share of the radius: 1 at the average wall.</summary>
    public float Distance(Vector3 p) => ((p - Middle) / Radius).Length();
}

/// <summary>A cavern at its place: its rooms and the way from its floor to the surface.</summary>
/// <param name="FloorY">Average height of the floor.</param>
/// <param name="Way">Middle of the way down, from the cavern to its mouth in the open.</param>
public sealed record CavernSite(Cavern Cavern, CavernRoom[] Rooms, int FloorY, Vector3[] Way, int Seed)
{
    /// <summary>Radius of the way down.</summary>
    public const float WayRadius = 2.4f;
    /// <summary>How much rock stays between a cavern and the flooded tunnels around it.</summary>
    public const int Shell = 2;
    /// <summary>Steps between two lights on the way down.</summary>
    private const int LightEvery = 9;

    /// <summary>Crystals on the ground around the mouth, so it is found: the lowest block of each and its height.</summary>
    public IReadOnlyList<(int X, int Y, int Z, int Height)> Marks { get; init; } = [];

    /// <summary>Below this height it is closed against tunnels from the side: the level of the sea, higher where the land and its water are lifted.</summary>
    public int ClosedBelow { get; init; } = TerrainGenerator.SeaLevel;

    /// <summary>Middle of the opening on the surface.</summary>
    public Vector3 Mouth => Way[^1];

    /// <summary>Box around everything the cavern may change, last blocks included.</summary>
    public (int X, int Y, int Z) Min { get; } = Corner(Rooms, Way, -1);
    public (int X, int Y, int Z) Max { get; } = Corner(Rooms, Way, 1);

    // A room's wall is uneven by up to CavernVoxels.Rough of its radius.
    internal static float Reach(float radius) => radius * CavernVoxels.Rough + Shell + 1;

    private static (int, int, int) Corner(CavernRoom[] rooms, Vector3[] way, int side)
    {
        Vector3 corner = rooms[0].Middle;
        void Take(Vector3 p) => corner = side < 0 ? Vector3.Min(corner, p) : Vector3.Max(corner, p);
        foreach (var room in rooms) Take(room.Middle + side * new Vector3(Reach(room.Radius.X), Reach(room.Radius.Y), Reach(room.Radius.Z)));
        foreach (var p in way) Take(p + new Vector3(side * (WayRadius + Shell + 1)));
        return ((int)MathF.Floor(corner.X), (int)MathF.Floor(corner.Y), (int)MathF.Floor(corner.Z));
    }

    public bool Meets(int minX, int minY, int minZ, int maxX, int maxY, int maxZ) =>
        minX <= Max.X && maxX >= Min.X && minY <= Max.Y && maxY >= Min.Y && minZ <= Max.Z && maxZ >= Min.Z;

    /// <summary>Sets the part of the crystals around the mouth that lies in the chunk at (cx, cy, cz).</summary>
    internal void PlaceMarks(ushort[] blocks, int cx, int cy, int cz)
    {
        if (Cavern.Mark == 0) return;
        foreach (var mark in Marks)
            for (int side = 0; side < 5; side++)
            {
                int x = mark.X + (side == 1 ? 1 : side == 2 ? -1 : 0) - cx, z = mark.Z + (side == 3 ? 1 : side == 4 ? -1 : 0) - cz;
                if ((x | z) is < 0 or > 15) continue;
                // The middle shard is the tallest, and all have a root in the ground.
                int height = side == 0 ? mark.Height : (mark.Height - 1) * side / 6;
                for (int y = Math.Max(0, mark.Y - 2 - cy); y < Math.Min(16, mark.Y + height - cy); y++) blocks[ChunkData.ToIndex(x, y, z)] = Cavern.Mark;
            }
    }

    /// <summary>Digs the part of the way that lies in the chunk at (cx, cy, cz).</summary>
    internal void DigWay(ushort[] blocks, int cx, int cy, int cz, ushort stone, Func<ushort, bool> isSolid)
    {
        // First the rock around it, so no flooded tunnel runs into it, then the way itself.
        foreach (var p in Way)
            Around(p, WayRadius + Shell, cx, cy, cz, (i, y, _) =>
            {
                // Tunnels above the sea may join it from the sides, but not take the ground away.
                if ((y < ClosedBelow || y + 1 < p.Y - 1) && !isSolid(blocks[i])) blocks[i] = stone;
            });
        if (Cavern.Light != 0)
            for (int k = LightEvery; k < Way.Length - 1; k += LightEvery)
            {
                // In the wall at eye height, left and right in turn.
                var ahead = Vector3.Normalize(new Vector3(Way[k + 1].X - Way[k].X, 0, Way[k + 1].Z - Way[k].Z));
                var side = new Vector3(-ahead.Z, 0, ahead.X) * (k / LightEvery % 2 == 0 ? 1 : -1);
                var at = Way[k] + side * (WayRadius + 0.6f);
                int x = (int)MathF.Floor(at.X) - cx, y = (int)MathF.Floor(at.Y) - cy, z = (int)MathF.Floor(at.Z) - cz;
                // Not where the way takes the ground from under it.
                var below = new Vector3(MathF.Floor(at.X) + 0.5f, MathF.Floor(at.Y) - 0.5f, MathF.Floor(at.Z) + 0.5f);
                if (Way.Any(p => Vector3.DistanceSquared(p, below) <= WayRadius * WayRadius)) continue;
                if ((x | y | z) is >= 0 and < 16 && isSolid(blocks[ChunkData.ToIndex(x, y, z)])) blocks[ChunkData.ToIndex(x, y, z)] = Cavern.Light;
            }
        foreach (var p in Way) Around(p, WayRadius, cx, cy, cz, (i, _, _) => blocks[i] = 0);
    }

    private static void Around(Vector3 p, float radius, int cx, int cy, int cz, Action<int, int, float> cell)
    {
        int x1 = Math.Min(cx + 15, (int)MathF.Floor(p.X + radius)), y1 = Math.Min(cy + 15, (int)MathF.Floor(p.Y + radius)), z1 = Math.Min(cz + 15, (int)MathF.Floor(p.Z + radius));
        for (int x = Math.Max(cx, (int)MathF.Floor(p.X - radius)); x <= x1; x++)
        for (int y = Math.Max(cy, (int)MathF.Floor(p.Y - radius)); y <= y1; y++)
        for (int z = Math.Max(cz, (int)MathF.Floor(p.Z - radius)); z <= z1; z++)
        {
            float d = Vector3.DistanceSquared(p, new Vector3(x + 0.5f, y + 0.5f, z + 0.5f));
            if (d <= radius * radius) cell(ChunkData.ToIndex(x - cx, y - cy, z - cz), y, d);
        }
    }
}
