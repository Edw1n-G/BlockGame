using EdwinCraft.Input;
using Egui;
using Egui.Containers;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.MainMenu;

/// <summary>Bottom-right list of the play keys; the controls page has all of them.</summary>
internal sealed class ControlsHint(InputManager input) : IUiElement
{
    public void Draw(Context ctx)
    {
        new Egui.Containers.Area("Controlls")
                .Anchor(Align2.RightBottom, new EVec2(20, 10))
                .Show(ctx, ui =>
                {
                    var backgroundFrame = new Egui.Containers.Frame
                    {
                        Fill = Color32.Black,
                        CornerRadius = new CornerRadius { Nw = 5, Ne = 5, Sw = 5, Se = 5 }
                    };

                    backgroundFrame.Show(ui, frameUi =>
                    {
                        // Generated from the action table, so it always matches the keys (and the player's own bindings).
                        new Egui.Grid("menu_controls").Show(frameUi, grid =>
                        {
                            foreach (var (keys, label) in input.ControlRows(a => a.Category is ActionCategory.Movement or ActionCategory.Blocks or ActionCategory.Window))
                            {
                                grid.Label(keys);
                                grid.Label(label);
                                grid.EndRow();
                            }
                        });
                        frameUi.Label(T("menu.controls.hint"));
                    });
                });
    }
}
