using System.Reflection;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Window;

namespace EdwinCraft.Tests;

public class ReviewFollowupTests : EngineTestBase
{
    [Fact]
    public async Task EditWaitsForLifetimeGateAndCannotModifyUnloadedChunk()
    {
        var coord = new EdwinCraft.Core.Common.ChunkCoord(0, 0, 0, 0);
        var chunk = AddChunk(coord);
        var lifetime = (ChunkLifetimeStore)typeof(ChunkProvider)
            .GetField("_lifetime", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Provider)!;
        using var started = new ManualResetEventSlim();
        Task<bool> edit;
        lock (lifetime.Gate)
        {
            edit = Task.Run(() => { started.Set(); return Provider.ModifyBlock(1, 1, 1, Stone); });
            Assert.True(started.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            Assert.False(edit.Wait(TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken));
            Provider.UnloadChunk(coord);
        }
        Assert.False(await edit.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(chunk.IsEmpty());
    }

    [Fact]
    public void WindowAnimationsIgnoreUnsupportedHandles()
    {
        NativeWindowHelper.DisableWindowAnimations(0, true);
        NativeWindowHelper.DisableWindowAnimations(0, false);
        if (!OperatingSystem.IsWindows())
        {
            NativeWindowHelper.DisableWindowAnimations(123, true);
            NativeWindowHelper.DisableWindowAnimations(123, false);
        }
    }
}
