using System.Numerics;
using EdwinCraft.Core.PhysicsSystem;

namespace EdwinCraft.Core.Blocks;

/// <summary>
/// The part of its cell a block fills: all of it, one half (a <see cref="Slab"/>), or the lower half and a step on it at one
/// side (<see cref="Stairs"/>, named after the side the step is at), or a small box on the floor (a fruit). From
/// <see cref="Column"/> on follow 64 upright boxes in the middle of the cell, around the models of blocks (see
/// <see cref="BlockShapes.Around"/>).
/// </summary>
public enum BlockShape : byte { Whole, LowerHalf, UpperHalf, StairsPlusX, StairsMinusX, StairsPlusZ, StairsMinusZ, Small, Column = 64 }

/// <summary>A block shape as boxes, for bodies, rays, chunk faces and pictures of the block.</summary>
public static class BlockShapes
{
    private const int Count = 128, Listed = 8, Eighths = 8;

    // Box codes as block_box.glsl knows them: 0-2 as in BlockShape, from 3 to 6 the step of those stairs without what is under it, 7 the small box.
    // From 64 on width - 1 (3 bits) and height - 1 (3 bits) of a column, in eighths of a block.
    private static readonly AABB[] CodedBoxes = BuildBoxes(
    [
        Box(0, 0, 0, 1, 1, 1), Box(0, 0, 0, 1, 0.5f, 1), Box(0, 0.5f, 0, 1, 1, 1),
        Box(0.5f, 0.5f, 0, 1, 1, 1), Box(0, 0.5f, 0, 0.5f, 1, 1), Box(0, 0.5f, 0.5f, 1, 1, 1), Box(0, 0.5f, 0, 1, 1, 0.5f),
        Box(0.3f, 0, 0.3f, 0.7f, 0.4f, 0.7f)
    ]);

    private static readonly byte[][] CodesByShape = [[0], [1], [2], [1, 3], [1, 4], [1, 5], [1, 6], [7],
        .. Enumerable.Range(Listed, Count - Listed).Select(code => new[] { (byte)code })];
    private static readonly AABB[][] BoxesByShape = Array.ConvertAll(CodesByShape, codes => Array.ConvertAll(codes, code => CodedBoxes[code]));

    // Which quarters of a cell's side a box fills, by code and face; and the same for whole shapes.
    private static readonly byte[] BoxSides = BuildBoxSides();
    private static readonly byte[] ShapeSides = BuildShapeSides();

    /// <summary>The boxes that make up a shape, within the unit cell. A step stands on the first box.</summary>
    public static ReadOnlySpan<AABB> Boxes(BlockShape shape) => BoxesByShape[(int)shape];

    /// <summary>The boxes of a shape as the shaders' numbers for them (block_box.glsl).</summary>
    public static ReadOnlySpan<byte> BoxCodes(BlockShape shape) => CodesByShape[(int)shape];

    /// <summary>
    /// The quarters of the cell's side in direction <paramref name="face"/> (the order of the block faces) that a box
    /// fills, as four bits; 0 when the box ends before that side.
    /// </summary>
    internal static int BoxSide(int boxCode, int face) => BoxSides[boxCode * 6 + face];

    /// <summary>As <see cref="BoxSide"/> for all boxes of a shape. The bits of opposite faces name the same quarters.</summary>
    internal static int ShapeSide(BlockShape shape, int face) => ShapeSides[(int)shape * 6 + face];

    /// <summary>
    /// Where a ray meets the shape of the block at (x, y, z): the distance, and the axis of the side it enters through, -1 when
    /// it starts inside. Null when it misses or gets there after <paramref name="maxDistance"/>.
    /// </summary>
    public static (float Distance, int Axis)? Meet(BlockShape shape, int x, int y, int z, Vector3 start, Vector3 direction, float maxDistance)
    {
        (float Distance, int Axis)? first = null;
        var corner = new Vector3(x, y, z);
        foreach (var box in Boxes(shape))
        {
            var low = new Vector3(box.MinX, box.MinY, box.MinZ) + corner - start;
            var high = new Vector3(box.MaxX, box.MaxY, box.MaxZ) + corner - start;
            float near = 0, far = maxDistance;
            int side = -1;
            bool hit = true;
            for (int axis = 0; axis < 3 && hit; axis++)
            {
                float along = direction[axis];
                if (MathF.Abs(along) < 1e-8f) { hit = low[axis] <= 0 && high[axis] >= 0; continue; }
                float a = low[axis] / along, b = high[axis] / along;
                float enter = MathF.Min(a, b);
                if (enter > near) { near = enter; side = axis; }
                far = MathF.Min(far, MathF.Max(a, b));
                hit = near <= far;
            }
            if (hit && (first is not { } other || near < other.Distance)) first = (near, side);
        }
        return first;
    }

    /// <summary>The column that holds a model from <paramref name="min"/> to <paramref name="max"/>, as far as that lies in its cell.</summary>
    public static BlockShape Around(Vector3 min, Vector3 max)
    {
        float reach = MathF.Max(MathF.Max(0.5f - min.X, max.X - 0.5f), MathF.Max(0.5f - min.Z, max.Z - 0.5f));
        // A little less, so that rounding in a file does not cost an eighth.
        static int Eighth(float length) => Math.Clamp((int)MathF.Ceiling(length * Eighths - 0.01f), 1, Eighths);
        int width = Eighth(2 * reach), height = Eighth(max.Y);
        return width == Eighths && height == Eighths ? BlockShape.Whole : (BlockShape)((int)BlockShape.Column | width - 1 | height - 1 << 3);
    }

    private static AABB[] BuildBoxes(AABB[] listed)
    {
        var boxes = new AABB[Count];
        listed.CopyTo(boxes, 0);
        for (int code = (int)BlockShape.Column; code < Count; code++)
        {
            float half = ((code & 7) + 1) / (2f * Eighths), height = ((code >> 3 & 7) + 1) / (float)Eighths;
            boxes[code] = Box(0.5f - half, 0, 0.5f - half, 0.5f + half, height, 0.5f + half);
        }
        return boxes;
    }

    private static AABB Box(float x0, float y0, float z0, float x1, float y1, float z1) =>
        new() { MinX = x0, MinY = y0, MinZ = z0, MaxX = x1, MaxY = y1, MaxZ = z1 };

    private static byte[] BuildBoxSides()
    {
        var sides = new byte[Count * 6];
        for (int code = 0; code < Count; code++)
        {
            var box = CodedBoxes[code];
            var min = new Vector3(box.MinX, box.MinY, box.MinZ);
            var max = new Vector3(box.MaxX, box.MaxY, box.MaxZ);
            for (int face = 0; face < 6; face++)
            {
                // Top, bottom, +Z, -Z, -X, +X.
                int axis = face < 2 ? 1 : face < 4 ? 2 : 0;
                bool high = face is 0 or 2 or 5;
                if (high ? max[axis] < 1 : min[axis] > 0) continue;
                int p = axis == 0 ? 1 : 0, q = axis == 2 ? 1 : 2;
                for (int quarter = 0; quarter < 4; quarter++)
                {
                    float u = 0.25f + 0.5f * (quarter & 1), v = 0.25f + 0.5f * (quarter >> 1);
                    if (min[p] < u && u < max[p] && min[q] < v && v < max[q]) sides[code * 6 + face] |= (byte)(1 << quarter);
                }
            }
        }
        return sides;
    }

    private static byte[] BuildShapeSides()
    {
        var sides = new byte[Count * 6];
        for (int shape = 0; shape < Count; shape++)
            foreach (byte code in CodesByShape[shape])
                for (int face = 0; face < 6; face++) sides[shape * 6 + face] |= BoxSides[code * 6 + face];
        return sides;
    }
}
