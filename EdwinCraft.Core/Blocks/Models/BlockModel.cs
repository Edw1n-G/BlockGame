using System.Numerics;
using System.Text.Json;
using EdwinCraft.Core.Characters;

namespace EdwinCraft.Core.Blocks.Models;

/// <summary>A corner of a <see cref="ModelQuad"/>: its place in the cell (0 to 1 is inside), texture coordinates from the lower left, and brightness.</summary>
public readonly record struct ModelCorner(Vector3 Position, Vector2 Uv, float Shade);

/// <summary>Four corners, counter-clockwise seen from outside. In a triangle the last two are the same.</summary>
/// <param name="Texture">Name of a block texture, "core:wheat".</param>
/// <param name="TwoSided">Whether it is seen from behind too, like a leaf.</param>
/// <param name="IsDetail">Whether it is only drawn near the player.</param>
public sealed record ModelQuad(ModelCorner A, ModelCorner B, ModelCorner C, ModelCorner D, string Texture, bool TwoSided, bool IsDetail = false)
{
    public ReadOnlySpan<ModelCorner> Corners => new[] { A, B, C, D };

    /// <summary>Unit length; zero for a quad without an area.</summary>
    public Vector3 Normal
    {
        get
        {
            var across = Vector3.Cross(C.Position - A.Position, D.Position - B.Position);
            return across.LengthSquared() > 1e-12f ? Vector3.Normalize(across) : Vector3.Zero;
        }
    }

    /// <summary>The same quad after quarter turns around the middle of the cell.</summary>
    public ModelQuad Turned(int quarters)
    {
        ModelCorner Turn(ModelCorner corner)
        {
            var (x, z) = (corner.Position.X - 0.5f, corner.Position.Z - 0.5f);
            for (int i = 0; i < quarters; i++) (x, z) = (z, -x);
            return corner with { Position = new(x + 0.5f, corner.Position.Y, z + 0.5f) };
        }
        return this with { A = Turn(A), B = Turn(B), C = Turn(C), D = Turn(D) };
    }
}

/// <summary>
/// The shape of a block that is no cube, read from a binary glTF file (<c>Content/&lt;Namespace&gt;/Models/*.glb</c>) as Blender and
/// Blockbench write it. One unit is one block, the cell reaches from (0, 0, 0) to (1, 1, 1), y is up. The name of a material
/// is the block texture it shows, <c>doubleSided</c> makes leaves, and vertex colors darken (their red channel counts).
/// What hangs on nodes with "detail" in their name is left out far away.
/// </summary>
public sealed class BlockModel
{
    /// <summary>How far a model may reach out of its cell, in blocks: culling knows only whole chunks.</summary>
    public const float Overhang = 0.25f;

    /// <summary>First the details, then what is drawn at every distance.</summary>
    public IReadOnlyList<ModelQuad> Quads { get; }
    public int DetailCount { get; }
    /// <summary>The texture on most of its surface.</summary>
    public string MainTexture => Quads.GroupBy(quad => quad.Texture)
        .MaxBy(quads => quads.Sum(quad => Vector3.Cross(quad.C.Position - quad.A.Position, quad.D.Position - quad.B.Position).Length()))!.Key;
    public Vector3 Min { get; }
    public Vector3 Max { get; }

    public BlockModel(IReadOnlyList<ModelQuad> quads)
    {
        if (quads.Count == 0) throw new FormatException("the model has no triangles");
        Quads = [.. quads.OrderBy(quad => quad.IsDetail ? 0 : 1)];
        DetailCount = quads.Count(quad => quad.IsDetail);
        Min = new(float.MaxValue);
        Max = new(float.MinValue);
        foreach (var quad in quads)
            foreach (var corner in quad.Corners)
                (Min, Max) = (Vector3.Min(Min, corner.Position), Vector3.Max(Max, corner.Position));
        // Written so that a number that is none fails, too.
        if (!(Min.X >= -Overhang && Min.Y >= -Overhang && Min.Z >= -Overhang && Max.X <= 1 + Overhang && Max.Y <= 1 + Overhang && Max.Z <= 1 + Overhang))
            throw new FormatException($"the model reaches from {Min} to {Max}, but may leave its cell (0 to 1) by {Overhang} at most");
    }

    public static BlockModel Parse(byte[] glb, string name)
    {
        try { return new(Read(glb)); }
        catch (Exception e) when (e is FormatException or JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException or ArgumentException)
        {
            throw new InvalidDataException($"{name}: not a usable block model ({e.Message})", e);
        }
    }

    private static List<ModelQuad> Read(byte[] glb)
    {
        var (json, bin) = GltfMesh.Open(glb);
        using (json)
        {
            var root = json.RootElement;
            var reader = new GltfMesh.Accessors(root, bin);
            var nodes = root.GetProperty("nodes");
            var parentOf = new Dictionary<int, int>();
            for (int i = 0; i < nodes.GetArrayLength(); i++)
                if (nodes[i].TryGetProperty("children", out var children))
                    foreach (var child in children.EnumerateArray()) parentOf[child.GetInt32()] = i;
            var quads = new List<ModelQuad>();
            for (int i = 0; i < nodes.GetArrayLength(); i++)
                if (nodes[i].TryGetProperty("mesh", out var mesh))
                {
                    bool detail = nodes[i].TryGetProperty("name", out var name) && name.GetString()?.Contains("detail", StringComparison.OrdinalIgnoreCase) == true;
                    foreach (var primitive in root.GetProperty("meshes")[mesh.GetInt32()].GetProperty("primitives").EnumerateArray())
                        Read(root, reader, primitive, GltfMesh.GlobalTransform(nodes, parentOf, i), detail, quads);
                }
            return quads;
        }
    }

    private static void Read(JsonElement root, GltfMesh.Accessors reader, JsonElement primitive, Matrix4x4 place, bool detail, List<ModelQuad> quads)
    {
        if (primitive.TryGetProperty("mode", out var mode) && mode.GetInt32() != 4) throw new FormatException("only triangles are supported");
        if (!primitive.TryGetProperty("material", out var number)) throw new FormatException("a part has no material, whose name says which texture it shows");
        var material = root.GetProperty("materials")[number.GetInt32()];
        string texture = material.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "";
        // Blender numbers materials of the same name: "core:wheat.001".
        if (texture.Length > 4 && texture[^4] == '.' && texture[^3..].All(char.IsAsciiDigit)) texture = texture[..^4];
        bool twoSided = material.TryGetProperty("doubleSided", out var sided) && sided.GetBoolean();

        var attributes = primitive.GetProperty("attributes");
        float[] positions = reader.Floats(attributes.GetProperty("POSITION").GetInt32(), 3);
        float[] uvs = reader.Floats(attributes.GetProperty("TEXCOORD_0").GetInt32(), 2);
        float[]? colors = null;
        int channels = 0;
        if (attributes.TryGetProperty("COLOR_0", out var color)) colors = reader.Floats(color.GetInt32(), channels = reader.Components(color.GetInt32()));
        // A mirrored part would be inside out.
        bool mirrored = place.GetDeterminant() < 0;

        ModelCorner Corner(int i)
        {
            var uv = new Vector2(uvs[i * 2], 1 - uvs[i * 2 + 1]);
            // Written so that a number that is none fails, too.
            if (!(uv.X >= -0.001f && uv.X <= 1.001f && uv.Y >= -0.001f && uv.Y <= 1.001f)) throw new FormatException($"texture coordinates {uv} lie outside the picture, which does not repeat");
            return new(Vector3.Transform(new(positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]), place),
                Vector2.Clamp(uv, Vector2.Zero, Vector2.One), colors == null ? 1 : Math.Clamp(colors[i * channels], 0, 1));
        }

        int[] indices = primitive.TryGetProperty("indices", out var ia)
            ? Array.ConvertAll(reader.Floats(ia.GetInt32(), 1, normalizedInts: false), i => (int)i) : [.. Enumerable.Range(0, positions.Length / 3)];
        if (indices.Length % 3 != 0) throw new FormatException("a triangle is incomplete");
        for (int t = 0; t < indices.Length; t += 3)
        {
            var (a, b, c) = (Corner(indices[t]), Corner(indices[t + 1]), Corner(indices[t + 2]));
            var d = c;
            // Two triangles that share an edge and are hardly folded there are one quad, whichever corner the file starts them with.
            if (t + 5 < indices.Length && Joined(a, b, c, Corner(indices[t + 3]), Corner(indices[t + 4]), Corner(indices[t + 5])) is { } quad)
            {
                (a, b, c, d) = quad;
                t += 3;
            }
            quads.Add(mirrored ? new(a, d, c, b, texture, twoSided, detail) : new(a, b, c, d, texture, twoSided, detail));
        }
    }

    private static (ModelCorner, ModelCorner, ModelCorner, ModelCorner)? Joined(ModelCorner a, ModelCorner b, ModelCorner c, ModelCorner p, ModelCorner q, ModelCorner r)
    {
        Span<ModelCorner> first = [a, b, c], second = [p, q, r];
        for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++)
        {
            // The first runs from "end" over "tip" to "start", the second back from "start" to "end".
            var (start, end, tip) = (first[i], first[(i + 1) % 3], first[(i + 2) % 3]);
            if (second[j] != end || second[(j + 1) % 3] != start) continue;
            var other = second[(j + 2) % 3];
            // Up to about 40 degrees between them: the quad is drawn as the same two triangles, only its light is that of the middle.
            Vector3 edge = end.Position - start.Position, one = Vector3.Cross(edge, tip.Position - start.Position), two = Vector3.Cross(other.Position - start.Position, edge);
            if (!(Vector3.Dot(one, two) >= 0.77f * one.Length() * two.Length())) return null;
            // The card splits along the first and third corner.
            return (start, other, end, tip);
        }
        return null;
    }
}
