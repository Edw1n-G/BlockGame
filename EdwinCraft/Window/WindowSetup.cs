using EdwinCraft.Input;
using EdwinCraft.Core.Settings;
using Silk.NET.Maths;
using Silk.NET.Windowing;

namespace EdwinCraft.Window;

public class WindowSetup
{
    public static IWindow Window { get; private set; } = null!;
    
    public static void CreateWindow()
    {
        WindowOptions options = WindowOptions.Default;
        options.Size = new Vector2D<int>(800, 600);
        options.Samples = GameSettings.Current.Msaa;
        options.Title = "EdwinCraft";
        
        options.FramesPerSecond = GameSettings.Current.FrameRate;
        options.UpdatesPerSecond = EdwinCraft.Core.Player.ScriptedMovementInput.NominalUpdatesPerSecond;
        options.VSync = GameSettings.Current.VSync;
        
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

    public static void Run()
    {
        Window.Run();
    }
    
    private static void OnFpsChanged(int newFps)
    {
        if (Window == null) return;
    
        // The frame cap generally takes effect only when VSync is disabled.
        Window.FramesPerSecond = newFps;
        Window.UpdatesPerSecond = newFps;
    }
    
    private static void OnVSyncChanged(bool VSync)
    {
        if (Window == null) return;
    
        Window.VSync = VSync;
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
