using EdwinCraft.Input;
using Silk.NET.GLFW;
using Silk.NET.Windowing;
using Silk.NET.Windowing.Glfw;

namespace EdwinCraft.Window;

/// <summary>Reads the characters of the active system keyboard layout from GLFW for <see cref="KeyNames"/>.</summary>
public static class PrintedKeys
{
    /// <summary>Call after the window was created (GLFW must be running), on the main thread.</summary>
    public static void Install(IWindow window)
    {
        if (!GlfwWindowing.IsViewGlfw(window)) return;
        var glfw = GlfwProvider.GLFW.Value;
        // Silk's key codes are GLFW's, and GLFW ignores the scancode when a key is given.
        KeyNames.Printed = key => glfw.GetKeyName((int)key, 0);
    }
}
