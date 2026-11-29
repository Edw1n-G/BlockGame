using EdwinCraft.Input;
using EdwinCraft.States;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;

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
        public void Enter(GL gl, IInputContext input, InputManager manager, StateManager states) { }
        public void Update(double delta) { calls.Add(name + ".update"); OnUpdate?.Invoke(); }
        public void Exit() => calls.Add(name + ".exit");
        public void Render(double delta) { }
        public void FramebufferResize(Vector2D<int> size) { }
    }
}
