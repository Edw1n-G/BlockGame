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

[Collection("StaticFacades")]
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
    public void PlayerDispose_RemovesStaticUiSubscription()
    {
        using var session = new EngineSession(new GameSettings());
        var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics);
        int notifications = 0;
        player.OnChunkChanged += _ => notifications++;
        try
        {
            UIManager.NotifyRenderDistanceChanged();
            Assert.Equal(1, notifications);
        }
        finally { player.Dispose(); }
        UIManager.NotifyRenderDistanceChanged();
        Assert.Equal(1, notifications);
    }

    [Fact]
    public void ChunkRequestor_StopWaitsForUpdateAndUnsubscribes()
    {
        var settings = new GameSettings { RenderDistance = 1, VerticalRenderDistance = 1 };
        using var session = new EngineSession(settings);
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics);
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
        using var player = new PlayerCharacter(Vector3.Zero, new InputManager(), session.World, session.Physics);
        using var provider = new TestChunkLoader { FailingRequest = 1 };
        var requestor = new ChunkRequestor(player, provider, settings);
        player.ForceChunkUpdate();
        Assert.True(provider.Entered.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(requestor.Stop(TimeSpan.FromSeconds(5)));
        Assert.Contains("request failed", requestor.LastUpdateFailure?.ToString());
    }
}
