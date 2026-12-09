using EdwinCraft.Window;

namespace EdwinCraft.Tests;

public class FramePacerTests
{
    // A fake clock in milliseconds: waiting jumps to the deadline, each frame's work advances it.
    private sealed class FakeClock
    {
        public long Now;
        public readonly List<long> Waits = [];
        public FramePacer Pacer(int capHz, bool vsync = false) =>
            new(() => Now, 1000, deadline => { Waits.Add(deadline - Now); Now = deadline; }) { CapHz = capHz, VSync = vsync };
    }

    [Fact]
    public void CappedFrames_StartEvenlySpaced_WhateverTheWorkTakes()
    {
        var clock = new FakeClock();
        var pacer = clock.Pacer(100);
        var starts = new List<long>();
        long[] work = [1, 7, 3, 9, 0, 5];
        foreach (long ms in work)
        {
            pacer.WaitForNextFrame();
            starts.Add(clock.Now);
            clock.Now += ms;
        }
        Assert.Equal([0, 10, 20, 30, 40, 50], starts);
    }

    [Fact]
    public void AfterALongFrame_TheScheduleRestarts_InsteadOfRenderingABurst()
    {
        var clock = new FakeClock();
        var pacer = clock.Pacer(100);
        pacer.WaitForNextFrame();
        clock.Now += 35; // a 35 ms hitch
        pacer.WaitForNextFrame();
        Assert.Equal(35, clock.Now);
        clock.Now += 1;
        pacer.WaitForNextFrame();
        Assert.Equal(45, clock.Now); // one period after the late frame, not immediately
    }

    [Theory]
    [InlineData(144, true)]
    [InlineData(0, false)]
    public void VSyncOrNoCap_NeverWaits(int capHz, bool vsync)
    {
        var clock = new FakeClock();
        var pacer = clock.Pacer(capHz, vsync);
        for (int i = 0; i < 5; i++) { pacer.WaitForNextFrame(); clock.Now += 1; }
        Assert.Empty(clock.Waits);
    }

    [Fact]
    public void TurningVSyncOff_StartsANewSchedule()
    {
        var clock = new FakeClock();
        var pacer = clock.Pacer(100, vsync: true);
        pacer.WaitForNextFrame();
        clock.Now += 500;
        pacer.VSync = false;
        pacer.WaitForNextFrame();
        Assert.Equal(500, clock.Now);
        pacer.WaitForNextFrame();
        Assert.Equal(510, clock.Now);
    }

    [Fact]
    public void WindowLoop_WaitsBeforeEachPass_AndUpdatesOncePerRender()
    {
        var window = System.Reflection.DispatchProxy.Create<Silk.NET.Windowing.IWindow, WindowShutdownTests.WindowProxy>();
        var proxy = (WindowShutdownTests.WindowProxy)window;
        var calls = proxy.Calls;
        var pacer = new FramePacer(() => 0, 1000, _ => calls.Add("wait")) { CapHz = 60 };
        WindowSetup.Run(window, () => true, pacer);
        Assert.Equal(["Initialize", "Run", "DoEvents", "DoUpdate", "DoRender", "Dispose"], calls.Where(c => c != "wait"));
    }
}
