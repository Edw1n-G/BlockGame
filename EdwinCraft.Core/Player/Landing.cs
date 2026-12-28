namespace EdwinCraft.Core.Player;

/// <summary>What a cell is to someone looking for a place to stand.</summary>
public enum LandingCell { Unloaded, Free, Ground, Water, Danger }

/// <summary>
/// Finds the ground for a player who may not fly but was put somewhere in the air or inside a mountain: the start of a
/// world, a respawn. Looks straight down (or up, out of the rock) and then further and further around for dry land.
/// </summary>
public static class Landing
{
    /// <summary>Columns are tried this many blocks apart, up to <see cref="Reach"/> to each side.</summary>
    private const int Step = 4, Reach = 64;
    /// <summary>A mountain higher than this above the point is not climbed.</summary>
    private const int HighestClimb = 256;

    /// <summary>
    /// The feet's cell of the nearest place to stand; water when there is no dry land. False with a null place while
    /// chunks it has to look at are missing, true with a null place when there is no ground at all.
    /// </summary>
    public static bool TryFind(int x, int y, int z, int lowest, Func<int, int, int, LandingCell> cellAt, out (int X, int Y, int Z)? place)
    {
        place = null;
        (int, int, int)? water = null;
        for (int ring = 0; ring <= Reach; ring += Step)
        for (int dz = -ring; dz <= ring; dz += Step)
        for (int dx = -ring; dx <= ring; dx += Step)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != ring) continue;
            var (ground, feet) = Column(x + dx, y, z + dz, lowest, cellAt);
            if (ground == LandingCell.Unloaded) return false;
            if (ground == LandingCell.Ground)
            {
                place = (x + dx, feet, z + dz);
                return true;
            }
            if (ground == LandingCell.Water) water ??= (x + dx, feet, z + dz);
        }
        place = water;
        return true;
    }

    // What one lands on in a column and the cell above it; Free when there is nothing.
    private static (LandingCell Ground, int Feet) Column(int x, int y, int z, int lowest, Func<int, int, int, LandingCell> cellAt)
    {
        int feet = y;
        // Out of the rock first, to where the whole body fits.
        for (; ; feet++)
        {
            var (at, above) = (cellAt(x, feet, z), cellAt(x, feet + 1, z));
            if (at == LandingCell.Unloaded || above == LandingCell.Unloaded) return (LandingCell.Unloaded, feet);
            if (at == LandingCell.Free && above == LandingCell.Free) break;
            if (feet - y > HighestClimb) return (LandingCell.Danger, feet);
        }
        for (; feet > lowest; feet--)
            if (cellAt(x, feet - 1, z) is var below && below != LandingCell.Free) return (below, feet);
        return (LandingCell.Free, feet);
    }
}
