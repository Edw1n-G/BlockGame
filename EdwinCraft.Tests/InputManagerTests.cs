using EdwinCraft.Input;
using System.Numerics;
using Silk.NET.Input;

namespace EdwinCraft.Tests;

public class InputManagerTests
{
    [Fact]
    public void SuspendedInputSuppressesCallbacksAndPollingWithoutDisposingDevices()
    {
        var (manager, keyboard, mouse) = CreateInitializedManager();
        int calls = 0;
        manager.SetActionBindings(Actions.Forward, () => calls++);
        manager.SetActionBindings(Actions.DestroyBlock, () => calls++);
        manager.MouseMoved += _ => calls++;
        keyboard.PressKey(Key.W);
        mouse.PressButton(MouseButton.Left);
        manager.Enabled = false;
        manager.KeyDown(keyboard, Key.W, 0);
        mouse.RaiseDown(MouseButton.Left);
        manager.OnMouseMove(mouse, Vector2.One);
        Assert.False(manager.IsActionPressed(Actions.Forward));
        Assert.False(manager.IsActionPressed(Actions.DestroyBlock));
        Assert.Equal(0, calls);
        manager.Enabled = true;
        manager.KeyDown(keyboard, Key.W, 0);
        mouse.RaiseDown(MouseButton.Left);
        manager.OnMouseMove(mouse, Vector2.One);
        Assert.True(manager.IsActionPressed(Actions.Forward));
        Assert.Equal(3, calls);
    }

    [Fact]
    public void WhileTypingKeysAreLetters_ButTheMenuStillCloses()
    {
        var (manager, keyboard, mouse) = CreateInitializedManager();
        var called = new List<Actions>();
        foreach (var action in new[] { Actions.ToggleCrafting, Actions.Close, Actions.DestroyBlock })
            manager.SetActionBindings(action, () => called.Add(action));
        keyboard.PressKey(Key.W);
        manager.Typing = true;
        manager.KeyDown(keyboard, Key.E, 0);
        Assert.Empty(called);
        Assert.False(manager.IsActionPressed(Actions.Forward));
        manager.KeyDown(keyboard, Key.Escape, 0);
        mouse.RaiseDown(MouseButton.Left);
        Assert.Equal([Actions.Close, Actions.DestroyBlock], called);
        manager.Typing = false;
        manager.KeyDown(keyboard, Key.E, 0);
        Assert.Equal(Actions.ToggleCrafting, called[^1]);
        Assert.True(manager.IsActionPressed(Actions.Forward));
    }

    private static (InputManager manager, FakeKeyboard keyboard, FakeMouse mouse) CreateInitializedManager()
    {
        var manager = new InputManager();
        var keyboard = new FakeKeyboard();
        var mouse = new FakeMouse();
        manager.InitializeDevices(keyboard, mouse);
        return (manager, keyboard, mouse);
    }

    // Behavior without input devices

    [Fact]
    public void IsActionPressed_NoDevicesInitialized_ReturnsFalse()
    {
        var manager = new InputManager();

        Assert.False(manager.IsActionPressed(Actions.Forward));
    }

    // Default key bindings

    [Fact]
    public void IsActionPressed_DefaultForwardBinding_ReflectsKeyboardState()
    {
        var (manager, keyboard, _) = CreateInitializedManager();

        Assert.False(manager.IsActionPressed(Actions.Forward));

        keyboard.PressKey(Key.W);

        Assert.True(manager.IsActionPressed(Actions.Forward));
    }

    [Fact]
    public void IsActionPressed_DefaultMouseBinding_ReflectsMouseState()
    {
        var (manager, _, mouse) = CreateInitializedManager();

        Assert.False(manager.IsActionPressed(Actions.DestroyBlock));

        mouse.PressButton(MouseButton.Left);

        Assert.True(manager.IsActionPressed(Actions.DestroyBlock));
    }

    [Fact]
    public void IsActionPressed_KeyboardBindingTakesPrecedenceOverMouse()
    {
        // A keyboard binding takes precedence over the mouse binding, even when its key is not pressed.
        var (manager, keyboard, mouse) = CreateInitializedManager();
        manager.SetkeyBindings(Actions.DestroyBlock, Key.X);

        mouse.PressButton(MouseButton.Left);

        Assert.False(manager.IsActionPressed(Actions.DestroyBlock));
    }

    // Rebinding keys

    [Fact]
    public void SetkeyBindings_OverridesExistingBinding_OldKeyNoLongerTriggers()
    {
        var (manager, keyboard, _) = CreateInitializedManager();
        manager.SetkeyBindings(Actions.Forward, Key.I);

        keyboard.PressKey(Key.W);

        Assert.False(manager.IsActionPressed(Actions.Forward));
    }

    [Fact]
    public void SetkeyBindings_OverridesExistingBinding_NewKeyTriggers()
    {
        var (manager, keyboard, _) = CreateInitializedManager();
        manager.SetkeyBindings(Actions.Forward, Key.I);

        keyboard.PressKey(Key.I);

        Assert.True(manager.IsActionPressed(Actions.Forward));
    }

    [Fact]
    public void SetkeyBindings_NewActionNotPreviouslyBound_AddsSuccessfully()
    {
        var manager = new InputManager();

        var exception = Record.Exception(() => manager.SetkeyBindings(Actions.PlaceBlock, Key.G));

        Assert.Null(exception);
    }

    // Action callbacks from KeyDown

    [Fact]
    public void KeyDown_BoundKey_InvokesRegisteredCallback()
    {
        var (manager, keyboard, _) = CreateInitializedManager();
        int callCount = 0;
        manager.SetActionBindings(Actions.Forward, () => callCount++);

        manager.KeyDown(keyboard, Key.W, 0);

        Assert.Equal(1, callCount);
    }

    [Fact]
    public void KeyDown_UnboundKey_DoesNotThrow_AndInvokesNothing()
    {
        var (manager, keyboard, _) = CreateInitializedManager();
        int callCount = 0;
        manager.SetActionBindings(Actions.Forward, () => callCount++);

        var exception = Record.Exception(() => manager.KeyDown(keyboard, Key.Z, 0));

        Assert.Null(exception);
        Assert.Equal(0, callCount);
    }

    [Fact]
    public void KeyDown_KeyBoundButNoActionCallbackRegistered_DoesNotThrow()
    {
        var (manager, keyboard, _) = CreateInitializedManager();
        // Forward has a key binding but no callback; initialization registers only ToggleMouseLock.

        var exception = Record.Exception(() => manager.KeyDown(keyboard, Key.W, 0));

        Assert.Null(exception);
    }

    [Fact]
    public void KeyDown_TwoDifferentActionsBoundToSameKey_BothCallbacksFire()
    {
        var (manager, keyboard, _) = CreateInitializedManager();
        manager.SetkeyBindings(Actions.ToggleDebugCamera, Key.Space); // Share Space with the Up action.
        int upCount = 0;
        int debugCount = 0;
        manager.SetActionBindings(Actions.Up, () => upCount++);
        manager.SetActionBindings(Actions.ToggleDebugCamera, () => debugCount++);

        manager.KeyDown(keyboard, Key.Space, 0);

        Assert.Equal(1, upCount);
        Assert.Equal(1, debugCount);
    }

    // Multiple events in one update

    [Fact]
    public void KeyDown_MultipleDifferentKeysInSequence_EachActionFiresIndependently()
    {
        var (manager, keyboard, _) = CreateInitializedManager();
        int forwardCount = 0, leftCount = 0, rightCount = 0;
        manager.SetActionBindings(Actions.Forward, () => forwardCount++);
        manager.SetActionBindings(Actions.Left, () => leftCount++);
        manager.SetActionBindings(Actions.Right, () => rightCount++);

        manager.KeyDown(keyboard, Key.W, 0);
        manager.KeyDown(keyboard, Key.A, 0);
        manager.KeyDown(keyboard, Key.D, 0);

        Assert.Equal(1, forwardCount);
        Assert.Equal(1, leftCount);
        Assert.Equal(1, rightCount);
    }

    [Fact]
    public void KeyDown_SameKeyFiredMultipleTimesInOneTick_CallbackFiresEveryTime()
    {
        // KeyDown invokes callbacks on every event, including OS key repeats without an intervening KeyUp.
        var (manager, keyboard, _) = CreateInitializedManager();
        int callCount = 0;
        manager.SetActionBindings(Actions.Forward, () => callCount++);

        manager.KeyDown(keyboard, Key.W, 0);
        manager.KeyDown(keyboard, Key.W, 0);
        manager.KeyDown(keyboard, Key.W, 0);

        Assert.Equal(3, callCount);
    }

    [Fact]
    public void KeyDown_RapidPressAndRebindBetweenCalls_UsesBindingActiveAtCallTime()
    {
        var (manager, keyboard, _) = CreateInitializedManager();
        int oldActionCount = 0, newActionCount = 0;
        manager.SetActionBindings(Actions.Forward, () => oldActionCount++);
        manager.SetActionBindings(Actions.Backward, () => newActionCount++);

        manager.KeyDown(keyboard, Key.W, 0);
        manager.SetkeyBindings(Actions.Backward, Key.W); // W now triggers both Forward and Backward.
        manager.KeyDown(keyboard, Key.W, 0);

        Assert.Equal(2, oldActionCount);
        Assert.Equal(1, newActionCount);
    }

    // Mouse events

    [Fact]
    public void OnMouseClick_BoundButton_InvokesRegisteredCallback()
    {
        var (manager, _, mouse) = CreateInitializedManager();
        int callCount = 0;
        manager.SetActionBindings(Actions.DestroyBlock, () => callCount++);

        manager.OnMouseDown(mouse, MouseButton.Left);

        Assert.Equal(1, callCount);
    }

    [Fact]
    public void OnMouseClick_UnboundButton_DoesNotThrow()
    {
        var (manager, _, mouse) = CreateInitializedManager();

        var exception = Record.Exception(() => manager.OnMouseDown(mouse, MouseButton.Middle));

        Assert.Null(exception);
    }

    [Fact]
    public void OnMouseMove_RaisesMouseMovedEvent_WithSamePosition()
    {
        var (manager, _, mouse) = CreateInitializedManager();
        Vector2? received = null;
        manager.MouseMoved += pos => received = pos;
        var expectedPosition = new Vector2(123f, 456f);

        manager.OnMouseMove(mouse, expectedPosition);

        Assert.Equal(expectedPosition, received);
    }

    [Fact]
    public void OnMouseMove_MultipleRapidMovements_EventFiresForEachWithCorrectValue()
    {
        var (manager, _, mouse) = CreateInitializedManager();
        var received = new List<Vector2>();
        manager.MouseMoved += pos => received.Add(pos);

        manager.OnMouseMove(mouse, new Vector2(1, 1));
        manager.OnMouseMove(mouse, new Vector2(2, 2));
        manager.OnMouseMove(mouse, new Vector2(3, 3));

        Assert.Equal(3, received.Count);
        Assert.Equal(new Vector2(1, 1), received[0]);
        Assert.Equal(new Vector2(2, 2), received[1]);
        Assert.Equal(new Vector2(3, 3), received[2]);
    }

    [Fact]
    public void OnMouseMove_NoSubscribers_DoesNotThrow()
    {
        var (manager, _, mouse) = CreateInitializedManager();

        var exception = Record.Exception(() => manager.OnMouseMove(mouse, Vector2.Zero));

        Assert.Null(exception);
    }

    // ---------- ToggleMouseLock ----------

    [Fact]
    public void Initialize_MouseLockStartsTrue()
    {
        var (manager, _, _) = CreateInitializedManager();

        Assert.True(manager.IsMouseLocked);
    }

    [Fact]
    public void ToggleMouseLock_ViaDefaultKeyBinding_FlipsLockState()
    {
        var (manager, keyboard, _) = CreateInitializedManager();
        Assert.True(manager.IsMouseLocked);

        manager.KeyDown(keyboard, Key.F, 0);

        Assert.False(manager.IsMouseLocked);
    }

    [Fact]
    public void ToggleMouseLock_PressedTwiceInOneTick_ReturnsToOriginalState()
    {
        // Repeated KeyDown events toggle on every event; this characterizes the current lack of debouncing.
        var (manager, keyboard, _) = CreateInitializedManager();

        manager.KeyDown(keyboard, Key.F, 0);
        manager.KeyDown(keyboard, Key.F, 0);

        Assert.True(manager.IsMouseLocked);
    }

    [Fact]
    public void KeyUp_CurrentlyNoOp_DoesNotThrowAndDoesNotAffectState()
    {
        var (manager, keyboard, _) = CreateInitializedManager();
        bool lockStateBefore = manager.IsMouseLocked;

        var exception = Record.Exception(() => manager.KeyUp(keyboard, Key.F, 0));

        Assert.Null(exception);
        Assert.Equal(lockStateBefore, manager.IsMouseLocked);
    }

    // Independent manager instances

    [Fact]
    public void TwoIndependentInstances_DoNotShareBindingsOrState()
    {
        var manager1 = new InputManager();
        var keyboard1 = new FakeKeyboard();
        var mouse1 = new FakeMouse();
        manager1.InitializeDevices(keyboard1, mouse1);

        var manager2 = new InputManager();
        var keyboard2 = new FakeKeyboard();
        var mouse2 = new FakeMouse();
        manager2.InitializeDevices(keyboard2, mouse2);

        manager1.SetkeyBindings(Actions.Forward, Key.I);

        keyboard2.PressKey(Key.W);

        Assert.True(manager2.IsActionPressed(Actions.Forward));
    }

    [Fact]
    public void TwoIndependentInstances_CanBothBeInitializedWithoutException()
    {
        // Static binding dictionaries previously made a second initialization throw on duplicate keys.
        var exception = Record.Exception(() =>
        {
            var m1 = new InputManager();
            m1.InitializeDevices(new FakeKeyboard(), new FakeMouse());

            var m2 = new InputManager();
            m2.InitializeDevices(new FakeKeyboard(), new FakeMouse());
        });

        Assert.Null(exception);
    }
}
