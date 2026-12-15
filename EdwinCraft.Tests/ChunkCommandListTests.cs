using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Graphics.Chunks;

namespace EdwinCraft.Tests;

public class ChunkCommandListTests
{
    [Fact]
    public void SlabsFollowNearestVisibleChunkAndKeepChunkCommandsAdjacent()
    {
        var allocator = new MeshPageAllocator(64, 2, 2);
        allocator.TryAllocate(8, out var far);
        allocator.TryAllocate(3, out var near);
        allocator.TryAllocate(1, out var middle);
        var commands = new ChunkCommandList(2);
        foreach (int slab in allocator.SlabIds) commands.Register(slab, allocator.PagesPerSlab);
        commands.Begin();
        commands.Add(near!, 17); commands.Add(far!, 4); commands.Add(middle!, 31);
        var batches = commands.Visible.ToArray();
        Assert.Equal(near!.Runs[0].SlabId, batches[0].SlabId);
        Assert.Equal(far!.Runs[0].SlabId, batches[1].SlabId);
        Assert.Equal(new MeshDrawCommand(18, 1, 0, 17), batches[0].Commands[0]);
        Assert.Equal(new MeshDrawCommand(6, 1, 24, 31), batches[0].Commands[1]);
        Assert.Equal(48u, batches[1].Commands[0].Count);
        commands.Begin();
        Assert.Empty(commands.Visible.ToArray());
        commands.Add(far, 4);
        Assert.Single(commands.Visible.ToArray());
        Assert.Single(commands.Visible[0].Commands);
        commands.Begin(); commands.Remove(near.Runs[0].SlabId);
        commands.Add(far, 4);
        Assert.Single(commands.Visible.ToArray());
    }

    [Fact]
    public void OnlyVisibleDirectionGroupsAreDrawnAndNeighboursShareACommand()
    {
        // Pages of 4 faces; a hole splits the mesh into two runs (pages 2-3, then page 0).
        var allocator = new MeshPageAllocator(128, 4, 1);
        allocator.TryAllocate(4, out var first); allocator.TryAllocate(4, out _);
        allocator.TryAllocate(4, out var third); allocator.TryAllocate(4, out var last);
        allocator.Free(last!, 0); allocator.Free(first!, 0); allocator.Free(third!, 0);
        allocator.TryAllocate(10, out var mesh);
        var expected = new List<int>();
        foreach (var run in mesh!.Runs) for (int i = 0; i < run.UsedFaces; i++) expected.Add(run.FirstPage * 4 + i);
        // Group sizes 2, 3, 0, 1, 4, 0.
        var groups = new FaceGroups([0, 2, 5, 5, 6, 10, 10]);
        var commands = new ChunkCommandList(4); commands.Register(0, 4);
        for (int mask = 0; mask <= FaceGroups.AllVisible; mask++)
        {
            commands.Begin();
            commands.Add(mesh, 7, groups, mask);
            var wanted = new List<int>();
            for (int g = 0; g < 6; g++) if ((mask & 1 << g) != 0) for (int i = groups.Start(g); i < groups.Start(g + 1); i++) wanted.Add(expected[i]);
            var drawn = new List<int>();
            foreach (var batch in commands.Visible) foreach (var c in batch.Commands)
            {
                Assert.Equal(7u, c.BaseInstance);
                for (uint i = 0; i < c.Count / 6; i++) drawn.Add((int)(c.First / 6 + i));
            }
            Assert.Equal(wanted, drawn);
            Assert.Equal(wanted.Count, commands.Faces);
            Assert.True(commands.Visible.ToArray().Sum(b => b.Commands.Count) <= mesh.Runs.Length + 2);
        }
    }

    [Fact]
    public void FragmentedRunsUseAbsoluteOffsetsAndExcludeLastPagePadding()
    {
        var allocator = new MeshPageAllocator(64, 2, 1);
        allocator.TryAllocate(2, out var first); allocator.TryAllocate(2, out var hole);
        allocator.TryAllocate(2, out var third); allocator.TryAllocate(2, out var last);
        allocator.Free(first!, 0); allocator.Free(third!, 0);
        allocator.TryAllocate(3, out var fragmented);
        var commands = new ChunkCommandList(2); commands.Register(0, 4);
        commands.Add(fragmented!, 5);
        Assert.Equal(new[] { new MeshDrawCommand(12, 1, 24, 5), new MeshDrawCommand(6, 1, 0, 5) }, commands.Visible[0].Commands);
    }
}
