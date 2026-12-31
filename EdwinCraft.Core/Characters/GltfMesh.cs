using System.Numerics;
using System.Text;
using System.Text.Json;

namespace EdwinCraft.Core.Characters;

/// <summary>
/// A skinned, textured character mesh read from a binary glTF 2.0 file (.glb), as Blender exports it. Only what
/// PS1-style characters need is read: one skinned mesh (all its triangle primitives), positions, normals, one UV set,
/// optional vertex colors, up to four joint weights per vertex, the skeleton's names, parents and rest positions,
/// and the base color texture as encoded image bytes (decoded by the app, which owns image libraries).
/// </summary>
public sealed class GltfMesh
{
    public required Vector3[] Positions { get; init; }
    public required Vector3[] Normals { get; init; }
    public required Vector2[] Uvs { get; init; }
    public required Vector3[] Colors { get; init; }
    public required (int A, int B, int C, int D)[] Joints { get; init; }
    public required Vector4[] Weights { get; init; }
    public required int[] Indices { get; init; }
    /// <summary>Skeleton in parent-first order; <see cref="Joints"/> index into it.</summary>
    public required string[] JointNames { get; init; }
    public required int[] JointParents { get; init; }
    /// <summary>Model-space position of each joint in the bind pose.</summary>
    public required Vector3[] JointRestPositions { get; init; }
    /// <summary>The base color texture as stored in the file (PNG or JPEG), or null.</summary>
    public byte[]? Texture { get; init; }

    public static GltfMesh Load(string path) => Parse(File.ReadAllBytes(path), path);

    public static GltfMesh Parse(byte[] glb, string name = "glb")
    {
        try { return ParseUnchecked(glb); }
        catch (Exception e) when (e is not FormatException and (JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException or ArgumentException))
        {
            throw new FormatException($"{name}: not a usable glTF character ({e.Message})", e);
        }
    }

    /// <summary>Splits a .glb into its description and its data.</summary>
    internal static (JsonDocument Json, ReadOnlyMemory<byte> Bin) Open(byte[] glb)
    {
        if (glb.Length < 20 || BitConverter.ToUInt32(glb, 0) != 0x46546C67) throw new FormatException("not a binary glTF (.glb) file");
        if (BitConverter.ToUInt32(glb, 4) != 2) throw new FormatException("only glTF 2.0 is supported");
        int offset = 12;
        JsonDocument? json = null;
        ReadOnlyMemory<byte> bin = default;
        while (offset + 8 <= glb.Length)
        {
            int length = BitConverter.ToInt32(glb, offset);
            uint type = BitConverter.ToUInt32(glb, offset + 4);
            var chunk = new ReadOnlyMemory<byte>(glb, offset + 8, length);
            if (type == 0x4E4F534A) json = JsonDocument.Parse(chunk);
            else if (type == 0x004E4942) bin = chunk;
            offset += 8 + length;
        }
        return (json ?? throw new FormatException("the .glb has no JSON chunk"), bin);
    }

    private static GltfMesh ParseUnchecked(byte[] glb)
    {
        var (json, bin) = Open(glb);
        using (json)
        {
            var root = json.RootElement;
            var reader = new Accessors(root, bin);
            var nodes = root.GetProperty("nodes");

            // The first node that has both a mesh and a skin.
            int meshIndex = -1, skinIndex = -1;
            foreach (var node in nodes.EnumerateArray())
                if (node.TryGetProperty("mesh", out var m) && node.TryGetProperty("skin", out var s)) { meshIndex = m.GetInt32(); skinIndex = s.GetInt32(); break; }
            if (meshIndex < 0) throw new FormatException("no skinned mesh: parent the mesh to an armature before exporting");

            var skin = root.GetProperty("skins")[skinIndex];
            int[] jointNodes = skin.GetProperty("joints").EnumerateArray().Select(j => j.GetInt32()).ToArray();
            var parentOf = new Dictionary<int, int>();
            for (int i = 0; i < nodes.GetArrayLength(); i++)
                if (nodes[i].TryGetProperty("children", out var children))
                    foreach (var c in children.EnumerateArray()) parentOf[c.GetInt32()] = i;

            // Rest positions: the inverse of each inverse bind matrix holds the joint's bind transform.
            var rest = new Vector3[jointNodes.Length];
            if (skin.TryGetProperty("inverseBindMatrices", out var ibmAccessor))
            {
                var ibm = reader.Floats(ibmAccessor.GetInt32(), 16);
                for (int j = 0; j < jointNodes.Length; j++)
                {
                    var m = ColumnMajor(ibm, j * 16);
                    if (!Matrix4x4.Invert(m, out var bind)) throw new FormatException("an inverse bind matrix cannot be inverted");
                    rest[j] = bind.Translation;
                }
            }
            else
                for (int j = 0; j < jointNodes.Length; j++) rest[j] = GlobalTransform(nodes, parentOf, jointNodes[j]).Translation;

            // Parent-first order, so the animator can walk the list once.
            var jointOfNode = jointNodes.Select((n, j) => (n, j)).ToDictionary(p => p.n, p => p.j);
            int JointParent(int j)
            {
                for (int n = jointNodes[j]; parentOf.TryGetValue(n, out int p); n = p)
                    if (jointOfNode.TryGetValue(p, out int pj)) return pj;
                return -1;
            }
            var order = new List<int>();
            var placed = new bool[jointNodes.Length];
            while (order.Count < jointNodes.Length)
            {
                bool progress = false;
                for (int j = 0; j < jointNodes.Length; j++)
                {
                    if (placed[j]) continue;
                    int p = JointParent(j);
                    if (p >= 0 && !placed[p]) continue;
                    placed[j] = true; order.Add(j); progress = true;
                }
                if (!progress) throw new FormatException("the skeleton has a cycle");
            }
            var newIndex = new int[jointNodes.Length];
            for (int k = 0; k < order.Count; k++) newIndex[order[k]] = k;

            var positions = new List<Vector3>(); var normals = new List<Vector3>(); var uvs = new List<Vector2>();
            var colors = new List<Vector3>(); var joints = new List<(int, int, int, int)>(); var weights = new List<Vector4>();
            var indices = new List<int>();
            byte[]? texture = null;
            foreach (var primitive in root.GetProperty("meshes")[meshIndex].GetProperty("primitives").EnumerateArray())
            {
                if (primitive.TryGetProperty("mode", out var mode) && mode.GetInt32() != 4) continue; // Triangles only.
                var attributes = primitive.GetProperty("attributes");
                int baseVertex = positions.Count;
                var pos = reader.Floats(attributes.GetProperty("POSITION").GetInt32(), 3);
                int count = pos.Length / 3;
                float[]? nrm = attributes.TryGetProperty("NORMAL", out var na) ? reader.Floats(na.GetInt32(), 3) : null;
                float[]? uv = attributes.TryGetProperty("TEXCOORD_0", out var ua) ? reader.Floats(ua.GetInt32(), 2) : null;
                float[]? col = attributes.TryGetProperty("COLOR_0", out var ca) ? reader.Floats(ca.GetInt32(), reader.Components(ca.GetInt32())) : null;
                int colStride = col != null ? col.Length / count : 0;
                float[] jnt = reader.Floats(attributes.GetProperty("JOINTS_0").GetInt32(), 4, normalizedInts: false);
                float[] wgt = reader.Floats(attributes.GetProperty("WEIGHTS_0").GetInt32(), 4);
                for (int v = 0; v < count; v++)
                {
                    positions.Add(new(pos[v * 3], pos[v * 3 + 1], pos[v * 3 + 2]));
                    normals.Add(nrm != null ? Vector3.Normalize(new(nrm[v * 3], nrm[v * 3 + 1], nrm[v * 3 + 2])) : Vector3.UnitY);
                    uvs.Add(uv != null ? new(uv[v * 2], uv[v * 2 + 1]) : Vector2.Zero);
                    colors.Add(col != null ? new(col[v * colStride], col[v * colStride + 1], col[v * colStride + 2]) : Vector3.One);
                    int J(int k) => newIndex[(int)jnt[v * 4 + k]];
                    joints.Add((J(0), J(1), J(2), J(3)));
                    var w = new Vector4(wgt[v * 4], wgt[v * 4 + 1], wgt[v * 4 + 2], wgt[v * 4 + 3]);
                    float sum = w.X + w.Y + w.Z + w.W;
                    weights.Add(sum > 1e-6f ? w / sum : new Vector4(1, 0, 0, 0));
                }
                if (primitive.TryGetProperty("indices", out var ia))
                    foreach (float i in reader.Floats(ia.GetInt32(), 1, normalizedInts: false)) indices.Add(baseVertex + (int)i);
                else
                    for (int i = 0; i < count; i++) indices.Add(baseVertex + i);
                texture ??= BaseColorTexture(root, primitive, bin);
            }

            return new GltfMesh
            {
                Positions = positions.ToArray(), Normals = normals.ToArray(), Uvs = uvs.ToArray(), Colors = colors.ToArray(),
                Joints = joints.ToArray(), Weights = weights.ToArray(), Indices = indices.ToArray(),
                JointNames = order.Select(j => nodes[jointNodes[j]].TryGetProperty("name", out var n) ? n.GetString() ?? $"joint{j}" : $"joint{j}").ToArray(),
                JointParents = order.Select(j => JointParent(j) is var p && p >= 0 ? newIndex[p] : -1).ToArray(),
                JointRestPositions = order.Select(j => rest[j]).ToArray(),
                Texture = texture,
            };
        }
    }

    private static byte[]? BaseColorTexture(JsonElement root, JsonElement primitive, ReadOnlyMemory<byte> bin)
    {
        if (!primitive.TryGetProperty("material", out var mi)) return null;
        var material = root.GetProperty("materials")[mi.GetInt32()];
        if (!material.TryGetProperty("pbrMetallicRoughness", out var pbr) || !pbr.TryGetProperty("baseColorTexture", out var bct)) return null;
        var texture = root.GetProperty("textures")[bct.GetProperty("index").GetInt32()];
        if (!texture.TryGetProperty("source", out var source)) return null;
        var image = root.GetProperty("images")[source.GetInt32()];
        if (!image.TryGetProperty("bufferView", out var bv)) return null; // External image files are not supported; pack textures into the .glb.
        var view = root.GetProperty("bufferViews")[bv.GetInt32()];
        int start = view.TryGetProperty("byteOffset", out var o) ? o.GetInt32() : 0;
        return bin.Slice(start, view.GetProperty("byteLength").GetInt32()).ToArray();
    }

    private static Matrix4x4 ColumnMajor(float[] m, int o) => new(
        m[o], m[o + 1], m[o + 2], m[o + 3],
        m[o + 4], m[o + 5], m[o + 6], m[o + 7],
        m[o + 8], m[o + 9], m[o + 10], m[o + 11],
        m[o + 12], m[o + 13], m[o + 14], m[o + 15]);

    private static Matrix4x4 LocalTransform(JsonElement node)
    {
        if (node.TryGetProperty("matrix", out var matrix)) return ColumnMajor(matrix.EnumerateArray().Select(e => e.GetSingle()).ToArray(), 0);
        var t = node.TryGetProperty("translation", out var tr) ? tr.EnumerateArray().Select(e => e.GetSingle()).ToArray() : [0f, 0, 0];
        var r = node.TryGetProperty("rotation", out var ro) ? ro.EnumerateArray().Select(e => e.GetSingle()).ToArray() : [0f, 0, 0, 1];
        var s = node.TryGetProperty("scale", out var sc) ? sc.EnumerateArray().Select(e => e.GetSingle()).ToArray() : [1f, 1, 1];
        return Matrix4x4.CreateScale(s[0], s[1], s[2]) * Matrix4x4.CreateFromQuaternion(new Quaternion(r[0], r[1], r[2], r[3]))
            * Matrix4x4.CreateTranslation(t[0], t[1], t[2]);
    }

    internal static Matrix4x4 GlobalTransform(JsonElement nodes, Dictionary<int, int> parentOf, int node)
    {
        var m = LocalTransform(nodes[node]);
        for (int n = node; parentOf.TryGetValue(n, out int p); n = p) m *= LocalTransform(nodes[p]);
        return m;
    }

    /// <summary>Reads accessors into floats, honouring strides and normalized integer types.</summary>
    internal sealed class Accessors(JsonElement root, ReadOnlyMemory<byte> bin)
    {
        public int Components(int index) => root.GetProperty("accessors")[index].GetProperty("type").GetString() switch
        {
            "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, "MAT4" => 16,
            var t => throw new FormatException($"accessor type {t} is not supported")
        };

        public float[] Floats(int index, int components, bool normalizedInts = true)
        {
            var accessor = root.GetProperty("accessors")[index];
            int count = accessor.GetProperty("count").GetInt32();
            int actual = Components(index);
            if (actual != components) throw new FormatException($"accessor {index} has {actual} components, expected {components}");
            int type = accessor.GetProperty("componentType").GetInt32();
            bool normalized = accessor.TryGetProperty("normalized", out var n) && n.GetBoolean();
            int size = type switch { 5126 or 5125 => 4, 5123 or 5122 => 2, 5121 or 5120 => 1, _ => throw new FormatException($"component type {type} is not supported") };
            var view = root.GetProperty("bufferViews")[accessor.GetProperty("bufferView").GetInt32()];
            int start = (view.TryGetProperty("byteOffset", out var vo) ? vo.GetInt32() : 0) + (accessor.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0);
            int stride = view.TryGetProperty("byteStride", out var st) ? st.GetInt32() : size * components;
            var span = bin.Span;
            var result = new float[count * components];
            for (int i = 0; i < count; i++)
                for (int c = 0; c < components; c++)
                {
                    int at = start + i * stride + c * size;
                    result[i * components + c] = type switch
                    {
                        5126 => BitConverter.ToSingle(span.Slice(at, 4)),
                        5125 => BitConverter.ToUInt32(span.Slice(at, 4)),
                        5123 => normalized && normalizedInts ? BitConverter.ToUInt16(span.Slice(at, 2)) / 65535f : BitConverter.ToUInt16(span.Slice(at, 2)),
                        5121 => normalized && normalizedInts ? span[at] / 255f : span[at],
                        5122 => BitConverter.ToInt16(span.Slice(at, 2)) / (normalized && normalizedInts ? 32767f : 1f),
                        _ => (sbyte)span[at] / (normalized && normalizedInts ? 127f : 1f),
                    };
                }
            return result;
        }
    }

    /// <summary>Writes a minimal .glb (used by tests and tools); <paramref name="json"/> must reference buffer 0 for <paramref name="bin"/>.</summary>
    public static byte[] Pack(string json, byte[] bin)
    {
        byte[] j = Encoding.UTF8.GetBytes(json);
        int jPad = (4 - j.Length % 4) % 4, bPad = (4 - bin.Length % 4) % 4;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(0x46546C67u); w.Write(2u); w.Write((uint)(12 + 8 + j.Length + jPad + 8 + bin.Length + bPad));
        w.Write((uint)(j.Length + jPad)); w.Write(0x4E4F534Au); w.Write(j); for (int i = 0; i < jPad; i++) w.Write((byte)' ');
        w.Write((uint)(bin.Length + bPad)); w.Write(0x004E4942u); w.Write(bin); for (int i = 0; i < bPad; i++) w.Write((byte)0);
        return ms.ToArray();
    }
}
