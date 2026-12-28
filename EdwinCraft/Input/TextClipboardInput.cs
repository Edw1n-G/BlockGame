using System.Runtime.InteropServices;
using Silk.NET.GLFW;
using Silk.NET.Input;
using Silk.NET.Windowing;

namespace EdwinCraft.Input;

/// <summary>
/// The window's input with a clipboard that is safe to use. Silk hands GLFW's UTF-8 text over in the system's code page,
/// so on Windows umlauts came in garbled and could not be copied at all, and it gives null when the clipboard holds no
/// text, such as a picture, on which the Egui package crashed at Ctrl+V.
/// </summary>
public sealed class TextClipboardInput : IInputContext
{
    private readonly IInputContext _input;

    /// <param name="read">The clipboard's text; null when it holds none.</param>
    /// <param name="write">Puts a text on the clipboard.</param>
    internal TextClipboardInput(IInputContext input, Func<string?> read, Action<string> write)
    {
        _input = input;
        Keyboards = [.. input.Keyboards.Select(keyboard => new Keyboard(keyboard, read, write))];
    }

    /// <summary>Creates the input of a window. Call on the main thread, after the window was created.</summary>
    public static IInputContext Create(IWindow window)
    {
        var input = window.CreateInput();
        if (window.Native?.Glfw is not { } handle) return input;
        var glfw = GlfwProvider.GLFW.Value.Context;
        var get = Marshal.GetDelegateForFunctionPointer<GetClipboardString>(glfw.GetProcAddress("glfwGetClipboardString"));
        var set = Marshal.GetDelegateForFunctionPointer<SetClipboardString>(glfw.GetProcAddress("glfwSetClipboardString"));
        return new TextClipboardInput(input, () => Marshal.PtrToStringUTF8(get(handle)), text => set(handle, text));
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint GetClipboardString(nint window);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetClipboardString(nint window, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);

    public nint Handle => _input.Handle;
    public IReadOnlyList<IGamepad> Gamepads => _input.Gamepads;
    public IReadOnlyList<IJoystick> Joysticks => _input.Joysticks;
    public IReadOnlyList<IKeyboard> Keyboards { get; }
    public IReadOnlyList<IMouse> Mice => _input.Mice;
    public IReadOnlyList<IInputDevice> OtherDevices => _input.OtherDevices;

    public event Action<IInputDevice, bool>? ConnectionChanged
    {
        add => _input.ConnectionChanged += value;
        remove => _input.ConnectionChanged -= value;
    }

    public void Dispose() => _input.Dispose();

    /// <summary>Passes everything on but the clipboard, and names itself as the keyboard of its events.</summary>
    private sealed class Keyboard : IKeyboard
    {
        private readonly IKeyboard _keyboard;
        private readonly Func<string?> _read;
        private readonly Action<string> _write;

        public Keyboard(IKeyboard keyboard, Func<string?> read, Action<string> write)
        {
            (_keyboard, _read, _write) = (keyboard, read, write);
            keyboard.KeyDown += (_, key, code) => KeyDown?.Invoke(this, key, code);
            keyboard.KeyUp += (_, key, code) => KeyUp?.Invoke(this, key, code);
            keyboard.KeyChar += (_, character) => KeyChar?.Invoke(this, character);
        }

        public event Action<IKeyboard, Key, int>? KeyDown;
        public event Action<IKeyboard, Key, int>? KeyUp;
        public event Action<IKeyboard, char>? KeyChar;

        public string ClipboardText
        {
            get => _read() ?? "";
            set => _write(value);
        }

        public string Name => _keyboard.Name;
        public int Index => _keyboard.Index;
        public bool IsConnected => _keyboard.IsConnected;
        public IReadOnlyList<Key> SupportedKeys => _keyboard.SupportedKeys;
        public bool IsKeyPressed(Key key) => _keyboard.IsKeyPressed(key);
        public bool IsScancodePressed(int scancode) => _keyboard.IsScancodePressed(scancode);
        public void BeginInput() => _keyboard.BeginInput();
        public void EndInput() => _keyboard.EndInput();
    }
}
