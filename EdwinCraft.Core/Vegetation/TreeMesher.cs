using System.Numerics;
using System.Runtime.InteropServices;

namespace EdwinCraft.Core.Vegetation;

/// <summary>
/// One tree mesh vertex (36 bytes): position relative to the batch origin, packed normal, colour (rgb; alpha is how
/// much a leaf flutters), texture coordinates and <see cref="TreeTextures"/> layer, which tree of the batch and which
/// branch (preorder index, so a branch and everything on it is one range) it belongs to, and how far wind moves it.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct TreeVertex
{
    public Vector3 Position;
    public uint Normal;
    public uint Color;
    public Vector2 Uv;
    public ushort Layer;
    public ushort Tree;
    public ushort Branch;
    public ushort Sway;

    public const int SizeInBytes = 36;
}

/// <summary>A tree to put into a batch: its skeleton, where its base is relative to the batch origin, and its number in the batch.</summary>
public readonly record struct TreeMeshInput(TreeSkeleton Skeleton, Vector3 Offset, ushort Tree);

/// <summary>
/// Builds indexed triangle meshes for trees from their skeletons. Branches become tubes (rings of vertices along the
/// polyline, turned with parallel transport so they do not twist), leaves become crossed alpha-tested cards. The
/// <c>detail</c> level trades shape for triangles, so the same skeleton serves near trees, distant trees and, later,
/// far terrain levels:
/// 0 = full (8/6/4 sides, three cards per cluster), 1 = medium (6/4/3 sides, two cards),
/// 2 = far (5/3 sides, no side branches, every second cluster at 1.6× size), 3 = very far (trunk and main branches with
/// 4/3 sides, every fourth cluster at 2.3×, one card). Fruits hang in all but the last, where they are smaller than a pixel.
/// </summary>
public static class TreeMesher
{
    public const int DetailLevels = 4;

    /// <summary>Appends the trees to <paramref name="vertices"/>/<paramref name="indices"/>.</summary>
    public static void Build(IEnumerable<TreeMeshInput> trees, int detail, List<TreeVertex> vertices, List<uint> indices)
    {
        foreach (var tree in trees) AddTree(tree, Math.Clamp(detail, 0, DetailLevels - 1), vertices, indices);
    }

    /// <summary>Triangles one tree has at a detail level (for budgets and tests).</summary>
    public static int TriangleCount(TreeSkeleton skeleton, int detail)
    {
        var vertices = new List<TreeVertex>();
        var indices = new List<uint>();
        AddTree(new TreeMeshInput(skeleton, Vector3.Zero, 0), detail, vertices, indices);
        return indices.Count / 3;
    }

    private static void AddTree(TreeMeshInput input, int detail, List<TreeVertex> vertices, List<uint> indices)
    {
        var skeleton = input.Skeleton;
        var species = skeleton.Species;
        float height = MathF.Max(0.3f, skeleton.Height);
        ushort barkLayer = (ushort)TreeTextures.BarkLayer(species.Bark);
        ushort leafLayer = (ushort)TreeTextures.LeafLayer(species.Leaves);
        var bark = species.BarkRgb;
        for (int b = 0; b < skeleton.Branches.Count; b++)
        {
            var branch = skeleton.Branches[b];
            int sides = Sides(branch.Level, detail, branch.Radii[0]);
            if (sides == 0) continue;
            AddTube(branch, sides, input, (ushort)b, barkLayer, bark, height, vertices, indices);
        }

        int every = detail switch { 2 => 2, 3 => 4, _ => 1 };
        float grow = detail switch { 2 => 1.6f, 3 => 2.3f, _ => 1 };
        int planes = detail switch { 0 => 3, 3 => 1, _ => 2 };
        var leafRgb = species.LeafRgb;
        for (int i = 0; i < skeleton.Leaves.Count; i += every)
        {
            var leaf = skeleton.Leaves[i];
            AddLeaf(leaf, leaf.Size * grow, planes, input, leafLayer, leafRgb, height, species.Leaves == LeafKind.Needle, vertices, indices);
        }
        if (detail == 3) return;
        foreach (var fruit in skeleton.Fruits)
        {
            var r = new TreeRandom(fruit.Hash);
            for (int piece = 0; piece < species.FruitPieces; piece++)
            {
                // A bunch hangs around its middle, close enough to touch.
                var beside = piece == 0 ? Vector3.Zero : new Vector3(r.Signed(), r.Signed() * 0.7f, r.Signed()) * species.FruitSize;
                AddFruit(fruit, fruit.Center + beside, input, species, height, vertices, indices);
            }
        }
    }

    private const int FruitSides = 5;
    // Rings from the stalk down, as height and width on a ball of radius one. A berry in a bunch is too small to look round.
    private static readonly (float Y, float Width)[] SingleFruit = [(0.85f, 0), (0.62f, 0.78f), (-0.5f, 0.86f), (-0.95f, 0)], Berry = [(1, 0), (0, 1), (-1, 0)];

    private static void AddFruit(TreeFruit fruit, Vector3 center, TreeMeshInput input, TreeSpecies species, float height,
        List<TreeVertex> vertices, List<uint> indices)
    {
        var rings = species.FruitPieces == 1 ? SingleFruit : Berry;
        float radius = species.FruitSize / 2;
        uint color = Pack(species.FruitRgb, 255), first = (uint)vertices.Count, stride = (uint)rings.Length;
        ushort sway = Sway(center, height, 3);
        for (int k = 0; k <= FruitSides; k++)
        {
            float a = MathF.Tau * k / FruitSides;
            foreach (var (y, width) in rings)
            {
                var ball = new Vector3(MathF.Cos(a) * width, y, MathF.Sin(a) * width);
                vertices.Add(new TreeVertex
                {
                    Position = input.Offset + center + ball * radius,
                    Normal = PackNormal(Vector3.Normalize(ball)),
                    Color = color,
                    Uv = new Vector2((float)k / FruitSides, 0.5f - 0.48f * y),
                    Layer = TreeTextures.FruitLayer,
                    Tree = input.Tree,
                    Branch = (ushort)fruit.Branch,
                    Sway = sway
                });
            }
        }
        for (uint k = 0; k < FruitSides; k++)
        for (uint ring = 0; ring + 1 < stride; ring++)
        {
            uint a = first + k * stride + ring, b = a + 1, c = a + stride, d = c + 1;
            // The first and the last ring are points.
            if (ring > 0) { indices.Add(a); indices.Add(c); indices.Add(b); }
            if (ring + 2 < stride) { indices.Add(b); indices.Add(c); indices.Add(d); }
        }
    }

    // Sides of a branch tube; 0 leaves it out.
    private static int Sides(int level, int detail, float radius)
    {
        if (detail >= 2 && level >= 2) return 0;
        if (detail == 3 && level == 1 && radius < 0.05f) return 0;
        int[] byLevel = detail switch
        {
            0 => [8, 6, 4],
            1 => [6, 4, 3],
            2 => [5, 3, 3],
            _ => [4, 3, 3]
        };
        int sides = byLevel[Math.Min(level, 2)];
        // Very thin twigs never need more than a triangle.
        if (radius < 0.02f) sides = Math.Min(sides, 3);
        return sides;
    }

    private static void AddTube(TreeBranch branch, int sides, TreeMeshInput input, ushort branchIndex, ushort layer,
        Vector3 bark, float height, List<TreeVertex> vertices, List<uint> indices)
    {
        var points = branch.Points;
        var radii = branch.Radii;
        int rings = points.Length;
        uint first = (uint)vertices.Count;
        // Bark tiles roughly one texture per block around and along the trunk; thin branches get one tile around.
        float around = MathF.Max(1, MathF.Round(MathF.Tau * radii[0]));
        float vScale = 1f / MathF.Max(0.25f, MathF.Tau * radii[0] / around);
        var tangent = Tangent(points, 0);
        var (normal, _) = TreeSkeleton.Basis(tangent);
        float along = 0;
        for (int i = 0; i < rings; i++)
        {
            if (i > 0)
            {
                along += Vector3.Distance(points[i - 1], points[i]);
                var next = Tangent(points, i);
                // Parallel transport: rotate the ring frame by the smallest turn between tangents.
                var axis = Vector3.Cross(tangent, next);
                float sin = axis.Length();
                if (sin > 1e-5f)
                {
                    float angle = MathF.Atan2(sin, Vector3.Dot(tangent, next));
                    normal = Vector3.Transform(normal, Quaternion.CreateFromAxisAngle(axis / sin, angle));
                }
                tangent = next;
            }
            var binormal = Vector3.Cross(tangent, normal);
            float shade = 0.62f + 0.38f * MathF.Min(1, (points[i].Y + 0.2f) / 2.5f);
            uint color = Pack(bark * shade, 0);
            ushort sway = Sway(points[i], height, branch.Level);
            for (int k = 0; k <= sides; k++)
            {
                float a = MathF.Tau * k / sides;
                var n = normal * MathF.Cos(a) + binormal * MathF.Sin(a);
                vertices.Add(new TreeVertex
                {
                    Position = input.Offset + points[i] + n * radii[i],
                    Normal = PackNormal(n),
                    Color = color,
                    Uv = new Vector2(around * k / sides, along * vScale),
                    Layer = layer,
                    Tree = input.Tree,
                    Branch = branchIndex,
                    Sway = sway
                });
            }
        }
        uint stride = (uint)sides + 1;
        for (int i = 0; i + 1 < rings; i++)
        for (int k = 0; k < sides; k++)
        {
            uint a = first + (uint)i * stride + (uint)k, b = a + 1, c = a + stride, d = c + 1;
            indices.Add(a); indices.Add(c); indices.Add(b);
            indices.Add(b); indices.Add(c); indices.Add(d);
        }
    }

    private static void AddLeaf(TreeLeaf leaf, float size, int planes, TreeMeshInput input, ushort layer, Vector3 rgb,
        float height, bool needles, List<TreeVertex> vertices, List<uint> indices)
    {
        var r = new TreeRandom(leaf.Hash);
        float tint = 0.9f + 0.2f * r.Float();
        uint color = Pack(rgb * leaf.Shade * tint, 255);
        uint normal = PackNormal(leaf.Outward);
        ushort sway = Sway(leaf.Center, height, 3);
        // A random frame around the outward direction, so neighbouring clusters never line up.
        var (side, other) = TreeSkeleton.Basis(leaf.Outward);
        float spin = r.Float() * MathF.Tau;
        var a = side * MathF.Cos(spin) + other * MathF.Sin(spin);
        var b = Vector3.Cross(leaf.Outward, a);
        var c = leaf.Outward;
        if (needles)
        {
            // Needle sprays hang mostly flat, like real spruce twigs.
            a = Vector3.Normalize(new Vector3(a.X, a.Y * 0.2f, a.Z));
            b = Vector3.Normalize(new Vector3(b.X, b.Y * 0.2f, b.Z));
            // The second card is tilted, not upright, so a spray never shows as a round blob from the side.
            c = Vector3.Normalize(b * 0.5f + Vector3.UnitY * 0.5f);
            planes = Math.Min(planes, 2);
        }
        (Vector3 U, Vector3 V)[] cards = [(a, b), (a, c), (b, c)];
        float half = size * 0.5f;
        for (int p = 0; p < planes; p++)
        {
            var (u, v) = cards[p];
            uint first = (uint)vertices.Count;
            for (int corner = 0; corner < 4; corner++)
            {
                float cu = corner is 1 or 2 ? 1 : 0, cv = corner >= 2 ? 1 : 0;
                vertices.Add(new TreeVertex
                {
                    Position = input.Offset + leaf.Center + (u * (cu * 2 - 1) + v * (cv * 2 - 1)) * half,
                    Normal = normal,
                    Color = color,
                    Uv = new Vector2(cu, cv),
                    Layer = layer,
                    Tree = input.Tree,
                    Branch = (ushort)leaf.Branch,
                    Sway = sway
                });
            }
            indices.Add(first); indices.Add(first + 1); indices.Add(first + 2);
            indices.Add(first); indices.Add(first + 2); indices.Add(first + 3);
        }
    }

    // Wind: nothing at the base, most at the top and on leaves; the trunk barely moves.
    private static ushort Sway(Vector3 point, float height, int level)
    {
        float up = Math.Clamp(point.Y / height, 0, 1);
        float amount = up * up * (level switch { 0 => 0.35f, 1 => 0.7f, 2 => 0.9f, _ => 1f });
        return (ushort)(amount * 65535);
    }

    private static Vector3 Tangent(Vector3[] points, int i)
    {
        var a = points[Math.Max(0, i - 1)];
        var b = points[Math.Min(points.Length - 1, i + 1)];
        var d = b - a;
        return d.LengthSquared() > 1e-10f ? Vector3.Normalize(d) : Vector3.UnitY;
    }

    /// <summary>RGB 0..1 (clamped) and an alpha byte into RGBA8.</summary>
    public static uint Pack(Vector3 rgb, byte alpha)
    {
        uint r = (uint)Math.Clamp(rgb.X * 255, 0, 255), g = (uint)Math.Clamp(rgb.Y * 255, 0, 255), b = (uint)Math.Clamp(rgb.Z * 255, 0, 255);
        return r | g << 8 | b << 16 | (uint)alpha << 24;
    }

    /// <summary>A unit normal as four signed bytes (x, y, z, 0).</summary>
    public static uint PackNormal(Vector3 n)
    {
        static uint Component(float v) => (uint)(byte)(sbyte)Math.Clamp(MathF.Round(v * 127), -127, 127);
        return Component(n.X) | Component(n.Y) << 8 | Component(n.Z) << 16;
    }
}
