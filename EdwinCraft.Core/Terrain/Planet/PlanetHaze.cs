using System.Numerics;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// How far one can see at a place of a planet: haze closes in on the open sea, so that it feels wide although the next
/// coast is not far, rain hides the distance, the far lands lie in gloom, and inside a cloud one sees a few steps.
/// </summary>
public sealed class PlanetHaze
{
    /// <summary>Blocks until everything is hidden: on the open sea, in heavy rain, inside a thick cloud.</summary>
    public const float OnSea = 1400, InRain = 1000, InCloud = 55;
    /// <summary>The same in the far, dark lands.</summary>
    public const float InGloom = 750;
    /// <summary>The same in the deep world. Coarse levels do not show it, so it must end before them.</summary>
    public const float InDeep = 620;

    private const int Size = 128, Blur = 3;
    private readonly PlanetGrid _grid;
    private readonly float[] _sea, _gloom;
    private readonly Deep.DeepMap? _deep;

    public PlanetHaze(PlanetAtlas atlas)
    {
        _deep = atlas.Deep;
        _grid = new PlanetGrid(Math.Min(Size, atlas.Grid.Size), atlas.Grid.Period);
        int each = atlas.Grid.Size / _grid.Size;
        var sea = new float[_grid.Count];
        var gloom = new float[_grid.Count];
        _grid.ForEach(p => gloom[p] = _grid.Block(p) is var (x, z) && atlas.FarRim?.Across(x, z) > 0 ? 1 : 0);
        for (int point = 0; point < atlas.Grid.Count; point++)
            if (atlas.IsBroad(point)) sea[_grid.At(atlas.Grid.Column(point) / each, atlas.Grid.Row(point) / each)] += 1f / (each * each);
        (_sea, _gloom) = (Blurred(sea), Blurred(gloom));
    }

    private float[] Blurred(float[] values)
    {
        var blurred = new float[values.Length];
        for (int point = 0; point < blurred.Length; point++)
        for (int row = -Blur; row <= Blur; row++)
        for (int column = -Blur; column <= Blur; column++)
            blurred[point] += values[_grid.Offset(point, column, row)] / ((2 * Blur + 1) * (2 * Blur + 1));
        return blurred;
    }

    /// <summary>
    /// How dark it is at a place, 0..1: it begins behind the rim around the far lands and is complete some hundred blocks
    /// further. On their heights there is more light than in the valleys.
    /// </summary>
    public float GloomAt(Vector3 place) => Between(0.45f, 0.95f, _grid.Sample(_gloom, place.X, place.Z)) * (1 - 0.4f * Between(70, 130, place.Y));

    /// <summary>How far a place lies in the open of the deep world, 0..1, where there is no sky (<see cref="Deep.DeepMap.OpenAt"/>).</summary>
    public float DeepAt(Vector3 place) => _deep?.OpenAt(place) ?? 0;

    /// <summary>How much light of the sky there can be at a place at all: none below the closed rock and in the hall of the boss sea.</summary>
    public float SkyAt(Vector3 place) => _deep == null ? 1 : place.Y < Deep.DeepMap.Plate ? 0 : 1 - DeepAt(place);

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
        if (DeepAt(place) is var deep and > 0) return Closer(farthest, InDeep, deep);
        // From high up one looks over the haze.
        float sea = Between(0.3f, 0.8f, SeaAround(place.X, place.Z)) * (1 - Between(70, 230, place.Y));
        float rain = sky.Rain * (1 - Between(PlanetWeather.CloudBase, PlanetWeather.CloudBase + 30, place.Y));
        float view = Closer(Closer(farthest, OnSea, sea), InRain, rain);
        view = Closer(view, InGloom, GloomAt(place));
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
