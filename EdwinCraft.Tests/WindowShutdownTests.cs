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

    public class WindowProxy : DispatchProxy
    {
        public readonly List<string> Calls = [];
        public string CloseDuring = "";
        private bool _closing;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            string method = targetMethod!.Name;
            if (method == "get_IsClosing") return _closing;
            Calls.Add(method);
            if (method == "Run") ((Action)args![0]!)();
            if (method == CloseDuring) _closing = true;
            return null;
        }
    }
}
