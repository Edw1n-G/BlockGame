using System.Numerics;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Terrain.Caverns;

/// <summary>Tells where a way from the deep comes out on the surface, from the terrain density alone. Thread safe.</summary>
internal sealed class WaySurvey(TerrainGenerator terrain)
{
    private const float Deep = TerrainGenerator.SeaLevel - 40;

    /// <summary>A block as the map counts it, for a place beyond the border of a planet.</summary>
    public int OnMap(float block) => (int)MathF.Floor(terrain.Islands?.Canonical(block) ?? block);

    /// <summary>
    /// Index of the first point in the open, or null when the sea or a gap below comes near the way before it.
    /// On a steep slope the ground may lie up to <paramref name="maxDrop"/> blocks below the last step.
    /// </summary>
    /// <param name="sea">Height of the sea there, higher where the land and its water are lifted.</param>
    public int? Mouth(IReadOnlyList<Vector3> points, int sea, float maxDrop = 0)
    {
        // Most ways never leave the rock, which their middle alone tells.
        if (!Solid(points).Contains(false)) return null;
        const float around = CavernSite.WayRadius + CavernSite.Shell + 1;
        const int perPoint = 7;
        var cells = new List<Vector3>(points.Count * perPoint);
        foreach (var p in points.Where((p, i) => IsChecked(p, i)))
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
        for (int i = 0, c = -perPoint; i < points.Count; i++)
        {
            if (!IsChecked(points[i], i)) continue;
            c += perPoint;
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

        // Deep below there is only rock or the bottom of a sea, and no gap so small that two of three points miss it.
        static bool IsChecked(Vector3 p, int i) => p.Y > Deep || i % 3 == 0;
    }

    // No water stands at a mouth or right beside it, where it would run in.
    private bool IsDry(Vector3 mouth, float ground)
    {
        const float beside = CavernSite.WayRadius + 2;
        bool Is(float x, float z, float above) => above > terrain.WaterAt(OnMap(mouth.X + x), OnMap(mouth.Z + z));
        float bottom = mouth.Y - CavernSite.WayRadius;
        return Is(0, 0, ground) && Is(beside, 0, bottom) && Is(-beside, 0, bottom) && Is(0, beside, bottom) && Is(0, -beside, bottom);
    }

    public bool[] Solid(IReadOnlyList<Vector3> cells) =>
        terrain.SampleSolid(cells.Count, i => (OnMap(cells[i].X), MathF.Floor(cells[i].Y), OnMap(cells[i].Z)));
}
