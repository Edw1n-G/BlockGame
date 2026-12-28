using EdwinCraft.Benchmarks.Workloads;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Selection;

namespace EdwinCraft.Tests;

public class ChunkRequestorMovementTests
{
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 32)]
    public void BenchmarkCommitsOnlyTheFinalSelection(bool burst, int finalCenter)
    {
        using var workload = new RequestorWorkload(burst);
        workload.Run();
        var expected = SelectionReference.Calculate(new(finalCenter, 0, finalCenter, 0), 8, 5);
        Assert.Equal(OutputChecks.Selection(expected), workload.Validate());
    }

    private static readonly GameSettings Small = new() { RenderDistance = 1, VerticalRenderDistance = 1 };

    [Fact]
    public async Task ProviderFailureRollsBackPartialSelectionAndNextNotificationCanRetry()
    {
        var settings = Small.Clone();
        var player = new TestChunkFocus();
        using var provider = new TestChunkLoader { FailingRequest = 2 };
        var requestor = new ChunkRequestor(player,provider,settings);
        try
        {
            player.Notify();
            Assert.True(await TestHelpers.WaitUntil(() => requestor.LastUpdateFailure is not null));
            Assert.Empty(provider.Chunks);
            player.Notify();
            var expected=SelectionReference.Calculate(new(0,0,0,0),1,1);
            Assert.True(await TestHelpers.WaitUntil(() => !requestor.IsUpdating && provider.Chunks.ToHashSet().SetEquals(expected)));
            Assert.True(requestor.Stop(TimeSpan.FromSeconds(5)));
            Assert.True(provider.Chunks.ToHashSet().SetEquals(expected));
            Assert.Contains("request failed",requestor.LastUpdateFailure!.ToString());
        }
        finally { Assert.True(requestor.Stop(TimeSpan.FromSeconds(5))); }
    }

    [Fact]
    public async Task RapidNotificationsSkipObsoleteRequestsAndReachLatestTarget()
    {
        var settings = Small.Clone();
        var player = new TestChunkFocus();
        using var provider = new TestChunkLoader();
        provider.HoldFirstRequest();
        var requestor = new ChunkRequestor(player,provider,settings);
        try
        {
            player.Notify(); Assert.True(provider.Entered.Wait(TimeSpan.FromSeconds(5)));
            for (int i = 1; i <= 200; i++) { player.MoveTo(new(i,0,i,0)); }
            var expected = SelectionReference.Calculate(new ChunkCoord(200,0,200,0),1,1);
            provider.Release.Set();
            Assert.True(await TestHelpers.WaitUntil(() => !requestor.IsUpdating && provider.Chunks.ToHashSet().SetEquals(expected)));
            Assert.True(requestor.Stop(TimeSpan.FromSeconds(5)));
            Assert.Equal(expected.Count+1,provider.Requests); // only the already in-flight old request, then the final set
            Assert.True(provider.Chunks.ToHashSet().SetEquals(expected));
        }
        finally { provider.Release.Set(); Assert.True(requestor.Stop(TimeSpan.FromSeconds(5))); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResetDuringRequestStaysEmptyUnlessNotifiedAgain(bool notifyAgain)
    {
        var settings = Small.Clone();
        var player = new TestChunkFocus();
        using var provider = new TestChunkLoader();
        provider.HoldFirstRequest();
        var requestor = new ChunkRequestor(player,provider,settings);
        try
        {
            player.Notify(); Assert.True(provider.Entered.Wait(TimeSpan.FromSeconds(5)));
            requestor.UnloadAllChunks();
            if (notifyAgain) player.Notify();
            provider.Release.Set();
            if (notifyAgain)
            {
                var expected = SelectionReference.Calculate(new(0,0,0,0),1,1);
                Assert.True(await TestHelpers.WaitUntil(() => !requestor.IsUpdating && provider.Chunks.ToHashSet().SetEquals(expected)));
                Assert.True(requestor.Stop(TimeSpan.FromSeconds(5)));
                Assert.True(provider.Chunks.ToHashSet().SetEquals(expected));
            }
            else { Assert.True(requestor.Stop(TimeSpan.FromSeconds(5))); Assert.Empty(provider.Chunks); }
        }
        finally { provider.Release.Set(); Assert.True(requestor.Stop(TimeSpan.FromSeconds(5))); }
    }

    [Fact]
    public async Task ResizingAtSamePositionReconcilesPreviouslyCommittedChunks()
    {
        var settings = Small.Clone();
        var player = new TestChunkFocus();
        using var provider = new TestChunkLoader();
        var requestor = new ChunkRequestor(player,provider,settings);
        try
        {
            player.Notify();
            Assert.True(await TestHelpers.WaitUntil(() => !requestor.IsUpdating && provider.Chunks.Count == 7));
            foreach (var (h,v) in new[] {(3,2),(0,2),(2,0),(1,1)})
            {
                settings.RenderDistance=h; settings.VerticalRenderDistance=v; player.Notify();
                var expected=SelectionReference.Calculate(new(0,0,0,0),h,v);
                Assert.True(await TestHelpers.WaitUntil(() => !requestor.IsUpdating && provider.Chunks.ToHashSet().SetEquals(expected)));
            }
            Assert.True(requestor.Stop(TimeSpan.FromSeconds(5)));
            Assert.True(provider.Chunks.ToHashSet().SetEquals(SelectionReference.Calculate(new(0,0,0,0),1,1)));
        }
        finally { provider.Release.Set(); Assert.True(requestor.Stop(TimeSpan.FromSeconds(5))); }
    }

    [Fact]
    public async Task SupersededRequestsAreUnloadedAfterMovement()
    {
        var settings = Small.Clone();
        var player = new TestChunkFocus();
        using var provider = new TestChunkLoader();
        provider.HoldFirstRequest();
        var requestor = new ChunkRequestor(player, provider, settings);
        try
        {
            player.Notify();
            Assert.True(provider.Entered.Wait(TimeSpan.FromSeconds(5)));
            player.MoveTo(new(10, 0, 0, 0));
            provider.Release.Set();
            var expected = ChunkSelection.Calculate(player.Current, 1, 1);
            Assert.True(await TestHelpers.WaitUntil(() => !requestor.IsUpdating && provider.Chunks.ToHashSet().SetEquals(expected)));
        }
        finally
        {
            provider.Release.Set();
            Assert.True(requestor.Stop(TimeSpan.FromSeconds(5)));
        }
    }

    [Fact]
    public async Task ReloadRequestsTheSameAreaAgain()
    {
        var player = new TestChunkFocus();
        using var provider = new TestChunkLoader();
        var requestor = new ChunkRequestor(player, provider, Small.Clone());
        int unloads = 0;
        requestor.AllChunksUnloaded += () => unloads++;
        player.MoveTo(new(4, 0, 4, 0));
        await requestor.CurrentUpdate;
        int first = provider.Requests;

        requestor.Reload();
        await requestor.CurrentUpdate;

        Assert.Equal(1, unloads);
        Assert.Equal(first * 2, provider.Requests);
        Assert.True(provider.Chunks.ToHashSet().SetEquals(SelectionReference.Calculate(player.Current, 1, 1)));
        Assert.True(requestor.Stop());
        Assert.False(player.HasListeners);
    }
}
