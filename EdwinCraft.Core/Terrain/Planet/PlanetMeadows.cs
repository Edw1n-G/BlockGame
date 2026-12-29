namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>
/// How well grass grows on a planet: tall and thick where it is moist and mild, short and thin where it is dry, cold or
/// steep, and kept short around villages. One byte per point of the map, for the graphics card.
/// </summary>
public sealed class PlanetMeadows
{
    /// <summary>The growth everywhere in a world without a planet.</summary>
    public const byte Elsewhere = 190;

    private const float Dry = 0.2f, Moist = 1.1f, Frozen = -5, Mild = 7, Level = 0.35f, Steep = 1;
    /// <summary>What animals and feet leave of the grass at a village.</summary>
    private const float Kept = 0.25f;

    private readonly byte[] _growth;

    public PlanetMeadows(PlanetAtlas atlas)
    {
        var grid = atlas.Grid;
        _growth = new byte[grid.Count];
        grid.ForEach(p => _growth[p] = (byte)(255 * Smooth(atlas.MoistureAt(p), Dry, Moist) * Smooth(atlas.TemperatureAt(p), Frozen, Mild)
            * (1 - 0.6f * Smooth(atlas.SlopeAt(p), Level, Steep))));
        foreach (var place in atlas.Places)
        {
            float reach = place.Kind switch { PlaceKind.City => 130, PlaceKind.Town => 100, PlaceKind.Village => 70, PlaceKind.Outpost => 40, _ => 0 };
            int points = (int)(reach / grid.Spacing);
            for (int row = -points; row <= points; row++)
            for (int column = -points; column <= points; column++)
            {
                float away = MathF.Sqrt(row * row + column * column) * grid.Spacing / reach;
                if (away >= 1) continue;
                int point = grid.Offset(place.Point, column, row);
                _growth[point] = (byte)MathF.Min(_growth[point], 255 * (Kept + (1 - Kept) * Smooth(away, 0.5f, 1)));
            }
        }
    }

    /// <summary>All points row by row, 255 where grass grows best.</summary>
    public ReadOnlySpan<byte> Growth => _growth;

    private static float Smooth(float value, float from, float to)
    {
        float t = Math.Clamp((value - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
