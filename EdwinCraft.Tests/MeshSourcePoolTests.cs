using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Tests;

public class MeshSourcePoolTests
{
    [Theory]
    [InlineData(1, 1024)]
    [InlineData(1024, 1024)]
    [InlineData(1025, 2048)]
    [InlineData(1_000_000, 1_000_000)]
    public void WordArraysAreLargeEnoughAndUsedAgain(int count, int length)
    {
        var pool = new MeshSourcePool();
        var words = pool.TakeWords(count);
        Assert.Equal(length, words.Length);
        pool.Return(null, null, words);
        if (count <= 1 << 17) Assert.Same(words, pool.TakeWords(count));
    }

    [Fact]
    public void AFarChunkGivesItsArraysBackOnceItIsMeshed()
    {
        var pool = new MeshSourcePool();
        var (blocks, air, words) = (pool.TakeBlocks(), pool.TakeAir(), pool.TakeWords(8));
        var blocky = ChunkData.Far(new ChunkCoord(0, 0, 0, 1), blocks, air, uniform: false, pool: pool);
        var smooth = ChunkData.Smooth(new ChunkCoord(0, 0, 0, 5), new(words, 0, 8), pool: pool);
        blocky.ReleaseMeshSource();
        smooth.ReleaseMeshSource();
        // Not twice, or two chunks would share an array.
        blocky.ReleaseMeshSource();
        smooth.ReleaseMeshSource();
        Assert.Same(blocks, pool.TakeBlocks());
        Assert.NotSame(blocks, pool.TakeBlocks());
        Assert.Same(air, pool.TakeAir());
        Assert.Same(words, pool.TakeWords(8));
        Assert.NotSame(words, pool.TakeWords(8));
    }
}
