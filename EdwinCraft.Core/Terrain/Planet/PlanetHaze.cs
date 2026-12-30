using System.Numerics;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// How far one can see at a place of a planet: haze closes in on the open sea, so that it feels wide although the next
/// coast is not far, rain hides the distance, and inside a cloud one sees a few steps.
/// </summary>
public sealed class PlanetHaze
{
    /// <summary>Blocks until everything is hidden: on the open sea, in heavy rain, inside a thick cloud.</summary>
    public const float OnSea = 1400, InRain = 1000, InCloud = 55;

    private const int Size = 128, Blur = 3;
    private readonly PlanetGrid _grid;
    private readonly float[] _sea;

    public PlanetHaze(PlanetAtlas atlas)
    {
        _grid = new PlanetGrid(Math.Min(Size, atlas.Grid.Size), atlas.Grid.Period);
        int each = atlas.Grid.Size / _grid.Size;
        var sea = new float[_grid.Count];
        for (int point = 0; point < atlas.Grid.Count; point++)
            if (atlas.IsSea(point)) sea[_grid.At(atlas.Grid.Column(point) / each, atlas.Grid.Row(point) / each)] += 1f / (each * each);
        _sea = new float[_grid.Count];
        for (int point = 0; point < _sea.Length; point++)
        for (int row = -Blur; row <= Blur; row++)
        for (int column = -Blur; column <= Blur; column++)
            _sea[point] += sea[_grid.Offset(point, column, row)] / ((2 * Blur + 1) * (2 * Blur + 1));
    }

    /// <summary>The part of the surroundings of a place that is sea, 0..1; about one half on a coast.</summary>
    public float SeaAround(float x, float z) => _grid.Sample(_sea, x, z);

    /// <summary>How much of a cloud is around a place, 0..1.</summary>
    public static float CloudAt(float y, in SkyOver sky) =>
        Between(PlanetWeather.CloudBase - 8, PlanetWeather.CloudBase + 6, y)
        * (1 - Between(-14, 6, y - PlanetWeather.CloudBase - PlanetWeather.ThicknessAt(sky.Rain)))
        * Between(0.35f, 0.85f, sky.Cover);

    /// <summary>Blocks until everything is hidden.</summary>
    /// <param name="farthest">On a clear day over land.</param>
    public float ViewFrom(Vector3 place, in SkyOver sky, float farthest)
    {
        // From high up one looks over the haze.
        float sea = Between(0.3f, 0.8f, SeaAround(place.X, place.Z)) * (1 - Between(70, 230, place.Y));
        float rain = sky.Rain * (1 - Between(PlanetWeather.CloudBase, PlanetWeather.CloudBase + 30, place.Y));
        float view = Closer(Closer(farthest, OnSea, sea), InRain, rain);
        return Closer(view, InCloud, CloudAt(place.Y, sky));
    }

    // Halfway in between is where the view is some times shorter, not some blocks.
    private static float Closer(float view, float closest, float part) => view <= closest ? view : view * MathF.Pow(closest / view, part);

    private static float Between(float from, float to, float value)
    {
        float t = Math.Clamp((value - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
