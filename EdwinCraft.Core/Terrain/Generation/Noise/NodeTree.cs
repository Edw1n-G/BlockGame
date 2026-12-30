namespace EdwinCraft.Core.Terrain.Generation.Noise;

/// <summary>
/// One node of an encoded FastNoise2 node tree (the text the Node Editor copies). The library decodes the text itself;
/// this is for code that needs to know what a tree is made of, see <see cref="TerrainNoise"/>.
/// </summary>
internal sealed class NodeTree
{
    /// <summary>Node kinds by their number in FastNoise2 1.1.1, as far as something here asks for them.</summary>
    public enum Kind : byte
    {
        Gradient = 4, Simplex = 6, Perlin = 8, Value = 9, CellularDistance = 11, CellularLookup = 12, FractalFBm = 13,
        Add = 21, Subtract = 22, Multiply = 23, MinSmooth = 28, DomainAxisScale = 36, SeedOffset = 37, DomainRotatePlane = 46
    }

    /// <summary>An input that takes a number or another node.</summary>
    public readonly record struct Input(NodeTree? Node, float Number);

    private readonly Dictionary<int, uint> _variables = [];
    private readonly Dictionary<int, Input> _inputs = [];

    public Kind Type { get; }
    /// <summary>The nodes this one cannot do without.</summary>
    public List<NodeTree> Sources { get; } = [];

    private NodeTree(Kind type) => Type = type;

    public float Float(int index, float normal) => _variables.TryGetValue(index, out uint bits) ? BitConverter.UInt32BitsToSingle(bits) : normal;
    public int Int(int index, int normal) => _variables.TryGetValue(index, out uint bits) ? (int)bits : normal;
    public Input InputAt(int index, float normal) => _inputs.TryGetValue(index, out var input) ? input : new(null, normal);

    /// <summary>Reads an encoded tree; null when the text is not one.</summary>
    public static NodeTree? Decode(string encoded)
    {
        if (Bytes(encoded) is not { } data) return null;
        try { return new Reader(data).Node(); }
        catch (InvalidDataException) { return null; }
    }

    // Base64 in which '@' and a digit stand for a run of at least two 'A'.
    private static byte[]? Bytes(string encoded)
    {
        const string digits = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < encoded.Length; i++)
        {
            if (encoded[i] != '@') { text.Append(encoded[i]); continue; }
            int more = ++i < encoded.Length ? digits.IndexOf(encoded[i]) : -1;
            if (more < 0) return null;
            text.Append('A', more + 3);
        }
        try { return Convert.FromBase64String(text.ToString()); }
        catch (FormatException) { return null; }
    }

    private sealed class Reader(byte[] data)
    {
        private const byte Reference = 0xFF;
        private readonly List<NodeTree> _finished = [];
        private int _at, _openEnds;

        // A member starts with a byte: what it is in the low three bits, which one in the others.
        private enum Member { Variable, Sources, InputNode, InputNumber, End }

        public NodeTree Node()
        {
            byte type = Byte();
            if (type == Reference)
            {
                int index = Byte() | Byte() << 8;
                return index < _finished.Count ? _finished[index] : throw new InvalidDataException();
            }
            var node = new NodeTree((Kind)type);
            while (true)
            {
                var (member, index) = Next();
                switch (member)
                {
                    case Member.Variable: node._variables[index] = Word(); break;
                    case Member.Sources: for (int i = 0; i < index; i++) node.Sources.Add(Node()); break;
                    case Member.InputNode: node._inputs[index] = new(Node(), 0); break;
                    case Member.InputNumber: node._inputs[index] = new(null, BitConverter.UInt32BitsToSingle(Word())); break;
                    case Member.End: _finished.Add(node); return node;
                    default: throw new InvalidDataException();
                }
            }
        }

        // One end byte can close several nodes.
        private (Member, int) Next()
        {
            if (_openEnds > 0) { _openEnds--; return (Member.End, 0); }
            byte value = Byte();
            var member = (Member)(value & 7);
            if (member == Member.End) _openEnds = value >> 3;
            return (member, value >> 3);
        }

        private byte Byte() => _at < data.Length ? data[_at++] : throw new InvalidDataException();
        private uint Word() => (uint)(Byte() | Byte() << 8 | Byte() << 16 | Byte() << 24);
    }
}
