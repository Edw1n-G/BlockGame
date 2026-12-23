using Egui;

namespace EdwinCraft.Graphics.UI.Hud;

/// <summary>The nine block slots at the bottom of the screen; while walking with how many the player carries (flying is unlimited).</summary>
internal sealed class HotbarView(HudState hud, SlotPainter slots) : IUiElement
{
    public void Draw(Context ctx)
    {
        new Egui.Containers.Area("Hotbar")
            .Anchor(Align2.CenterBottom, new EVec2(0, -60))
            .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.FromBlackAlpha(170), InnerMargin = Margin.Same(4) }
                .Show(ui, content => content.Horizontal(row =>
                {
                    foreach (var (key, id, label) in hud.Hotbar)
                    {
                        bool selected = key - 1 == hud.SelectedSlot;
                        var rect = slots.Draw(ctx, row, id, hud.CountOnBar(key - 1), Sense.Hover, key, selected).Rect;
                        // The selected block's name floats above its slot and the hearts (painted, so it never wraps or resizes the bar).
                        if (selected)
                            row.Painter.Text(new EPos2((rect.Min.X + rect.Max.X) / 2, rect.Min.Y - 10 - SurvivalView.RowsHeight(hud)), Align2.CenterBottom, label,
                                new FontId(14, new FontFamily.Proportional()), SlotPainter.Highlight);
                    }
                })));
    }
}
