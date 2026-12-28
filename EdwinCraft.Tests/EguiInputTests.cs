using System.Collections.Immutable;
using EdwinCraft.Graphics.UI;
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
    public void ControlASelectsAllAndCopies()
    {
        var field = new Field("a world");
        field.Send(Ctrl(Egui.Key.A));
        Assert.Equal("a world", field.Send(new Event.Copy()));
        Assert.Equal("a world", field.Text);
    }

    [Fact]
    public void CuttingTakesTheTextOutAndPastingReplacesIt()
    {
        var field = new Field("a world");
        Assert.Null(field.Send(new Event.Copy())); // Nothing selected.
        field.Send(Ctrl(Egui.Key.A));
        Assert.Equal("a world", field.Send(new Event.Cut()));
        Assert.Equal("", field.Text);
        field.Send(new Event.Paste { Value = "grün" });
        field.Send(Ctrl(Egui.Key.A));
        field.Send(new Event.Paste { Value = "blau" });
        Assert.Equal("blau", field.Text);
    }

    [Fact]
    public void UndoListensToThePrintedLetter()
    {
        // On a German keyboard Z is where a US keyboard has Y.
        static string? German(Silk.NET.Input.Key key) =>
            key switch { Silk.NET.Input.Key.Y => "z", Silk.NET.Input.Key.Z => "y", _ => key.ToString().ToLowerInvariant() };
        var field = new Field("a world", German);
        field.Send(Ctrl(Egui.Key.A));
        field.Send(new Event.Cut());
        field.Send(Ctrl(Egui.Key.Y));
        Assert.Equal("a world", field.Text);
        field.Send(Ctrl(Egui.Key.Z));
        Assert.Equal("", field.Text);
    }

    // As the package reports it: without Command.
    private static Event Ctrl(Egui.Key key) =>
        new Event.Key { LogicalKey = key, PhysicalKey = key, Pressed = true, Modifiers = new Modifiers { Ctrl = true } };

    /// <summary>A text field with the keyboard, in an Egui without a window.</summary>
    private sealed class Field
    {
        private readonly Context _context = new();
        private readonly Func<Silk.NET.Input.Key, string?>? _printed;
        private double _time;
        private string _text;

        public Field(string text, Func<Silk.NET.Input.Key, string?>? printed = null)
        {
            (_text, _printed) = (text, printed);
            Run([]);
            Run([]); // The focus asked for in the first run counts from the second.
        }

        public string Text => _text;

        /// <summary>Gives the field an input; returns what was copied.</summary>
        public string? Send(Event input) => Run([input]);

        private string? Run(ImmutableArray<Event> events)
        {
            var input = new RawInput
            {
                Focused = true,
                Time = _time += 2, // Egui makes a step to undo once the text rests for a second.
                Events = GameEguiIntegration.Prepare(events, mouseLocked: false, printed: _printed)
            };
            return EguiPainter.CopiedText(_context.Run(input, ui => ui.TextEditSingleline(ref _text).RequestFocus()));
        }
    }

    [Fact]
    public void WithoutInputTheUiIsMadeAnewOnlyNowAndThen()
    {
        Assert.False(GameEguiIntegration.NeedsRun(input: false, resized: false, secondsSinceLast: 0.01));
        Assert.True(GameEguiIntegration.NeedsRun(input: false, resized: false, secondsSinceLast: 0.04));
        Assert.True(GameEguiIntegration.NeedsRun(input: true, resized: false, secondsSinceLast: 0.01));
        Assert.True(GameEguiIntegration.NeedsRun(input: false, resized: true, secondsSinceLast: 0.01));
    }
}
