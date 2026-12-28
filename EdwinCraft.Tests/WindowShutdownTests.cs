using System.Reflection;
using EdwinCraft.Window;
using Silk.NET.Windowing;

namespace EdwinCraft.Tests;

public class WindowShutdownTests
{
    [Theory]
    [InlineData("DoEvents")]
    [InlineData("DoUpdate")]
    [InlineData("DoRender")]
    public void NativeWindowSurvivesFailedShutdownAndEventsContinueUntilCleanupSucceeds(string closeDuring)
    {
        var window = DispatchProxy.Create<IWindow, WindowProxy>();
        var proxy = (WindowProxy)window;
        proxy.CloseDuring = closeDuring;
        int attempts = 0;
        WindowSetup.Run(window, () =>
        {
            Assert.DoesNotContain("Dispose", proxy.Calls);
            Assert.DoesNotContain("Reset", proxy.Calls);
            proxy.Calls.Add("exit");
            if (++attempts < 3) return false;
            proxy.Calls.Add("graphics.dispose");
            return true;
        });
        Assert.Equal(3, attempts);
        Assert.Equal(["exit", "DoEvents", "exit", "DoEvents", "exit", "graphics.dispose", "Dispose"],
            proxy.Calls.SkipWhile(c => c != "exit"));
        if (closeDuring != "DoRender") Assert.DoesNotContain("DoRender", proxy.Calls);
        if (closeDuring == "DoEvents") Assert.DoesNotContain("DoUpdate", proxy.Calls);
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(800, 600, false)]
    public void AMinimizedWindowDoesNotRunAsFastAsItCan(int width, int height, bool waits)
    {
        var window = DispatchProxy.Create<IWindow, WindowProxy>();
        var proxy = (WindowProxy)window;
        proxy.Size = new(width, height);
        proxy.Frames = 4;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        WindowSetup.Run(window, () => true);
        Assert.Equal(4, proxy.Calls.Count(c => c == "DoRender"));
        // Without a wait the frames take no time; the bound leaves room for a busy computer.
        Assert.Equal(waits, watch.ElapsedMilliseconds >= 3 * WindowSetup.MinimizedFrameMs);
    }

    public class WindowProxy : DispatchProxy
    {
        public Silk.NET.Maths.Vector2D<int> Size = new(800, 600);
        public int Frames = 1;
        public readonly List<string> Calls = [];
        public string CloseDuring = "";
        private bool _closing;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            string method = targetMethod!.Name;
            if (method == "get_IsClosing") return _closing;
            if (method == "get_FramebufferSize") return Size;
            Calls.Add(method);
            if (method == "Run")
                for (int i = 0; i < Frames; i++) ((Action)args![0]!)();
            if (method == CloseDuring) _closing = true;
            return null;
        }
    }
}
