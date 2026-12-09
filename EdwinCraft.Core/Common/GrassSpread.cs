using System.Numerics;

namespace EdwinCraft.Core.Common;

/// <summary>
/// Grass slowly grows back: a few random columns near the camera are checked each second, and a surface dirt block
/// (air above) that touches grass, one block up, down or level, turns into grass. Main thread only.
/// </summary>
public sealed class GrassSpread
{
    /// <summary>Columns checked per second.</summary>
    public const float ColumnsPerSecond = 40f;
    /// <summary>Horizontal distance from the camera of the checked columns.</summary>
    public const int Radius = 24;
    /// <summary>How far above and below the camera a column's surface is searched for.</summary>
    public const int SearchHeight = 16;

    private readonly Random _random;
    private float _pending;

    public GrassSpread(int seed = 1) => _random = new Random(seed);

    /// <summary>Whether the dirt at (x, y, z) should become grass: it is dirt, has air above and grass beside it (up to one block higher or lower).</summary>
    public static bool ShouldGrow(int x, int y, int z, Func<int, int, int, ushort> getBlock, ushort dirt, ushort grass)
    {
        if (getBlock(x, y, z) != dirt || getBlock(x, y + 1, z) != 0) return false;
        for (int dx = -1; dx <= 1; dx++)
        for (int dz = -1; dz <= 1; dz++)
        {
            if (dx == 0 && dz == 0) continue;
            for (int dy = -1; dy <= 1; dy++)
                if (getBlock(x + dx, y + dy, z + dz) == grass) return true;
        }
        return false;
    }

    /// <summary>
    /// Checks <see cref="ColumnsPerSecond"/> × <paramref name="seconds"/> random columns around <paramref name="camera"/>:
    /// the highest dirt block with air above in the search range is grown into grass when <see cref="ShouldGrow"/> says so.
    /// Returns how many blocks became grass.
    /// </summary>
    public int Update(float seconds, Vector3 camera, Func<int, int, int, ushort> getBlock, Action<int, int, int, ushort> setBlock,
        ushort dirt, ushort grass)
    {
        if (seconds <= 0 || dirt == 0 || grass == 0) return 0;
        _pending += seconds * ColumnsPerSecond;
        int grown = 0;
        int top = (int)MathF.Floor(camera.Y) + SearchHeight;
        for (; _pending >= 1; _pending--)
        {
            int x = (int)MathF.Floor(camera.X) + _random.Next(-Radius, Radius + 1);
            int z = (int)MathF.Floor(camera.Z) + _random.Next(-Radius, Radius + 1);
            // The highest dirt in the column with air above (under tree crowns too) is the candidate.
            for (int y = top; y > top - 2 * SearchHeight; y--)
            {
                if (getBlock(x, y, z) != dirt || getBlock(x, y + 1, z) != 0) continue;
                if (ShouldGrow(x, y, z, getBlock, dirt, grass))
                {
                    setBlock(x, y, z, grass);
                    grown++;
                }
                break;
            }
        }
        return grown;
    }
}
