using System.Numerics;

namespace EdwinCraft.Core.Characters;

/// <summary>
/// Turns a <see cref="CharacterModel"/> into triangles with per-vertex normals and colors (unindexed). Smooth shapes
/// average normals across gentle edges (Gouraud shading, like PS1 models); flat shapes and sharp edges stay faceted.
/// Positions are relative to the owning part's pivot.
/// </summary>
public static class CharacterMesh
{
    /// <summary>Floats per vertex: position (3), normal (3), color (3), texture coordinate (2), four part indices (4)
    /// and their weights (4). Shape-built vertices use one part with weight 1 and texture coordinate (0, 0).</summary>
    public const int Stride = 19;
    /// <summary>Edges sharper than this stay hard on smooth shapes (cone tips, caps, the rim of an open hair shell).</summary>
    public const float CreaseDegrees = 55f;

    private readonly record struct Corner(Vector3 Position, Vector3 Color);
    private readonly record struct Triangle(Corner A, Corner B, Corner C);

    public static float[] Build(CharacterModel model)
    {
        if (model.Skin is { } skin) return BuildSkin(skin);
        var data = new List<float>();
        var triangles = new List<Triangle>();
        for (int part = 0; part < model.Parts.Count; part++)
            foreach (var shape in model.Parts[part].Shapes)
            {
                triangles.Clear();
                AddShape(triangles, shape);
                Emit(data, triangles, shape.Look, part);
            }
        return data.ToArray();
    }

    /// <summary>How much larger <see cref="BoundingSphere"/> is than the rest pose, so it also holds stretched limbs, jumps and leans.</summary>
    public const float PoseMargin = 1.7f;

    /// <summary>
    /// A sphere in model space (before <see cref="CharacterModel.Scale"/>) that holds the model in every clip, for culling.
    /// <paramref name="data"/> is the model's <see cref="Build"/> result.
    /// </summary>
    public static (Vector3 Center, float Radius) BoundingSphere(CharacterModel model, ReadOnlySpan<float> data)
    {
        if (data.Length == 0) return (Vector3.Zero, 0);
        var pose = new CharacterAnimator(model).Pose;
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        for (int v = 0; v < data.Length; v += Stride)
        {
            var p = Posed(model, pose, data.Slice(v, Stride));
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        return ((min + max) / 2, (max - min).Length() / 2 * PoseMargin);
    }

    /// <summary>Model-space position of one <see cref="Build"/> vertex in <paramref name="pose"/>, as character.vert computes it.</summary>
    public static Vector3 Posed(CharacterModel model, Matrix4x4[] pose, ReadOnlySpan<float> vertex)
    {
        var position = new Vector3(vertex[0], vertex[1], vertex[2]);
        var sum = Vector3.Zero;
        for (int i = 0; i < 4; i++)
        {
            float weight = vertex[15 + i];
            if (weight == 0) continue;
            int part = (int)vertex[11 + i];
            sum += Vector3.Transform(position, model.InverseRest[part] * pose[part]) * weight;
        }
        return sum;
    }

    /// <summary>
    /// The vertex numbers of a <see cref="Build"/> result's triangles, sorted by the part that moves each triangle's first
    /// corner most.
    /// </summary>
    public static SortedDictionary<int, List<uint>> TrianglesByPart(ReadOnlySpan<float> data)
    {
        var parts = new SortedDictionary<int, List<uint>>();
        for (int v = 0; v < data.Length / Stride; v += 3)
        {
            var corner = data.Slice(v * Stride, Stride);
            int strongest = 0;
            for (int i = 1; i < 4; i++) if (corner[15 + i] > corner[15 + strongest]) strongest = i;
            int part = (int)corner[11 + strongest];
            if (!parts.TryGetValue(part, out var list)) parts[part] = list = [];
            list.AddRange([(uint)v, (uint)v + 1, (uint)v + 2]);
        }
        return parts;
    }

    /// <summary>Number of triangles the model draws.</summary>
    public static int TriangleCount(CharacterModel model) => Build(model).Length / (Stride * 3);

    private static void AddShape(List<Triangle> tris, CharacterShape shape)
    {
        switch (shape)
        {
            case PrismShape p: AddPrism(tris, p); break;
            case BallShape b: AddBall(tris, b); break;
            case BoxShape b: AddBox(tris, b); break;
            case MeshShape m:
                for (int i = 0; i + 2 < m.Triangles.Length; i += 3)
                    Add(tris, new(m.Vertices[m.Triangles[i]], m.Look.Color), new(m.Vertices[m.Triangles[i + 1]], m.Look.Color),
                        new(m.Vertices[m.Triangles[i + 2]], m.Look.Color));
                break;
        }
    }

    /// <summary>Unit vectors across an axis: "back" (towards -Z, or -Y for a front-pointing axis) and "left" (towards +X).</summary>
    private static (Vector3 Back, Vector3 Left) Basis(Vector3 axis)
    {
        var reference = MathF.Abs(Vector3.Dot(axis, Vector3.UnitZ)) < 0.95f ? -Vector3.UnitZ : -Vector3.UnitY;
        var back = Vector3.Normalize(reference - axis * Vector3.Dot(reference, axis));
        return (back, Vector3.Cross(back, axis));
    }

    /// <summary>Angles of a ring: <paramref name="arc"/> degrees centred on the back, turned by <paramref name="twist"/>.
    /// A full circle repeats its first point at the end so the loop closes.</summary>
    private static float[] RingAngles(int sides, float arc, float twist)
    {
        bool full = arc >= 360;
        var angles = new float[sides + 1];
        float start = full ? twist : twist - arc / 2;
        for (int i = 0; i <= sides; i++) angles[i] = (start + arc * i / sides) * MathF.PI / 180f;
        return angles;
    }

    private static void AddPrism(List<Triangle> tris, PrismShape p)
    {
        var axis = Vector3.Normalize(p.To - p.From);
        var (back, left) = Basis(axis);
        var angles = RingAngles(p.Sides, p.Arc, p.Twist);
        int ringCount = p.Radii.Length;
        var rings = new Corner[ringCount][];
        for (int r = 0; r < ringCount; r++)
        {
            float t = r / (float)(ringCount - 1);
            var center = p.Centers?[r] ?? Vector3.Lerp(p.From, p.To, t);
            var color = Vector3.Lerp(p.Look.Color, p.Look.ColorTo, t);
            rings[r] = new Corner[angles.Length];
            for (int i = 0; i < angles.Length; i++)
            {
                var dir = back * (MathF.Cos(angles[i]) * p.Squash) + left * MathF.Sin(angles[i]);
                rings[r][i] = new(center + dir * p.Radii[r], color);
            }
        }
        for (int r = 0; r + 1 < ringCount; r++)
            for (int i = 0; i < p.Sides; i++)
            {
                Add(tris, rings[r][i], rings[r + 1][i], rings[r + 1][i + 1]);
                Add(tris, rings[r][i], rings[r + 1][i + 1], rings[r][i + 1]);
            }
        if (p.Arc < 360) return; // Open shells have no caps.
        var from = new Corner(p.Centers?[0] ?? p.From, p.Look.Color);
        var to = new Corner(p.Centers?[^1] ?? p.To, p.Look.ColorTo);
        for (int i = 0; i < p.Sides; i++)
        {
            Add(tris, from, rings[0][i], rings[0][i + 1]);
            Add(tris, to, rings[^1][i + 1], rings[^1][i]);
        }
    }

    private static void AddBall(List<Triangle> tris, BallShape b)
    {
        var angles = RingAngles(b.Segments, b.Arc, b.Twist);
        float cut = b.Cut * MathF.PI / 180f;
        Corner Point(int ring, int segment)
        {
            float polar = cut * ring / b.Rings;
            float a = angles[segment];
            // Azimuth 0 is the back (-Z), increasing towards the left (+X).
            var unit = new Vector3(MathF.Sin(polar) * MathF.Sin(a), MathF.Cos(polar), -MathF.Sin(polar) * MathF.Cos(a));
            return new(b.Center + unit * b.Radius, Vector3.Lerp(b.Look.Color, b.Look.ColorTo, polar / MathF.PI));
        }
        for (int r = 0; r < b.Rings; r++)
            for (int s = 0; s < b.Segments; s++)
            {
                Corner a = Point(r, s), c = Point(r, s + 1), d = Point(r + 1, s), e = Point(r + 1, s + 1);
                Add(tris, a, c, d);
                Add(tris, c, e, d);
            }
    }

    private static void AddBox(List<Triangle> tris, BoxShape b)
    {
        var min = Vector3.Min(b.From, b.To);
        var max = Vector3.Max(b.From, b.To);
        Corner C(int x, int y, int z) => new(new(x == 0 ? min.X : max.X, y == 0 ? min.Y : max.Y, z == 0 ? min.Z : max.Z),
            y == 0 ? b.Look.ColorTo : b.Look.Color);
        void Quad(Corner a, Corner c, Corner d, Corner e)
        {
            Add(tris, a, c, d);
            Add(tris, a, d, e);
        }
        Quad(C(0, 1, 0), C(0, 1, 1), C(1, 1, 1), C(1, 1, 0)); // +Y
        Quad(C(0, 0, 0), C(1, 0, 0), C(1, 0, 1), C(0, 0, 1)); // -Y
        Quad(C(0, 0, 1), C(1, 0, 1), C(1, 1, 1), C(0, 1, 1)); // +Z
        Quad(C(1, 0, 0), C(0, 0, 0), C(0, 1, 0), C(1, 1, 0)); // -Z
        Quad(C(0, 0, 0), C(0, 0, 1), C(0, 1, 1), C(0, 1, 0)); // -X
        Quad(C(1, 0, 1), C(1, 0, 0), C(1, 1, 0), C(1, 1, 1)); // +X
    }

    private static void Add(List<Triangle> tris, Corner a, Corner b, Corner c)
    {
        // Cone tips and ball poles leave degenerate triangles.
        if (Vector3.Cross(b.Position - a.Position, c.Position - a.Position).LengthSquared() > 1e-12f) tris.Add(new(a, b, c));
    }

    private static Vector3 FaceNormal(Triangle t) =>
        Vector3.Normalize(Vector3.Cross(t.B.Position - t.A.Position, t.C.Position - t.A.Position));

    private static void Emit(List<float> data, List<Triangle> tris, ShapeLook look, int part)
    {
        var faces = new Vector3[tris.Count];
        for (int i = 0; i < tris.Count; i++) faces[i] = FaceNormal(tris[i]);
        // Faces around each corner position, for smoothing.
        Dictionary<(int, int, int), List<int>>? around = null;
        if (look.Smooth)
        {
            around = [];
            for (int i = 0; i < tris.Count; i++)
                foreach (var corner in Corners(tris[i]))
                {
                    var key = Key(corner.Position);
                    if (!around.TryGetValue(key, out var list)) around[key] = list = [];
                    list.Add(i);
                }
        }
        float crease = MathF.Cos(CreaseDegrees * MathF.PI / 180f);
        Span<Vector3> normals = stackalloc Vector3[3];
        for (int i = 0; i < tris.Count; i++)
        {
            var corners = Corners(tris[i]);
            for (int k = 0; k < 3; k++)
            {
                var n = faces[i];
                if (around != null)
                {
                    var sum = Vector3.Zero;
                    foreach (int j in around[Key(corners[k].Position)])
                        if (Vector3.Dot(faces[j], faces[i]) >= crease) sum += faces[j];
                    if (sum.LengthSquared() > 1e-12f) n = Vector3.Normalize(sum);
                }
                normals[k] = n;
            }
            for (int k = 0; k < 3; k++) Write(data, corners[k], normals[k], part);
            if (look.DoubleSided)
            {
                // The inside of an open shell: reversed winding, reversed normals.
                Write(data, corners[0], -normals[0], part);
                Write(data, corners[2], -normals[2], part);
                Write(data, corners[1], -normals[1], part);
            }
        }
    }

    private static Corner[] Corners(Triangle t) => [t.A, t.B, t.C];

    private static (int, int, int) Key(Vector3 p) =>
        ((int)MathF.Round(p.X * 1e4f), (int)MathF.Round(p.Y * 1e4f), (int)MathF.Round(p.Z * 1e4f));

    private static void Write(List<float> data, Corner c, Vector3 n, int part)
    {
        data.Add(c.Position.X); data.Add(c.Position.Y); data.Add(c.Position.Z);
        data.Add(n.X); data.Add(n.Y); data.Add(n.Z);
        data.Add(c.Color.X); data.Add(c.Color.Y); data.Add(c.Color.Z);
        data.Add(0); data.Add(0);
        data.Add(part); data.Add(0); data.Add(0); data.Add(0);
        data.Add(1); data.Add(0); data.Add(0); data.Add(0);
    }

    /// <summary>Expands the indexed .glb mesh; normals come from the file, so the artist's smooth and sharp edges stay.</summary>
    private static float[] BuildSkin(GltfMesh m)
    {
        var data = new float[m.Indices.Length * Stride];
        int o = 0;
        foreach (int i in m.Indices)
        {
            var p = m.Positions[i]; var n = m.Normals[i]; var c = m.Colors[i]; var uv = m.Uvs[i];
            var (a, b, d, e) = m.Joints[i]; var w = m.Weights[i];
            ReadOnlySpan<float> v = [p.X, p.Y, p.Z, n.X, n.Y, n.Z, c.X, c.Y, c.Z, uv.X, uv.Y, a, b, d, e, w.X, w.Y, w.Z, w.W];
            v.CopyTo(data.AsSpan(o));
            o += Stride;
        }
        return data;
    }
}
