using EdwinCraft.Benchmarks.Workloads;

namespace EdwinCraft.Tests;

public class SelectionMovementWorkloadTests
{
    public static IEnumerable<object[]> ColdCases => WorkloadCatalog.SelectionCases.Select(id => new object[] { id });

    [Theory]
    [MemberData(nameof(ColdCases))]
    public void ColdPopulationMatchesOracleAndOwnsIndependentStorage(string id)
    {
        var (center, horizontal, vertical) = WorkloadCatalog.Selection(id);
        var expected = SelectionReference.Calculate(center, horizontal, vertical);
        var first = SelectionColdWorkload.Populate(center, horizontal, vertical);
        Assert.True(expected.SetEquals(first));
        first.Clear();
        Assert.True(expected.SetEquals(SelectionColdWorkload.Populate(center, horizontal, vertical)));
    }

    public static IEnumerable<object[]> Cases => SelectionMovementWorkload.Cases.Select(id => new object[] {id});
    [Theory]
    [MemberData(nameof(Cases))]
    public void ReferencePathReturnsToSameSetAndDoesEquivalentWork(string id)
    {
        var workload = new SelectionRebuildWorkload(id);
        var before = workload.Snapshot();
        long first = workload.Run();
        Assert.True(first > 0); Assert.True(before.SetEquals(workload.Snapshot()));
        Assert.Equal(first,workload.Run()); Assert.True(before.SetEquals(workload.Snapshot()));
        var candidate = new SelectionDeltaWorkload(id);
        SelectionCapacity? warmed = null;
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(first,candidate.Run());
            Assert.True(before.SetEquals(candidate.Snapshot()));
            var capacity = candidate.Capacity();
            Assert.Equal(before.Count, capacity.ActiveCount);
            Assert.True(capacity.ActiveCapacity >= capacity.ActiveCount);
            Assert.True(capacity.AddedCapacity >= capacity.AddedCount);
            Assert.True(capacity.RemovedCapacity >= capacity.RemovedCount);
            if (warmed.HasValue) Assert.Equal(warmed.Value, capacity);
            warmed = capacity;
        }
    }
}
