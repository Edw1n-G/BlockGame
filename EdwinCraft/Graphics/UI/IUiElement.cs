using Egui;

namespace EdwinCraft.Graphics.UI;

/// <summary>One self-contained part of the UI: a HUD display or a settings window. Drawn once per frame while shown.</summary>
public interface IUiElement
{
    void Draw(Context ctx);
}
