using System.Numerics;

namespace EdwinCraft.Core.Blocks.Models;

/// <summary>How a block uses a model (<c>properties.model</c>).</summary>
/// <param name="Turns">Whether each block of it is turned another way, so that a field does not look like a pattern.</param>
/// <param name="Sways">How far its top moves in the wind, 0 (not at all, the default) to 1.</param>
/// <param name="Quarter">Quarter turns all blocks of it get.</param>
public sealed record ModelUse(string Mesh, bool Turns, float Sways, int Quarter = 0);

/// <summary>
/// All block models of a registry in one table of quads, as the shaders read it (<c>block_model.glsl</c>). A block takes one run of
/// quads, or four runs, one for each way it can be turned. Chunk meshes only name the numbers of quads.
/// </summary>
public sealed class BlockModels
{
    /// <summary>Per corner x, y, z and the packed rest, then one word for the quad.</summary>
    public const int WordsPerQuad = 17;
    /// <summary>A face in a chunk mesh has 16 bits for the number.</summary>
    public const int MaxQuads = 1 << 16;
    private const uint TwoSidedBit = 1u << 16;
    private const int SwayShift = 17, SwaySteps = 15;

    private readonly Dictionary<ushort, Entry> _entries = new();
    private readonly List<ModelQuad> _quads = new();
    private readonly List<uint> _words = new(), _faces = new();

    /// <summary>A block's quads in the table.</summary>
    /// <param name="Count">Quads of one block.</param>
    /// <param name="Turns">1, or 4 when the same quads follow turned by one, two and three quarters.</param>
    public sealed record Entry(BlockModel Model, int First, int Count, int Turns)
    {
        /// <summary>The first quad of the block at a place in the world.</summary>
        public int FirstAt(int x, int y, int z)
        {
            if (Turns == 1) return First;
            uint hash = (uint)x * 0x9E3779B1u ^ (uint)y * 0x85EBCA77u ^ (uint)z * 0xC2B2AE3Du;
            hash = (hash ^ hash >> 15) * 0x2C1B3C6Du;
            return First + (int)(hash >> 30) * Count;
        }
    }

    public bool Any => _entries.Count > 0;
    /// <summary>The table for the graphics card.</summary>
    public ReadOnlySpan<uint> Words => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_words);
    /// <summary>For each quad the two words of a face in a chunk mesh, without place and light.</summary>
    internal ReadOnlySpan<uint> Faces => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_faces);

    public bool Has(ushort block) => _entries.ContainsKey(block);
    public Entry? Of(ushort block) => _entries.GetValueOrDefault(block);

    internal void Add(ushort block, BlockModel model, ModelUse use, Func<string, ushort> layerOf)
    {
        int turns = use.Turns ? 4 : 1, first = _quads.Count;
        if (first + model.Quads.Count * turns > MaxQuads) throw new InvalidDataException($"all block models together have more than {MaxQuads} quads");
        uint sway = (uint)MathF.Round(Math.Clamp(use.Sways, 0, 1) * SwaySteps) << SwayShift;
        for (int turn = 0; turn < turns; turn++)
            foreach (var original in model.Quads)
            {
                var quad = original.Turned((use.Quarter + turn) & 3);
                uint layer = layerOf(quad.Texture);
                _faces.Add(layer << 15 | (uint)MainFace(quad.Normal) << 12);
                _faces.Add((uint)_quads.Count << 16 | 1u << 15);
                foreach (var corner in quad.Corners)
                {
                    _words.Add(BitConverter.SingleToUInt32Bits(corner.Position.X));
                    _words.Add(BitConverter.SingleToUInt32Bits(corner.Position.Y));
                    _words.Add(BitConverter.SingleToUInt32Bits(corner.Position.Z));
                    // 4096 steps, so that the borders of texels are met exactly.
                    _words.Add((uint)MathF.Round(corner.Uv.X * 4096) | (uint)MathF.Round(corner.Uv.Y * 4096) << 13 | (uint)MathF.Round(corner.Shade * 63) << 26);
                }
                _words.Add(layer | (quad.TwoSided ? TwoSidedBit : 0) | sway);
                _quads.Add(quad);
            }
        _entries[block] = new(model, first, model.Quads.Count, turns);
    }

    private static int MainFace(Vector3 normal)
    {
        var size = Vector3.Abs(normal);
        return size.Y >= size.X && size.Y >= size.Z ? normal.Y >= 0 ? BlockRegistry.Top : BlockRegistry.Bottom
            : size.Z >= size.X ? normal.Z >= 0 ? BlockRegistry.Front : BlockRegistry.Back : normal.X >= 0 ? BlockRegistry.Right : BlockRegistry.Left;
    }
}
