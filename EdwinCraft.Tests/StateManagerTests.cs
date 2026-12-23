using EdwinCraft.Input;
using EdwinCraft.States;
using Silk.NET.Input;
using Silk.NET.Maths;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Tests;

public class StateManagerTests
{
    [Fact]
    public void TransitionsFollowUpdateAndPreserveTransitionsScheduledDuringEnter()
    {
        var calls = new List<string>();
        var first = new State("first", calls);
        var second = new State("second", calls);
        var third = new State("third", calls);
        StateManager manager = null!;
        manager = new(first, state =>
        {
            calls.Add(((State)state).Name + ".enter");
            if (state == second) manager.StateChange(third);
        });
        first.OnUpdate = () => manager.StateChange(second);
        manager.onUpdate(.1);
        Assert.Equal(["first.update", "first.exit", "second.enter"], calls);
        manager.onUpdate(.1);
        Assert.Equal(["first.update", "first.exit", "second.enter", "second.update", "second.exit", "third.enter"], calls);
        manager.onUpdate(.1);
        Assert.Equal("third.update", calls[^1]);
    }

    [Fact]
    public void SchedulingDoesNotExitImmediatelyAndLastRequestWins()
    {
        var calls = new List<string>();
        var first = new State("first", calls);
        var manager = new StateManager(first, s => calls.Add(((State)s).Name + ".enter"));
        manager.StateChange(new State("skipped", calls));
        manager.StateChange(new State("last", calls));
        Assert.Empty(calls);
        manager.onUpdate(.1);
        Assert.Equal(["first.update", "first.exit", "last.enter"], calls);
    }

    private sealed class State(string name, List<string> calls) : IStates
    {
        public string Name => name;
        public Action? OnUpdate;
        public bool CanExit = true;
        public void Enter(Gpu gpu, IInputContext input, InputManager manager, StateManager states) { }
        public void Update(double delta) { calls.Add(name + ".update"); OnUpdate?.Invoke(); }
        public bool TryExit() { calls.Add(name + ".exit"); return CanExit; }
        public void Render(double delta) => calls.Add(name + ".render");
        public void FramebufferResize(Vector2D<int> size) => calls.Add(name + ".resize");
    }

    [Fact]
    public void FailedTransitionRetainsStateAndSuppressesCallbacksUntilExitSucceeds()
    {
        var calls = new List<string>();
        var first = new State("first", calls) { CanExit = false };
        var manager = new StateManager(first, s => calls.Add(((State)s).Name + ".enter"));
        manager.StateChange(new State("second", calls));
        manager.onUpdate(.1);
        manager.onRender(.1);
        manager.onFramebufferResize(new(800, 600));
        manager.onUpdate(.1);
        Assert.Equal(["first.update", "first.exit", "first.exit"], calls);
        first.CanExit = true;
        manager.onUpdate(.1);
        manager.onRender(.1);
        Assert.Equal(["first.update", "first.exit", "first.exit", "first.exit", "second.enter", "second.render"], calls);
    }

    [Fact]
    public void CloseRetriesExitBeforeDisposingSharedResourcesAndCancelsPendingTransition()
    {
        var calls = new List<string>();
        var first = new State("first", calls) { CanExit = false };
        var manager = new StateManager(first, _ => calls.Add("enter"), () =>
        {
            calls.Add("input.dispose");
            calls.Add("gpu.dispose");
        });
        manager.StateChange(new State("second", calls));
        manager.onUpdate(.1);
        Assert.False(manager.TryShutdown());
        manager.onUpdate(.1);
        manager.onRender(.1);
        manager.onFramebufferResize(new(800, 600));
        Assert.Equal(["first.update", "first.exit", "first.exit"], calls);
        first.CanExit = true;
        Assert.True(manager.TryShutdown());
        Assert.True(manager.TryShutdown());
        manager.onUpdate(.1);
        Assert.Equal(["first.update", "first.exit", "first.exit", "first.exit", "input.dispose", "gpu.dispose"], calls);
    }
}
