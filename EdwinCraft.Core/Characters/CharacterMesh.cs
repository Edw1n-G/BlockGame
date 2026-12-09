using System.Numerics;

namespace EdwinCraft.Core.Characters;

/// <summary>
/// Turns a <see cref="CharacterModel"/> into flat-shaded triangles: every triangle gets its own three vertices
/// so faces stay crisp (the faceted look of N64/PS1 models). Positions are relative to the owning part's pivot.
/// </summary>
public static class CharacterMesh
{
    /// <summary>Floats per vertex: position (3), normal (3), color (3), part index (1).</summary>
    public const int Stride = 10;

    public static float[] Build(CharacterModel model)
    {
        var data = new List<float>();
        for (int part = 0; part < model.Parts.Count; part++)
            foreach (var shape in model.Parts[part].Shapes)
                AddShape(data, shape, part);
        return data.ToArray();
    }

    private static void AddShape(List<float> data, CharacterShape shape, int part)
    {
        switch (shape)
        {
            case PrismShape p: AddPrism(data, p, part); break;
            case BallShape b: AddBall(data, b, part); break;
            case BoxShape b: AddBox(data, b, part); break;
            case MeshShape m:
                for (int i = 0; i + 2 < m.Triangles.Length; i += 3)
                    AddTriangle(data, m.Vertices[m.Triangles[i]], m.Vertices[m.Triangles[i + 1]], m.Vertices[m.Triangles[i + 2]], m.Color, part);
                break;
        }
    }

    private static void AddPrism(List<float> data, PrismShape p, int part)
    {
        var axis = Vector3.Normalize(p.To - p.From);
        // A side vector perpendicular to the axis; prefer the model's forward (Z) so squash flattens front to back.
        var reference = MathF.Abs(Vector3.Dot(axis, Vector3.UnitZ)) < 0.9f ? Vector3.UnitZ : Vector3.UnitX;
        var u = Vector3.Normalize(Vector3.Cross(reference, axis)); // Across (left-right for an upright prism).
        var v = Vector3.Cross(axis, u);                             // Front-back, scaled by Squash.
        float twist = p.Twist * MathF.PI / 180f;
        var ring0 = new Vector3[p.Sides];
        var ring1 = new Vector3[p.Sides];
        for (int i = 0; i < p.Sides; i++)
        {
            float a = twist + MathF.Tau * i / p.Sides;
            var dir = u * MathF.Cos(a) + v * (MathF.Sin(a) * p.Squash);
            ring0[i] = p.From + dir * p.RadiusFrom;
            ring1[i] = p.To + dir * p.RadiusTo;
        }
        for (int i = 0; i < p.Sides; i++)
        {
            int j = (i + 1) % p.Sides;
            AddTriangle(data, ring0[i], ring0[j], ring1[j], p.Color, part);
            AddTriangle(data, ring0[i], ring1[j], ring1[i], p.Color, part);
            AddTriangle(data, p.From, ring0[j], ring0[i], p.Color, part); // Cap at From faces away from To.
            AddTriangle(data, p.To, ring1[i], ring1[j], p.Color, part);
        }
    }

    private static void AddBall(List<float> data, BallShape b, int part)
    {
        Vector3 Point(int ring, int segment)
        {
            float polar = MathF.PI * ring / b.Rings;
            float a = MathF.Tau * segment / b.Segments;
            var unit = new Vector3(MathF.Sin(polar) * MathF.Cos(a), MathF.Cos(polar), MathF.Sin(polar) * MathF.Sin(a));
            return b.Center + unit * b.Radius;
        }
        for (int r = 0; r < b.Rings; r++)
            for (int s = 0; s < b.Segments; s++)
            {
                Vector3 a = Point(r, s), c = Point(r, s + 1), d = Point(r + 1, s), e = Point(r + 1, s + 1);
                if (r > 0) AddTriangle(data, a, c, d, b.Color, part);
                if (r < b.Rings - 1) AddTriangle(data, c, e, d, b.Color, part);
            }
    }

    private static void AddBox(List<float> data, BoxShape b, int part)
    {
        var min = Vector3.Min(b.From, b.To);
        var max = Vector3.Max(b.From, b.To);
        Vector3 C(int x, int y, int z) => new(x == 0 ? min.X : max.X, y == 0 ? min.Y : max.Y, z == 0 ? min.Z : max.Z);
        void Quad(Vector3 a, Vector3 c, Vector3 d, Vector3 e)
        {
            AddTriangle(data, a, c, d, b.Color, part);
            AddTriangle(data, a, d, e, b.Color, part);
        }
        Quad(C(0, 1, 0), C(0, 1, 1), C(1, 1, 1), C(1, 1, 0)); // +Y
        Quad(C(0, 0, 0), C(1, 0, 0), C(1, 0, 1), C(0, 0, 1)); // -Y
        Quad(C(0, 0, 1), C(1, 0, 1), C(1, 1, 1), C(0, 1, 1)); // +Z
        Quad(C(1, 0, 0), C(0, 0, 0), C(0, 1, 0), C(1, 1, 0)); // -Z
        Quad(C(0, 0, 0), C(0, 0, 1), C(0, 1, 1), C(0, 1, 0)); // -X
        Quad(C(1, 0, 1), C(1, 0, 0), C(1, 1, 0), C(1, 1, 1)); // +X
    }

    private static void AddTriangle(List<float> data, Vector3 a, Vector3 b, Vector3 c, Vector3 color, int part)
    {
        var cross = Vector3.Cross(b - a, c - a);
        if (cross.LengthSquared() < 1e-12f) return; // Cone tips and ball poles leave degenerate triangles.
        var n = Vector3.Normalize(cross);
        foreach (var p in (ReadOnlySpan<Vector3>)[a, b, c])
        {
            data.Add(p.X); data.Add(p.Y); data.Add(p.Z);
            data.Add(n.X); data.Add(n.Y); data.Add(n.Z);
            data.Add(color.X); data.Add(color.Y); data.Add(color.Z);
            data.Add(part);
        }
    }
}
