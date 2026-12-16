using System.Numerics;
using System.Runtime.CompilerServices;

namespace EdwinCraft.Core.Terrain.Meshing;

/// <summary>
/// Where each face direction starts in a mesh whose records are grouped by direction, so a renderer can skip the
/// directions that face away from the camera before their vertices are shaded (back-face culling only rejects them
/// afterwards). The default value means "not grouped": draw everything.
/// </summary>
public readonly struct FaceGroups
{
    public const int Count = 6;
    public const int AllVisible = (1 << Count) - 1;

    /// <summary>
    /// Face direction stored at each group position: top, +Z, +X, bottom, -Z, -X. Opposite directions sit three apart,
    /// so the (usually three) visible groups are often neighbours and need fewer draw commands than in face order.
    /// </summary>
    public static ReadOnlySpan<byte> StorageOrder => [0, 2, 5, 1, 3, 4];

    // A chunk has at most 4096 faces per direction, 24576 in total.
    [InlineArray(Count + 1)]
    private struct Offsets { private ushort _first; }

    private readonly Offsets _starts;
    public bool IsGrouped { get; }

    /// <param name="starts">First record of each group in <see cref="StorageOrder"/>, then the total record count.</param>
    public FaceGroups(ReadOnlySpan<int> starts)
    {
        if (starts.Length != Count + 1) throw new ArgumentException("Expected seven offsets.", nameof(starts));
        for (int i = 0; i <= Count; i++) _starts[i] = checked((ushort)starts[i]);
        IsGrouped = true;
    }

    /// <summary>First record of the group at a storage position; position 6 is the total record count.</summary>
    public int Start(int position) => _starts[position];

    /// <summary>
    /// Bit per storage position, set when some face of that direction can point toward a camera at
    /// <paramref name="camera"/>, given in cells from the chunk's lowest corner. Faces toward +X lie on the planes
    /// x = 1..16 and show only from larger x, faces toward -X on x = 0..15 and show only from smaller x; so a camera at
    /// x &lt;= 1 sees no +X face of the chunk and one at x &gt;= 15 no -X face. Same for Y and Z.
    /// </summary>
    public static int VisibleMask(Vector3 camera)
    {
        const float first = 1, last = 15;
        return (camera.Y > first ? 1 : 0) | (camera.Z > first ? 2 : 0) | (camera.X > first ? 4 : 0) |
               (camera.Y < last ? 8 : 0) | (camera.Z < last ? 16 : 0) | (camera.X < last ? 32 : 0);
    }

    /// <summary>
    /// The same for smooth triangles (<see cref="SurfaceNets"/>), grouped by the main axis of their normal: a normal
    /// is then at most 54.7 degrees off its axis (its other two components together are at most √2 times the main
    /// one). A triangle at p faces away when dot(n, camera - p) &lt; 0, which holds for every such normal when the
    /// camera lies behind p along the axis by more than √2 times its distance across. The group is skipped when that
    /// holds for every point of the mesh, whose corners lie in -1..16 cells. Must match cull.comp.
    /// </summary>
    public static int SmoothVisibleMask(Vector3 camera)
    {
        const float low = -1, high = 16;
        static float Far(float c) => MathF.Max(MathF.Abs(c - low), MathF.Abs(c - high));
        float fx = Far(camera.X), fy = Far(camera.Y), fz = Far(camera.Z);
        float acrossY = MathF.Sqrt(2 * (fx * fx + fz * fz)), acrossZ = MathF.Sqrt(2 * (fx * fx + fy * fy)), acrossX = MathF.Sqrt(2 * (fy * fy + fz * fz));
        return (low - camera.Y > acrossY ? 0 : 1) | (low - camera.Z > acrossZ ? 0 : 2) | (low - camera.X > acrossX ? 0 : 4) |
               (camera.Y - high > acrossY ? 0 : 8) | (camera.Z - high > acrossZ ? 0 : 16) | (camera.X - high > acrossX ? 0 : 32);
    }
}
