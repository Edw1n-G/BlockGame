using System.Runtime.InteropServices;
using System.Text;

namespace EdwinCraft.Graphics.Vulkan;

/// <summary>What a shader binding holds.</summary>
public enum BindingKind { Uniforms, Texture, StorageImage, StorageBuffer, AccelerationStructure }

/// <summary>A resource of a shader: its name, kind and where its binding number stands in the code.</summary>
/// <param name="BindingWord">Index of the word to change to renumber the binding.</param>
public sealed record SpirvBinding(string Name, BindingKind Kind, uint Binding, int BindingWord);

/// <summary>A uniform inside the block that collects them.</summary>
/// <param name="Stride">Bytes from one array element to the next; 0 when it is no array.</param>
public sealed record SpirvUniform(string Name, int Offset, int Size, int Stride);

/// <summary>A value passed from the vertex to the fragment stage.</summary>
public sealed record SpirvVarying(string Name, bool Output, int LocationWord);

/// <summary>
/// The parts of a compiled shader the renderer needs to know: uniform names with their offsets, and the numbers of
/// bindings and varyings. The compiler numbers each stage by itself, so <see cref="Shader"/> renumbers them here to
/// make the stages of a program agree. Only reads what the game's own GLSL compiles to, not all of SPIR-V.
/// </summary>
public sealed class SpirvModule
{
    private const uint Magic = 0x07230203;

    // Opcodes, decorations and storage classes from the SPIR-V specification.
    private const int OpName = 5, OpMemberName = 6, OpTypeBool = 20, OpTypeInt = 21, OpTypeFloat = 22, OpTypeVector = 23,
        OpTypeMatrix = 24, OpTypeImage = 25, OpTypeSampledImage = 27, OpTypeArray = 28, OpTypeRuntimeArray = 29, OpTypeStruct = 30,
        OpTypePointer = 32, OpConstant = 43, OpVariable = 59, OpDecorate = 71, OpMemberDecorate = 72,
        OpTypeAccelerationStructure = 5341;
    private const int ArrayStride = 6, MatrixStride = 7, Location = 30, Binding = 33, Offset = 35;
    private const int InputClass = 1, UniformClass = 2, OutputClass = 3;

    private readonly Dictionary<uint, string> _names = [];
    private readonly Dictionary<(uint, int), string> _memberNames = [];
    private readonly Dictionary<(uint, int), int> _decorations = [];
    private readonly Dictionary<(uint, int, int), int> _memberDecorations = [];
    private readonly Dictionary<uint, uint[]> _types = [];
    private readonly Dictionary<uint, uint> _constants = [];

    public uint[] Words { get; }
    public IReadOnlyList<SpirvBinding> Bindings { get; }
    public IReadOnlyList<SpirvVarying> Varyings { get; }
    public IReadOnlyList<SpirvUniform> Uniforms { get; } = [];
    /// <summary>Bytes of the uniform block; 0 when the shader has no uniforms.</summary>
    public int UniformBytes { get; }

    public SpirvModule(ReadOnlySpan<byte> code)
    {
        Words = MemoryMarshal.Cast<byte, uint>(code).ToArray();
        if (Words.Length < 5 || Words[0] != Magic) throw new InvalidDataException("Not a SPIR-V module.");

        var variables = new List<(uint Type, uint Id, uint Class)>();
        for (int at = 5; at < Words.Length;)
        {
            int length = (int)(Words[at] >> 16), code16 = (int)(Words[at] & 0xffff);
            if (length == 0) throw new InvalidDataException("Broken SPIR-V module.");
            var w = Words.AsSpan(at, length);
            switch (code16)
            {
                case OpName: _names[w[1]] = Text(w[2..]); break;
                case OpMemberName: _memberNames[(w[1], (int)w[2])] = Text(w[3..]); break;
                // The position is kept, not the value: renumbering writes there.
                case OpDecorate when length > 3: _decorations[(w[1], (int)w[2])] = at + 3; break;
                case OpMemberDecorate when length > 4: _memberDecorations[(w[1], (int)w[2], (int)w[3])] = at + 4; break;
                case OpConstant: _constants[w[2]] = w[3]; break;
                case OpVariable: variables.Add((w[1], w[2], w[3])); break;
                case >= OpTypeBool and <= OpTypePointer or OpTypeAccelerationStructure: _types[w[1]] = [(uint)code16, .. w[2..]]; break;
            }
            at += length;
        }

        var bindings = new List<SpirvBinding>();
        var varyings = new List<SpirvVarying>();
        foreach (var (type, id, storage) in variables)
        {
            uint targetId = _types[type][2];
            if (!_types.TryGetValue(targetId, out uint[]? target)) continue; // A shader's own variable, such as a ray.
            if (_decorations.TryGetValue((id, Binding), out int bindingWord))
            {
                var kind = target[0] switch
                {
                    OpTypeSampledImage => BindingKind.Texture,
                    OpTypeImage => BindingKind.StorageImage,
                    OpTypeAccelerationStructure => BindingKind.AccelerationStructure,
                    _ => storage == UniformClass ? BindingKind.Uniforms : BindingKind.StorageBuffer
                };
                // Blocks without an instance name leave the variable's name empty; the type carries it.
                string name = _names.GetValueOrDefault(id, "") is { Length: > 0 } own ? own : _names.GetValueOrDefault(targetId, "");
                bindings.Add(new(name, kind, Words[bindingWord], bindingWord));
                if (kind != BindingKind.Uniforms) continue;
                if (UniformBytes > 0) throw new InvalidDataException("A shader stage has more than one uniform block.");
                Uniforms = Members(targetId, target);
                UniformBytes = (Uniforms.Max(u => u.Offset + u.Size) + 15) & ~15;
            }
            else if (storage is InputClass or OutputClass && _decorations.TryGetValue((id, Location), out int locationWord))
            {
                if (target[0] is OpTypeArray or OpTypeMatrix or OpTypeStruct)
                    throw new InvalidDataException($"'{_names[id]}' takes more than one location, which passing values by name does not support.");
                varyings.Add(new(_names.GetValueOrDefault(id, ""), storage == OutputClass, locationWord));
            }
        }
        (Bindings, Varyings) = (bindings, varyings);
    }

    /// <summary>Changes the number of a binding or location.</summary>
    public void Renumber(int word, uint number) => Words[word] = number;

    private List<SpirvUniform> Members(uint structure, uint[] type)
    {
        var members = new List<SpirvUniform>();
        for (int i = 0; i < type.Length - 1; i++)
        {
            int matrixStride = _memberDecorations.TryGetValue((structure, i, MatrixStride), out int m) ? (int)Words[m] : 0;
            var (size, stride) = Measure(type[i + 1], matrixStride);
            members.Add(new(_memberNames[(structure, i)], (int)Words[_memberDecorations[(structure, i, Offset)]], size, stride));
        }
        return members;
    }

    private (int Size, int Stride) Measure(uint id, int matrixStride)
    {
        uint[] type = _types[id];
        switch ((int)type[0])
        {
            case OpTypeBool or OpTypeInt or OpTypeFloat: return (4, 0);
            case OpTypeVector: return ((int)type[2] * 4, 0);
            case OpTypeMatrix: return ((int)type[2] * matrixStride, 0);
            case OpTypeArray:
                int stride = (int)Words[_decorations[(id, ArrayStride)]];
                return ((int)_constants[type[2]] * stride, stride);
            default: throw new InvalidDataException($"Unsupported uniform type (SPIR-V opcode {type[0]}).");
        }
    }

    private static string Text(ReadOnlySpan<uint> words)
    {
        var bytes = MemoryMarshal.AsBytes(words);
        int end = bytes.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]);
    }
}
