using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Input;
using EdwinCraft.Core.Player;
using EdwinCraft.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Selection;
using System.Numerics;

namespace EdwinCraft.Tests;

public class GameLifecycleTests
{
    [Fact]
    public void GraphicsResourcesWaitForWorkersAndDisposeExactlyOnceAfterRetry()
    {
        var calls = new List<string>();
        bool requestorStopped = false, workersStopped = false;
        var resources = new EdwinCraft.States.GameResources(
            () => { calls.Add("requestor"); return requestorStopped; },
            () => { calls.Add("engine"); return workersStopped; },
            new Disposal(() => calls.Add("renderer")), new Disposal(() => calls.Add("texture")));
        Assert.False(resources.TryShutdown());
        Assert.Equal(["requestor"], calls);
        requestorStopped = true;
        Assert.False(resources.TryShutdown());
        Assert.DoesNotContain("renderer", calls);
        workersStopped = true;
        Assert.True(resources.TryShutdown());
        Assert.Equal(["requestor", "requestor", "engine", "requestor", "engine", "renderer", "texture"], calls);
        Assert.True(resources.TryShutdown());
        Assert.Equal(7, calls.Count);
    }

    private sealed class Disposal(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }

    [Fact]
    public void ANewRenderDistanceLoadsAroundTheSamePlaceUntilTheRequestorStops()
    {
        var settings = new GameSettings { RenderDistance = 1, VerticalRenderDistance = 1 };
        var focus = new TestChunkFocus();
        using var loader = new TestChunkLoader();
        var requestor = new ChunkRequestor(focus, loader, settings);
        var place = new ChunkCoord(40, 2, -7, 0);
        focus.MoveTo(place);
        Settle(requestor);
        int near = requestor.SnapshotActiveChunks().Length;

        settings.SetRenderDistance(GameSettings.MinimumRenderDistance);
        Settle(requestor);
        var active = requestor.SnapshotActiveChunks();
        Assert.True(active.Length > near);
        Assert.Contains(place, active);

        settings.SetVerticalRenderDistance(GameSettings.MinimumRenderDistance);
        Settle(requestor);
        Assert.True(requestor.SnapshotActiveChunks().Length > active.Length);

        Assert.True(requestor.Stop(TimeSpan.FromSeconds(5)));
        int requests = loader.Requests;
        settings.SetRenderDistance(GameSettings.MinimumRenderDistance + 3);
        Assert.False(requestor.IsUpdating);
        Assert.Equal(requests, loader.Requests);
    }

    private static void Settle(ChunkRequestor requestor) => Assert.True(SpinWait.SpinUntil(() => !requestor.IsUpdating, TimeSpan.FromSeconds(5)));

    [Fact]
    public void ChunkRequestor_StopWaitsForUpdateAndUnsubscribes()
    {
        var settings = new GameSettings { RenderDistance = 1, VerticalRenderDistance = 1 };
        using var session = new EngineSession(settings);
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics, session.Rules);
        using var provider = new TestChunkLoader();
        provider.HoldFirstRequest();
        var entered = provider.Entered;
        var release = provider.Release;
        var requestor = new ChunkRequestor(player, provider, settings);
        player.ForceChunkUpdate();
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            Assert.False(requestor.Stop(TimeSpan.FromMilliseconds(50)));
        }
        finally { release.Set(); }
        Assert.True(requestor.Stop(TimeSpan.FromSeconds(5)));
        int count = provider.Requests;
        player.ForceChunkUpdate();
        Assert.True(requestor.Stop(TimeSpan.FromSeconds(5)));
        Assert.Equal(count, provider.Requests);
        Assert.True(session.Context.Shutdown(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void ChunkRequestor_FaultIsExposedAfterTaskExits()
    {
        var settings = new GameSettings { RenderDistance = 1, VerticalRenderDistance = 1 };
        using var session = new EngineSession(settings);
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics, session.Rules);
        using var provider = new TestChunkLoader { FailingRequest = 1 };
        var requestor = new ChunkRequestor(player, provider, settings);
        player.ForceChunkUpdate();
        Assert.True(provider.Entered.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(requestor.Stop(TimeSpan.FromSeconds(5)));
        Assert.Contains("request failed", requestor.LastUpdateFailure?.ToString());
    }
}
