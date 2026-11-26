using EdwinCraft.Benchmarks.Workloads;

namespace EdwinCraft.Tests;

public class FrustumBenchmarkWorkloadTests
{
    [Theory]
    [InlineData("distance-20")]
    [InlineData("distance-32")]
    public void HighDistanceScanMatchesIndependentPositiveCornerCheck(string scenario)
    {
        var workload = new FrustumWorkload(scenario);
        Assert.True(workload.Count > 10_000);
        int visible = workload.CountVisible();
        Assert.InRange(visible, 1, workload.Count - 1);
        Assert.Equal(workload.CountVisibleReference(), visible);
    }
}
