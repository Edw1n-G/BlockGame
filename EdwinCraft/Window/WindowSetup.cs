using EdwinCraft.Input;
using EdwinCraft.Core.Settings;
using Silk.NET.Maths;
using Silk.NET.Windowing;

namespace EdwinCraft.Window;

public class WindowSetup
{
    public static IWindow Window { get; private set; } = null!;

    /// <summary>Frame cap for the game loop; null while Silk paces the loop (frame benchmarks).</summary>
    internal static FramePacer? Pacer { get; private set; }
    
    public static void CreateWindow()
    {
        WindowOptions options = WindowOptions.Default;
        options.API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.ForwardCompatible, new APIVersion(4, 6));
        options.Size = new Vector2D<int>(800, 600);
        // The world is multisampled in its own framebuffer (SceneTarget), so the window needs no samples.
        options.Samples = 0;
        options.Title = "EdwinCraft";
        
        options.VSync = GameSettings.Current.VSync;
        if (EdwinCraft.Diagnostics.FrameBenchmarkRun.Options is { } benchmark)
        {
            options.Size = new Vector2D<int>(benchmark.WindowSize.Width, benchmark.WindowSize.Height);
            // Frame benchmarks keep Silk's fixed 60 Hz updates so their evidence stays comparable.
            options.FramesPerSecond = GameSettings.Current.FrameRate;
            options.UpdatesPerSecond = GameSettings.Current.UpdateRate;
        }
        else
        {
            // One update per drawn frame (see FramePacer): the camera moves on every frame.
            options.FramesPerSecond = 0;
            options.UpdatesPerSecond = 0;
            Pacer = new FramePacer { CapHz = GameSettings.Current.FrameRate, VSync = GameSettings.Current.VSync };
        }
        
        Window = Silk.NET.Windowing.Window.Create(options);
        
        GameSettings.Current.OnFpsChanged += OnFpsChanged;
        GameSettings.Current.OnVSyncChanged += OnVSyncChanged;
    }
    
    /// <summary>Binds window actions after InputManager initialization in StateManager.onLoad.</summary>
    public static void BindWindowActions(InputManager inputManager)
    {
        inputManager.SetActionBindings(Actions.Close, () => Window.Close());
        inputManager.SetActionBindings(Actions.Fullscreen, ToggleFullscreen);
        inputManager.SetActionBindings(Actions.Borderless, ToggleBorderless);
    }

    public static void Run(Func<bool> tryShutdown) => Run(Window, tryShutdown, Pacer);

    internal static void Run(IWindow window, Func<bool> tryShutdown, FramePacer? pacer = null)
    {
        // The parameterless Silk Run extension resets the native context on return.
        // Own that boundary so a timed-out state exit can safely retry GL cleanup.
        window.Initialize();
        window.Run(() =>
        {
            pacer?.WaitForNextFrame();
            window.DoEvents();
            if (!window.IsClosing) window.DoUpdate();
            if (!window.IsClosing) window.DoRender();
        });
        while (!tryShutdown())
        {
            window.DoEvents();
            Thread.Sleep(10);
        }
        window.Dispose();
    }
    
    private static void OnFpsChanged(int newFps)
    {
        if (Window == null) return;
    
        // The frame cap takes effect only when VSync is disabled.
        if (Pacer != null) Pacer.CapHz = newFps;
        else Window.FramesPerSecond = newFps;
    }
    
    private static void OnVSyncChanged(bool VSync)
    {
        if (Window == null) return;
    
        Window.VSync = VSync;
        if (Pacer != null) Pacer.VSync = VSync;
    }
    
    private static nint GetNativeHandle()
    {
        if (Window.Native?.Win32 is (var hWnd, _, _))
            return hWnd;
        return nint.Zero;
    }
    
    private static void ToggleFullscreen()
    {   
        var hwnd = GetNativeHandle();
        NativeWindowHelper.DisableWindowAnimations(hwnd, true);

        if (Window.WindowState == WindowState.Fullscreen)
        {
            Window.WindowState = WindowState.Normal;
            Window.WindowBorder = WindowBorder.Resizable;
        }
        else
        {
            Window.WindowState = WindowState.Fullscreen;
        }

        NativeWindowHelper.DisableWindowAnimations(hwnd, false);
    }

    private static void ToggleBorderless()
    {
        var hwnd = GetNativeHandle();
        NativeWindowHelper.DisableWindowAnimations(hwnd, true);

        if (Window.WindowBorder == WindowBorder.Hidden || Window.WindowState == WindowState.Fullscreen)
        {
            Window.WindowState = WindowState.Normal;
            Window.WindowBorder = WindowBorder.Resizable;
        }
        else
        {
            // Use the monitor currently containing the window, which may not be the primary display.
            var monitor = Window.Monitor;
            if (monitor is null) return;

            Window.WindowBorder = WindowBorder.Hidden;
            Window.WindowState = WindowState.Normal;

            Window.Position = monitor.Bounds.Origin;
            Window.Size = new Vector2D<int>(monitor.Bounds.Size.X, monitor.Bounds.Size.Y - 1);
        }

        NativeWindowHelper.DisableWindowAnimations(hwnd, false);
    }
}
