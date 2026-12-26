using EdwinCraft.Core.Blocks;

namespace EdwinCraft.Core.Cartography;

/// <summary>What a cell of the map (<see cref="PaintedMap"/>) should show.</summary>
public readonly record struct SurveyedCell(int X, int Z, MapLand Land);

/// <summary>A tree as a map shows it, with how far its branches reach.</summary>
public readonly record struct MapTree(int X, int Z, float Reach);

/// <summary>
/// Looks at the land around the player for the map: which paint suits the highest block, where a slope is lit, and
/// where the ink lines run, along coasts and every <see cref="ContourBlocks"/> blocks of height. Holds no state, so it can run on a worker.
/// </summary>
/// <param name="blockAt">The block at a place; null where the chunk is not loaded, about which nothing is known.</param>
public sealed class MapSurvey(MapPaints paints, Func<ushort, bool> isFluid, Func<int, int, int, ushort?> blockAt, int treePaint = 0)
{
    /// <summary>How far the player draws, in cells.</summary>
    public const int Radius = 32;
    public const int ContourBlocks = 8;
    /// <summary>How many cells there are to see when everything is loaded.</summary>
    public static readonly int Cells = Enumerable.Range(-Radius, 2 * Radius + 1).Sum(dz => Enumerable.Range(-Radius, 2 * Radius + 1).Count(dx => dx * dx + dz * dz <= Radius * Radius));
    /// <summary>Under a roof up to this high the player sees no land to draw.</summary>
    private const int RoofHeight = 96;
    /// <summary>Hills are looked down on from this far above the eyes, or from the air above them when they are higher.</summary>
    private const int LookAbove = 32, HighestAbove = 128, LookBelow = 160;
    /// <summary>Water of this depth is drawn dark.</summary>
    private const int DeepWater = 5;

    private readonly record struct Column(int Paint, int Height, bool Fluid, bool Deep);

    /// <summary>The land around the eyes, the nearest first; nothing in a cave or a house.</summary>
    public List<SurveyedCell> Look(int x, int y, int z, IEnumerable<MapTree>? trees = null)
    {
        var cells = new List<SurveyedCell>();
        if (IsUnderRoof(x, y, z)) return cells;
        const int reach = Radius + 1, size = 2 * reach + 1;
        int cx = x >> 1, cz = z >> 1;
        var columns = new Column[size * size];
        for (int dz = -reach; dz <= reach; dz++)
        for (int dx = -reach; dx <= reach; dx++)
            if (dx * dx + dz * dz <= reach * reach)
                columns[(dz + reach) * size + dx + reach] = Look((cx + dx) * PaintedMap.CellBlocks, y, (cz + dz) * PaintedMap.CellBlocks);

        var crowns = treePaint == 0 || trees == null ? [] : Crowns(trees, cx, cz);
        for (int dz = -Radius; dz <= Radius; dz++)
        for (int dx = -Radius; dx <= Radius; dx++)
        {
            if (dx * dx + dz * dz > Radius * Radius) continue;
            int at = (dz + reach) * size + dx + reach;
            var here = columns[at];
            if (here.Paint == 0) continue;
            if (crowns.TryGetValue((dx, dz), out var crown)) cells.Add(new(cx + dx, cz + dz, new MapLand(treePaint, crown.Relief, crown.Line)));
            else cells.Add(new(cx + dx, cz + dz, Draw(here, columns[at - size], columns[at - 1], columns[at + 1], columns[at + size])));
        }
        cells.Sort((a, b) => Distance(a).CompareTo(Distance(b)));
        return cells;

        int Distance(SurveyedCell cell) => (cell.X - cx) * (cell.X - cx) + (cell.Z - cz) * (cell.Z - cz);
    }

    private static MapLand Draw(Column here, Column north, Column west, Column east, Column south)
    {
        if (here.Fluid) return new(here.Paint, here.Deep ? MapRelief.Shaded : MapRelief.Flat, line: false);
        bool line = Edge(north) || Edge(west) || Edge(east) || Edge(south);
        var relief = north.Paint == 0 || north.Height == here.Height ? MapRelief.Flat : here.Height > north.Height ? MapRelief.Lit : MapRelief.Shaded;
        return new(here.Paint, relief, line);

        // The line runs on the higher side.
        bool Edge(Column other) => other.Paint != 0 && (other.Fluid || Level(here) > Level(other));
    }

    private static int Level(Column column) => (int)Math.Floor(column.Height / (double)ContourBlocks);

    // A round crown, lit from the north-west, with a line where its shadow falls.
    private static Dictionary<(int X, int Z), (MapRelief Relief, bool Line)> Crowns(IEnumerable<MapTree> trees, int cx, int cz)
    {
        var crowns = new Dictionary<(int, int), (MapRelief, bool)>();
        foreach (var tree in trees)
        {
            int radius = Math.Clamp((int)MathF.Round(tree.Reach / PaintedMap.CellBlocks), 1, 3);
            int tx = (tree.X >> 1) - cx, tz = (tree.Z >> 1) - cz;
            for (int dz = -radius; dz <= radius; dz++)
            for (int dx = -radius; dx <= radius; dx++)
                if (dx * dx + dz * dz <= radius * radius + 1 && (radius > 1 || dx * dz == 0))
                    crowns[(tx + dx, tz + dz)] = (dx + dz < 0 ? MapRelief.Lit : dx + dz > 0 ? MapRelief.Shaded : MapRelief.Flat, dz == radius);
        }
        return crowns;
    }

    private bool IsUnderRoof(int x, int y, int z)
    {
        for (int up = 1; up <= RoofHeight; up++)
        {
            if (blockAt(x, y + up, z) is not { } block) return false;
            if (!isFluid(block) && paints.Of(block) != 0) return true;
        }
        return false;
    }

    private Column Look(int x, int eyes, int z)
    {
        int top = eyes + LookAbove;
        while (blockAt(x, top, z) is var block && (block is not { } known || paints.Of(known) != 0))
            if (block == null || ++top > eyes + HighestAbove) return default;
        for (int y = top; y > eyes - LookBelow; y--)
        {
            if (blockAt(x, y, z) is not { } block) return default;
            if (paints.Of(block) is not (not 0 and var paint)) continue;
            bool fluid = isFluid(block);
            return new(paint, y, fluid, fluid && blockAt(x, y - DeepWater, z) is { } below && isFluid(below));
        }
        return default;
    }
}
