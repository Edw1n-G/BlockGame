using System.Numerics;

namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>
/// Arrays that far chunks are meshed from. They are done with them as soon as the mesh is on the card, and a view holds
/// over a hundred thousand far chunks: fresh memory for each took longer than filling it.
/// </summary>
internal sealed class MeshSourcePool
{
    /// <summary>Arrays kept per kind and size, about what workers make between two frames.</summary>
    private const int Kept = 64;
    // Words come in powers of two from this one on.
    private const int LeastWords = 1024, WordSizes = 8;

    // Blocks have a pool of their own: whoever still reads an array that is used again finds block ids in it.
    private readonly BoundedConcurrentPool<ushort[]> _blocks = new(Kept);
    private readonly BoundedConcurrentPool<uint[]> _air = new(Kept);
    private readonly BoundedConcurrentPool<uint[]>[] _words = [.. Enumerable.Range(0, WordSizes).Select(_ => new BoundedConcurrentPool<uint[]>(Kept))];

    // None of these are cleared.
    public ushort[] TakeBlocks() => _blocks.TryDequeue(out var blocks) ? blocks : GC.AllocateUninitializedArray<ushort>(ChunkData.BlockCount);
    public uint[] TakeAir() => _air.TryDequeue(out var air) ? air : new uint[Meshing.RowMasks.Length];

    /// <summary>An array of at least <paramref name="count"/> words.</summary>
    public uint[] TakeWords(int count)
    {
        int size = SizeOf(count);
        if (size >= WordSizes) return new uint[count];
        return _words[size].TryDequeue(out var words) ? words : GC.AllocateUninitializedArray<uint>(LeastWords << size);
    }

    /// <summary>Takes back arrays from here that nobody needs any more.</summary>
    public void Return(ushort[]? blocks, uint[]? air, uint[]? words)
    {
        if (blocks is not null) _blocks.Enqueue(blocks);
        if (air is not null) _air.Enqueue(air);
        if (words is not null && SizeOf(words.Length) is < WordSizes and var size) _words[size].Enqueue(words);
    }

    private static int SizeOf(int count) => BitOperations.Log2(BitOperations.RoundUpToPowerOf2((uint)Math.Max(count, LeastWords)) / LeastWords);
}
