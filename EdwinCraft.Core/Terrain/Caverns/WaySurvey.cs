using System.Numerics;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Terrain.Caverns;

/// <summary>Tells where a way from the deep comes out on the surface, from the terrain density alone. Thread safe.</summary>
internal sealed class WaySurvey(TerrainGenerator terrain)
{
    /// <summary>A block as the map counts it, for a place beyond the border of a planet.</summary>
    public int OnMap(float block) => (int)MathF.Floor(terrain.Islands?.Canonical(block) ?? block);

    /// <summary>
    /// Index of the first point in the open, or null when the sea or a gap below comes near the way before it.
    /// On a steep slope the ground may lie up to <paramref name="maxDrop"/> blocks below the last step.
    /// </summary>
    public int? Mouth(IReadOnlyList<Vector3> points, float maxDrop = 0)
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
            if (points[i].Y - around <= TerrainGenerator.SeaLevel + 1)
            {
                // Everything around must be rock as long as the sea could run in.
                for (int k = 0; k < perPoint; k++) if (!solid[c + k]) return null;
            }
            // Ground must stay under the feet, but nothing may be above the last step.
            else if (!solid[c + 2])
                return !solid[c] && i > 0 && terrain.GroundAt(OnMap(points[i].X), OnMap(points[i].Z)) is var ground && ground > points[i].Y - maxDrop
                    && ground > terrain.WaterAt(OnMap(points[i].X), OnMap(points[i].Z)) ? i - 1 : null;
            else if (!solid[c] && !solid[c + 1])
                return points[i].Y > terrain.WaterAt(OnMap(points[i].X), OnMap(points[i].Z)) ? i : null;
        }
        return null;
    }

    public bool[] Solid(IReadOnlyList<Vector3> cells) =>
        terrain.SampleSolid(cells.Count, i => (OnMap(cells[i].X), MathF.Floor(cells[i].Y), OnMap(cells[i].Z)));
}
