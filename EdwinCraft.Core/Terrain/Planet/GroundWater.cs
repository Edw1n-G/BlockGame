namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>What plants find in the ground: the rain, and much more of it beside rivers and lakes.</summary>
internal static class GroundWater
{
    /// <summary>Water beside a river counts as this much rain; 1 is the mean rain over all land.</summary>
    public const float AtTheBank = 1.2f;
    // How far it seeps, in blocks, and how much of that a block uphill costs.
    private const float LakeReach = 260, MostReach = 320, ReachPerDoubling = 40, SmallestStream = 8, FadeWithin = 160, PerBlockUp = 5;

    public static float[] Calculate(PlanetSurface surface, float[] rain)
    {
        var grid = surface.Grid;
        var reach = new float[grid.Count];
        grid.ForEach(p =>
        {
            if (surface.Sea[p]) return;
            if (surface.Discharge[p] > SmallestStream) reach[p] = MathF.Min(MostReach, ReachPerDoubling * MathF.Log2(surface.Discharge[p] / SmallestStream));
            if (surface.IsLake(p)) reach[p] = MathF.Max(reach[p], LakeReach);
        });
        // Each round carries it one point further.
        var spare = new float[grid.Count];
        for (int left = (int)(MostReach / grid.Spacing); left > 0; left--)
        {
            float[] from = reach, to = spare;
            grid.ForEach(p =>
            {
                float most = from[p];
                if (!surface.Sea[p])
                    for (int d = 0; d < 8; d++)
                    {
                        int next = grid.Next(p, d);
                        float arriving = from[next] - grid.Step(d);
                        if (arriving > most) most = MathF.Max(most, arriving - PerBlockUp * MathF.Max(0, surface.Height[p] - surface.Level[next]));
                    }
                to[p] = most;
            });
            (reach, spare) = (to, from);
        }
        var moisture = spare;
        grid.ForEach(p => moisture[p] = rain[p] + (surface.Sea[p] ? 0 : AtTheBank * MathF.Min(1, reach[p] / FadeWithin)));
        return moisture;
    }
}
