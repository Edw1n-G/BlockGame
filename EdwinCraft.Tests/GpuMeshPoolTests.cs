using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Tests;

public class GpuMeshPoolTests
{
    private sealed class Mesh(ulong bytes, bool reusable = true) : IChunkGpuMesh
    {
        public ulong AllocatedBytes => bytes;
        public bool CanReuse => reusable;
        public int Disposals;
        public int DisposeThread;
        public void Dispose() { Disposals++; DisposeThread = Environment.CurrentManagedThreadId; }
    }

    [Fact]
    public void ByteBudgetDisposesSurplusOnCallingThread()
    {
        using var pool = new GpuMeshPool(100);
        var first = new Mesh(60);
        var oversized = new Mesh(101);
        var exceedsRemaining = new Mesh(41);
        var second = new Mesh(40);
        var empty = new Mesh(0);
        foreach (var mesh in new[] { first, oversized, exceedsRemaining, second, empty })
            pool.Enqueue(new(mesh));
        Assert.Equal(2, pool.Count);
        Assert.Equal(100UL, pool.RetainedBytes);
        foreach (var mesh in new[] { oversized, exceedsRemaining, empty })
        {
            Assert.Equal(1, mesh.Disposals);
            Assert.Equal(Environment.CurrentManagedThreadId, mesh.DisposeThread);
        }
        Assert.Equal(0, first.Disposals);
        Assert.Equal(0, second.Disposals);
    }

    [Fact]
    public void CheckoutReleasesBudgetAndShutdownDoesNotDisposeCheckedOutMeshes()
    {
        var pool = new GpuMeshPool(100);
        var first = new Mesh(100);
        pool.Enqueue(new(first));
        Assert.True(pool.TryDequeue(out var checkout));
        Assert.Same(first, checkout.Mesh);
        Assert.Equal(0UL, pool.RetainedBytes);
        var second = new Mesh(100);
        pool.Enqueue(new(second));
        pool.Dispose();
        pool.Dispose();
        Assert.Equal(1, second.Disposals);
        Assert.Equal(0, first.Disposals);
        pool.Enqueue(checkout);
        Assert.Equal(1, first.Disposals);
        Assert.Equal(0, pool.Count);
        Assert.Equal(0UL, pool.RetainedBytes);
    }

    [Fact]
    public void MemoryPressureTrimsExistingBuffersAndBudgetRecovers()
    {
        using var pool = new GpuMeshPool();
        pool.UpdateAvailableMemory(800);
        Assert.Equal(100UL, pool.BudgetBytes);
        var first = new Mesh(60);
        var second = new Mesh(40);
        pool.Enqueue(new(first));
        pool.Enqueue(new(second));
        pool.UpdateAvailableMemory(320);
        Assert.Equal(1, first.Disposals);
        Assert.Equal(0, second.Disposals);
        Assert.Equal(40UL, pool.RetainedBytes);
        pool.UpdateAvailableMemory(null);
        Assert.Equal(1, second.Disposals);
        Assert.Equal(0UL, pool.RetainedBytes);
        pool.UpdateAvailableMemory(8000);
        Assert.Equal(1000UL, pool.BudgetBytes);
        pool.Enqueue(new(new Mesh(500)));
        pool.UpdateAvailableMemory(0);
        Assert.True(pool.IsEmpty);
    }

    [Fact]
    public void NonReusableAndDisabledPoolReturnsAreDisposed()
    {
        using var pool = new GpuMeshPool();
        var invalid = new Mesh(1, false);
        pool.Enqueue(new(invalid));
        Assert.Equal(1, invalid.Disposals);
        Assert.Equal(0, pool.Count);
        using var disabled = new GpuMeshPool();
        var valid = new Mesh(1);
        disabled.Enqueue(new(valid));
        Assert.Equal(1, valid.Disposals);
    }
}
