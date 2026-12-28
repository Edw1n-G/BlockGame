using System.Runtime.InteropServices;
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
        // Silk's own GetKeyName reads the UTF-8 text in the system's code page, which on Windows turns "ä" into "Ã¤".
        var nameOf = Marshal.GetDelegateForFunctionPointer<GetKeyName>(glfw.Context.GetProcAddress("glfwGetKeyName"));
        // Silk's key codes are GLFW's, and GLFW ignores the scancode when a key is given.
        KeyNames.Printed = key => Marshal.PtrToStringUTF8(nameOf((int)key, 0));
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint GetKeyName(int key, int scancode);
}
