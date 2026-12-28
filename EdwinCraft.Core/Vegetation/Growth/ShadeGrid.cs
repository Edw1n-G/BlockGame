using System.Numerics;

namespace EdwinCraft.Core.Vegetation.Growth;

/// <summary>
/// The shade a tree's own leaves throw: a grid of cells around the trunk, where every leafy shoot darkens a widening
/// cone below itself. Cells are about one shoot wide, so a tree with longer shoots is not shaded more than a small one.
/// </summary>
internal sealed class ShadeGrid(float cell)
{
    private const int Depth = 6;
    private const float Fade = 0.62f;

    private float[] _shade = [];
    private int _width, _height;

    /// <summary>Empties the grid and makes it large enough for shoots up to <paramref name="reach"/> from the trunk and <paramref name="top"/> high.</summary>
    public void Clear(float reach, float top)
    {
        _width = (int)(reach / cell) * 2 + 10;
        _height = (int)(top / cell) + 4;
        int size = _width * _width * _height;
        if (_shade.Length < size) _shade = new float[size + size / 2];
        else Array.Clear(_shade, 0, size);
    }

    public void Add(Vector3 leaf, float amount)
    {
        var (cx, cy, cz) = CellOf(leaf);
        for (int down = 0; down < Depth && cy - down >= 0; down++, amount *= Fade)
        {
            int spread = (down + 1) / 2;
            for (int z = Math.Max(0, cz - spread); z <= Math.Min(_width - 1, cz + spread); z++)
            {
                int row = ((cy - down) * _width + z) * _width;
                for (int x = Math.Max(0, cx - spread); x <= Math.Min(_width - 1, cx + spread); x++) _shade[row + x] += amount;
            }
        }
    }

    public float At(Vector3 point)
    {
        var (x, y, z) = CellOf(point);
        return At(x, y, z);
    }

    /// <summary>The way out of the shade, no longer than 1; zero where it is even.</summary>
    public Vector3 Brighter(Vector3 point)
    {
        var (x, y, z) = CellOf(point);
        var way = new Vector3(At(x - 1, y, z) - At(x + 1, y, z), At(x, y - 1, z) - At(x, y + 1, z), At(x, y, z - 1) - At(x, y, z + 1));
        float length = SteadyMath.Length(way);
        return length > 1e-4f ? way / MathF.Max(length, 0.3f) : default;
    }

    private float At(int x, int y, int z) =>
        x < 0 || y < 0 || z < 0 || x >= _width || y >= _height || z >= _width ? 0 : _shade[(y * _width + z) * _width + x];

    private (int X, int Y, int Z) CellOf(Vector3 p) =>
        ((int)(p.X / cell + _width / 2f), (int)(p.Y / cell) + 1, (int)(p.Z / cell + _width / 2f));
}
