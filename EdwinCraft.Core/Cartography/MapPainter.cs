using EdwinCraft.Core.Player;

namespace EdwinCraft.Core.Cartography;

/// <summary>
/// Draws on a <see cref="PaintedMap"/> with what the player carries. A pot lasts for <see cref="CellsPerPot"/> cells and is gone
/// from the inventory when it is empty. Land is first sketched with ink; without ink nothing new gets on the map, and
/// without the paint that suits it the land stays a sketch until the player comes by with that paint.
/// </summary>
/// <param name="used">Cells already drawn with the opened pot of each paint.</param>
public sealed class MapPainter(PaintedMap map, MapPaints paints, int[] used)
{
    /// <summary>As many cells as a piece of land of 128 x 128 blocks has.</summary>
    public const int CellsPerPot = 4096;

    public PaintedMap Map => map;
    public MapPaints Paints => paints;
    public IReadOnlyList<int> Used => used;

    /// <summary>How many pots of a paint are left, the opened one as the part that is still in it. Endless for a flying player, who has no inventory.</summary>
    public float Left(int paint, Inventory? carried) =>
        carried == null ? float.PositiveInfinity : carried.Count(paints.All[paint].Item) is var pots and > 0 ? pots - used[paint] / (float)CellsPerPot : 0;

    /// <summary>Uses up paint for one cell; false when the player has none.</summary>
    private bool TryUse(int paint, Inventory? carried)
    {
        if (carried == null) return true;
        ushort item = paints.All[paint].Item;
        if (carried.Count(item) == 0) return false;
        map.Unsaved = true;
        if (++used[paint] < CellsPerPot) return true;
        used[paint] = 0;
        return carried.TryTake(item);
    }

    /// <summary>
    /// Sketches and colors land the player sees, in this order. Drawing something again that is on the map already costs nothing.
    /// Returns false when the ink ran out before everything new was drawn.
    /// </summary>
    public bool Sketch(IEnumerable<SurveyedCell> cells, Inventory? carried)
    {
        bool enough = true;
        foreach (var (x, z, seen) in cells)
        {
            var known = map.Land(x, z);
            if (known.IsBlank && !TryUse(MapPaints.Ink, carried))
            {
                enough = false;
                continue;
            }
            bool colored = known.Colored && known.Paint == seen.Paint || TryUse(seen.Paint, carried);
            map.SetLand(x, z, colored ? seen.AsColored() : seen);
        }
        return enough;
    }

    /// <summary>
    /// Draws a line by hand from cell to cell with a square brush; without a paint it rubs out what was drawn by hand, which
    /// costs nothing. Returns false when the paint ran out.
    /// </summary>
    public bool Stroke((int X, int Z) from, (int X, int Z) to, int brush, int? paint, Inventory? carried)
    {
        int steps = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Z - from.Z)), first = -(brush - 1) / 2;
        for (int step = 0; step <= steps; step++)
        {
            float t = steps == 0 ? 0 : step / (float)steps;
            int x = (int)MathF.Round(from.X + (to.X - from.X) * t) + first, z = (int)MathF.Round(from.Z + (to.Z - from.Z) * t) + first;
            for (int dz = 0; dz < brush; dz++)
            for (int dx = 0; dx < brush; dx++)
            {
                if (map.Drawn(x + dx, z + dz) == paint) continue;
                if (paint is { } color && !TryUse(color, carried)) return false;
                map.Draw(x + dx, z + dz, paint);
            }
        }
        return true;
    }
}
