using System.Runtime.InteropServices;

namespace EdwinCraft.Window;

/// <summary>Controls native Windows window properties not exposed by Silk.NET.</summary>
internal static class NativeWindowHelper
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int pvAttribute, int cbAttribute);

    private const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;

    /// <summary>Disables or restores DWM transitions to avoid flicker when changing window styles.</summary>
    public static void DisableWindowAnimations(nint hwnd, bool disable)
    {
        if (!OperatingSystem.IsWindows() || hwnd == nint.Zero) return;
        int value = disable ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, ref value, sizeof(int));
    }
}
