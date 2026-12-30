using System.Numerics;
using Silk.NET.Input;

namespace EdwinCraft.Input;

/// <summary>Semantic keyboard and mouse actions used by gameplay and UI bindings.</summary>
public enum Actions
{
    Close,
    Fullscreen,
    Borderless,
    ToggleDebugCamera,
    Up,
    Down,
    Left,
    Right,
    Forward,
    Backward,
    ToggleMouseLock,
    DestroyBlock,
    PlaceBlock,
    ToggleWalkMode,
    HotbarSlot1, HotbarSlot2, HotbarSlot3, HotbarSlot4, HotbarSlot5,
    HotbarSlot6, HotbarSlot7, HotbarSlot8, HotbarSlot9,
    Sprint,
    PickBlock,
    Screenshot,
    ToggleDebugUi,
    Zoom,
    SendToNodeEditor,
    StartNodeEditor,
    CopyNodeTree,
    ToggleThirdPerson,
    ToggleWireframe,
    ToggleChunkBorders,
    ToggleLodColors,
    OpenMap,
    ToggleCrafting,
    OpenChat,
    ShowPlayers,
    ToggleInventory,
    ToggleGoals,
    TogglePlaces,
    ToggleVillages
}

/// <summary>Maps keyboard and mouse input to semantic actions and registered callbacks.</summary>
public class InputManager
{
    // Keep devices alive while state cleanup retries, without dispatching callbacks
    // into resources that have already started shutting down.
    internal bool Enabled { get; set; } = true;
    private IKeyboard? _keyboard;
    private IMouse? _mouse;
    // One delegate for all polls: movement asks several times per frame.
    private readonly Func<InputButton, bool> _isDown;

    public InputManager() => _isDown = IsDown;
    
    private Boolean _isMouseLocked = false;
    public bool IsMouseLocked => _isMouseLocked;

    public void Initialize(IInputContext input)
    {
        InitializeDevices(input.Keyboards.FirstOrDefault(), input.Mice.FirstOrDefault());
    }
    
    /// <summary>The system clipboard's text; null without a keyboard.</summary>
    public string? GetClipboardText() => _keyboard?.ClipboardText;

    /// <summary>Puts text on the system clipboard; false without a keyboard.</summary>
    public bool SetClipboardText(string text)
    {
        if (_keyboard == null) return false;
        _keyboard.ClipboardText = text;
        return true;
    }

    /// <summary>Initializes devices directly so tests do not need a window input context.</summary>
    internal void InitializeDevices(IKeyboard? keyboard, IMouse? mouse)
    {
        _keyboard = keyboard;
        if (_keyboard != null)
        {
            _keyboard.KeyDown += KeyDown;
            _keyboard.KeyUp += KeyUp;
        }

        _mouse = mouse;
        if (_mouse != null)
        {
            _mouse.Cursor.CursorMode = CursorMode.Raw;
            _isMouseLocked = true;
            _mouse.MouseMove += OnMouseMove;
            _mouse.Scroll += OnMouseWheel;
            // Not Click: that comes when the button is let go, one more action after holding it, and not at all for the
            // second of two quick clicks.
            _mouse.MouseDown += OnMouseDown;
        }

        SetActionBindings(Actions.ToggleMouseLock, ToggleMouseLock);
    }
    
    /// <summary>Which keys and mouse buttons trigger which action; edited by the controls page.</summary>
    public KeyBindings Bindings { get; } = new();

    /// <summary>
    /// While set, every key and mouse button goes only to this callback and no action triggers. Pages that read raw
    /// input (binding a key, typing a search) use it so that their keys do not also open the map or close the window.
    /// </summary>
    public Action<InputButton>? RawInput { get; set; }

    /// <summary>
    /// While a text field of a menu has the focus: keys write into it (Escape leaves it) and trigger no action, but the
    /// mouse still does. Unlike <see cref="RawInput"/> nothing takes the keys instead.
    /// </summary>
    public bool TypingText { get; set; }

    /// <summary>Control-list rows with the current bindings (see <see cref="ActionCatalog.Rows"/>).</summary>
    public IReadOnlyList<(string Keys, string Label)> ControlRows(Func<ActionInfo, bool>? include = null) =>
        ActionCatalog.Rows(Bindings, include);

    /// <summary>Makes a key the only binding of an action.</summary>
    public void SetkeyBindings(Actions action, Key key) => Bindings.Set(action, key);

    // Action-to-callback bindings
    // ==========================================================
    private Dictionary<Actions, Action> _actionBindings = new Dictionary<Actions, Action>();
    
    public void SetActionBindings(Actions action, Action method)
    {
        if (_actionBindings.ContainsKey(action))
        {
            _actionBindings[action] = method;
        }
        else
        {
            _actionBindings.Add(action, method);
        }
    }
    // ==========================================================
    
    // ==========================================================
    /// <summary>Whether a key or mouse button bound to the action is held (with its modifier, if it has one).</summary>
    public bool IsActionPressed(Actions action) => Enabled && RawInput == null && Bindings.IsHeld(action, _isDown);

    /// <summary>Whether a Shift key is held. For menus: the Egui package does not pass it on with clicks.</summary>
    public bool IsShiftHeld => Enabled && (IsDown(Key.ShiftLeft) || IsDown(Key.ShiftRight));

    /// <summary>The same for the Ctrl keys.</summary>
    public bool IsControlHeld => Enabled && (IsDown(Key.ControlLeft) || IsDown(Key.ControlRight));

    private bool IsDown(InputButton button) =>
        button.Key is { } key ? _keyboard?.IsKeyPressed(key) == true
        : button.Mouse is { } mouseButton && _mouse?.IsButtonPressed(mouseButton) == true;
    // ==========================================================

    internal void KeyDown(IKeyboard keyboard, Key key, int arg3) => Press(key);

    /// <summary>Invokes the callbacks of every action bound to the button; several actions may share it.</summary>
    private void Press(InputButton button)
    {
        if (!Enabled) return;
        if (RawInput is { } raw)
        {
            raw(button);
            return;
        }
        if (TypingText && button.Key != null) return;
        foreach (var action in Bindings.TriggeredBy(button, _isDown))
        {
            // A callback can start a state change, which disables input for the rest.
            if (!Enabled) return;
            if (_actionBindings.TryGetValue(action, out var callback)) callback?.Invoke();
        }
    }

    internal void KeyUp(IKeyboard keyboard, Key key, int arg3)
    {
        
    }
    
    internal void OnMouseMove(IMouse mouse, Vector2 position)
    {
        if (Enabled) MouseMoved?.Invoke(position);
    }
    
    public event Action<Vector2>? MouseMoved;

    internal void OnMouseWheel(IMouse mouse, ScrollWheel scrollWheel)
    {
        if (Enabled && scrollWheel.Y != 0) MouseScrolled?.Invoke(scrollWheel.Y);
    }

    /// <summary>Vertical wheel movement; positive values scroll up.</summary>
    public event Action<float>? MouseScrolled;
    
    internal void OnMouseDown(IMouse mouse, MouseButton button) => Press(button);

    public void LockMouse()
    {
        if (_mouse == null) return;
        _mouse.Cursor.CursorMode = CursorMode.Raw;
        _isMouseLocked = true;
    }
    
    public void UnlockMouse()
    {
        if (_mouse == null) return;
        _mouse.Cursor.CursorMode = CursorMode.Normal;
        _isMouseLocked = false;
    }
    
    private void ToggleMouseLock()
    {
        if (_isMouseLocked) UnlockMouse();
        else LockMouse();
    }
}
