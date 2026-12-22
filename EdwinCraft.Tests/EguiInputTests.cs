using System.Collections.Immutable;
using EdwinCraft.Input;
using Egui;

namespace EdwinCraft.Tests;

public class EguiInputTests
{
    [Fact]
    public void WheelTurnsScrollLists()
    {
        ImmutableArray<Event> events = [new Event.MouseWheel { Unit = MouseWheelUnit.Line, Delta = new EVec2(0, -2) }];
        var wheel = Assert.IsType<Event.MouseWheel>(Assert.Single(GameEguiIntegration.Prepare(events, mouseLocked: false)).Inner);
        Assert.Equal(TouchPhase.Move, wheel.Phase);
        Assert.Equal(-2, wheel.Delta.Y);
    }

    [Fact]
    public void ALockedMouseDoesNotMoveThePointer()
    {
        ImmutableArray<Event> events = [new Event.PointerMoved { Value = new EPos2(3, 4) }, new Event.PointerGone()];
        Assert.IsType<Event.PointerGone>(Assert.Single(GameEguiIntegration.Prepare(events, mouseLocked: true)).Inner);
        Assert.Equal(2, GameEguiIntegration.Prepare(events, mouseLocked: false).Length);
    }

    [Fact]
    public void WhilePlayingTheUiIsMadeAnewOnlyNowAndThen()
    {
        Assert.False(GameEguiIntegration.NeedsRun(mouseLocked: true, input: false, resized: false, secondsSinceLast: 0.01));
        Assert.True(GameEguiIntegration.NeedsRun(mouseLocked: true, input: false, resized: false, secondsSinceLast: 0.04));
        Assert.True(GameEguiIntegration.NeedsRun(mouseLocked: true, input: true, resized: false, secondsSinceLast: 0.01));
        Assert.True(GameEguiIntegration.NeedsRun(mouseLocked: true, input: false, resized: true, secondsSinceLast: 0.01));
        // A menu is open: buttons answer at once.
        Assert.True(GameEguiIntegration.NeedsRun(mouseLocked: false, input: false, resized: false, secondsSinceLast: 0.01));
    }
}
