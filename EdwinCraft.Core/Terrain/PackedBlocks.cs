using System.Numerics;

namespace EdwinCraft.Core.Terrain;

/// <summary>
/// The blocks of a chunk that is only looked at now and then: the kinds in it once, and per block only which of them it is,
/// with as many bits as that takes. Most chunks need an eighth of the memory, those of a single kind next to none. Never
/// changes.
/// </summary>
internal sealed class PackedBlocks
{
    private const int MostKinds = 256;

    private readonly ushort[] _kinds;
    // 64 / _bits blocks to a word; empty with a single kind.
    private readonly ulong[] _words;
    private readonly int _bits, _wordShift;

    private PackedBlocks(ushort[] kinds, ulong[] words, int bits) =>
        (_kinds, _words, _bits, _wordShift) = (kinds, words, bits, bits == 0 ? 0 : 6 - BitOperations.Log2((uint)bits));

    public ushort this[int index]
    {
        get
        {
            if (_bits == 0) return _kinds[0];
            int place = (index & (1 << _wordShift) - 1) * _bits;
            return _kinds[(int)(_words[index >> _wordShift] >> place) & (1 << _bits) - 1];
        }
    }

    /// <summary>Null when there are too many kinds to save anything.</summary>
    public static PackedBlocks? Pack(ReadOnlySpan<ushort> blocks)
    {
        Span<ushort> kinds = stackalloc ushort[MostKinds];
        Span<byte> places = stackalloc byte[ChunkData.BlockCount];
        int count = 0;
        // Most blocks are of the same kind as the one before.
        for (int i = 0; i < places.Length;)
        {
            int run = blocks[i..].IndexOfAnyExcept(blocks[i]);
            if (run < 0) run = blocks.Length - i;
            int kind = kinds[..count].IndexOf(blocks[i]);
            if (kind < 0)
            {
                if (count == MostKinds) return null;
                kinds[kind = count++] = blocks[i];
            }
            places.Slice(i, run).Fill((byte)kind);
            i += run;
        }
        int bits = count == 1 ? 0 : count <= 2 ? 1 : count <= 4 ? 2 : count <= 16 ? 4 : 8;
        var words = new ulong[places.Length * bits / 64];
        for (int word = 0, i = 0; word < words.Length; word++)
        {
            ulong value = 0;
            for (int place = 0; place < 64; place += bits) value |= (ulong)places[i++] << place;
            words[word] = value;
        }
        return new(kinds[..count].ToArray(), words, bits);
    }

    public void Unpack(Span<ushort> blocks)
    {
        if (_bits == 0)
        {
            blocks[..ChunkData.BlockCount].Fill(_kinds[0]);
            return;
        }
        int mask = (1 << _bits) - 1, i = 0;
        foreach (ulong word in _words)
        {
            ulong value = word;
            for (int place = 0; place < 64; place += _bits, value >>= _bits) blocks[i++] = _kinds[(int)value & mask];
        }
    }
}
