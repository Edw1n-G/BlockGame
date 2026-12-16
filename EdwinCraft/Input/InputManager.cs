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
    ToggleMinimap,
    ToggleCrafting
}

/// <summary>Maps keyboard and mouse input to semantic actions and registered callbacks.</summary>
public class InputManager
{
    // Keep devices alive while state cleanup retries, without dispatching callbacks
    // into resources that have already started shutting down.
    internal bool Enabled { get; set; } = true;
    private IKeyboard? _keyboard;
    private IMouse? _mouse;
    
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
            _mouse.Click += OnMouseClick;
        }

        DefaultKeyBindings();
        DefaultMouseBindings();
        SetActionBindings(Actions.ToggleMouseLock, ToggleMouseLock);
    }
    
    // ==========================================================
    private Dictionary<Actions, Key> _keyBindings = new Dictionary<Actions, Key>();
    
    /// <summary>Default keys come from <see cref="ActionCatalog"/>, the same table the control lists show.</summary>
    private void DefaultKeyBindings()
    {
        foreach (var info in ActionCatalog.All)
            if (info.Key is { } key) _keyBindings[info.Action] = key;
    }

    /// <summary>The key an action is bound to, if any.</summary>
    public Key? KeyFor(Actions action) => _keyBindings.TryGetValue(action, out var key) ? key : null;

    /// <summary>The mouse button an action is bound to, if any.</summary>
    public MouseButton? MouseButtonFor(Actions action) => _mouseBindings.TryGetValue(action, out var button) ? button : null;

    /// <summary>Control-list rows with the current bindings (see <see cref="ActionCatalog.Rows"/>).</summary>
    public IReadOnlyList<(string Keys, string Label)> ControlRows(Func<ActionInfo, bool>? include = null) =>
        ActionCatalog.Rows(KeyFor, MouseButtonFor, include);

    /// <summary>
    /// Applies a player's own bindings (settings.json "KeyBindings": action name to key or mouse button name, e.g.
    /// "ToggleWalkMode": "H" or "PlaceBlock": "Right"). Unknown names are reported and skipped. Returns how many applied.
    /// </summary>
    public int ApplyBindings(IReadOnlyDictionary<string, string> bindings)
    {
        int applied = 0;
        foreach (var (actionName, inputName) in bindings)
        {
            if (!Enum.TryParse<Actions>(actionName, ignoreCase: true, out var action))
            {
                Console.Error.WriteLine($"[Input] Unknown action '{actionName}' in KeyBindings.");
                continue;
            }
            if (Enum.TryParse<Key>(inputName, ignoreCase: true, out var key) && key != Key.Unknown)
            {
                _mouseBindings.Remove(action);
                _keyBindings[action] = key;
                applied++;
            }
            else if (Enum.TryParse<MouseButton>(inputName, ignoreCase: true, out var button) && button != MouseButton.Unknown)
            {
                _keyBindings.Remove(action);
                _mouseBindings[action] = button;
                applied++;
            }
            else Console.Error.WriteLine($"[Input] Unknown key '{inputName}' for {action} in KeyBindings.");
        }
        return applied;
    }

    public void SetkeyBindings(Actions action, Key key)
    {
        if (_keyBindings.ContainsKey(action))
        {
            _keyBindings[action] = key;
        }
        else
        {
            _keyBindings.Add(action, key);
        }
    }
    
    private Dictionary<Actions, MouseButton> _mouseBindings = new Dictionary<Actions, MouseButton>();
    
    private void DefaultMouseBindings()
    {
        foreach (var info in ActionCatalog.All)
            if (info.Mouse is { } button) _mouseBindings[info.Action] = button;
    }
    // ==========================================================
    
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
    public bool IsKeyPressed(IKeyboard keyboard, Key key)
    {
        if (_keyboard == null) return false;
        return _keyboard.IsKeyPressed(key);
    }
    
    public bool IsActionPressed(Actions action)
    {
        if (!Enabled) return false;
        if (_keyboard == null) return false;
        if (_keyBindings.TryGetValue(action, out Key key))
        {
            return _keyboard.IsKeyPressed(key);
        }
        
        if (_mouse != null && _mouseBindings.TryGetValue(action, out MouseButton button))
        {
            if (_mouse.IsButtonPressed(button)) return true;
        }
        
        return false;
    }
    // ==========================================================

    internal void KeyDown(IKeyboard keyboard, Key key, int arg3)
    {
        // Resolve every action bound to this key; multiple actions may share a binding.
        foreach (var binding in _keyBindings)
        {
            if (!Enabled) return;
            if (binding.Value == key) 
            {
                if (_actionBindings.TryGetValue(binding.Key, out var callback))
                {
                    callback?.Invoke();
                }
            }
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
    
    internal void OnMouseClick(IMouse mouse, MouseButton button, Vector2 pos)
    {
        // Check if the clicked button is bound to an action
        foreach (var binding in _mouseBindings)
        {
            if (!Enabled) return;
            if (binding.Value == button)
            {
                // If yes, invoke the corresponding logic
                if (_actionBindings.TryGetValue(binding.Key, out var callback))
                {
                    callback?.Invoke();
                }
            }
        }
    }
    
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
