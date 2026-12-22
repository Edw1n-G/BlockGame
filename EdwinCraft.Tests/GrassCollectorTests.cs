using System.Numerics;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Graphics.Chunks;

namespace EdwinCraft.Tests;

public class GrassCollectorTests
{
    [Fact]
    public void Jobs_CoverExactlyTheTopFaces_AcrossRunsAndSlabs()
    {
        // 512 faces in slab 0, page 3, then the rest in slab 1, page 0; the first 600 records are top faces.
        MeshPageAllocator.Run[] runs = [new(0, 3, 1, 512), new(1, 0, 1, 300)];
        var jobs = new Dictionary<int, List<GrassCollector.Job>>();
        GrassCollector.AddJobs(runs, 512, 600, 16, -32, 48, jobs);

        Assert.Equal(Enumerable.Range(3 * 512, 512), Records(jobs[0]));
        Assert.Equal(Enumerable.Range(0, 88), Records(jobs[1]));
        Assert.All(jobs.Values.SelectMany(list => list), job => Assert.Equal((16, -32, 48), (job.X, job.Y, job.Z)));
    }

    [Fact]
    public void Jobs_AreEmpty_ForAMeshWithoutTopFaces()
    {
        var jobs = new Dictionary<int, List<GrassCollector.Job>>();
        GrassCollector.AddJobs([new(0, 0, 1, 10)], 512, 0, 0, 0, 0, jobs);
        Assert.Empty(jobs.Values.SelectMany(list => list));
    }

    [Fact]
    public void Visibility_KeepsChunksWhoseGrassReachesIntoView()
    {
        // One plane: everything with y >= 0 is visible.
        Vector4[] planes = [new(0, 1, 0, 0)];
        Assert.True(GrassCollector.IsVisible(planes, new(0, -8, 0), 8, 0));
        Assert.True(GrassCollector.IsVisible(planes, new(0, -8.9f, 0), 8, 1));
        Assert.False(GrassCollector.IsVisible(planes, new(0, -9.1f, 0), 8, 1));
    }

    [Theory]
    [InlineData(64, 20, 64)]
    [InlineData(128, 5, 48)]
    [InlineData(16, 5, 16)]
    public void Radius_StaysInsideTheMeshedChunks(int distance, int renderDistance, float expected) =>
        Assert.Equal(expected, EdwinCraft.Graphics.Renderer.GrassRadius(distance, renderDistance));

    private static IEnumerable<int> Records(IEnumerable<GrassCollector.Job> jobs) =>
        jobs.SelectMany(job => Enumerable.Range((int)(job.Records & 0xFFFFFF), (int)(job.Records >> 24) + 1));
}
