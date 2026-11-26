using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Tests;

public class BoundedConcurrentPoolTests
{
    [Fact]
    public void ConcurrentReturnsKeepAtMostTheConfiguredNumberOfBuffers()
    {
        const int limit = 8;
        var pool = new BoundedConcurrentPool<List<byte>>(limit);
        Parallel.For(0, 200, i => pool.Enqueue(new List<byte>(60_000) { (byte)i }));

        Assert.Equal(limit, pool.Count);
        Assert.Equal(limit, pool.Count());
        int consumed = 0;
        while (pool.TryDequeue(out var list))
        {
            Assert.Single(list);
            consumed++;
        }
        Assert.Equal(limit, consumed);
        Assert.Empty(pool);
        Assert.True(pool.IsEmpty);
    }
}
