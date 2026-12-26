using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;

namespace EdwinCraft.Tests;

public class PackedBlocksTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(256)]
    public void EveryBlockComesBack(int kinds)
    {
        var random = new Random(kinds);
        var names = Enumerable.Range(0, kinds).Select(i => (ushort)(i * 251)).ToArray();
        var blocks = new ushort[ChunkData.BlockCount];
        for (int i = 0; i < blocks.Length; i++) blocks[i] = names[i < kinds ? i : random.Next(kinds)];
        var packed = PackedBlocks.Pack(blocks)!;
        Assert.Equal(blocks, Enumerable.Range(0, blocks.Length).Select(i => packed[i]));
        var back = new ushort[ChunkData.BlockCount];
        packed.Unpack(back);
        Assert.Equal(blocks, back);
    }

    [Fact]
    public void TooManyKindsStayAsTheyAre() =>
        Assert.Null(PackedBlocks.Pack([.. Enumerable.Range(0, ChunkData.BlockCount).Select(i => (ushort)i)]));

    [Fact]
    public void ARestingChunkReadsAndChangesAsBefore()
    {
        var blocks = new ushort[ChunkData.BlockCount];
        for (int i = 0; i < 700; i++) blocks[i * 5] = (ushort)(i % 7);
        var expected = (ushort[])blocks.Clone();
        var data = new ChunkData(default, blocks);
        Assert.False(data.Rest(60_000)); // Just made: others may still need it.
        Assert.True(data.Rest(0));
        Assert.Equal(expected, data.Blocks);
        Assert.NotSame(blocks, data.Blocks);
        Assert.False(data.IsEmpty());
        Assert.False(data.HasEdits);
        var buffer = new ushort[ChunkData.BlockCount];
        Assert.Same(buffer, data.ReadBlocks(buffer));
        Assert.Equal(expected, buffer);

        long revision = data.MeshRevision;
        data.SetBlock(3, 4, 5, 99);
        expected[ChunkData.ToIndex(3, 4, 5)] = 99;
        Assert.Equal(expected, data.Blocks);
        Assert.Equal(99, data.GetBlock(3, 4, 5));
        Assert.True(data.MeshRevision > revision && data.HasEdits);
        Assert.Equal(expected, buffer.Select((b, i) => i == ChunkData.ToIndex(3, 4, 5) ? (ushort)99 : b));

        var air = new ChunkData(default);
        Assert.True(air.Rest(0));
        Assert.Null(air.Blocks);
    }
}
