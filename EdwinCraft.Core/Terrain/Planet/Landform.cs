namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// Where the sea is and where the ground rises: noise for the coasts, one large basin that keeps the ocean together, and
/// plates that push up mountains where they meet.
/// </summary>
internal sealed class Landform
{
    /// <summary>The part of the planet under the sea: enough for an ocean, the rest is for playing.</summary>
    public const float SeaShare = 0.25f;
    /// <summary>The deepest sea floor.</summary>
    public const float SeaFloor = -140;

    // The basin: how strongly it pulls the ground down, and its size as a part of the planet.
    private const float BasinStrength = 0.45f, BasinWidth = 0.17f, BasinHeight = 0.13f;
    private const int Plates = 11;
    /// <summary>Half the width of the mountains along a border between plates, as a part of the planet.</summary>
    private const float RangeWidth = 0.03f;

    private readonly int _seed;
    private readonly (float U, float V, float MoveU, float MoveV)[] _plates;
    private readonly float _basinU, _basinV;

    public Landform(int seed)
    {
        _seed = seed;
        _plates = new (float, float, float, float)[Plates];
        for (int i = 0; i < Plates; i++)
        {
            var (sin, cos) = MathF.SinCos(PlanetNoise.Random(i, 3, seed + 7) * MathF.Tau);
            _plates[i] = (PlanetNoise.Random(i, 1, seed + 7), PlanetNoise.Random(i, 2, seed + 7), cos, sin);
        }
        // Halfway between the equator and the cold belt, on either side, so that the ocean has no ice over its middle.
        _basinU = PlanetNoise.Random(1, 1, seed + 50);
        _basinV = 0.5f + (PlanetNoise.Random(1, 2, seed + 50) < 0.5f ? -0.24f : 0.24f);
    }

    /// <summary>Height above the coast in an own measure, for every point: below 0 is sea.</summary>
    public float[] AboveCoast(PlanetGrid grid)
    {
        var above = new float[grid.Count];
        grid.ForEach(p => above[p] = Raw(grid.Column(p) / (float)grid.Size, grid.Row(p) / (float)grid.Size));
        var sorted = (float[])above.Clone();
        Array.Sort(sorted);
        float coast = sorted[(int)(sorted.Length * SeaShare)];
        for (int p = 0; p < above.Length; p++) above[p] -= coast;
        return above;
    }

    private float Raw(float u, float v)
    {
        // Bending the place where the noise is read makes bays and headlands instead of round blobs.
        float bentU = u + 0.055f * PlanetNoise.Fractal(u, v, 4, 3, _seed + 100), bentV = v + 0.055f * PlanetNoise.Fractal(u, v, 4, 3, _seed + 200);
        float fromU = Short(bentU - _basinU), fromV = Short(bentV - _basinV);
        float basin = MathF.Exp(-(fromU * fromU / (BasinWidth * BasinWidth) + fromV * fromV / (BasinHeight * BasinHeight)));
        return PlanetNoise.Fractal(bentU, bentV, 3, 6, _seed + 1, 0.52f) - BasinStrength * basin;
    }

    public static float SeaDepth(float above) => Math.Clamp(above * 420, SeaFloor, -PlanetBuilder.LowestLand);

    /// <summary>How fast each point of the land rises, and how far it is from the next border between plates (as a part of the planet).</summary>
    public (float[] Uplift, float[] Border) Rise(PlanetGrid grid, float[] aboveCoast)
    {
        var uplift = new float[grid.Count];
        var border = new float[grid.Count];
        grid.ForEach(p =>
        {
            float u = grid.Column(p) / (float)grid.Size, v = grid.Row(p) / (float)grid.Size;
            var (distance, push) = PlateBorder(u, v);
            float inland = Math.Clamp(aboveCoast[p] / 0.1f, 0, 1);
            float hills = 0.1f + 0.2f * MathF.Max(0, PlanetNoise.Fractal(u, v, 7, 3, _seed + 300) + 0.15f);
            float range = MathF.Exp(-distance * distance / (RangeWidth * RangeWidth)) * MathF.Max(0, push);
            uplift[p] = inland * (hills + 1.5f * range) + 0.01f;
            border[p] = distance;
        });
        return (uplift, border);
    }

    // The distance to the nearest border and how hard the two plates push against each other there.
    private (float Distance, float Push) PlateBorder(float u, float v)
    {
        float bentU = u + 0.05f * PlanetNoise.Fractal(u, v, 5, 4, _seed + 400), bentV = v + 0.05f * PlanetNoise.Fractal(u, v, 5, 4, _seed + 500);
        (float Square, int Plate, float U, float V) first = (float.MaxValue, 0, 0, 0), second = first;
        for (int i = 0; i < Plates; i++)
        {
            float du = Short(_plates[i].U - bentU), dv = Short(_plates[i].V - bentV);
            var here = (du * du + dv * dv, i, du, dv);
            if (here.Item1 < first.Square) (first, second) = (here, first);
            else if (here.Item1 < second.Square) second = here;
        }
        float normalU = second.U - first.U, normalV = second.V - first.V, apart = MathF.Sqrt(normalU * normalU + normalV * normalV) + 1e-6f;
        var (a, b) = (_plates[first.Plate], _plates[second.Plate]);
        float closing = ((a.MoveU - b.MoveU) * normalU + (a.MoveV - b.MoveV) * normalV) / apart;
        return ((second.Square - first.Square) / (2 * apart), closing * 0.6f + 0.25f);
    }

    private static float Short(float way) => way - MathF.Round(way);

    /// <summary>Small bumps where erosion has made the ground too even; none on the shore.</summary>
    public float Bumps(PlanetGrid grid, int point, float height) =>
        MathF.Min(1, height / 14) * 17 * PlanetNoise.Fractal(grid.Column(point) / (float)grid.Size, grid.Row(point) / (float)grid.Size, 24, 3, _seed + 600);
}
