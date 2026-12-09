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
    
    private void DefaultKeyBindings()
    {
        _keyBindings.Add(Actions.Close, Key.Escape);
        _keyBindings.Add(Actions.Fullscreen, Key.F11);
        _keyBindings.Add(Actions.Borderless, Key.F12);
        _keyBindings.Add(Actions.Screenshot, Key.F2);
        _keyBindings.Add(Actions.ToggleDebugUi, Key.F3);
        _keyBindings.Add(Actions.SendToNodeEditor, Key.F6);
        _keyBindings.Add(Actions.StartNodeEditor, Key.F7);
        _keyBindings.Add(Actions.CopyNodeTree, Key.F8);
        _keyBindings.Add(Actions.ToggleThirdPerson, Key.F5);
        _keyBindings.Add(Actions.ToggleWireframe, Key.F9);
        _keyBindings.Add(Actions.ToggleChunkBorders, Key.F10);
        _keyBindings.Add(Actions.ToggleMinimap, Key.M);
        _keyBindings.Add(Actions.ToggleCrafting, Key.E);
        _keyBindings.Add(Actions.ToggleDebugCamera, Key.F1);
        _keyBindings.Add(Actions.Up, Key.Space);
        _keyBindings.Add(Actions.Down, Key.ShiftLeft);
        _keyBindings.Add(Actions.Left, Key.A);
        _keyBindings.Add(Actions.Right, Key.D);
        _keyBindings.Add(Actions.Forward, Key.W);
        _keyBindings.Add(Actions.Backward, Key.S);
        _keyBindings.Add(Actions.ToggleMouseLock, Key.F);
        _keyBindings.Add(Actions.ToggleWalkMode, Key.G);
        _keyBindings.Add(Actions.Sprint, Key.ControlLeft);
        _keyBindings.Add(Actions.Zoom, Key.C);
        for (int slot = 0; slot < 9; slot++)
            _keyBindings.Add(Actions.HotbarSlot1 + slot, Key.Number1 + slot);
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
        _mouseBindings.Add(Actions.DestroyBlock, MouseButton.Left);
        _mouseBindings.Add(Actions.PlaceBlock, MouseButton.Right);
        _mouseBindings.Add(Actions.PickBlock, MouseButton.Middle);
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
