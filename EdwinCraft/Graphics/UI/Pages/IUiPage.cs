using EdwinCraft.Input;
using Egui;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>
/// A full-screen page over the start menu or the paused game. While it is open no key triggers an action; the page
/// gets them instead. Open pages with <see cref="PageStack.Open"/>.
/// </summary>
public interface IUiPage
{
    /// <param name="close">Closes this page after the frame, like Escape.</param>
    void Draw(Ui ui, Action close);

    /// <summary>A key or mouse button was pressed (Escape goes to <see cref="Back"/>).</summary>
    void Pressed(InputButton button) { }

    /// <summary>Escape: true when the page used it for itself (for example to cancel a selection), false to close.</summary>
    bool Back() => false;

    /// <summary>The page was closed: save what it changed.</summary>
    void Closed() { }
}
