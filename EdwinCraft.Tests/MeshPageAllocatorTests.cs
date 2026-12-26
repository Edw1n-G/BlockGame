using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Tests;

public class MeshPageAllocatorTests
{
    [Fact]
    public void GrowthPartialPagesAndFailureAreAtomic()
    {
        var a = new MeshPageAllocator(64, 2, 2);
        Assert.True(a.TryAllocate(11, out var first));
        Assert.Equal(2, a.SlabCount);
        Assert.Equal(6, a.UsedPages);
        Assert.Equal(8, a.PaddingBytes);
        Assert.False(a.TryAllocate(5, out _));
        Assert.Equal(6, a.UsedPages);
        a.Free(first!, 10);
        Assert.Equal(0, a.UsedPages);
        Assert.Empty(a.RetireEmpty(12.99));
        Assert.Equal(2, a.RetireEmpty(13).Length);
    }

    [Fact]
    public void FullestSlabWinsAndReuseCancelsRetirement()
    {
        var a = new MeshPageAllocator(64, 2, 2);
        a.TryAllocate(8, out var full);
        a.TryAllocate(2, out var partial);
        a.Free(full!, 0);
        a.TryAllocate(2, out var next);
        Assert.Equal(partial!.Runs[0].SlabId, next!.Runs[0].SlabId);
        Assert.Single(a.RetireEmpty(3));
        a.Free(partial, 4); a.Free(next, 4);
        a.TryAllocate(1, out var reused);
        Assert.Empty(a.RetireEmpty(100));
        a.MaxSlabs = 0;
        Assert.False(a.TryAllocate(100, out _));
        a.Free(reused!, 100);
        Assert.Throws<InvalidOperationException>(() => a.Free(reused!, 100));
        Assert.Throws<InvalidOperationException>(() => new MeshPageAllocator().Free(reused!, 100));
    }

    [Fact]
    public void RandomRemeshAndFragmentationNeverOverlapOrLeak()
    {
        var a = new MeshPageAllocator(1024, 4, 4);
        var live = new List<MeshPageAllocator.Allocation>();
        var random = new Random(715);
        for (int i = 0; i < 3000; i++)
        {
            if (live.Count > 0 && random.Next(3) == 0)
            { int index = random.Next(live.Count); a.Free(live[index], i); live.RemoveAt(index); }
            else if (a.TryAllocate(random.Next(1, 80), out var allocation)) live.Add(allocation!);
            var occupied = new HashSet<(int, int)>();
            foreach (var mesh in live)
            {
                int faces = 0;
                foreach (var run in mesh.Runs)
                {
                    Assert.InRange(run.FirstPage + run.PageCount, 1, a.PagesPerSlab);
                    for (int p = 0; p < run.PageCount; p++) Assert.True(occupied.Add((run.SlabId, run.FirstPage + p)));
                    faces += run.UsedFaces;
                }
                Assert.Equal(mesh.FaceCount, faces);
            }
            Assert.Equal(occupied.Count, a.UsedPages);
            a.RetireEmpty(i);
        }
        foreach (var mesh in live) a.Free(mesh, 3000);
        a.RetireEmpty(3003);
        Assert.Equal(0, a.SlabCount);
        Assert.Equal(0, a.PaddingBytes);
    }

    [Fact]
    public void AMeshStaysInOnePieceWhereverThatFits()
    {
        var a = new MeshPageAllocator(1024, 4, 2); // 32 pages of 4 faces
        a.TryAllocate(4 * 8, out var first);
        a.TryAllocate(4 * 8, out _);
        a.TryAllocate(4 * 3, out var third);
        a.TryAllocate(4 * 8, out _);
        a.Free(first!, 0);
        a.Free(third!, 0);
        // Free now: pages 0-7, 16-18 and 27-31. The smallest piece that holds the mesh is taken.
        a.TryAllocate(4 * 3, out var small);
        Assert.Equal([new(0, 16, 3, 12)], small!.Runs.ToArray());
        a.TryAllocate(4 * 7, out var large);
        Assert.Equal([new(0, 0, 7, 28)], large!.Runs.ToArray());
        a.TryAllocate(4 * 6, out var split);
        Assert.Equal([new(0, 27, 5, 20), new(0, 7, 1, 4)], split!.Runs.ToArray());
        Assert.Equal(1, a.SlabCount);
    }

    // Far terrain takes all it gets; the ground around the player and edited chunks must still fit afterwards.
    [Fact]
    public void FarTerrainLeavesRoomForNearTerrain_AndNearForEdits()
    {
        var a = new MeshPageAllocator(maxSlabs: 1);
        int Fill(MeshUse use)
        {
            int pages = 0;
            for (; a.CanAllocate(MeshPageAllocator.PageFaces, use); pages++)
                Assert.True(a.TryAllocate(MeshPageAllocator.PageFaces, out _, far: use == MeshUse.Far));
            return pages;
        }
        int all = a.PagesPerSlab;
        Assert.Equal(all / 2, Fill(MeshUse.Far));
        Assert.Equal(all / 2, a.FarPages);
        Assert.Equal(all / 2 - all / 16, Fill(MeshUse.Near));
        Assert.Equal(all / 16, Fill(MeshUse.Edit));
        Assert.True(a.CanAllocate(0, MeshUse.Far)); // An empty mesh takes no room.
    }

    [Fact]
    public void FarReserve_CountsNearTerrainAlreadyLoaded_AndIsSmallInALargeBudget()
    {
        var a = new MeshPageAllocator(128 * 1024 * 1024, maxSlabs: 8);
        int slab = a.PagesPerSlab * MeshPageAllocator.PageFaces;
        a.TryAllocate(slab, out _); // Near terrain fills its 128 MB...
        for (int i = 0; i < 6; i++) Assert.True(a.TryAllocate(slab, out _, far: true));
        Assert.True(a.CanAllocate(slab / 2, MeshUse.Far)); // ...so far terrain may have the rest, but for the edits.
        a.TryAllocate(slab / 2, out var last, far: true);
        Assert.False(a.CanAllocate(slab / 2, MeshUse.Far));
        a.Free(last!, 0);
        Assert.Equal(6 * a.PagesPerSlab, a.FarPages);
    }
}
